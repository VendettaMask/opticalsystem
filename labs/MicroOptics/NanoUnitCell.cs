namespace OpticalSystemDesign.MicroOptics;

// A rectangular periodic unit cell, repeated in XY. Z = 0 at the top of the finite substrate.
// CountX/Y and BaseX/Y determine how many copies the editor draws, not an aperture.
internal sealed class NanoUnitCell
{
    internal NanoScene Scene { get; }
    // Native comparison controls. Setting a nonzero Bloch momentum merely
    // to disable mirror symmetry also changes Meep's real/complex source.
    internal bool UseXMirror { get; init; } = true;
    internal bool ForceComplexFields { get; init; }
    internal double X { get; }
    internal double Y { get; }
    internal NanoStructure[] Objects { get; }
    internal double[] Interfaces { get; }
    // A continuous ridge cannot couple to additional harmonics along
    // its length. The preview length therefore never becomes a diffraction pitch.
    internal bool UniformX { get; }
    internal bool UniformY { get; }

    internal NanoUnitCell(NanoScene scene, bool centerFirst = true)
    {
        Scene = scene.Validate();
        if (scene.Finite != null) throw new InvalidDataException("有限器件请使用有限区域场仿真。");
        var origin = scene.Structures.FirstOrDefault();
        X = origin?.PitchX ?? 300;
        Y = origin?.PitchY ?? 300;
        // The editor anchors its periodic cell at the first solid. When
        // importing an already positioned Yee lattice, retain its origin:
        // a fractional-cell translation changes point sampling at a contact.
        Objects = scene.Structures.Select(s => s with
        {
            X = Wrap(s.X - (centerFirst ? origin!.X : 0), X),
            Y = Wrap(s.Y - (centerFirst ? origin!.Y : 0), Y)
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
}
