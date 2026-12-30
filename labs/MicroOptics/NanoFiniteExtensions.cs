// NanoComp/meep v1.25.0, GPL-2.0-or-later. MIT 2005-2022.
// See third_party/meep/README.md for the upstream file and function map.
using System.Numerics;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.MicroOptics;

// Non-zero extents select a uniform line, sheet or cuboid. EndFs selects
// Scheme continuous-src instead of gaussian-src (times are in fs).
public sealed record NanoSourceProfile(double SizeXNm = 0, double SizeYNm = 0, double SizeZNm = 0,
    double Amplitude = 1, double? EndFs = null, double RampFs = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VacuumMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoGaussianBeam? Beam { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoSourceArray? Amplitudes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoCurrentSamples? Current { get; init; }
    [JsonIgnore] public int Dimensions => (SizeXNm > 0 ? 1 : 0) + (SizeYNm > 0 ? 1 : 0) + (SizeZNm > 0 ? 1 : 0);

    internal void Validate()
    {
        if (!(SizeXNm >= 0 && SizeYNm >= 0 && SizeZNm >= 0) || !double.IsFinite(SizeXNm + SizeYNm + SizeZNm) ||
            !double.IsFinite(Amplitude) || !double.IsFinite(RampFs) || RampFs < 0 ||
            (EndFs is { } end ? !NanoScene.Positive(end) || (float)(end * .299792458) == 0 : RampFs != 0))
            throw new InvalidDataException("请检查源尺寸、振幅、结束时间和过渡宽度。");
        if (Beam != null && (Dimensions != 2 || Amplitudes != null || VacuumMode) ||
            Amplitudes != null && VacuumMode || Current != null && (EndFs != null || VacuumMode))
            throw new InvalidDataException("高斯光束须使用面源，模式源不能叠加自定义源，电流表不能叠加连续波。");
        Beam?.Validate();
        Amplitudes?.Validate();
        Current?.Validate();
    }

    // loop_in_chunks.cpp::vec2diel_floor/ceil, compute_boundary_weights,
    // translated to zero-based indices after applying the component Yee shift.
    internal static (int First, double[] Weights) Boundary(double centre, double width)
    {
        double lo = centre - width * .5, hi = centre + width * .5;
        int first = (int)Math.Floor(lo), last = (int)Math.Ceiling(hi);
        double w0 = 1 - lo + first, w1 = 1 + hi - last;
        if (width == 0) return (first, first == last ? [1] : [w0, w1]);
        if (last <= first) throw new InvalidDataException("请检查源尺寸、振幅、结束时间和过渡宽度。");
        var weights = new double[last - first + 1];
        Array.Fill(weights, 1d);
        double a = (1 - w0) * (1 - w0) / 2, b = (1 - w1) * (1 - w1) / 2;
        weights[0] = w0 * w0 / 2;
        weights[^1] = w1 * w1 / 2;
        if (last >= first + 3)
        {
            weights[1] = 1 - a;
            weights[^2] = 1 - b;
        }
        else if (last == first + 2) weights[1] = 1 - a - b;
        else
        {
            weights[0] -= b;
            weights[^1] -= a;
        }
        return (first, weights);
    }
}

// Meep python/tests/utils.py::ApproxComparisonTestCase.assertClose,
// flatten both DFT maps at identical physical coordinates. No power verdict.
public sealed record NanoFieldMeshReview(double CoarseNm, double FineNm, double Difference, double Scale,
    IReadOnlyList<Complex> CoarseValues)
{
    public const double Epsilon = 1e-2;
    public bool Passed => Difference <= Epsilon * Scale;
    public double? RelativeDifference => Scale == 0 ? null : Difference / Scale;

    internal static NanoFieldMeshReview Compare(double h, NanoFieldSlice coarse, NanoFieldSlice fine)
    {
        if ((coarse.Width, coarse.Height, coarse.LeftNm, coarse.BottomNm, coarse.DuNm, coarse.DvNm) !=
            (fine.Width, fine.Height, fine.LeftNm, fine.BottomNm, fine.DuNm, fine.DvNm))
            throw new InvalidOperationException();
        double diff = 0, scale = 0;
        for (int i = 0; i < coarse.Values.Count; i++)
        {
            var x = coarse.Values[i];
            var y = fine.Values[i];
            scale = Math.Max(scale, Math.Max(x.Magnitude, y.Magnitude));
            diff = Math.Max(diff, (x - y).Magnitude);
        }
        if (!double.IsFinite(diff) || !double.IsFinite(scale)) throw new ArithmeticException();
        return new(h, h / 2, diff, scale, coarse.Values);
    }
}
