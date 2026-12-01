using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Exponential free flight and a uniform-solid-angle cone about the incoming direction.</summary>
public sealed record NonSequentialBulkScatter(double MeanFreePathMillimeters, double ConeHalfAngleDegrees)
{
    internal void Validate(NonSequentialObjectDefinition item)
    {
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
        var cosine=1-random.NextDouble()*(1-Math.Cos(ConeHalfAngleDegrees*Math.PI/180));
        var sine=Math.Sqrt(Math.Max(0,1-cosine*cosine));var phi=2*Math.PI*random.NextDouble();
        var reference=Math.Abs(incoming.Z)<.9?new Vector3D(0,0,1):new(1,0,0);
        var x=Cross(reference,incoming);x/=x.Length;var y=Cross(incoming,x);
        return cosine*incoming+sine*(Math.Cos(phi)*x+Math.Sin(phi)*y);
    }
    private static Vector3D Cross(Vector3D a,Vector3D b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
}
