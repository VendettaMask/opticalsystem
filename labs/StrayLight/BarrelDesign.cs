using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

public sealed record Seat(int Surface, double Inner, double Outer, double Radius, double Z, double Relief)
{
    // For a curved face the projecting lip touches along a circle only.
    public double BearingWidth { get; init; }
}
public sealed record MountGap(string Span, bool Integral, double ContactDistance, double FrontRelief, double RearRelief,
    double Web, double MinimumWeb);
public sealed record LensMount(Seat Front, Seat Back, double OriginalRadius, double Radius,
    double Bore, double EdgeThickness, bool HasSleeve)
{
    public string Span => $"S{Front.Surface}–S{Back.Surface}";
}

/// <summary>Compare insertion orders using the clear bore each blank must traverse.</summary>
internal sealed class BarrelDesign
{
    // Nominal prototype allowances (mm). The relief at each end is reduced
    // symmetrically when the specified solid spacer web needs more room.
    private const double NominalRelief = .12;
    internal const double MinimumRelief = .01;
    internal record Glass(int First, int Last, double Clear, double OriginalRadius);
    internal IReadOnlyList<HousingPart> Parts { get; }
    internal IReadOnlyList<Diaphragm> Stops { get; }
    internal IReadOnlyList<LensMount> Mounts { get; }
    internal double EntryZ { get; }
    internal double EntryRadius { get; }

    internal int FrontCount { get; }
    internal static IEnumerable<int> Orders(LensSection section, HousingSettings settings)
    {
        int n = section.Groups.Count;
        var candidates = new List<(int Split, int Hardware, double Diameter)>();
        for (int split = 0; split <= n; split++)
        {
            if (settings.Loading == Loading.Front && split != n || settings.Loading == Loading.Rear && split != 0 ||
                settings.Loading == Loading.Both && (split == 0 || split == n)) continue;
            var bores = Bores(section, settings.Clearance, split);
            int sleeves = bores.Where((v, k) => v > section.Interfaces[section.Groups[k].First].MechanicalSemiDiameterMillimeters + settings.Clearance + 1e-8).Count();
            candidates.Add((split, sleeves + (split > 0 && split < n ? 1 : 0), bores.Max()));
        }
        // For otherwise equal assemblies prefer a fixed centre datum in the
        // stop gap. Neither stack then needs to load the thin aperture plate.
        int stop = section.Interfaces.ToList().FindIndex(f => f.IsStop && f.Profile == null);
        bool AtStop(int k) => k > 0 && k < n && section.Groups[k - 1].Last < stop && stop < section.Groups[k].First;
        return candidates.OrderBy(c => c.Hardware).ThenBy(c => c.Diameter).ThenByDescending(c => AtStop(c.Split))
            .ThenByDescending(c => c.Split).Select(c => c.Split);
    }
    private static double[] Bores(LensSection section, double fit, int split)
    {
        var result = new double[section.Groups.Count];
        void Assign(int i, double pass)
        {
            double radius = section.Interfaces[section.Groups[i].First].MechanicalSemiDiameterMillimeters;
            double bore = radius + fit;
            result[i] = pass <= bore + 1e-9 ? bore : Math.Max(pass, radius + 2 * fit + .2);
        }
        for (int i = split - 1; i >= 0; i--) Assign(i, i == split - 1 ? 0 : result[i + 1]);
        for (int i = split; i < result.Length; i++) Assign(i, i == split ? 0 : result[i - 1]);
        return result;
    }

    private readonly (double Left, double Right)? _requiredPassage;

    internal static BarrelDesign Build(LensSection assembly, HousingSettings settings, double field, ImagingBundle bundle, int split)
    {
        var design = new BarrelDesign(assembly, settings, field, bundle, split, null);
        if (design._requiredPassage is not { } passage) return design;
        // Rebuild the two shoulders with the insertion envelope, so the
        // reported contacts and the machined profile always agree.
        return new BarrelDesign(assembly, settings, field, bundle, split, passage);
    }

    private BarrelDesign(LensSection assembly, HousingSettings settings, double field, ImagingBundle bundle, int split,
        (double Left, double Right)? passage)
    {
        var groups = assembly.Groups;
        var faces = assembly.Interfaces;
        var parts = new List<HousingPart>();
        var mounts = new LensMount[groups.Count];
        var fit = settings.Clearance;
        FrontCount = split;
        var bores = Bores(assembly, fit, split);
        for (int k = groups.Count - 1; k >= 0; k--)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var g = groups[k];
            double radius = faces[g.First].MechanicalSemiDiameterMillimeters;
            double groupLimit = g.Clear + settings.Margin;
            double outer = radius - Math.Min(.1, (radius - groupLimit) / 3);
            double bore = bores[k];
            bool sleeve = bore > radius + fit + 1e-8;
            var edge = assembly.EvaluateSurfacePoint(g.Last, 1, 0).Z - assembly.EvaluateSurfacePoint(g.First, 1, 0).Z;
            Seat Contact(int i, bool front)
            {
                var face = faces[i];
                var profile = face.Profile!;
                double inner = groupLimit;
                // The largest aperture of a cemented group sets its OD, not
                // the inner radius of both shoulders. Use the actual ground
                // annulus on this face, leaving the edge relief intact.
                double land = face.PlaneLandStart ?? profile.CapRadius;
                bool planar = land <= inner;
                if (planar && bundle.Count > 0 && bundle.MissingBundles == 0 && bundle.Diagnostic == null)
                {
                    double clear = Math.Max(land, bundle.At(profile.Z(outer))) + settings.Margin;
                    if (passage is { } required)
                    {
                        if (k == split - 1 && !front) clear = Math.Max(clear, required.Left);
                        if (k == split && front) clear = Math.Max(clear, required.Right);
                    }
                    inner = Math.Min(inner, Math.Max(outer - settings.Wall, clear));
                }
                // Flat lands contact a convex cap at the inside corner, a concave
                // cap at the outside corner. Bound the full annulus for aspheres.
                var band = assembly.RadialZBounds(i, inner, outer);
                var z = planar ? profile.Z(outer) : front ? band.Low : band.High;
                var r = planar ? inner : new[] { inner, outer }.MinBy(r => Math.Abs(profile.Z(r) - z));
                if (Math.Abs(assembly.EvaluateSurfacePoint(i, r / radius, 0).Z - z) > 1e-5)
                    throw new NotSupportedException($"S{i + 1} 支承带内的矢高极值无法确定为边缘接触，请调整安装边。");
                // Behind the projecting lip, clear the full rim and any taper
                // leading to a smaller adjacent aperture.
                int neighbor = front ? k - 1 : k + 1;
                var start = !assembly.HasLands && neighbor >= 0 && neighbor < groups.Count
                    ? Math.Min(inner, groups[neighbor].Clear + settings.Margin) : inner;
                var rim = assembly.RadialZBounds(i, start);
                return new(face.SourceSurfaceNumber, inner, outer, r, z, front ? rim.Low - NominalRelief : rim.High + NominalRelief)
                { BearingWidth = planar ? outer - inner : 0 };
            }
            mounts[k] = new(Contact(g.First, true), Contact(g.Last, false), g.OriginalRadius, radius, bore, edge, sleeve);
        }
        // Calculate available axial relief after reserving the requested
        // solid web. Keep both glass-contact stations unchanged.
        for (int k = 1; k < mounts.Length; k++)
        {
            var a = mounts[k - 1].Back;
            var b = mounts[k].Front;
            double free = b.Relief - a.Relief + 2 * NominalRelief - settings.MinimumWeb;
            if (free < 2 * MinimumRelief - 1e-9) throw new NotSupportedException($"S{a.Surface}–S{b.Surface} 隔圈实体厚度不足 {settings.MinimumWeb:G4} mm。");
            double adjustment = Math.Max(0, NominalRelief - free / 2);
            mounts[k - 1] = mounts[k - 1] with { Back = a with { Relief = a.Relief - adjustment } };
            mounts[k] = mounts[k] with { Front = b with { Relief = b.Relief + adjustment } };
        }
        Mounts = Array.AsReadOnly(mounts);

        HousingPart Emit(PartKind kind, int rank, string support, (double Z, double R)[] points)
        {
            var profile = new List<(double Z, double R)>();
            foreach (var p in points)
            {
                if (!(p.R > 0 && double.IsFinite(p.Z) && double.IsFinite(p.R)))
                    throw new InvalidDataException("镜筒轮廓超出有效尺寸。");
                if (profile.Count == 0 || profile[^1] != p) profile.Add(p);
            }
            if (profile[^1] != profile[0]) profile.Add(profile[0]);
            if (profile.Count < 4 || !(profile.Zip(profile.Skip(1)).Sum(e => e.First.Z * e.Second.R - e.First.R * e.Second.Z) > 0))
                throw new NotSupportedException($"{kind} / {support} 零件剖面退化或方向错误。");
            parts.Add(new(kind, parts.Count + 1, profile.AsReadOnly(), support) { Rank = rank });
            return parts[^1];
        }

        var builder = new StopBuilder(assembly, settings, bundle, split * 2);
        void Part(PartKind kind, int rank, string support, params (double Z, double R)[] points)
            => builder.Build(kind, rank, support, points, Emit);

        var first = mounts[0]; var last = mounts[^1];
        var front = first.Front; var back = last.Back;
        var startZ = Math.Min(front.Relief - settings.RingWidth, assembly.MinimumZ - .25);
        double endZ = Math.Max(back.Relief + settings.RingWidth, assembly.MaximumZ + .25);
        // A machined integral shoulder needs the specified web, not a
        // threaded retainer's engagement length. Do not shorten a retainer.
        if (split == mounts.Length && endZ >= assembly.SensorZ)
            endZ = Math.Max(back.Relief + settings.MinimumWeb, assembly.MaximumZ);
        if (endZ >= assembly.SensorZ)
            throw new NotSupportedException("镜筒后肩与像面冲突，请检查后工作距和压圈厚度。");
        double slope = Math.Tan(field * Math.PI / 180);
        // Size the blank around the larger of the assembly bore and the
        // required ray clearance, including stock for the retaining ring.
        double wall = Math.Max(bores.Max(), Math.Max(bundle.At(startZ), bundle.At(endZ)) +
            settings.Margin + .3) + settings.Wall;
        double throat(double z, double limit, double min) => Math.Max(min, Math.Min(limit, bundle.At(z) + settings.Margin));
        double mouth = front.Inner + (front.Z - startZ) * slope;
        double exit = back.Inner + (endZ - back.Relief) * slope;
        bool frontRing = split > 0, rearRing = split < mounts.Length;
        double frontThread = Math.Clamp(Math.Max(mouth, bundle.At(startZ) + settings.Margin) + .3, first.Bore + settings.Wall * .35, wall - settings.Wall * .25);
        double rearThread = Math.Clamp(Math.Max(exit, bundle.At(endZ) + settings.Margin) + .3, last.Bore + settings.Wall * .35, wall - settings.Wall * .25);
        mouth = Math.Max(front.Inner, Math.Min(Math.Max(mouth, bundle.At(startZ) + settings.Margin),
            frontRing ? frontThread - .25 : wall - settings.Wall * .5));
        exit = Math.Max(back.Inner, Math.Min(Math.Max(exit, bundle.At(endZ) + settings.Margin),
            rearRing ? rearThread - .25 : wall - settings.Wall * .5));
        var body = new List<(double Z, double R)>();
        var retain = frontRing ? new List<(double Z, double R)>() : body;
        builder.Channel(retain, 0, 0, groups[0].First, startZ, front.Relief, mouth, throat(front.Relief, front.Outer - .05, front.Inner));
        retain.AddRange([(front.Z, front.Inner), (front.Z, front.Outer), (front.Relief, front.Outer)]);
        if (frontRing)
        {
            retain.AddRange([(front.Relief, frontThread), (startZ, frontThread)]);
            body.AddRange([(startZ, frontThread), (front.Relief + .05, frontThread), (front.Relief + .05, first.Bore)]);
        }
        else body.Add((front.Relief, first.Bore));

        var spacers = new Dictionary<int, (string Support, (double Z, double R)[] Profile)>();
        for (int k = 1; k < mounts.Length; k++)
        {
            var left = mounts[k - 1]; var right = mounts[k];
            var a = left.Back; var b = right.Front;
            double length = b.Relief - a.Relief;
            if (length < settings.MinimumWeb - 1e-9) throw new NotSupportedException($"S{a.Surface}–S{b.Surface} 隔圈实体厚度不足 {settings.MinimumWeb:G4} mm。");
            double Throat(Seat seat) => throat(seat.Relief, seat.Outer - .05,
                seat.Inner + Math.Min((seat.Outer - seat.Inner) * .55, Math.Abs(seat.Z - seat.Relief)));
            double r = Throat(a), s = Throat(b);
            bool integral = k == split;
            bool forward = left.Bore > right.Bore;
            double offset = Math.Min(.25, length * .25);
            double gap = Math.Min(.05, length * .1);
            double step = forward ? b.Relief - offset : a.Relief + offset;
            double cut = step + (forward ? -gap : gap);
            double limit = Math.Min(left.Bore, right.Bore) - fit - .1;
            double atCut = r + (s - r) * (cut - a.Relief) / length;
            bool neck = !integral && atCut > limit;
            double neckBore = forward ? s : r;
            if (neck && left.Bore != right.Bore)
            {
                // The outside step is not at the glass contact. Size the
                // smaller bore at its own station. Shorten its projection
                // if necessary, retaining the axial gap and radial wall.
                while (true)
                {
                    double needed = Math.Max(neckBore, bundle.At(cut) + settings.Margin);
                    if (needed <= limit) { neckBore = needed; break; }
                    if (offset <= MinimumRelief)
                        throw new NotSupportedException($"S{a.Surface}–S{b.Surface} 隔圈台阶壁厚不足，请调整镜片外径。");
                    offset = Math.Max(MinimumRelief, offset / 2);
                    step = forward ? b.Relief - offset : a.Relief + offset;
                    cut = step + (forward ? -gap : gap);
                }
            }
            var spacer = integral ? body : new List<(double Z, double R)>();
            if (integral) spacer.AddRange([(a.Relief, left.Bore), (a.Relief, a.Outer), (a.Z, a.Outer)]);
            spacer.Add((a.Z, a.Inner));
            if (neck && !forward) spacer.Add((a.Relief, r));
            builder.Channel(spacer, 2 * k, groups[k - 1].Last + 1, groups[k].First,
                neck && !forward ? cut : a.Relief, neck && forward ? cut : b.Relief,
                neck && !forward ? neckBore : r, neck && forward ? neckBore : s);
            if (neck && forward) spacer.Add((b.Relief, s));
            spacer.AddRange([(b.Z, b.Inner), (b.Z, b.Outer), (b.Relief, b.Outer)]);
            if (integral) { body.Add((b.Relief, right.Bore)); continue; }
            spacer.Add((b.Relief, right.Bore - fit));
            if (left.Bore != right.Bore)
            {
                if ((forward ? s : r) > Math.Min(left.Bore, right.Bore) - fit - .1)
                    throw new NotSupportedException($"S{a.Surface}–S{b.Surface} 隔圈台阶壁厚不足，请调整镜片外径。");
                body.AddRange([(step, left.Bore), (step, right.Bore)]);
                spacer.AddRange([(cut, right.Bore - fit), (cut, left.Bore - fit)]);
            }
            spacer.AddRange([(a.Relief, left.Bore - fit), (a.Relief, a.Outer), (a.Z, a.Outer)]);
            spacers[k] = ($"S{a.Surface} / S{b.Surface}", spacer.ToArray());
        }
        var tail = rearRing ? new List<(double Z, double R)>() : body;
        if (rearRing)
        {
            body.AddRange([(back.Relief - .05, last.Bore), (back.Relief - .05, rearThread), (endZ, rearThread)]);
            tail.Add((back.Relief, rearThread));
        }
        else body.Add((back.Relief, last.Bore));
        tail.AddRange([(back.Relief, back.Outer), (back.Z, back.Outer), (back.Z, back.Inner)]);
        builder.Channel(tail, 2 * mounts.Length, groups[^1].Last + 1, faces.Count, back.Relief, endZ, throat(back.Relief, back.Outer - .05, back.Inner), exit);
        if (rearRing) tail.Add((endZ, rearThread));
        body.AddRange([(endZ, wall), (startZ, wall)]);
        string datum = split == 0 ? $"S{front.Surface}" : split == mounts.Length ? $"S{back.Surface}" :
            $"S{mounts[split - 1].Back.Surface} / S{mounts[split].Front.Surface}";
        Part(PartKind.Barrel, split * 2, datum, body.ToArray());
        foreach (int k in Enumerable.Range(0, split).Reverse().Concat(Enumerable.Range(split, mounts.Length - split)))
        {
            var m = mounts[k];
            if (m.HasSleeve)
            {
                var a = m.Front.Relief + .03; var b = m.Back.Relief - .03;
                Part(PartKind.Sleeve, k * 2 + 1, m.Span, (a, m.Radius + fit), (b, m.Radius + fit), (b, m.Bore - fit), (a, m.Bore - fit));
            }
            int next = k < split ? k : k + 1;
            if (spacers.TryGetValue(next, out var spacer)) Part(PartKind.Spacer, 2 * next, spacer.Support, spacer.Profile);
        }
        if (frontRing) Part(PartKind.Retainer, 0, $"S{front.Surface}", retain.ToArray());
        if (rearRing) Part(PartKind.RearRetainer, 2 * mounts.Length, $"S{back.Surface}", tail.ToArray());

        EntryZ = startZ - settings.Hood;
        EntryRadius = mouth;
        if (settings.Hood > 0)
        {
            var flange = Math.Min(settings.Wall * .5, settings.Hood * .1);
            double ClearAt(double z) => mouth + (startZ - z) * slope;
            double neck = ClearAt(startZ - flange);
            if (neck >= wall) throw new NotSupportedException("遮光罩法兰没有安装空间，请增加镜筒壁厚或减小半视场。");
            EntryRadius = Math.Max(wall, ClearAt(EntryZ) + .2);
            Part(PartKind.Hood, -1, "—", (EntryZ, EntryRadius), (startZ - flange, EntryRadius), (startZ - flange, neck),
                (startZ, neck), (startZ, EntryRadius + settings.Wall), (EntryZ, EntryRadius + settings.Wall));
            var pitch = (settings.Hood - flange) / (settings.Baffles + 1);
            for (int i = 1; i <= settings.Baffles; i++)
            {
                var a = EntryZ + i * pitch; var b = a + Math.Min(.3, pitch * .25);
                Part(PartKind.Baffle, -1, "—", (a, ClearAt(a)), (b, ClearAt(a)), (b, EntryRadius), (a, EntryRadius));
            }
        }
        Parts = parts.AsReadOnly();
        Stops = builder.Installed;
        _requiredPassage = builder.RequiredPassage;
        if (Stops.Count(d => d.Surface != null) != faces.Count(f => f.Profile == null && f.HasOpening))
            throw new NotSupportedException("未能为所有独立光阑确定支承位置。");
    }
}
