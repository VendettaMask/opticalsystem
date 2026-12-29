using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Contracts;

/// <summary>A prism in the common world frame of the creation preview.</summary>
public sealed record PrismPlacement(NonSequentialPrism Design, double X = 0, double Y = 0, double Z = 0)
{
    // The 3010 layout uses a 19 mm right prism and an oblique, truncated entrance wedge.
    // B's origin is the first vertex of its mating edge. All dimensions here are millimetres.
    public static PrismQuadrilateral Wedge { get; } = new(new(0, 0, 0), new(17.9, 0, 17.9),
        new(17.9, 0, 18.453748093737197), new(-6.391010841646517, 0, 6.391010841646517));

    public static PrismPlacement[] Rtir(double depth, double gapMicrons, double offset, double z)
    {
        if (!double.IsFinite(gapMicrons) || gapMicrons <= 0)
            throw new InvalidDataException("法向间隙必须大于零。");
        var root = Math.Sqrt(2);
        if (!double.IsFinite(offset) || offset >= 19 * root || offset <= -17.9 * root)
            throw new InvalidDataException("两个配合面须有重叠，请检查沿面偏移。");
        var normal = (gapMicrons - 5) / 1000;
        var a = new NonSequentialPrism(19, depth, 45, 90);
        var b = new NonSequentialPrism(Depth: depth) { Corners = Wedge };
        // Maintain the nominal 5 µm registration. Translation along (-X,+Z)
        // changes the normal gap independently of sliding along (+X,+Z).
        return [new(a, 3, -3.4, z),
            new(b, -6.5 + (offset - normal) / root, -3.4, z + .005 * root + (offset + normal) / root)];
    }
}
