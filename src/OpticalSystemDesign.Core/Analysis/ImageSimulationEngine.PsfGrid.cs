using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class ImageSimulationEngine
{
    internal static RgbImage RenderPsfGrid(Optic optic, ImageSimulationConfig config)
    {
        _ = ConfiguredPitch(optic, config);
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
        var pitch = EstimateDetectorPixelPitch(working, ResolveReferenceWavelength(working, config), halfX, halfY,
            activeWidth, activeHeight, fieldCenter.X, fieldCenter.Y);
        var rows = config.PsfGridRows;
        var cols = config.PsfGridColumns;
        // Place kernels on the same pixel pitch as the image. The field cells are
        // indexed from the lower-left detector pixel, while bitmap rows run down.
        var width = dimensions.PreparedWidth;
        var height = dimensions.PreparedHeight;
        var raster = new double[config.WavelengthsMicrometers.Count, height, width];
        var localPeak = optic.ImageSpaceAfocal && NormalizeAberrationMode(config.AberrationMode) == "Geometric";
        double peak = 0;
        for (var channel = 0; channel < raster.GetLength(0); channel++)
        {
            var wavelength = ResolveWavelength(working, config.WavelengthsMicrometers[channel]);
            var weights = config.UsePolarization || optic.ImageSpaceAfocal ? ImageIlluminationGrid(working, wavelength, halfX, halfY,
                optic.ImageSpaceAfocal ? config.NumRays : Math.Clamp(config.NumRays, 5, 33), fieldCenter.X, fieldCenter.Y, config.UsePolarization, config.UseRelativeIllumination, rows, cols) : null;
            if (weights is not null && !weights.Cast<double>().Any(power => power > 0)) continue;
            var (samples, _, _) = SamplePsfGrid(working, wavelength, config, halfX, halfY, pitch, weights);
            // The afocal geometric grid compares the shapes of separate spot histograms.
            // A broader off-axis spot has fewer rays in its brightest bin even at
            // equal transmission. Normalize its display locally, then apply the
            // measured field power. The energy-normalized convolution PSFs are unchanged.
            var channelPeak = 0.0;
            if (!localPeak)
                foreach (var intensity in samples) channelPeak = Math.Max(channelPeak, intensity);
            for (var field = 0; field < rows * cols; field++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var kernelPeak = channelPeak;
                if (localPeak)
                    for (var bin = 0; bin < samples.GetLength(1); bin++)
                        kernelPeak = Math.Max(kernelPeak, samples[field, bin]);
                if (kernelPeak <= 0) continue;
                var power = (weights?[field / cols, field % cols] ?? 1) / kernelPeak;
                var startX = config.Padding + PsfFieldCenter(field % cols, cols, activeWidth)
                    - PsfCenterColumn(config.PsfSize, optic.ImageSpaceAfocal);
                var startY = config.Padding + PsfFieldCenter(field / cols, rows, activeHeight, fromBottom: true)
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
        if (width != dimensions.OutputWidth || height != dimensions.OutputHeight)
            raster = ResamplePsfDisplay(raster, dimensions.OutputHeight, dimensions.OutputWidth, out peak);
        if (peak > 0)
            for (var c = 0; c < raster.GetLength(0); c++)
                for (var y = 0; y < raster.GetLength(1); y++)
                    for (var x = 0; x < raster.GetLength(2); x++)
                        raster[c, y, x] /= peak;
        return new RgbImage(raster);
    }

    private static int PsfFieldCenter(int index, int count, int length, bool fromBottom = false)
    {
        // Keep the whole-cell origin and the subpixel-grid fallback. For a
        // fractional pitch, anchor the centre field on the lower detector
        // pixel (bitmap rows run downwards) and round each offset independently.
        if (length <= count || length % count == 0) return (2 * index + 1) * length / (2 * count);
        int centre = fromBottom ? length / 2 : (length - 1) / 2;
        double offset = (2 * index + 1 - count) * (double)length / (2 * count);
        return centre + (int)Math.Round(offset, MidpointRounding.AwayFromZero);
    }

    // A point-like PSF can fall between all nearest-neighbour samples on a
    // coarser display. Integrate overlapping cells of the diagnostic only,
    // using integer endpoints in a unit common to the two pixel grids.
    internal static double[,,] ResamplePsfDisplay(double[,,] source, int height, int width, out double peak)
    {
        int h = source.GetLength(1), w = source.GetLength(2);
        var output = new double[source.GetLength(0), height, width];
        peak = 0;
        for (int c = 0; c < source.GetLength(0); c++)
            for (int row = 0; row < height; row++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                int top = row * h, bottom = top + h;
                for (int col = 0; col < width; col++)
                {
                    int left = col * w, right = left + w;
                    double sum = 0;
                    for (int y = top / height; y * height < bottom; y++)
                    {
                        int dy = Math.Min(bottom, (y + 1) * height) - Math.Max(top, y * height);
                        for (int x = left / width; x * width < right; x++)
                        {
                            int dx = Math.Min(right, (x + 1) * width) - Math.Max(left, x * width);
                            sum += source[c, y, x] * dx * dy;
                        }
                    }
                    output[c, row, col] = sum / (w * h);
                    peak = Math.Max(peak, output[c, row, col]);
                }
            }
        return output;
    }
}
