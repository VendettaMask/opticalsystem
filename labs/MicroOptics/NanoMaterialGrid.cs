// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// meepgeom.cpp::material_grid_val, tanh_projection, cinterp_tensors,
// epsilon_material_grid. U_DEFAULT, no subpixel averaging. The containing
// NanoMeepMedium supplies medium_1, this object supplies medium_2.
public sealed record NanoMaterialGrid(int Nx, int Ny, int Nz, double[] Weights, NanoTensor Epsilon,
    NanoMeepPole[] Electric, NanoVector DConductivity = default, double Beta = 0, double Eta = .5, double Damping = 0)
{
    internal void Validate()
    {
        if (Nx < 1 || Ny < 1 || Nz < 1 || Nx > 800000 || Ny > 800000 || Nz > 800000 ||
            Weights is not { Length: > 0 and <= 800000 } || (long)Nx*Ny*Nz != Weights.Length ||
            Weights.Any(u => !(u >= 0 && u <= 1)) || !DConductivity.Finite || !Epsilon.Invert().Finite ||
            !double.IsFinite(Beta+Eta+Damping) || Beta < 0 || Eta < 0 || Eta > 1 || Damping < 0 ||
            Electric == null || Electric.Length > 64 || Electric.Any(t => t == null || t.Gyro || t.Noise != 0))
            throw new InvalidDataException("请检查连续材料网格的尺寸、权重、端点和投影参数。");
        foreach (var p in Electric) p.Validate();
    }

    internal Func<NanoVector,double> Sampler()
    {
        var data = Array.ConvertAll(Weights, u => new Complex(u,0));
        return point =>
        {
            double u = NanoMeepInterpolation.Linear(point, Nx, Ny, Nz, data).Real;
            if (Beta == 0) return u;
            if (u == Eta) return .5;
            double t = Math.Tanh(Beta*Eta);
            return (t+Math.Tanh(Beta*(u-Eta)))/(t+Math.Tanh(Beta*(1-Eta)));
        };
    }

    internal NanoTensor Interpolate(NanoTensor a, double u)
    {
        double Mix(double x,double y) => x+u*(y-x);
        return new(Mix(a.XX,Epsilon.XX),Mix(a.YY,Epsilon.YY),Mix(a.ZZ,Epsilon.ZZ),
            Mix(a.XY,Epsilon.XY),Mix(a.XZ,Epsilon.XZ),Mix(a.YZ,Epsilon.YZ));
    }
}
