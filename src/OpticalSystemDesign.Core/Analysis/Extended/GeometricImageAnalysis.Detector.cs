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
        (GeometricImageMetricsResult)TraceDetector(true, fieldNumber, wavelengthNumber, surfaceNumber).Values["Metrics"];

    // Weighted incoherent extended source, centered on the selected field. The chief is a
    // coordinate reference. Only rays transmitted by every aperture add power.
    private AnalysisData TraceDetector(bool metricsOnly = false, int fieldNumber = 1, int wavelengthNumber = 0, int surfaceNumber = 0)
    {
        if (Optic.ImageSpaceAfocal || !metricsOnly && _detectorWidth <= 0 || _fieldHeight <= 0)
            throw new AnalysisDataUnavailableException(Name, "A finite detector width and a positive source field height are required.");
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
        var chief = tracer.RayGenerator.GenerateAtPhysicalField(midX, midY, 0, 0,
            (waves.FirstOrDefault(w => w.IsPrimary) ?? waves[0]).Micrometers, Optic.RayAimingEnabled).Rays[0];
        var reference = metricsOnly ? null : tracer.DiagnoseAperturesForPower(chief,
            stopAtIncidentImage: true).UnclippedImage
            ?? throw new AnalysisDataUnavailableException(Name, "The reference ray has no image-plane intercept.");
        var detector = Optic.SurfaceGroup.Items[targetIndex];
        var origin = reference is null ? OpticalSystemDesign.Core.Backend.Vector3D.Zero : detector.CoordinateSystem.ToLocalPoint(reference.Position);
        var pitch = metricsOnly ? 0 : _detectorWidth / _detectorPixels;
        var bin = new double[metricsOnly ? 1 : _detectorPixels, metricsOnly ? 1 : _detectorPixels];
        var rng = new Random(5347);
        var batch = new List<RealRay>(512);
        var launched = 0;
        var collected = 0.0;
        var weightSum = 0d; var meanX = 0d; var meanY = 0d; var momentX = 0d; var momentY = 0d;
        var request = TraceRequest.IncidentSurface(targetIndex) with { ComputeOpticalPhase = false };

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
                var x = (int)Math.Floor(p.X / pitch + _detectorPixels * .5);
                var y = (int)Math.Floor(p.Y / pitch + _detectorPixels * .5);
                if ((uint)x >= _detectorPixels || (uint)y >= _detectorPixels) continue;
                bin[y, x] += hit.Intensity;
                collected += hit.Intensity;
            }
            batch.Clear();
        }

        foreach (var wave in waves)
            for (var row = 0; row < source.Height; row++)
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
        if (batch.Count > 0) Accumulate();
        var rmsX = weightSum > 0 ? Math.Sqrt(Math.Max(0, momentX / weightSum)) : double.NaN;
        var rmsY = weightSum > 0 ? Math.Sqrt(Math.Max(0, momentY / weightSum)) : double.NaN;
        var metrics = new GeometricImageMetricsResult(weightSum, weightSum > 0 ? meanX : double.NaN,
            weightSum > 0 ? meanY : double.NaN, rmsX, rmsY, double.Hypot(rmsX, rmsY));
        if (metricsOnly)
        {
            return new AnalysisData(Name, new Dictionary<string, object>
            { ["Metrics"] = metrics });
        }
        var peak = bin.Cast<double>().Max();
        var pitchInLensUnits = pitch / Optic.LensLengthUnit.Millimeters();
        var pixelArea = pitchInLensUnits * pitchInLensUnits;
        var points = new List<AnalysisPoint>(bin.Length);
        for (var y = 0; y < _detectorPixels; y++)
            for (var x = 0; x < _detectorPixels; x++)
            {
                var gray = peak > 0 ? bin[y, x] / peak : 0;
                points.Add(new AnalysisPoint(x, y, Value: bin[y, x] / pixelArea, Red: gray, Green: gray, Blue: gray));
            }
        var series = new AnalysisSeries("X (px)", "Y (px)", points, AnalysisSeriesKind.Raster,
            ValueLabel: $"W/{Optic.LensLengthUnit.Symbol()}²", ColorMap: AnalysisColorMap.Gray,
            ValueMinimum: 0, ValueMaximum: peak / pixelArea);
        var pane = new AnalysisPlotPane(Name, [series], new AnalysisPlotOptions(EqualAspect: true, HideAxes: true,
            XMinimum: -.5, XMaximum: _detectorPixels - .5, YMinimum: -.5, YMaximum: _detectorPixels - .5));
        return new AnalysisData(Name, new Dictionary<string, object>
        {
            ["Metrics"] = metrics,
            ["DetectorPixels"] = _detectorPixels, ["DetectorWidthMm"] = _detectorWidth,
            ["LaunchedRays"] = launched, ["CollectedPowerWatts"] = collected,
            ["PeakIrradianceWattsPerSquareMillimeter"] = peak / (pitch * pitch)
        }, series, [series], PlotPanes: [pane], PlotPaneColumns: 1);
    }
}
