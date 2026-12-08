using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Equidistant polar projection of a detector's incident hemisphere.</summary>
public static class NonSequentialDetectorAngles
{
    public static (double X, double Y) Project(Vector3D direction)
    {
        var radial = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        if (radial == 0) return (0, 0);
        var scale = Math.Atan2(radial, Math.Abs(direction.Z)) / radial * 180 / Math.PI;
        return (direction.X * scale, direction.Y * scale);
    }

    public static double PixelSolidAngle(DetectorRectangleParameters detector, int x, int y)
    {
        if (detector.Polar is { } polar) return polar.PixelSolidAngle(x, detector.PixelsX, detector.PixelsY);
        const double radians = Math.PI / 180;
        var x0 = (detector.AngularXMinDegrees + x * (detector.AngularXMaxDegrees - detector.AngularXMinDegrees) / detector.PixelsX) * radians;
        var x1 = (detector.AngularXMinDegrees + (x + 1) * (detector.AngularXMaxDegrees - detector.AngularXMinDegrees) / detector.PixelsX) * radians;
        var y0 = (detector.AngularYMinDegrees + y * (detector.AngularYMaxDegrees - detector.AngularYMinDegrees) / detector.PixelsY) * radians;
        var y1 = (detector.AngularYMinDegrees + (y + 1) * (detector.AngularYMaxDegrees - detector.AngularYMinDegrees) / detector.PixelsY) * radians;
        const double radius = Math.PI / 2;
        if (Math.Pow(Math.Max(x0, -x1), 2) + Math.Pow(Math.Max(y0, -y1), 2) > radius * radius &&
            (x0 >= 0 || x1 <= 0) && (y0 >= 0 || y1 <= 0)) return 0;

        // Split at every rectangle corner and hemisphere intersection. Between
        // these angles the radial clipping is smooth, including boundary pixels.
        var cuts = new SortedSet<double> { 0, Math.PI / 2, Math.PI, 3 * Math.PI / 2, 2 * Math.PI };
        void Cut(double angle) => cuts.Add((angle + 2 * Math.PI) % (2 * Math.PI));
        foreach (var a in new[] { x0, x1 })
        {
            foreach (var b in new[] { y0, y1 }) Cut(Math.Atan2(b, a));
            if (Math.Abs(a) <= radius) { Cut(Math.Acos(a / radius)); Cut(-Math.Acos(a / radius)); }
        }
        foreach (var b in new[] { y0, y1 })
            if (Math.Abs(b) <= radius) { var angle = Math.Asin(b / radius); Cut(angle); Cut(Math.PI - angle); }

        double Density(double phi)
        {
            double low = 0, high = radius;
            if (!Clip(Math.Cos(phi), x0, x1, ref low, ref high) ||
                !Clip(Math.Sin(phi), y0, y1, ref low, ref high)) return 0;
            return 2 * Math.Sin((high + low) / 2) * Math.Sin((high - low) / 2);
        }
        var points = cuts.ToArray();
        double result = 0;
        var tolerance = 2e-14 * Math.Max(1e-5, (x1 - x0) * (y1 - y0));
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1]; var b = points[i];
            result += Integrate(a, b, Rule(a, b), tolerance, 24);
        }
        return result;

        double Rule(double a, double b)
        {
            ReadOnlySpan<double> nodes = [0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363];
            ReadOnlySpan<double> weights = [0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763];
            var middle = (a + b) / 2; var half = (b - a) / 2;
            double sum = 0;
            for (int i = 0; i < nodes.Length; i++)
                sum += weights[i] * (Density(middle - half * nodes[i]) + Density(middle + half * nodes[i]));
            return sum * half;
        }

        double Integrate(double a, double b, double whole, double error, int depth)
        {
            var m = (a + b) / 2;
            var left = Rule(a, m); var right = Rule(m, b);
            if (Math.Abs(left + right - whole) <= error) return left + right;
            if (depth == 0) throw new InvalidOperationException("探测器角像素立体角积分未收敛。");
            return Integrate(a, m, left, error / 2, depth - 1) + Integrate(m, b, right, error / 2, depth - 1);
        }
    }

    private static bool Clip(double direction, double lower, double upper, ref double minimum, ref double maximum)
    {
        if (Math.Abs(direction) < 1e-15) return lower <= 0 && upper >= 0;
        var a = lower / direction; var b = upper / direction;
        minimum = Math.Max(minimum, Math.Min(a, b));
        maximum = Math.Min(maximum, Math.Max(a, b));
        return maximum > minimum;
    }
}
