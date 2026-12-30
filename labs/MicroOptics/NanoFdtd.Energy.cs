// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoEnergyVolume(NanoVector CenterNm, NanoVector SizeNm)
{
    internal void Validate(NanoFinitePlan plan)
    {
        double[] limits = [plan.HalfX,plan.HalfY,plan.HalfZ];
        if (!CenterNm.Finite || !NanoScene.Positive(SizeNm.X,SizeNm.Y,SizeNm.Z) ||
            Enumerable.Range(0,3).Any(d => Math.Abs(CenterNm[d])+SizeNm[d]/2+plan.Mesh.Step > limits[d]))
            throw new InvalidDataException("能量积分体须在 PML 内侧，三个方向的尺寸必须为正。");
    }
}

public sealed record NanoEnergy(double Electric, double Magnetic)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double Total => Electric+Magnetic;
}

internal sealed partial class NanoFdtd
{
    private sealed partial class FiniteYee
    {
        // dft.cpp::add_dft_energy. The centred E/H DFT includes the
        // integration weight. The paired D/B DFT is unweighted.
        private sealed class EnergyRecorder
        {
            private readonly FiniteYee _solver;
            private readonly (int Index, double Weight)[] _sites;
            private readonly Complex[][] _f, _g;

            internal EnergyRecorder(FiniteYee solver, NanoEnergyVolume volume, NanoFinitePlan plan)
            {
                _solver = solver;
                double h = plan.Mesh.Step;
                double dv = h/1000*(h/1000)*(h/1000);
                (int,double[]) Axis(int d) =>
                    NanoSourceProfile.Boundary(volume.CenterNm[d]/h-.5,volume.SizeNm[d]/h);
                var (x0,wx) = Axis(0);
                var (y0,wy) = Axis(1);
                var (z0,wz) = Axis(2);
                _sites = new (int,double)[wx.Length*wy.Length*wz.Length];
                int j = 0;
                for (int x = 0; x < wx.Length; x++)
                for (int y = 0; y < wy.Length; y++)
                for (int z = 0; z < wz.Length; z++)
                    _sites[j++] = (solver.Index(plan.Nx/2+x0+x,plan.Ny/2+y0+y,plan.Nz/2-1-z0-z),
                        dv*wx[x]*wy[y]*wz[z]);
                _f = Enumerable.Range(0,6).Select(_ => new Complex[_sites.Length]).ToArray();
                _g = Enumerable.Range(0,6).Select(_ => new Complex[_sites.Length]).ToArray();
            }

            // vec.cpp::yee2cent_offsets and dft_chunk::update_dft, decimation 1.
            internal void Record(Complex e, Complex h)
            {
                for (int c = 0; c < 6; c++)
                {
                    bool magnetic = c >= 3;
                    int a = c%3;
                    int u = _solver.Stride(magnetic ? a : a == 0 ? 1 : 0);
                    int v = magnetic ? 0 : _solver.Stride(a == 2 ? 1 : 2);
                    var f = _solver._field[c];
                    var g = _solver._flux[c];
                    var phase = magnetic ? h : e;
                    for (int j = 0; j < _sites.Length; j++)
                    {
                        var (i,w) = _sites[j];
                        if (magnetic)
                        {
                            _f[c][j] += (.5*w*(f[i]+f[i+u]))*phase;
                            _g[c][j] += (.5*(g[i]+g[i+u]))*phase;
                        }
                        else
                        {
                            _f[c][j] += (.25*w*(f[i]+f[i+u]+f[i+v]+f[i+u+v]))*phase;
                            _g[c][j] += (.25*(g[i]+g[i+u]+g[i+v]+g[i+u+v]))*phase;
                        }
                    }
                }
            }

            // dft_energy::electric, magnetic and total.
            internal NanoEnergy Finish()
            {
                double Sum(int start)
                {
                    double sum = 0;
                    for (int c = start+2; c >= start; c--)
                    for (int j = 0; j < _sites.Length; j++)
                        sum += .5*(Complex.Conjugate(_f[c][j])*_g[c][j]).Real;
                    return sum;
                }
                var energy = new NanoEnergy(Sum(0),Sum(3));
                if (!double.IsFinite(energy.Total)) throw new ArithmeticException("积分体能量未收敛。");
                return energy;
            }
        }
    }
}
