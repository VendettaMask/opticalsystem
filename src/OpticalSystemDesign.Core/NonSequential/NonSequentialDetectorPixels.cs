namespace OpticalSystemDesign.Core.NonSequential;

internal readonly record struct NonSequentialPixelContribution(int X, int Y, double Weight);

public static class NonSequentialDetectorPixels
{
    internal static bool RequiresSpatialIdentity(NonSequentialDocument document) => document.Objects.Any(o =>
        o.Parameters is DetectorRectangleParameters d && (d.UsePixelInterpolation || d.PixelsX > 1 || d.PixelsY > 1));

    public static bool TrySpatialIndex(double coordinate, double extent, int count, out int index)
    {
        index = -1;
        if (!(extent > 0) || !double.IsFinite(extent) || count < 1 ||
            !double.IsFinite(coordinate) || coordinate < -extent / 2 || coordinate > extent / 2) return false;
        // A hit exactly on an internal spatial boundary belongs to the lower
        // pixel. Do not introduce an epsilon that moves nearby physical hits.
        index = Math.Clamp((int)Math.Ceiling((coordinate / extent + .5) * count) - 1, 0, count - 1);
        return true;
    }

    internal static int Interpolate(double x, double y, DetectorRectangleParameters parameters,
        Span<NonSequentialPixelContribution> contributions)
    {
        if (contributions.Length < 4) throw new ArgumentException("Four contribution slots are required.", nameof(contributions));
        if (!TryIndex(x, parameters.WidthMillimeters, parameters.PixelsX, out _)
            || !TryIndex(y, parameters.HeightMillimeters, parameters.PixelsY, out _)) return 0;
        var u = (x / parameters.WidthMillimeters + .5) * parameters.PixelsX - .5;
        var v = (y / parameters.HeightMillimeters + .5) * parameters.PixelsY - .5;
        var left = (int)Math.Floor(u); var bottom = (int)Math.Floor(v);
        var fx = u - left; var fy = v - bottom; var count = 0;
        for (var iy = 0; iy < 2; iy++) for (var ix = 0; ix < 2; ix++)
        {
            var weight = (ix == 0 ? 1 - fx : fx) * (iy == 0 ? 1 - fy : fy);
            if (weight <= 0) continue;
            var column = Math.Clamp(left + ix, 0, parameters.PixelsX - 1);
            var row = Math.Clamp(bottom + iy, 0, parameters.PixelsY - 1);
            var existing = 0;
            for (; existing < count; existing++)
                if (contributions[existing].X == column && contributions[existing].Y == row) break;
            if (existing < count)
                contributions[existing] = contributions[existing] with { Weight = contributions[existing].Weight + weight };
            else contributions[count++] = new(column, row, weight);
        }
        return count;
    }

    internal static bool TryIndex(double coordinate, double extent, int count, out int index)
    {
        index = -1;
        if (!double.IsFinite(coordinate) || coordinate < -extent / 2 || coordinate > extent / 2) return false;
        // The physical rectangle includes both edges. The positive edge belongs
        // to the last pixel, rather than a nonexistent pixel numbered count.
        index = Math.Clamp((int)Math.Floor((coordinate / extent + 0.5) * count), 0, count - 1);
        return true;
    }
}
