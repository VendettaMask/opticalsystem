using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Rotational lens caps, flat annular shoulders and a straight tapered rim.</summary>
internal static class StandardLensBoundary
{
    internal static bool IsFullConicAperture(double radius, double shape, double clear) =>
        shape > 0 && double.IsFinite(radius) && Math.Abs(radius) >= 1e-12
        && clear >= Math.Abs(radius) / Math.Sqrt(shape);

    internal static double SagAtRadius(double radius, double conic, double radial)
    {
        // At the represented equator the axial coordinate is known. The
        // sag square root can otherwise magnify roundoff and expose the rim.
        var shape = 1 + conic;
        if (shape > 0 && double.IsFinite(radius) && Math.Abs(radius) >= 1e-12
            && radial == Math.Abs(radius) / Math.Sqrt(shape))
            return radius / shape;
        return RotationalSurfaceEquation.StandardSag(radius, conic, radial, 0);
    }

    internal static (double X, double Y, double MinZ, double MaxZ) Bounds(StandardLensParameters lens)
    {
        var radius = Math.Max(lens.SemiDiameterMillimeters, lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters);
        var front = SagAtRadius(lens.FrontRadiusMillimeters, lens.FrontConic, lens.FrontClearRadius ?? lens.SemiDiameterMillimeters);
        var back = lens.CenterThicknessMillimeters + SagAtRadius(lens.BackRadiusMillimeters, lens.BackConic,
            lens.BackClearRadius ?? lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters);
        return (radius, radius, Math.Min(0, Math.Min(front, back)), Math.Max(lens.CenterThicknessMillimeters, Math.Max(front, back)));
    }

    internal static void Validate(StandardLensParameters lens)
    {
        var frontEdge = lens.SemiDiameterMillimeters;
        var backEdge = lens.BackMechanicalRadius ?? frontEdge;
        var frontClear = lens.FrontClearRadius ?? frontEdge;
        var backClear = lens.BackClearRadius ?? backEdge;
        var front = new StandardGeometry(lens.FrontRadiusMillimeters, lens.FrontConic);
        var back = new StandardGeometry(lens.BackRadiusMillimeters, lens.BackConic);
        double F(double r) => SagAtRadius(front.Radius, front.Conic, Math.Min(r, frontClear));
        double B(double r) => lens.CenterThicknessMillimeters + SagAtRadius(back.Radius, back.Conic, Math.Min(r, backClear));
        var z1 = F(frontClear); var z2 = B(backClear);
        if (!double.IsFinite(z1) || !double.IsFinite(z2) || z2 - z1 <= 1e-9)
            throw new InvalidDataException("透镜机械边缘的曲面定义域或厚度无效。");
        var limit = Math.Min(frontEdge, backEdge);
        var samples = new List<double> { lens.InnerRadiusMillimeters, limit, Math.Min(limit, frontClear), Math.Min(limit, backClear) };
        // The only interior stationary point of the difference of two conic sags.
        if (lens.FrontRadiusMillimeters * lens.BackRadiusMillimeters > 0 && lens.FrontConic != lens.BackConic)
        {
            var r2 = (lens.FrontRadiusMillimeters * lens.FrontRadiusMillimeters - lens.BackRadiusMillimeters * lens.BackRadiusMillimeters)
                / (lens.FrontConic - lens.BackConic);
            if (r2 > lens.InnerRadiusMillimeters * lens.InnerRadiusMillimeters && r2 < Math.Pow(Math.Min(limit, Math.Min(frontClear, backClear)), 2)) samples.Add(Math.Sqrt(r2));
        }
        if (samples.Any(r => !double.IsFinite(B(r) - F(r)) || B(r) - F(r) <= 1e-9))
            throw new InvalidDataException("透镜的前后曲面或平面环带相交。");
        if (frontEdge == backEdge) return;
        // Check the tapered rim against each curved cap, including the region
        // outside the smaller mechanical radius. Annuli meet this rim at its ends.
        var slope = (z2 - z1) / (backEdge - frontEdge);
        var intercept = z1 - slope * frontEdge;
        CheckCap(front, lens.FrontRadiusMillimeters, lens.FrontConic, 0, frontClear, frontEdge);
        CheckCap(back, lens.BackRadiusMillimeters, lens.BackConic, lens.CenterThicknessMillimeters, backClear, backEdge);

        void CheckCap(StandardGeometry geometry, double radius, double conic, double offset, double clear, double ownEdge)
        {
            if (radius == 0) return; // Plane caps/shoulders can only meet a monotone rim at its endpoint.
            var c = intercept - offset; var k = 1 + conic;
            var a = 1 + k * slope * slope; var b = 2 * slope * (k * c - radius); var d = c * (k * c - 2 * radius);
            var roots = new List<double>();
            if (a == 0) { if (b != 0) roots.Add(-d / b); }
            else
            {
                var discriminant = b * b - 4 * a * d;
                if (discriminant >= 0)
                {
                    var q = -.5 * (b + Math.CopySign(Math.Sqrt(discriminant), b));
                    if (q == 0) roots.Add(-b / (2 * a));
                    else { roots.Add(q / a); roots.Add(d / q); }
                }
            }
            if (roots.Any(r => r >= Math.Min(frontEdge, backEdge) && r <= Math.Max(frontEdge, backEdge)
                && r <= clear && Math.Abs(r - ownEdge) > 1e-8
                && Math.Abs(SagAtRadius(geometry.Radius, geometry.Conic, r) + offset - (slope * r + intercept)) < 1e-8))
                throw new InvalidDataException("透镜锥形侧壁与光学曲面相交。");
        }
    }
}
