using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public enum NonSequentialBulkScatterMode { Many, Once, Never }

/// <summary>A single Stokes line. The only positive relative weight normalizes to one.</summary>
public sealed record NonSequentialWavelengthShift(int From, int To, double Weight)
{
    internal void Validate(IReadOnlyList<NonSequentialWavelength> wavelengths)
    {
        if (From < 1 || From > wavelengths.Count || To < 1 || To > wavelengths.Count
            || !double.IsFinite(Weight) || Weight <= 0
            || wavelengths[To - 1].Nanometers <= wavelengths[From - 1].Nanometers
            || wavelengths.Any(w => wavelengths.Count(v =>
                Math.Abs(v.Nanometers - w.Nanometers) <= NonSequentialWavelengthIndex.ToleranceNanometers) != 1))
            throw new InvalidDataException("体散射波长转换需要唯一的有效波长编号、较长的输出波长和正权重。");
    }
}

/// <summary>Exponential free flight and a uniform-solid-angle cone about the incoming direction.</summary>
public sealed record NonSequentialBulkScatter(double MeanFreePathMillimeters, double ConeHalfAngleDegrees)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialWavelengthShift? WavelengthShift { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialPhotoluminescence? Photoluminescence { get; init; }

    internal void Validate(NonSequentialObjectDefinition item)
    {
        if (Photoluminescence is { } photo && (WavelengthShift is not null || ConeHalfAngleDegrees != 180
            || MeanFreePathMillimeters != photo.MeanFreePath(photo.ExtinctionNanometers)))
            throw new InvalidDataException("Invalid photoluminescence medium.");
        if (!double.IsFinite(MeanFreePathMillimeters) || MeanFreePathMillimeters <= 0
            || !double.IsFinite(ConeHalfAngleDegrees) || ConeHalfAngleDegrees is < 0 or > 180)
            throw new InvalidDataException("体散射需要正平均自由程和 0 到 180 度的锥半角。");
        if (item.Parameters is not (BoxParameters or CylinderParameters or SphereParameters or StandardLensParameters or MeshObjectParameters)
            || NonSequentialDocumentTracer.Behavior(item) != NonSequentialSurfaceBehavior.Refractive
            || item.Parameters.Waveplate is not null)
            throw new NotSupportedException("角度体散射需要均匀、折射实体介质。");
    }
    internal double FreeFlight(Random random) => -MeanFreePathMillimeters * Math.Log(1 - random.NextDouble());
    internal Vector3D Direction(Vector3D incoming, Random random)
    {
        var cosine = 1 - random.NextDouble() * (1 - Math.Cos(ConeHalfAngleDegrees * Math.PI / 180));
        var sine = Math.Sqrt(Math.Max(0, 1 - cosine * cosine)); var phi = 2 * Math.PI * random.NextDouble();
        var reference = Math.Abs(incoming.Z) < .9 ? new Vector3D(0, 0, 1) : new(1, 0, 0);
        var x = Cross(reference, incoming); x /= x.Length; var y = Cross(incoming, x);
        return cosine * incoming + sine * (Math.Cos(phi) * x + Math.Sin(phi) * y);
    }
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
