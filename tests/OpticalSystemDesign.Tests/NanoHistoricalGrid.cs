using OpticalSystemDesign.MicroOptics;
using System.Runtime.CompilerServices;

namespace OpticalSystemDesign.Tests;

// Isolated identities for the pre-Meep stencil and analytic voxel tests.
// Never linked into the application or used to compute a reference spectrum.

internal static class NanoHistoricalGrid
{
    // Integrate the actual periodic solid over a voxel centred on an electric
    // edge. Air is the unoccupied fraction. Subtract displaced substrate even
    // when an object crosses z = 0 or the back of the substrate.
    internal static double FillEdge(NanoUnitCell cell, double x, double y, double z,
        double dx, double dy, double dz, int axis, Span<double> fill)
    {
        fill.Clear();
        double z0 = z - dz / 2, z1 = z + dz / 2, bottom = -cell.Scene.Thickness;
        double slab = Overlap(z0, z1, bottom, 0) / dz;
        int substrate = (int)cell.Scene.BaseMaterial;
        fill[substrate] = slab;
        double normal = slab is > 0 and < 1 ? dx * dy : 0;
        double projected = axis == 2 ? normal : 0;
        foreach (var obj in cell.Objects)
        {
            double low = Math.Max(z0, obj.Z - obj.Height / 2);
            double high = Math.Min(z1, obj.Z + obj.Height / 2);
            if (high <= low) continue;
            double height = high - low;
            double a = Math.IEEERemainder(x - obj.X, cell.X), b = Math.IEEERemainder(y - obj.Y, cell.Y);
            double area = 0, side = 0, along = 0;
            if (obj.Shape == NanoShape.Box)
            {
                double lx = Width(a, dx, obj.Width, cell.X), ly = Width(b, dy, obj.Length, cell.Y);
                area = lx * ly;
                double nx = lx > 0 && lx < dx ? ly : 0, ny = ly > 0 && ly < dy ? lx : 0;
                side = nx + ny;
                along = axis == 0 ? nx : axis == 1 ? ny : 0;
            }
            else
            {
                // At a periodic seam the same voxel can intersect two images
                // on either axis. Use exact disc/rectangle areas and the
                // area gradient as a local sidewall normal.
                double r = obj.Radius;
                for (int i = -1; i <= 1; i++)
                {
                    double u = a + i * cell.X;
                    if (Math.Abs(u) >= r + dx / 2) continue;
                    for (int j = -1; j <= 1; j++)
                    {
                        double v = b + j * cell.Y;
                        if (Math.Abs(v) >= r + dy / 2) continue;
                        double x0 = u - dx / 2, x1 = u + dx / 2, y0 = v - dy / 2, y1 = v + dy / 2;
                        double part = Disc(r, x1, y1) - Disc(r, x0, y1) - Disc(r, x1, y0) + Disc(r, x0, y0);
                        if (part <= 0) continue;
                        area += part;
                        double gx = Chord(r, x1, y0, y1) - Chord(r, x0, y0, y1);
                        double gy = Chord(r, y1, x0, x1) - Chord(r, y0, x0, x1);
                        double length = Math.Sqrt(gx * gx + gy * gy);
                        if (length == 0) continue;
                        side += length;
                        along += axis == 0 ? gx * gx / length : axis == 1 ? gy * gy / length : 0;
                    }
                }
            }
            if (area <= 0) continue;
            double footprint = Math.Min(1, area / (dx * dy));
            fill[(int)obj.Material] += footprint * height / dz;
            fill[substrate] -= footprint * Overlap(low, high, bottom, 0) / dz;
            double cap = height < dz * (1 - 1e-12) ? area : 0;
            normal += side * height + cap;
            projected += along * height + (axis == 2 ? cap : 0);
        }
        for (int i = 0; i < fill.Length; i++)
            fill[i] = fill[i] < 1e-12 ? 0 : fill[i] >= 1 - 1e-12 ? 1 : fill[i];
        return normal > 0 ? Math.Clamp(projected / normal, 0, 1) : 0;
    }

    private static double Overlap(double a, double b, double lo, double hi) => Math.Max(0, Math.Min(b, hi) - Math.Max(a, lo));

    private static double Width(double offset, double step, double size, double pitch)
    {
        if (size == pitch) return step;
        double a = Math.Abs(offset) - step / 2, b = a + step;
        double length = Overlap(a, b, -size / 2, size / 2) + Overlap(a, b, pitch - size / 2, pitch + size / 2);
        return length >= step * (1 - 1e-12) ? step : length;
    }

    private static double Chord(double r, double x, double lo, double hi)
    {
        double half = Math.Sqrt(Math.Max(0, (r - x) * (r + x)));
        return Overlap(lo, hi, -half, half);
    }

    // Oriented area from the disc centre to (x,y), by integrating the
    // circular arc only over the part not occupied by the rectangle.
    private static double Disc(double r, double x, double y)
    {
        double u = Math.Min(Math.Abs(x), r), v = Math.Min(Math.Abs(y), r);
        double start = Math.Sqrt((r - v) * (r + v));
        double area = u * v;
        if (u > start)
            area = .5 * (start * v + u * Math.Sqrt((r - u) * (r + u))
                + r * r * (Math.Asin(u / r) - Math.Asin(start / r)));
        return Math.CopySign(area, x * y);
    }

    // At full weight this is the staggered (27,-1)/24 derivative.
    // With variable weights the backward operator must be the negative
    // transpose, including at the last smooth edge before an interface.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double Forward(double[] e, double[] w, int m, int i, int p, int pp)
    {
        double d = e[p] - e[i];
        return d + w[i] * (d - (e[i] - e[m])) + w[p] * (d - (e[pp] - e[p]));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double Backward(double[] h, double[] w, int mm, int m, int i, int p) =>
        (1 + 2 * w[i]) * (h[i] - h[m]) - w[m] * (h[m] - h[mm]) - w[p] * (h[p] - h[i]);
}
