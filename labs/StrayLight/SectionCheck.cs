using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

/// <summary>Check the revolved solids in r,z. Between vertex radii each metal boundary
/// is linear in r. Use interval bounds, rather than a drawing mesh, for the glass.</summary>
internal static class SectionCheck
{
    private const double Tolerance = 1e-8;
    private readonly record struct Line(double Low, double High)
    {
        public double Mid => (Low + High) / 2;
        public bool Before(Line other) => Low <= other.Low + Tolerance && High <= other.High + Tolerance;
    }
    private sealed record Slice(HousingPart Part, Line Front, Line Back);

    internal static void Verify(LensSection section, IReadOnlyList<HousingPart> parts)
    {
        var radii = parts.SelectMany(p => p.Profile.Select(v => v.R))
            .Concat(section.Groups.Select(g => section.Interfaces[g.First].MechanicalSemiDiameterMillimeters))
            .Distinct().Order().ToArray();
        var glasses = section.Groups.Select((g, k) => (A: section.Interfaces[g.First].Profile!, B: section.Interfaces[g.Last].Profile!,
            Name: $"S{g.First + 1}–S{g.Last + 1}", Rank: k * 2 + 1)).ToArray();
        var edges = parts.SelectMany(p => p.Profile.Zip(p.Profile.Skip(1))
            .Where(e => e.First.R != e.Second.R).Select(e => (Part: p, A: e.First, B: e.Second))).ToArray();
        foreach (var (lo, hi) in radii.Zip(radii.Skip(1)))
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            if (hi - lo < Tolerance) continue;
            var spans = new List<Slice>();
            foreach (var group in edges.Where(e => Math.Min(e.A.R, e.B.R) <= lo && Math.Max(e.A.R, e.B.R) >= hi).GroupBy(e => e.Part))
            {
                var crossings = group.Select(e =>
                {
                    double At(double r) => e.A.Z + (e.B.Z - e.A.Z) * ((r - e.A.R) / (e.B.R - e.A.R));
                    return (Boundary: new Line(At(lo), At(hi)), Entering: e.A.R > e.B.R);
                }).OrderBy(l => l.Boundary.Mid).ToArray();
                if (crossings.Length % 2 != 0) throw new InvalidDataException("零件剖面没有闭合。");
                for (int i = 0; i < crossings.Length; i += 2)
                {
                    if (!crossings[i].Entering || crossings[i + 1].Entering || !crossings[i].Boundary.Before(crossings[i + 1].Boundary))
                        throw new NotSupportedException($"{group.Key.Id} 剖面相交或局部壁厚不足。");
                    spans.Add(new(group.Key, crossings[i].Boundary, crossings[i + 1].Boundary));
                }
            }
            spans.Sort((x, y) => x.Front.Mid.CompareTo(y.Front.Mid));
            for (int i = 0; i < spans.Count; i++)
            {
                var s = spans[i];
                if (i > 0 && !spans[i - 1].Back.Before(s.Front))
                    throw new NotSupportedException($"{spans[i - 1].Part.Id} / {s.Part.Id} 机械零件干涉。");
                // At each shared radius the order must remain monotone through
                // the full translation from either end to the fixed shoulder.
                if (i > 0 && spans[i - 1].Part.Rank > s.Part.Rank)
                    throw new NotSupportedException($"{s.Part.Id} 沿装入方向被 {spans[i - 1].Part.Id} 阻挡。");
                foreach (var glass in glasses)
                {
                    if (hi > glass.A.Radius) continue;
                    int budget = 8192;
                    if (s.Part.Rank < glass.Rank && Clear(glass.A, s.Back, lo, hi, true, 0, ref budget)) continue;
                    if (s.Part.Rank > glass.Rank && Clear(glass.B, s.Front, lo, hi, false, 0, ref budget)) continue;
                    throw new NotSupportedException($"{s.Part.Id} / {glass.Name} 在 R={lo:G5}–{hi:G5} mm 内干涉或间隙无法确认。");
                }
            }
        }
    }

    // A collision-free barrel can still leave a lens floating. Match each
    // axial datum against a load-bearing radial face in the emitted meridian.
    internal static void VerifySeats(LensSection section, IReadOnlyList<HousingPart> parts, IReadOnlyList<LensMount> mounts)
    {
        var supports = parts.Where(p => p.Kind is PartKind.Barrel or PartKind.Spacer or PartKind.Retainer or PartKind.RearRetainer)
            .ToLookup(p => p.Rank);
        for (int k = 0; k < mounts.Count; k++)
        {
            Check(mounts[k].Front, 2 * k, true);
            Check(mounts[k].Back, 2 * k + 2, false);
        }

        void Check(Seat seat, int rank, bool front)
        {
            var glass = section.Interfaces[seat.Surface - 1].Profile!;
            bool Touches(HousingPart p)
            {
                for (int i = 1; i < p.Profile.Count; i++)
                {
                    var a = p.Profile[i - 1]; var b = p.Profile[i];
                    if (Math.Abs(a.Z - seat.Z) > Tolerance || Math.Abs(b.Z - seat.Z) > Tolerance) continue;
                    if ((front ? a.R : b.R) <= seat.Inner + Tolerance && (front ? b.R : a.R) >= seat.Outer - Tolerance)
                        return true;
                }
                return false;
            }
            if (seat.Inner >= seat.Outer || Math.Abs(glass.Z(seat.Radius) - seat.Z) > Tolerance ||
                !supports[rank].Any(Touches))
                throw new NotSupportedException($"S{seat.Surface} 缺少与玻璃接触的轴向承靠面。");
            if (seat.BearingWidth <= 0) return;
            var band = glass.Bounds(seat.Inner, seat.Outer);
            if (band.Low < seat.Z - Tolerance || band.High > seat.Z + Tolerance)
                throw new NotSupportedException($"S{seat.Surface} 承靠带未贴合镜片平面。");
        }
    }

    private static bool Clear(RadialProfile profile, Line line, double lo, double hi, bool before, int depth, ref int budget)
    {
        if ((budget & 127) == 0) ComputationCancellation.ThrowIfCancellationRequested();
        if (--budget < 0) return false;
        var range = profile.Bounds(lo, hi);
        if (before ? Math.Max(line.Low, line.High) <= range.Low + Tolerance : Math.Min(line.Low, line.High) >= range.High - Tolerance)
            return true;
        double mid = (lo + hi) / 2;
        if (depth >= 22 || (before ? line.Mid > profile.Z(mid) + Tolerance : line.Mid < profile.Z(mid) - Tolerance)) return false;
        return Clear(profile, new(line.Low, line.Mid), lo, mid, before, depth + 1, ref budget) &&
            Clear(profile, new(line.Mid, line.High), mid, hi, before, depth + 1, ref budget);
    }
}
