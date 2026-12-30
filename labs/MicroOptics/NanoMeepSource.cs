// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// sources.cpp::gaussianbeam::get_fields. The focus is relative to the
// centre of the source sheet. Direction and polarization use physical XYZ.
public sealed record NanoGaussianBeam(NanoVector FocusNm, NanoVector Direction, double WaistNm,
    NanoVector RealE, NanoVector ImaginaryE = default, double Epsilon = 1, double Mu = 1)
{
    internal void Validate()
    {
        if (!FocusNm.Finite || !Direction.Finite || !RealE.Finite || !ImaginaryE.Finite ||
            !NanoScene.Positive(WaistNm, Epsilon, Mu, Direction.Length) ||
            !(RealE.Length > 1e-13 || ImaginaryE.Length > 1e-13))
            throw new InvalidDataException("请检查高斯光束的束腰、方向、介质和偏振向量。");
    }

    internal Complex Field(int component, NanoVector positionNm, double frequency)
    {
        double k = 2 * Math.PI * frequency * Math.Sqrt(Epsilon*Mu);
        double w0 = WaistNm / 1000, z0 = k*w0*w0/2, kz0 = k*z0;
        var xrel = (positionNm - FocusNm)/1000;
        var zhat = Direction/Direction.Length;
        double rho = zhat.Cross(xrel).Length;
        var zc = new Complex(zhat.Dot(xrel), -z0);
        var rsq = rho*rho + zc*zc;
        var kr = k * Complex.Sqrt(rsq);
        var kr2 = kr * kr;
        bool rescaled = Math.Abs(kr.Imaginary) > 30;
        Complex f,g,d;
        if (kr.Magnitude > 1e-4)
        {
            var kr3 = kr2*kr;
            Complex cos, sin;
            if (rescaled)
            {
                var expI = Complex.Exp(Complex.ImaginaryOne*kr.Real);
                var plus = Complex.Conjugate(expI)*Math.Exp(kr.Imaginary-kz0);
                var minus = expI*Math.Exp(-(kr.Imaginary+kz0));
                cos = .5*(minus+plus);
                sin = -.5*Complex.ImaginaryOne*(minus-plus);
            }
            else
            {
                cos = Complex.Cos(kr);
                sin = Complex.Sin(kr);
            }
            f = -3*(cos/kr2-sin/kr3);
            g = 1.5*(sin/kr+cos/kr2-sin/kr3);
            d = (f-g)/rsq;
        }
        else
        {
            var kr4 = kr2*kr2;
            f = kr4/280-kr2/10+1;
            g = 3*kr4/280-kr2/5+1;
            d = (kr4/5040-kr2/140+.1)*(k*k);
        }
        var i2fk = .5*Complex.ImaginaryOne*f*k;
        int a = component%3;
        Complex Part(NanoVector polarization)
        {
            double norm = polarization.Length;
            if (norm <= 1e-13) return Complex.Zero;
            var xhat = polarization/norm;
            var yhat = zhat.Cross(xhat);
            double x = xhat.Dot(xrel), y = yhat.Dot(xrel);
            if (component < 3)
                return norm*((g+d*x*x+i2fk*zc)*xhat[a] + d*x*y*yhat[a] + (d*x*zc-i2fk*x)*zhat[a]);
            // v1.25.0 reads gb_Hx from EH[1] before writing the output array.
            // gaussianbeam_ampfunc supplies a zero-initialized complex array.
            return norm*((g+d*y*y+i2fk*zc)*yhat[a] + (d*y*zc-i2fk*y)*zhat[a]);
        }
        double eorig = 3/(2*kz0*kz0*kz0) * (rescaled
            ? kz0*(kz0-1)+.5*(1-Math.Exp(-2*kz0))
            : Math.Exp(kz0)*kz0*(kz0-1)+Math.Sinh(kz0));
        var value = (Part(RealE)+Complex.ImaginaryOne*Part(ImaginaryE)) /
            (component < 3 ? eorig : eorig*Math.Sqrt(Mu/Epsilon));
        if (!Complex.IsFinite(value)) throw new ArithmeticException("请检查高斯光束的束腰、方向、介质和偏振向量。");
        return value;
    }
}

// fields.cpp::mirrorindex, map_coordinates, linear_interpolate. The
// flattened source and material arrays both use z as the fastest axis.
internal static class NanoMeepInterpolation
{
    private static (int First, int Second, double Weight) Map(double r, int n)
    {
        int Mirror(int i) => i >= n ? 2*n-1-i : i < 0 ? -1-i : i;
        r = r < 0 ? -r : r > 1 ? 1-r : r;
        int first = Mirror((int)(r*n));
        double delta = r*n-first-.5;
        int second = Mirror(delta >= 0 ? first+1 : first-1);
        if ((uint)first >= n || (uint)second >= n)
            throw new InvalidDataException("采样位置超出了原版插值网格范围，请增大光源尺寸或细化网格。");
        return (first,second,Math.Abs(delta));
    }

    internal static Complex Linear(NanoVector p, int nx, int ny, int nz, Complex[] data)
    {
        var (x1,x2,dx) = Map(p.X,nx);
        var (y1,y2,dy) = Map(p.Y,ny);
        var (z1,z2,dz) = Map(p.Z,nz);
        Complex D(int x,int y,int z) => data[(x*ny+y)*nz+z];
        Complex Plane(int z) => (D(x1,y1,z)*(1-dx)+D(x2,y1,z)*dx)*(1-dy) +
                                (D(x1,y2,z)*(1-dx)+D(x2,y2,z)*dx)*dy;
        return Plane(z1)*(1-dz)+Plane(z2)*dz;
    }
}

public sealed record NanoSourceArray(int Nx, int Ny, int Nz, Complex[] Values)
{
    public bool Equals(NanoSourceArray? other) => ReferenceEquals(this, other) ||
        other != null && Nx == other.Nx && Ny == other.Ny && Nz == other.Nz &&
        Values != null && Values.AsSpan().SequenceEqual(other.Values);
    public override int GetHashCode() => HashCode.Combine(Nx, Ny, Nz, Values?.Length);
    internal void Validate()
    {
        if (Nx < 1 || Ny < 1 || Nz < 1 || Nx > 800000 || Ny > 800000 || Nz > 800000 ||
            Values is not { Length: > 0 and <= 800000 } || (long)Nx*Ny*Nz != Values.Length ||
            Values.Any(v => !Complex.IsFinite(v))) throw new InvalidDataException("请检查复振幅数组的尺寸和数值。");
    }

    // sources.cpp::amp_file_func
    internal Complex Amplitude(NanoVector r, NanoSourceProfile s) => NanoMeepInterpolation.Linear(
        new(s.SizeXNm == 0 ? 0 : .5+r.X/s.SizeXNm, s.SizeYNm == 0 ? 0 : .5+r.Y/s.SizeYNm,
            s.SizeZNm == 0 ? 0 : .5+r.Z/s.SizeZNm), Nx, Ny, Nz, Values);
}

// meep.hpp::custom_src_time. The callback is stored as exact samples
// at all integer and half-integer solver times, starting at t=0.
public sealed record NanoCurrentSamples(double HalfStepFs, Complex[] Values)
{
    public bool Equals(NanoCurrentSamples? other) => ReferenceEquals(this, other) ||
        other != null && HalfStepFs == other.HalfStepFs && Values != null && Values.AsSpan().SequenceEqual(other.Values);
    public override int GetHashCode() => HashCode.Combine(HalfStepFs, Values?.Length);
    internal void Validate()
    {
        if (!NanoScene.Positive(HalfStepFs) || Values is not { Length: > 0 and <= 480001 } ||
            Values.Any(v => !Complex.IsFinite(v)))
            throw new InvalidDataException("请检查自定义电流的半步间隔和复数样本。");
    }
    internal double End => (float)((Values.Length-1)*HalfStepFs*.299792458);
    internal Complex Current(double time, double dt)
    {
        float t = (float)time;
        if (t < 0 || t > End) return Complex.Zero;
        return Values[(int)Math.Round(2*time/dt)];
    }
}
