// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.
using System.Numerics;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.MicroOptics;

// Meep Cartesian components. Frequencies and gamma are cycles/µm,
// conductivities in c/µm, lengths in the scene remain nm.
public readonly record struct NanoVector(double X, double Y, double Z)
{
    internal double this[int i] => i == 0 ? X : i == 1 ? Y : Z;
    internal double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    internal bool Finite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    internal double Dot(NanoVector v) => X * v.X + Y * v.Y + Z * v.Z;
    internal NanoVector Cross(NanoVector b) => new(Y*b.Z-Z*b.Y, Z*b.X-X*b.Z, X*b.Y-Y*b.X);
    public static NanoVector operator /(NanoVector v, double d) => new(v.X / d, v.Y / d, v.Z / d);
    public static NanoVector operator *(double d, NanoVector v) => new(v.X*d, v.Y*d, v.Z*d);
    public static NanoVector operator +(NanoVector a, NanoVector b) => new(a.X+b.X, a.Y+b.Y, a.Z+b.Z);
    public static NanoVector operator -(NanoVector a, NanoVector b) => new(a.X-b.X, a.Y-b.Y, a.Z-b.Z);
}

public readonly record struct NanoTensor(double XX, double YY, double ZZ, double XY = 0, double XZ = 0, double YZ = 0)
{
    public static NanoTensor Isotropic(double v) => new(v, v, v);
    internal bool Diagonal => XY == 0 && XZ == 0 && YZ == 0;
    internal bool Finite => double.IsFinite(XX + YY + ZZ + XY + XZ + YZ);
    internal double this[int a,int b] => a == b ? a == 0 ? XX : a == 1 ? YY : ZZ :
        a + b == 1 ? XY : a + b == 2 ? XZ : YZ;

    internal bool Metal => XX < 0 || YY < 0 || ZZ < 0;

    // meepgeom.cpp::sym_matrix_rotate. R is supplied by columns.
    private NanoTensor Rotate(NanoVector x, NanoVector y, NanoVector z)
    {
        NanoVector Apply(NanoVector v) => new(X(v),Y(v),Z(v));
        var a = new NanoVector(XX,XY,XZ);
        var b = new NanoVector(XY,YY,YZ);
        var c = new NanoVector(XZ,YZ,ZZ);
        double X(NanoVector v) => a.Dot(v);
        double Y(NanoVector v) => b.Dot(v);
        double Z(NanoVector v) => c.Dot(v);
        var ax = Apply(x);
        var ay = Apply(y);
        var az = Apply(z);
        return new(x.Dot(ax),y.Dot(ay),z.Dot(az),x.Dot(ay),x.Dot(az),y.Dot(az));
    }

    // meepgeom.cpp::geom_epsilon::eff_chi1inv_matrix, Kottke averaging.
    internal static NanoTensor EffectiveInverse(NanoTensor front, NanoTensor back, double fill, NanoVector n)
    {
        var z = Math.Abs(n.X) > 1e-2 || Math.Abs(n.Y) > 1e-2
            ? new NanoVector(n.Y,-n.X,0) : new NanoVector(0,-n.Z,n.Y);
        z /= z.Length;
        var y = z.Cross(n);
        var a = front.Rotate(n,y,z);
        var b = back.Rotate(n,y,z);
        double Mix(double x, double w) => fill*x+(1-fill)*w;
        double xx = Mix(-1/a.XX,-1/b.XX);
        double yy = Mix(a.YY-a.XY*a.XY/a.XX,b.YY-b.XY*b.XY/b.XX);
        double zz = Mix(a.ZZ-a.XZ*a.XZ/a.XX,b.ZZ-b.XZ*b.XZ/b.XX);
        double xy = Mix(a.XY/a.XX,b.XY/b.XX), xz = Mix(a.XZ/a.XX,b.XZ/b.XX);
        double yz = Mix(a.YZ-a.XZ*a.XY/a.XX,b.YZ-b.XZ*b.XY/b.XX);
        var eps = new NanoTensor(-1/xx, yy-xy*xy/xx, zz-xz*xz/xx, -xy/xx, -xz/xx, yz-xz*xy/xx);
        return eps.Rotate(new(n.X,y.X,z.X), new(n.Y,y.Y,z.Y), new(n.Z,y.Z,z.Z)).Invert();
    }

    // meepgeom.cpp::sym_matrix_invert
    internal NanoTensor Invert()
    {
        if (Diagonal && XX * YY * ZZ != 0) return new(1 / XX, 1 / YY, 1 / ZZ);
        double det = XX*YY*ZZ - XZ*YY*XZ + 2*XY*YZ*XZ - XY*XY*ZZ - YZ*YZ*XX;
        if (!Finite || det == 0 || !double.IsFinite(det)) throw new InvalidDataException("介质张量不可逆。");
        double r = 1 / det;
        return new(r*(YY*ZZ-YZ*YZ), r*(XX*ZZ-XZ*XZ), r*(YY*XX-XY*XY),
            r*(YZ*XZ-XY*ZZ), r*(XY*YZ-YY*XZ), r*(XY*XZ-XX*YZ));
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<NanoPoleKind>))]
public enum NanoPoleKind { Lorentz, Drude, GyroLorentz, GyroDrude, GyroSaturated }

public sealed record NanoMeepPole(NanoPoleKind Kind, double Frequency, double Gamma, NanoTensor Sigma,
    NanoVector Bias = default, double Alpha = 0, double Noise = 0)
{
    internal bool Gyro => Kind >= NanoPoleKind.GyroLorentz;
    internal bool Drude => Kind is NanoPoleKind.Drude or NanoPoleKind.GyroDrude;
    internal void Validate()
    {
        if (!Enum.IsDefined(Kind) || !(Frequency > 0 && Gamma >= 0 && Noise >= 0) ||
            !double.IsFinite(Frequency + Gamma + Alpha + Noise) || !Sigma.Finite || !Bias.Finite ||
            (Gyro && (!Sigma.Diagonal || !(Bias.Length > 0) || Noise != 0)) ||
            (!Gyro && Bias != default) || (Kind != NanoPoleKind.GyroSaturated && Alpha != 0) ||
            Noise != 0 && Math.Min(Sigma.XX, Math.Min(Sigma.YY, Sigma.ZZ)) < 0)
            throw new InvalidDataException("请检查色散极点、偏置向量和噪声参数。");
    }

    // susceptibility.cpp::lorentzian_susceptibility::chi1. The base
    // implementation used by gyrotropic_susceptibility returns zero.
    internal Complex Chi(double f, double sigma) => Gyro ? Complex.Zero :
        sigma * Frequency * Frequency / new Complex((Drude ? 0 : Frequency * Frequency) - f * f, -Gamma * f);
}

// Replace the indicated material everywhere in this finite scene. The
// existing optical library and the materials of other scenes stay unchanged.
public sealed record NanoMeepMedium(NanoMaterial Material, NanoTensor Epsilon, NanoTensor Mu,
    NanoMeepPole[] Electric, NanoMeepPole[] Magnetic, NanoVector DConductivity = default,
    NanoVector BConductivity = default)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoMultilevelAtom? ElectricAtom { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoMultilevelAtom? MagneticAtom { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoMaterialGrid? Grid { get; init; }

    internal NanoTensor InverseAt(double u) => (Grid?.Interpolate(Epsilon,u) ?? Epsilon).Invert();
    internal double Conductivity(int a, double u) => Grid == null ? DConductivity[a] :
        DConductivity[a]+u*(Grid.DConductivity[a]-DConductivity[a])+u*(1-u)*Grid.Damping;
    internal void Validate()
    {
        if (!Enum.IsDefined(Material) || !DConductivity.Finite || !BConductivity.Finite ||
            Electric == null || Magnetic == null || Electric.Length + Magnetic.Length > 64 ||
            Electric.Concat(Magnetic).Any(p => p == null) || !Epsilon.Invert().Finite || !Mu.Invert().Finite)
            throw new InvalidDataException("请检查自定义介质、张量和电导率。");
        foreach (var p in Electric.Concat(Magnetic)) p.Validate();
        ElectricAtom?.Validate();
        MagneticAtom?.Validate();
        Grid?.Validate();
        if (Grid != null && (ElectricAtom != null || MagneticAtom != null || Mu != NanoTensor.Isotropic(1) ||
            Magnetic.Length != 0 || BConductivity != default || Electric.Any(p => p.Gyro || p.Noise != 0)))
            throw new InvalidDataException("连续材料网格只支持电介质、电导和无噪声的洛伦兹或 Drude 极点。");
    }
}
