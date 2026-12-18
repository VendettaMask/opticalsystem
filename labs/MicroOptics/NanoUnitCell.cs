namespace OpticalSystemDesign.MicroOptics;

// A rectangular periodic unit cell, repeated in XY. Z = 0 at the top of the finite substrate.
// CountX/Y and BaseX/Y determine how many copies the editor draws, not an aperture.
internal sealed class NanoUnitCell
{
    internal NanoScene Scene { get; }
    internal double X { get; }
    internal double Y { get; }
    internal NanoStructure[] Objects { get; }
    internal double[] Interfaces { get; }
    // A continuous ridge cannot couple to additional harmonics along
    // its length. The preview length therefore never becomes a diffraction pitch.
    internal bool UniformX { get; }
    internal bool UniformY { get; }

    internal NanoUnitCell(NanoScene scene)
    {
        Scene = scene.Validate();
        var origin = scene.Structures.FirstOrDefault();
        X = origin?.PitchX ?? 300;
        Y = origin?.PitchY ?? 300;
        // Translating the entire cell changes order phases but not power.
        Objects = scene.Structures.Select(s => s with
        {
            X = Wrap(s.X - origin!.X, X),
            Y = Wrap(s.Y - origin!.Y, Y)
        }).ToArray();
        for (int i = 0; i < Objects.Length; i++)
        {
            var s = Objects[i];
            if (s.PitchX != X || s.PitchY != Y)
                throw new InvalidDataException("周期求解要求各结构使用相同的 X、Y 周期。");
            if (s.SizeX > X || s.SizeY > Y)
                throw new InvalidDataException("结构尺寸超出周期，请增大周期或减小结构尺寸。");
            for (int j = 0; j < i; j++)
                if (Overlap(s, Objects[j]))
                    throw new InvalidDataException("同一周期内的结构重叠，请检查位置、尺寸及周期边界。");
        }
        UniformX = scene.UniformX;
        UniformY = scene.UniformY;
        Interfaces = Objects.SelectMany(s => new[] { s.Z + s.Height / 2, s.Z - s.Height / 2 })
            .Append(0).Append(-scene.Thickness).Distinct().OrderDescending().ToArray();
    }

    private static double Wrap(double x, double period) => Math.IEEERemainder(x, period);

    private bool Overlap(NanoStructure a, NanoStructure b)
    {
        if (Math.Abs(a.Z - b.Z) >= (a.Height + b.Height) / 2) return false;
        double dx = Math.Abs(Wrap(a.X - b.X, X)), dy = Math.Abs(Wrap(a.Y - b.Y, Y));
        if (a.Shape == NanoShape.Box && b.Shape == NanoShape.Box)
            return dx < (a.Width + b.Width) / 2 && dy < (a.Length + b.Length) / 2;
        if (a.Shape == NanoShape.Box) (a, b) = (b, a);
        double radius = a.Radius;
        if (b.Shape == NanoShape.Cylinder) radius += b.Radius;
        else
        {
            dx = Math.Max(0, dx - b.Width / 2);
            dy = Math.Max(0, dy - b.Length / 2);
        }
        return dx * dx + dy * dy < radius * radius;
    }

    internal NanoMaterial? Background(double z) => z <= 0 && z > -Scene.Thickness ? Scene.BaseMaterial : null;

    internal NanoMaterial? MaterialAt(double x, double y, double z)
    {
        foreach (var s in Objects)
        {
            if (z > s.Z + s.Height / 2 || z <= s.Z - s.Height / 2) continue;
            double a = Wrap(x - s.X, X), b = Wrap(y - s.Y, Y);
            // If both edges fall on Yee sites, including both would add a whole
            // grid line of material. Full-width ridges also include the wrap seam.
            if (s.Shape == NanoShape.Cylinder ? a * a + b * b <= s.Radius * s.Radius
                : (s.Width == X || (a >= -s.Width / 2 && a < s.Width / 2)) &&
                  (s.Length == Y || (b >= -s.Length / 2 && b < s.Length / 2))) return s.Material;
        }
        return Background(z);
    }
}
