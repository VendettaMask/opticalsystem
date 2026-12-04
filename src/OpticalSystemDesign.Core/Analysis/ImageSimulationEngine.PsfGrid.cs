using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class ImageSimulationEngine
{
    internal static RgbImage RenderPsfGrid(Optic optic, ImageSimulationConfig config)
    {
        var configuredPitch = ConfiguredPitch(optic, config);
        var sourceWidth = config.SourceImage?.Width ?? config.ImageWidth;
        var sourceHeight = config.SourceImage?.Height ?? config.ImageHeight;
        var dimensions = AnalysisResourceLimits.ResolveImageSimulationDimensions(sourceWidth, sourceHeight, config);
        var activeWidth = dimensions.PreparedWidth - 2 * config.Padding;
        var activeHeight = dimensions.PreparedHeight - 2 * config.Padding;
        if (config.WavelengthsMicrometers.Count is < 1 or > 3)
            throw new ArgumentException("The PSF grid display requires one to three wavelength channels.");
        AnalysisResourceLimits.ValidatePsfSampling(config, config.WavelengthsMicrometers.Count);
        if (optic.ImageSpaceAfocal) AnalysisResourceLimits.ValidateAngularPupilWork(config, config.WavelengthsMicrometers.Count);

        var working = PrepareOptic(optic, config, sourceWidth, sourceHeight);
        var fieldCenter = SamplingFieldCenter(working, config);
        var (halfX, halfY) = ResolveNormalizedFieldExtent(working, config.FieldHeight, activeWidth, activeHeight);
        // PSFs live on the modified source lattice; detector pitch belongs to
        // the subsequent resampling, not this convolution diagnostic.
        var pitch = optic.ImageSpaceAfocal && configuredPitch > 0 ? configuredPitch :
            EstimateDetectorPixelPitch(working, ResolveReferenceWavelength(working, config), halfX, halfY,
                activeWidth, activeHeight, fieldCenter.X, fieldCenter.Y);
        var rows = config.PsfGridRows;
        var cols = config.PsfGridColumns;
        // Place kernels on the same pixel pitch as the image. The field cells are
        // indexed from the lower-left detector pixel, while bitmap rows run down.
        var width = dimensions.PreparedWidth;
        var height = dimensions.PreparedHeight;
        var raster = new double[config.WavelengthsMicrometers.Count, height, width];
        var cellWidth = activeWidth / cols;
        var cellHeight = activeHeight / rows;
        double peak = 0;
        for (var channel = 0; channel < raster.GetLength(0); channel++)
        {
            var wavelength = ResolveWavelength(working, config.WavelengthsMicrometers[channel]);
            var weights = config.UsePolarization || optic.ImageSpaceAfocal ? ImageIlluminationGrid(working, wavelength, halfX, halfY,
                optic.ImageSpaceAfocal ? config.NumRays : Math.Clamp(config.NumRays, 5, 33), fieldCenter.X, fieldCenter.Y, config.UsePolarization, config.UseRelativeIllumination, rows, cols) : null;
            if (weights is not null && !weights.Cast<double>().Any(power => power > 0)) continue;
            var (samples, _, _) = SamplePsfGrid(working, wavelength, config, halfX, halfY, pitch, weights);
            // Display each wavelength relative to its monochromatic PSF peak.
            // Apply field transmission afterwards so relative illumination survives.
            var kernelPeak = 0.0;
            foreach (var intensity in samples) kernelPeak = Math.Max(kernelPeak, intensity);
            if (kernelPeak <= 0) continue;
            for (var field = 0; field < rows * cols; field++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var power = (weights?[field / cols, field % cols] ?? 1) / kernelPeak;
                var startX = config.Padding + (2 * (field % cols) + 1) * cellWidth / 2
                    - PsfCenterColumn(config.PsfSize, optic.ImageSpaceAfocal);
                var startY = height - 1 - config.Padding - (2 * (rows - 1 - field / cols) + 1) * cellHeight / 2
                    - (config.PsfSize - 1) / 2;
                for (var y = Math.Max(0, -startY); y < Math.Min(config.PsfSize, height - startY); y++)
                    for (var x = Math.Max(0, -startX); x < Math.Min(config.PsfSize, width - startX); x++)
                    {
                        var iy = startY + y;
                        var ix = startX + x;
                        raster[channel, iy, ix] += power * samples[field, y * config.PsfSize + x];
                        peak = Math.Max(peak, raster[channel, iy, ix]);
                    }
            }
        }
        if (peak > 0)
            for (var c = 0; c < raster.GetLength(0); c++)
                for (var y = 0; y < raster.GetLength(1); y++)
                    for (var x = 0; x < raster.GetLength(2); x++)
                        raster[c, y, x] /= peak;
        return new RgbImage(width == dimensions.OutputWidth && height == dimensions.OutputHeight
            ? raster : ResizeRgb(raster, dimensions.OutputHeight, dimensions.OutputWidth));
    }
}
