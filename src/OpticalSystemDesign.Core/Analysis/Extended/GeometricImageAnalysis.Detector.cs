using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed partial class GeometricImageAnalysis
{
    // Uniform incoherent extended source, centered on field 1. The chief is a
    // coordinate reference. Only rays transmitted by every aperture add power.
    private AnalysisData TraceDetector()
    {
        if (Optic.ImageSpaceAfocal || _detectorWidth <= 0 || _fieldHeight <= 0)
            throw new AnalysisDataUnavailableException(Name, "A finite detector width and a positive source field height are required.");
        AnalysisResourceLimits.ValidateSimulationDimensions(_detectorPixels, _detectorPixels, Name);
        ArgumentOutOfRangeException.ThrowIfLessThan(_raysInThousands, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_raysInThousands, 5000);
        var source = _source ?? ImageSimulationEngine.CreateSourceImage(_sourcePattern, _imageSize, _imageSize);
        var sourceWeights = new double[source.Height, source.Width];
        for (var row = 0; row < source.Height; row++)
            for (var col = 0; col < source.Width; col++)
                sourceWeights[row, col] = Enumerable.Range(0, source.Channels).Average(ch => source[ch, row, col]);
        var total = sourceWeights.Cast<double>().Sum();
        if (total <= 0) throw new AnalysisDataUnavailableException(Name, "The source contains no radiant power.");

        var tracer = Optic.SequentialRayTracer;
        var waves = Optic.Wavelengths.Where(w => w.Weight > 0).ToArray();
        if (waves.Length == 0) throw new AnalysisDataUnavailableException(Name, "No wavelength has positive weight.");
        var waveSum = waves.Sum(w => w.Weight);
        var center = Optic.Fields.FirstOrDefault();
        var midX = center?.X ?? 0;
        var midY = center?.Y ?? 0;
        var chief = tracer.RayGenerator.GenerateAtPhysicalField(midX, midY, 0, 0,
            (waves.FirstOrDefault(w => w.IsPrimary) ?? waves[0]).Micrometers, Optic.RayAimingEnabled).Rays[0];
        var reference = tracer.DiagnoseAperturesForPower(chief, stopAtIncidentImage: true).UnclippedImage
            ?? throw new AnalysisDataUnavailableException(Name, "The reference ray has no image-plane intercept.");
        var detector = Optic.SurfaceGroup.Items[^1];
        var origin = detector.CoordinateSystem.ToLocalPoint(reference.Position);
        var pitch = _detectorWidth / _detectorPixels;
        var bin = new double[_detectorPixels, _detectorPixels];
        var rng = new Random(5347);
        var batch = new List<RealRay>(512);
        var launched = 0;
        var collected = 0.0;
        var request = TraceRequest.IncidentSurface(Optic.SurfaceGroup.Items.Count - 1) with { ComputeOpticalPhase = false };

        void Accumulate()
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            using var trace = tracer.Trace(new RealRayBundle(batch), request);
            for (var i = 0; i < batch.Count; i++)
            {
                if (!trace.TryGetSample(i, Optic.SurfaceGroup.Items.Count - 1, out var hit) || hit.Vignetted || hit.Intensity <= 0) continue;
                var p = detector.CoordinateSystem.ToLocalPoint(hit.Position) - origin;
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
            ["DetectorPixels"] = _detectorPixels, ["DetectorWidthMm"] = _detectorWidth,
            ["LaunchedRays"] = launched, ["CollectedPowerWatts"] = collected,
            ["PeakIrradianceWattsPerSquareMillimeter"] = peak / (pitch * pitch)
        }, series, [series], PlotPanes: [pane], PlotPaneColumns: 1);
    }
}
