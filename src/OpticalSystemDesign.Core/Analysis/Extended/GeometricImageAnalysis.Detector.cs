using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed record GeometricImageMetricsResult(double Efficiency, double CentroidX, double CentroidY,
    double RmsX, double RmsY, double RmsRadius);

public sealed partial class GeometricImageAnalysis
{
    public GeometricImageMetricsResult GenerateMetrics(int fieldNumber = 1, int wavelengthNumber = 0, int surfaceNumber = 0) =>
        (GeometricImageMetricsResult)(_traceSettings is null
            ? TraceDetector(true, fieldNumber, wavelengthNumber, surfaceNumber)
            : TraceConfiguredImage(true, fieldNumber, wavelengthNumber, surfaceNumber)).Values["Metrics"];

    // Weighted incoherent extended source, centered on the selected field. The chief is a
    // coordinate reference. Only rays transmitted by every aperture add power.
    private AnalysisData TraceDetector(bool metricsOnly = false, int fieldNumber = 1, int wavelengthNumber = 0, int surfaceNumber = 0)
    {
        if (Optic.ImageSpaceAfocal || !double.IsFinite(_detectorWidth) || _detectorWidth < 0
            || !double.IsFinite(_fieldHeight) || _fieldHeight < 0 || metricsOnly && _fieldHeight == 0)
            throw new AnalysisDataUnavailableException(Name, "Finite nonnegative detector width and source field width are required; metrics require a positive source width.");
        if (!metricsOnly) AnalysisResourceLimits.ValidateSimulationDimensions(_detectorPixels, _detectorPixels, Name);
        if (fieldNumber < 1 || fieldNumber > Optic.Fields.Count || wavelengthNumber < 0 || wavelengthNumber > Optic.Wavelengths.Count)
            throw new ArgumentOutOfRangeException(nameof(fieldNumber));
        var targetIndex = surfaceNumber == 0 ? Optic.SurfaceGroup.Items.Count - 1
            : Optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.Number == surfaceNumber);
        if (targetIndex < Optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop) || targetIndex < 1)
            throw new NotSupportedException("Geometric image metrics require a surface at or after the stop.");
        ArgumentOutOfRangeException.ThrowIfLessThan(_raysInThousands, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_raysInThousands, 5000);
        var source = _source ?? ImageSimulationEngine.CreateSourceImage(_sourcePattern, _imageSize, _imageSize);
        var sourceWeights = new double[source.Height, source.Width];
        for (var row = 0; row < source.Height; row++)
            for (var col = 0; col < source.Width; col++)
                sourceWeights[row, col] = Enumerable.Range(0, source.Channels).Average(ch => source[ch, row, col]);
        if (sourceWeights.Cast<double>().Any(value => !double.IsFinite(value) || value < 0))
            throw new AnalysisDataUnavailableException(Name, "Source radiant power must be finite and nonnegative.");
        var total = sourceWeights.Cast<double>().Sum();
        if (!double.IsFinite(total) || total <= 0) throw new AnalysisDataUnavailableException(Name, "The source contains no finite radiant power.");

        var tracer = Optic.SequentialRayTracer;
        var waves = wavelengthNumber == 0 ? Optic.Wavelengths.Where(w => w.Weight > 0).ToArray()
            : new[] { new Wavelength { Nanometers = Optic.Wavelengths[wavelengthNumber - 1].Nanometers, Weight = 1, IsPrimary = true } };
        if (waves.Length == 0) throw new AnalysisDataUnavailableException(Name, "No wavelength has positive weight.");
        var waveSum = waves.Sum(w => w.Weight);
        if (!double.IsFinite(waveSum)) throw new AnalysisDataUnavailableException(Name, "The spectral weight sum is not finite.");
        var emittingPixels = sourceWeights.Cast<double>().LongCount(value => value > 0);
        if (1000L * _raysInThousands + emittingPixels * waves.Length > AnalysisResourceLimits.MaximumAnalysisRayWork)
            throw new AnalysisDataUnavailableException(Name, "The source exceeds the shared ray-work budget.");
        var center = Optic.Fields[fieldNumber - 1];
        var midX = center?.X ?? 0;
        var midY = center?.Y ?? 0;
        var request = TraceRequest.IncidentSurface(targetIndex) with { ComputeOpticalPhase = false };
        var chief = tracer.RayGenerator.GenerateAtPhysicalField(midX, midY, 0, 0,
            (waves.FirstOrDefault(w => w.IsPrimary) ?? waves[0]).Micrometers, Optic.RayAimingEnabled).Rays[0];
        var detector = Optic.SurfaceGroup.Items[targetIndex];
        var origin = OpticalSystemDesign.Core.Backend.Vector3D.Zero;
        if (!metricsOnly)
        {
            // An obscured chief may still define coordinates; only actual source
            // rays must pass all apertures to contribute detected power.
            var reference = targetIndex == Optic.SurfaceGroup.Items.Count - 1
                ? tracer.DiagnoseAperturesForPower(chief, stopAtIncidentImage: true).UnclippedImage
                : tracer.TraceApertureDiagnosticHistory(chief).History.FirstOrDefault(sample => sample.SurfaceNumber == detector.Number);
            if (reference is null) throw new AnalysisDataUnavailableException(Name, "The reference ray has no intercept on the selected surface.");
            origin = detector.CoordinateSystem.ToLocalPoint(reference.Position);
        }
        var scatter = !metricsOnly && _display == GeometricImageDisplay.SpotDiagram;
        var retainHits = !metricsOnly && (scatter || _detectorWidth == 0);
        if (retainHits && 1000L * _raysInThousands + emittingPixels * waves.Length > AnalysisResourceLimits.MaximumSimulationPixels)
            throw new AnalysisDataUnavailableException(Name, "Spot diagrams and automatic detector sizing exceed the retained-ray budget; reduce ray count or set a fixed detector width.");
        var hits = new List<(double X, double Y, double Power, int Wave)>();
        var pitch = metricsOnly ? 0 : _detectorWidth / _detectorPixels;
        var bin = new double[metricsOnly ? 1 : _detectorPixels, metricsOnly ? 1 : _detectorPixels];
        var rng = new Random(5347);
        var batch = new List<RealRay>(512);
        var launched = 0;
        var collected = 0.0;
        var weightSum = 0d; var meanX = 0d; var meanY = 0d; var momentX = 0d; var momentY = 0d;
        var waveIndex = 0;

        void Bin(double x, double y, double power)
        {
            var col = (int)Math.Floor(x / pitch + _detectorPixels * .5);
            var row = (int)Math.Floor(y / pitch + _detectorPixels * .5);
            if ((uint)col >= _detectorPixels || (uint)row >= _detectorPixels) return;
            bin[row, col] += power;
            collected += power;
        }

        void Accumulate()
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            using var trace = tracer.Trace(new RealRayBundle(batch), request);
            for (var i = 0; i < batch.Count; i++)
            {
                if (!trace.TryGetSample(i, targetIndex, out var hit) || hit.Vignetted || hit.Intensity <= 0) continue;
                var local = detector.CoordinateSystem.ToLocalPoint(hit.Position);
                var nextWeight = weightSum + hit.Intensity; var dx = local.X - meanX; var dy = local.Y - meanY;
                meanX += dx * hit.Intensity / nextWeight; meanY += dy * hit.Intensity / nextWeight;
                momentX += hit.Intensity * dx * (local.X - meanX); momentY += hit.Intensity * dy * (local.Y - meanY);
                weightSum = nextWeight;
                if (metricsOnly) continue;
                var p = local - origin;
                if (retainHits) hits.Add((p.X, p.Y, hit.Intensity, waveIndex));
                else Bin(p.X, p.Y, hit.Intensity);
            }
            batch.Clear();
        }

        foreach (var wave in waves)
        {
            for (var row = 0; row < source.Height; row++)
            {
                for (var col = 0; col < source.Width; col++)
                {
                    var fraction = sourceWeights[row, col] / total * wave.Weight / waveSum;
                    var count = (int)Math.Ceiling(1000.0 * _raysInThousands * fraction);
                    for (var i = 0; i < count; i++)
                    {
                        var fx = midX + (col + rng.NextDouble() - source.Width * .5) * _fieldHeight / source.Height;
                        var fy = midY + (source.Height * .5 - row - rng.NextDouble()) * _fieldHeight / source.Height;
                        var radius = Math.Sqrt(rng.NextDouble());
                        var angle = 2 * Math.PI * rng.NextDouble();
                        var ray = tracer.RayGenerator.GenerateAtPhysicalField(fx, fy, radius * Math.Cos(angle),
                            radius * Math.Sin(angle), wave.Micrometers, Optic.RayAimingEnabled).Rays[0];
                        batch.Add(ray with { Intensity = ray.Intensity * fraction / count });
                        launched++;
                        if (batch.Count == batch.Capacity) Accumulate();
                    }
                }
                ComputationProgress.Report(ComputationStage.RayTracing, waveIndex * source.Height + row + 1, waves.Length * source.Height);
            }
            if (batch.Count > 0) Accumulate();
            waveIndex++;
        }
        var rmsX = weightSum > 0 ? Math.Sqrt(Math.Max(0, momentX / weightSum)) : double.NaN;
        var rmsY = weightSum > 0 ? Math.Sqrt(Math.Max(0, momentY / weightSum)) : double.NaN;
        var metrics = new GeometricImageMetricsResult(weightSum, weightSum > 0 ? meanX : double.NaN,
            weightSum > 0 ? meanY : double.NaN, rmsX, rmsY, double.Hypot(rmsX, rmsY));
        if (metricsOnly)
        {
            return new AnalysisData(Name, new Dictionary<string, object>
            { ["Metrics"] = metrics });
        }
        if (weightSum <= 0)
            throw new AnalysisDataUnavailableException(Name, "No unvignetted rays reached the selected surface; check apertures, surface and source field width.");
        var width = _detectorWidth;
        if (retainHits)
        {
            // Fit real intercepts, never a substitute PSF or a fabricated image.
            if (width == 0) width = Math.Max(1e-9, 2.1 * hits.Max(hit => Math.Max(Math.Abs(hit.X), Math.Abs(hit.Y))));
            pitch = width / _detectorPixels;
            if (!scatter) foreach (var hit in hits) Bin(hit.X, hit.Y, hit.Power);
            else collected = weightSum; // The spot scale never clips rays.
        }
        if (collected <= 0)
            throw new AnalysisDataUnavailableException(Name, "No rays fell inside the detector; increase detector width or use automatic sizing.");
        var values = new Dictionary<string, object>
        {
            ["Metrics"] = metrics,
            ["Pipeline"] = "Direct geometric ray tracing",
            ["DetectorPixels"] = _detectorPixels,
            ["DetectorWidthMm"] = width,
            ["LaunchedRays"] = launched,
            ["CollectedPowerWatts"] = collected,
            ["DisplayAs"] = _display.ToString()
        };
        if (scatter)
        {
            var groups = hits.GroupBy(hit => hit.Wave).Select(group => new AnalysisSeries("X (mm)", "Y (mm)",
                group.Select(hit => new AnalysisPoint(hit.X, hit.Y, Value: hit.Power)).ToArray(), AnalysisSeriesKind.Scatter,
                Name: $"{waves[group.Key].Micrometers:G6} µm", ColorIndex: group.Key, MarkerSize: 1,
                XQuantity: AnalysisAxisQuantity.ImageHeight, XUnit: AnalysisAxisUnit.Millimeter,
                YQuantity: AnalysisAxisQuantity.ImageHeight, YUnit: AnalysisAxisUnit.Millimeter,
                ValueQuantity: AnalysisAxisQuantity.Intensity, ValueUnit: AnalysisAxisUnit.Watt)).ToArray();
            var pane = new AnalysisPlotPane(Name, groups, new AnalysisPlotOptions(EqualAspect: true, ShowLegend: true));
            return new AnalysisData(Name, values, groups[0], groups, PlotPanes: [pane], PlotPaneColumns: 1);
        }
        var peak = bin.Cast<double>().Max();
        var pitchInLensUnits = pitch / Optic.LensLengthUnit.Millimeters();
        var pixelArea = pitchInLensUnits * pitchInLensUnits;
        var points = new List<AnalysisPoint>(bin.Length);
        for (var y = 0; y < _detectorPixels; y++)
            for (var x = 0; x < _detectorPixels; x++)
            {
                var gray = peak > 0 ? bin[y, x] / peak : 0;
                points.Add(_display == GeometricImageDisplay.GrayScale
                    ? new AnalysisPoint(x, y, Value: bin[y, x] / pixelArea, Red: gray, Green: gray, Blue: gray)
                    : new AnalysisPoint(x, y, Value: bin[y, x] / pixelArea));
            }
        var series = new AnalysisSeries("X (px)", "Y (px)", points,
            _display == GeometricImageDisplay.GrayScale ? AnalysisSeriesKind.Raster : AnalysisSeriesKind.Heatmap,
            ValueLabel: $"W/{Optic.LensLengthUnit.Symbol()}²",
            ColorMap: _display == GeometricImageDisplay.GrayScale ? AnalysisColorMap.Gray : AnalysisColorMap.Viridis,
            ValueMinimum: 0, ValueMaximum: peak / pixelArea,
            XQuantity: AnalysisAxisQuantity.Pixel, XUnit: AnalysisAxisUnit.Pixel,
            YQuantity: AnalysisAxisQuantity.Pixel, YUnit: AnalysisAxisUnit.Pixel);
        var detectorPane = new AnalysisPlotPane(Name, [series], new AnalysisPlotOptions(EqualAspect: true, HideAxes: true,
            XMinimum: -.5, XMaximum: _detectorPixels - .5, YMinimum: -.5, YMaximum: _detectorPixels - .5));
        values["PeakIrradianceWattsPerSquareMillimeter"] = peak / (pitch * pitch);
        return new AnalysisData(Name, values, series, [series], PlotPanes: [detectorPane], PlotPaneColumns: 1);
    }
}
