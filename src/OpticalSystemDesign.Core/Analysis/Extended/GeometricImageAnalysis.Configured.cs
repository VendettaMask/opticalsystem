using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed partial class GeometricImageAnalysis
{
    private sealed class ImageMoments
    {
        public double Weight, X, Y, XX, YY;
        public void Add(double x, double y, double power)
        {
            if (power <= 0) return;
            var next = Weight + power; var dx = x - X; var dy = y - Y;
            X += dx * power / next; Y += dy * power / next;
            XX += power * dx * (x - X); YY += power * dy * (y - Y); Weight = next;
        }
        public GeometricImageMetricsResult Result(double denominator)
        {
            var rx = Weight > 0 ? Math.Sqrt(Math.Max(0, XX / Weight)) : double.NaN;
            var ry = Weight > 0 ? Math.Sqrt(Math.Max(0, YY / Weight)) : double.NaN;
            return new(denominator > 0 ? Weight / denominator : 0, Weight > 0 ? X : double.NaN,
                Weight > 0 ? Y : double.NaN, rx, ry, double.Hypot(rx, ry));
        }
    }
    private readonly record struct ImageHit(double X, double Y, double Power, int Wave, bool Valid);

    private AnalysisData TraceConfiguredImage(bool metricsOnly, int fieldNumber, int wavelengthNumber, int surfaceNumber)
    {
        var settings = _traceSettings ?? new(); settings.Validate();
        if (!double.IsFinite(_fieldHeight) || _fieldHeight < 0 || !double.IsFinite(_detectorWidth) || _detectorWidth < 0)
            throw new ArgumentException("Source and detector widths must be finite and nonnegative.");
        if (!metricsOnly) AnalysisResourceLimits.ValidateSimulationDimensions(_detectorPixels, _detectorPixels, Name);
        ArgumentOutOfRangeException.ThrowIfLessThan(_raysInThousands, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_raysInThousands, 5000);
        if (fieldNumber < 1 || fieldNumber > Optic.Fields.Count || wavelengthNumber < 0 || wavelengthNumber > Optic.Wavelengths.Count)
            throw new ArgumentOutOfRangeException(nameof(fieldNumber));
        var target = surfaceNumber == 0 ? Optic.SurfaceGroup.Items.Count - 1
            : Optic.SurfaceGroup.Items.ToList().FindIndex(s => s.Number == surfaceNumber);
        if (target < 1) throw new ArgumentOutOfRangeException(nameof(surfaceNumber));
        var optic = Optic;
        if (settings.RemoveVignettingFactors || !settings.ScatterRays && optic.SurfaceGroup.Items.Any(s => s.ScatteringModel is not null)
            || settings.UsePolarization)
        {
            optic = Optic.CreateMeritEvaluationCopy(); // Detached cache; source document stays untouched.
            if (settings.RemoveVignettingFactors)
                foreach (var f in optic.Fields)
                { f.VignetteFactorX = f.VignetteFactorY = f.VignetteDecenterX = f.VignetteDecenterY = f.VignetteAngleDegrees = 0; }
            if (!settings.ScatterRays) foreach (var s in optic.SurfaceGroup.Items) s.ScatteringModel = null;
        }
        if (settings.ScatterRays && optic.SurfaceGroup.Items.Take(target).Any(s => s.ScatteringModel is not null))
            throw new AnalysisDataUnavailableException(Name, "Sequential statistical direction scattering is not supported; a scalar scatter-loss approximation cannot substitute for scattered rays.");
        OpticCapabilityPreflight.EnsureSupported(optic, OpticCapabilityOperation.RayTrace);
        var allWaves = optic.Wavelengths.ToArray();
        var waves = allWaves.Select((w, i) => (Wave: w, Number: i + 1))
            .Where(w => wavelengthNumber == 0 ? w.Wave.Weight > 0 : w.Number == wavelengthNumber).ToArray();
        if (waves.Length == 0) throw new AnalysisDataUnavailableException(Name, "No selected wavelength has positive power.");
        var spectralSum = wavelengthNumber == 0 ? waves.Sum(w => w.Wave.Weight) : 1;
        if (!double.IsFinite(spectralSum) || spectralSum <= 0) throw new ArgumentException("Invalid spectral weights.");
        var tracer = optic.SequentialRayTracer;
        if (settings.UsePolarization)
        {
            var responses = new Dictionary<int, SurfaceCoatingResponse>();
            var designs = new Dictionary<string, SurfaceCoatingResponse>(StringComparer.OrdinalIgnoreCase);
            foreach (var surface in optic.SurfaceGroup.Items.Skip(1).Take(target - 1))
                if (surface.CoatingModel is NoneCoatingModel && !string.IsNullOrWhiteSpace(surface.ReferencedCoating)
                    && !surface.ReferencedCoating.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                {
                    if (!designs.TryGetValue(surface.ReferencedCoating, out var response))
                        designs[surface.ReferencedCoating] = response = _coatingResolver?.Invoke(surface.ReferencedCoating, waves.Select(w => w.Wave.Micrometers).ToArray())
                            ?? throw new AnalysisDataUnavailableException(Name, $"Unresolved polarization coating: {surface.ReferencedCoating}.");
                    responses[surface.Number] = response;
                }
            tracer.ImageSimulationCoatings = responses;
        }
        var source = _source ?? ImageSimulationEngine.CreateSourceImage(_sourcePattern, _imageSize, _imageSize);
        var sourceWeights = new double[source.Height, source.Width];
        for (var row = 0; row < source.Height; row++) for (var col = 0; col < source.Width; col++)
        {
            var v = Enumerable.Range(0, source.Channels).Average(c => source[c, row, col]);
            if (!double.IsFinite(v) || v < 0) throw new AnalysisDataUnavailableException(Name, "Source power must be finite and nonnegative.");
            sourceWeights[row, col] = v;
        }
        var total = sourceWeights.Cast<double>().Sum();
        if (!double.IsFinite(total) || total <= 0) throw new AnalysisDataUnavailableException(Name, "The source contains no positive power.");
        var emitting = sourceWeights.Cast<double>().LongCount(v => v > 0);
        var workBound = 1000L * _raysInThousands + emitting * waves.Length;
        if (workBound > AnalysisResourceLimits.MaximumAnalysisRayWork) throw new AnalysisDataUnavailableException(Name, "Ray-work budget exceeded.");
        var scatter = !metricsOnly && _display == GeometricImageDisplay.SpotDiagram;
        var retain = !metricsOnly && (scatter || _detectorWidth == 0 || settings.Reference == GeometricImageReference.Centroid);
        if (retain && workBound > AnalysisResourceLimits.MaximumSimulationPixels)
            throw new AnalysisDataUnavailableException(Name, "Retained-ray budget exceeded; use a fixed detector and a non-centroid reference, or fewer rays.");
        var detector = optic.SurfaceGroup.Items[target];
        var center = optic.Fields[fieldNumber - 1];
        var origin = Vector3D.Zero;
        if (!metricsOnly && settings.Reference is GeometricImageReference.ChiefRay or GeometricImageReference.PrimaryChiefRay)
        {
            var wave = settings.Reference == GeometricImageReference.PrimaryChiefRay
                ? allWaves.FirstOrDefault(w => w.IsPrimary) ?? allWaves[0]
                : wavelengthNumber > 0 ? allWaves[wavelengthNumber - 1] : allWaves.FirstOrDefault(w => w.IsPrimary) ?? waves[0].Wave;
            var chief = tracer.RayGenerator.GenerateAtPhysicalField(center.X, center.Y, 0, 0, wave.Micrometers, optic.RayAimingEnabled).Rays[0];
            var reference = tracer.DiagnoseGeometricImageRay(chief, target, false).UnclippedImage
                ?? throw new AnalysisDataUnavailableException(Name, "No geometric reference intercept on the selected surface.");
            origin = detector.CoordinateSystem.ToLocalPoint(reference.Position);
        }
        var surfaceMoments = new ImageMoments(); var imageMoments = new ImageMoments();
        var hits = new List<ImageHit>();
        var bins = new double[metricsOnly ? 1 : _detectorPixels, metricsOnly ? 1 : _detectorPixels];
        var width = _detectorWidth; var launchedPower = 0d; var launched = 0; var currentWave = 0;
        var totalRays = waves.Sum(selected => sourceWeights.Cast<double>().Sum(weight => (long)Math.Ceiling(
            1000d * _raysInThousands * (weight / total * (wavelengthNumber == 0 ? selected.Wave.Weight : 1) / spectralSum))));
        long completedRays = 0;
        var rng = new Random(5347); var batch = new List<RealRay>(512);
        var angle = settings.RotationDegrees * Math.PI / 180; var cos = Math.Cos(angle); var sin = Math.Sin(angle);

        void Deposit(ImageHit hit)
        {
            if (!hit.Valid || hit.Power <= 0) return;
            var x = hit.X - origin.X; var y = hit.Y - origin.Y;
            if (x < -width / 2 || x >= width / 2 || y < -width / 2 || y >= width / 2) return;
            imageMoments.Add(hit.X, hit.Y, hit.Power);
            var pitch = width / _detectorPixels;
            if (!settings.PixelInterpolation)
            { bins[(int)Math.Floor(y / pitch + _detectorPixels * .5), (int)Math.Floor(x / pitch + _detectorPixels * .5)] += hit.Power; return; }
            var gx = x / pitch + (_detectorPixels - 1) * .5; var gy = y / pitch + (_detectorPixels - 1) * .5;
            var x0 = (int)Math.Floor(gx); var y0 = (int)Math.Floor(gy); var tx = gx - x0; var ty = gy - y0;
            for (var j = 0; j < 2; j++) for (var i = 0; i < 2; i++)
                bins[Math.Clamp(y0 + j, 0, _detectorPixels - 1), Math.Clamp(x0 + i, 0, _detectorPixels - 1)]
                    += hit.Power * (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
        }
        void Accumulate()
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var results = new OpticalSystemDesign.Core.Raytrace.ApertureRayDiagnostic[batch.Count];
            try
            {
                Parallel.For(0, batch.Count, new ParallelOptions { CancellationToken = ComputationCancellation.Current }, i =>
                    results[i] = tracer.DiagnoseGeometricImageRay(batch[i], target, settings.UsePolarization));
            }
            catch (AggregateException error)
            { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.Flatten().InnerExceptions[0]).Throw(); throw; }
            for (var i = 0; i < batch.Count; i++)
            {
                var result = results[i]; var sample = result.UnclippedImage;
                if (sample is null) continue;
                var p = detector.CoordinateSystem.ToLocalPoint(sample.Position);
                var direction = detector.CoordinateSystem.ToLocalDirection(sample.IncidentDirection ?? sample.Direction);
                var na = settings.NumericalAperture == 0 ? 0 : (sample.RefractiveIndexBefore
                    ?? throw new AnalysisDataUnavailableException(Name, "The selected surface has no incident refractive index."))
                    * double.Hypot(direction.X, direction.Y) / direction.Length;
                var power = settings.UsePolarization ? result.PolarizationWeightedIntensity ?? 0 : sample.Intensity;
                var withinNA = settings.NumericalAperture == 0 || na <= settings.NumericalAperture;
                var valid = result.InsideAllApertures && withinNA;
                var hit = new ImageHit(p.X, p.Y, power, currentWave, valid);
                if (valid) surfaceMoments.Add(p.X, p.Y, power);
                if (retain && withinNA && (valid || scatter && !settings.DeleteVignetted)) hits.Add(hit);
                else if (!metricsOnly && !scatter) Deposit(hit);
            }
            completedRays += batch.Count;
            batch.Clear();
            ComputationProgress.Report(ComputationStage.RayTracing, completedRays, totalRays);
        }
        ComputationProgress.Report(ComputationStage.RayTracing, 0, totalRays);
        foreach (var selected in waves)
        {
            for (var row = 0; row < source.Height; row++)
            {
                for (var col = 0; col < source.Width; col++)
                {
                    var fraction = sourceWeights[row, col] / total * (wavelengthNumber == 0 ? selected.Wave.Weight : 1) / spectralSum;
                    var count = (int)Math.Ceiling(1000d * _raysInThousands * fraction);
                    for (var i = 0; i < count; i++)
                    {
                        var x = (col + rng.NextDouble() - source.Width * .5) * _fieldHeight / source.Width;
                        var y = (source.Height * .5 - row - rng.NextDouble()) * _fieldHeight / source.Width;
                        if (settings.OddParity) y = -y;
                        var radius = Math.Sqrt(rng.NextDouble()); var phi = 2 * Math.PI * rng.NextDouble();
                        var ray = tracer.RayGenerator.GenerateAtPhysicalField(center.X + cos * x - sin * y,
                            center.Y + sin * x + cos * y, radius * Math.Cos(phi), radius * Math.Sin(phi),
                            selected.Wave.Micrometers, optic.RayAimingEnabled).Rays[0];
                        var sourceCosine = settings.Source == GeometricImageSource.Lambertian
                            ? Math.Abs(optic.SurfaceGroup.Items[0].CoordinateSystem.ToLocalDirection(ray.Direction).Z / ray.Direction.Length) : 1;
                        ray = ray with { Intensity = ray.Intensity * fraction / count * sourceCosine };
                        launchedPower += ray.Intensity; launched++; batch.Add(ray);
                        if (batch.Count == batch.Capacity) Accumulate();
                    }
                }
                if (batch.Count > 0) Accumulate();
            }
            currentWave++;
        }
        if (!double.IsFinite(launchedPower) || launchedPower <= 0) throw new AnalysisDataUnavailableException(Name, "No finite source power enters the pupil.");
        var surfaceMetrics = surfaceMoments.Result(launchedPower);
        if (metricsOnly) return new AnalysisData(Name, new Dictionary<string, object> { ["Metrics"] = surfaceMetrics });
        if (settings.Reference == GeometricImageReference.Centroid)
        {
            if (surfaceMoments.Weight <= 0) throw new AnalysisDataUnavailableException(Name, "The centroid reference is undefined without detected power.");
            origin = new(surfaceMoments.X, surfaceMoments.Y, 0);
        }
        if (retain)
        {
            if (width == 0)
            {
                if (hits.Count == 0) throw new AnalysisDataUnavailableException(Name, "No rays reached the selected surface; automatic detector extent is undefined.");
                width = Math.Max(1e-9, 2.1 * hits.Max(h => Math.Max(Math.Abs(h.X - origin.X), Math.Abs(h.Y - origin.Y))));
            }
            if (!scatter) foreach (var hit in hits) Deposit(hit);
        }
        var metrics = scatter ? surfaceMetrics : imageMoments.Result(launchedPower);
        metrics = metrics with { CentroidX = metrics.CentroidX - origin.X, CentroidY = metrics.CentroidY - origin.Y };
        var values = new Dictionary<string, object>
        {
            ["EfficiencyPercent"] = metrics.Efficiency * 100,
            ["LaunchedRays"] = launched,
            ["CollectedPowerWatts"] = metrics.Efficiency * settings.TotalWatts,
            ["DetectorWidthMm"] = width,
            ["Efficiency"] = metrics.Efficiency,
            ["Metrics"] = metrics,
            ["SurfaceMetrics"] = surfaceMetrics,
            ["TotalWatts"] = settings.TotalWatts,
            ["DetectorPixels"] = _detectorPixels,
            ["Pipeline"] = "Direct geometric ray tracing",
            ["DisplayAs"] = _display.ToString(),
            ["Reference"] = settings.Reference.ToString(),
            ["ReferenceXmm"] = origin.X,
            ["ReferenceYmm"] = origin.Y,
            ["UsePolarization"] = settings.UsePolarization,
            ["NumericalAperture"] = settings.NumericalAperture
        };
        if (scatter)
        {
            var groups = hits.GroupBy(h => h.Wave).Select(g => new AnalysisSeries("X (mm)", "Y (mm)",
                g.Select(h => new AnalysisPoint(h.X - origin.X, h.Y - origin.Y, Value: h.Valid ? h.Power / launchedPower * settings.TotalWatts : 0)).ToArray(),
                AnalysisSeriesKind.Scatter, Name: $"{waves[g.Key].Wave.Micrometers:G6} µm", ColorIndex: waves[g.Key].Number - 1,
                MarkerSize: 1, XQuantity: AnalysisAxisQuantity.ImageHeight, XUnit: AnalysisAxisUnit.Millimeter,
                YQuantity: AnalysisAxisQuantity.ImageHeight, YUnit: AnalysisAxisUnit.Millimeter,
                ValueQuantity: AnalysisAxisQuantity.Intensity, ValueUnit: AnalysisAxisUnit.Watt)).ToArray();
            if (groups.Length == 0) groups = [new("X (mm)", "Y (mm)", [], AnalysisSeriesKind.Scatter,
                XQuantity: AnalysisAxisQuantity.ImageHeight, XUnit: AnalysisAxisUnit.Millimeter,
                YQuantity: AnalysisAxisQuantity.ImageHeight, YUnit: AnalysisAxisUnit.Millimeter)];
            return new AnalysisData(Name, values, groups[0], groups,
                PlotPanes: [new(Name, groups, new(EqualAspect: true, ShowLegend: true))], PlotPaneColumns: 1);
        }
        var pitchInLensUnits = width / _detectorPixels / optic.LensLengthUnit.Millimeters();
        var factor = settings.TotalWatts / launchedPower / (pitchInLensUnits * pitchInLensUnits);
        ComputationProgress.Report(ComputationStage.PreparingResults, 0, _detectorPixels);
        var peak = 0d;
        for (var y = 0; y < _detectorPixels; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < _detectorPixels; x++) peak = Math.Max(peak, bins[y, x]);
        }
        peak *= factor;
        values["PeakIrradianceWattsPerSquareMillimeter"] = peak / Math.Pow(optic.LensLengthUnit.Millimeters(), 2);
        var points = new List<AnalysisPoint>(bins.Length);
        for (var y = 0; y < _detectorPixels; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < _detectorPixels; x++)
            {
                var v = bins[y, x] * factor; var gray = peak > 0 ? v / peak : 0;
                points.Add(_display == GeometricImageDisplay.GrayScale
                    ? new(x, y, Value: v, Red: gray, Green: gray, Blue: gray) : new(x, y, Value: v));
            }
            ComputationProgress.Report(ComputationStage.PreparingResults, y + 1, _detectorPixels);
        }
        var series = new AnalysisSeries("X (px)", "Y (px)", points,
            _display == GeometricImageDisplay.GrayScale ? AnalysisSeriesKind.Raster : AnalysisSeriesKind.Heatmap,
            ValueLabel: $"W/{optic.LensLengthUnit.Symbol()}²", ValueMinimum: 0, ValueMaximum: peak,
            ColorMap: _display == GeometricImageDisplay.GrayScale ? AnalysisColorMap.Gray : AnalysisColorMap.Viridis,
            XQuantity: AnalysisAxisQuantity.Pixel, XUnit: AnalysisAxisUnit.Pixel, YQuantity: AnalysisAxisQuantity.Pixel, YUnit: AnalysisAxisUnit.Pixel);
        return new AnalysisData(Name, values, series, [series], PlotPanes: [new(Name, [series], new(EqualAspect: true, HideAxes: true,
            XMinimum: -.5, XMaximum: _detectorPixels - .5, YMinimum: -.5, YMaximum: _detectorPixels - .5))], PlotPaneColumns: 1);
    }
}
