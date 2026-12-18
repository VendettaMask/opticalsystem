namespace OpticalSystemDesign.StrayLight;

public enum ApertureRole { SystemStop, PrescribedMask, GapBaffle }
public enum ApertureMount { Surface, Reference, Plate, Integral }

/// <summary>The edge station is at the clear radius on a curved face, not its vertex.</summary>
public sealed record Diaphragm(int? Surface, ApertureRole Role, ApertureMount Mount, double Z, double? Radius,
    double Thickness, double? BeamRadius, int? PartNumber, string Support, double? OuterRadius = null,
    double? FrontWeb = null, double? RearWeb = null, double? FrontZ = null, double? RearZ = null)
{
    public double? RadialMargin => Radius - BeamRadius;
    // Overlap of the two faces bearing on the plate at nominal alignment.
    public double? ClampInnerRadius { get; init; }
    public double? ClampOuterRadius { get; init; }
    public double? ClampWidth => (ClampOuterRadius ?? OuterRadius) - ClampInnerRadius;
    public int? RetainerNumber { get; init; }
    public Loading? InstalledFrom { get; init; }
    public StopStyle Style { get; init; }
    public double? MaximumRadius { get; init; }
    public double? MouthFrontZ { get; init; }
    public double? MouthRearZ { get; init; }
    public double? MouthRadius { get; init; }

    internal static IReadOnlyList<Diaphragm> Collect(LensSection section, IReadOnlyList<Diaphragm> installed, ImagingBundle bundle)
    {
        var rows = installed.Select(d => d with
        {
            BeamRadius = bundle.Count == 0 ? null :
            d.Role == ApertureRole.GapBaffle ? bundle.BaffleRadius(d.Z) : bundle.At(d.Z)
        }).ToList();
        foreach (var f in section.Interfaces.Where(f => f.HasOpening))
        {
            int i = f.SourceSurfaceNumber;
            if (rows.Any(d => d.Surface == i)) continue;
            double z = f.Profile != null && f.ApertureRadius is double r && r <= f.Profile.Radius
                ? f.Profile.Z(r) : f.VertexZMillimeters;
            rows.Add(new(i, f.IsStop ? ApertureRole.SystemStop : ApertureRole.PrescribedMask,
                f.Profile != null ? ApertureMount.Surface : ApertureMount.Reference, z, f.ApertureRadius, 0,
                bundle.Count > 0 ? bundle.SurfaceRadii[i] : null, null, $"S{i}"));
        }
        return Array.AsReadOnly(rows.OrderBy(d => d.Z).ToArray());
    }
}

/// <summary>Locate the clear edge at the prescribed station. A separate plate
/// fits either a barrel register with its own retaining ring or a pair of
/// spacers. Otherwise the channel itself carries the aperture.</summary>
internal sealed class StopBuilder(LensSection section, HousingSettings settings, ImagingBundle bundle, int fixedRank)
{
    private sealed record Rim(int Rank, Diaphragm Info, double From, double To, double FrontSeat, double RearSeat);
    private readonly List<Rim> _rims = [];
    private readonly List<Diaphragm> _installed = [];
    internal IReadOnlyList<Diaphragm> Installed => _installed.AsReadOnly();
    internal (double Left, double Right)? RequiredPassage { get; private set; }

    internal void Channel(List<(double Z, double R)> path, int rank, int from, int to, double a, double b, double r, double s)
    {
        path.Add((a, r));
        var openings = section.Interfaces.Skip(from).Take(to - from).Where(f => f.HasOpening).ToArray();
        bool between = from > 0 && to < section.Interfaces.Count;
        if (settings.GapBaffles && between && openings.Length == 0)
        {
            if (bundle.Count == 0 || bundle.MissingBundles != 0 || bundle.Diagnostic != null)
                throw new NotSupportedException("成像光束不完整，无法确定组间挡光环孔径。");
            double z = (a + b) / 2;
            Add(null, ApertureRole.GapBaffle, z, bundle.BaffleRadius(z) + settings.Margin);
        }
        foreach (var f in openings)
            Add(f.SourceSurfaceNumber, f.IsStop ? ApertureRole.SystemStop : ApertureRole.PrescribedMask,
                f.VertexZMillimeters, f.SemiDiameterMillimeters);
        path.Add((b, s));

        void Add(int? source, ApertureRole role, double z, double radius)
        {
            bool isolated = between && openings.Length == 1 && role == ApertureRole.SystemStop;
            if (isolated && settings.StopStyle == StopStyle.FixedFlare && Flare(source!.Value, z, radius)) return;
            double thickness = settings.DiaphragmThickness;
            // An asymmetric bevel can clear a nearby seat. Only the blank
            // shifts, never the aperture edge. Keep relief on both faces.
            double left = path[^1].Z + BarrelDesign.MinimumRelief, right = b - BarrelDesign.MinimumRelief;
            double front = left + thickness <= right ? Math.Clamp(z - thickness / 2, left, right - thickness) : z - thickness / 2;
            double back = front + thickness;
            string label = source is int i ? $"S{i}" : $"S{from} / S{to + 1}";
            if (!(radius > 0 && front >= left - 1e-9 && back <= right + 1e-9 && z > front + 1e-8 && z < back - 1e-8))
                throw new NotSupportedException($"{label} 光阑空间不足。所需 Z={front:G6}–{back:G6} mm，可用 {path[^1].Z:G6}–{b:G6} mm。");
            // The two relieved faces clear the measured bundle. Keep the throat
            // at the prescribed z and radius, even for a non-telecentric beam.
            double Beam(double station) => role == ApertureRole.GapBaffle ? bundle.BaffleRadius(station) : bundle.At(station);
            double edgeA = Math.Max(radius + (z - front), Beam(front) + settings.Margin);
            double edgeB = Math.Max(radius + (back - z), Beam(back) + settings.Margin);
            double seatA = Math.Max(edgeA + .1, r), seatB = Math.Max(edgeB + .1, s);
            path.AddRange([(front, seatA), (front, edgeA), (z, radius), (back, edgeB), (back, seatB)]);
            var info = new Diaphragm(source, role, ApertureMount.Integral, z, radius, thickness,
                bundle.Count == 0 ? null : Beam(z), null, label, FrontZ: front, RearZ: back);
            if (isolated && settings.StopStyle == StopStyle.Iris)
                info = info with { Style = StopStyle.Iris, MaximumRadius = radius, MouthFrontZ = a, MouthRearZ = b, MouthRadius = Math.Max(r, s) };
            _rims.Add(new(rank, info, front - a, b - back, seatA, seatB));
            r = s;
        }

        // Cut the throat directly into the support. The two slopes are independent.
        // Delay each taper only as far as necessary to clear the adjacent glass.
        bool Flare(int surface, double z, double radius)
        {
            if (!(radius > 0 && radius < Math.Min(r, s)) || bundle.Count == 0 ||
                bundle.MissingBundles != 0 || bundle.Diagnostic != null) return false;
            var (start, end) = ClearSpan(rank, a, b, radius);
            if (start >= z - BarrelDesign.MinimumRelief || end <= z + BarrelDesign.MinimumRelief) return false;
            // A short relieved lip and a shoulder back up the edge instead of
            // extending the two long cones to a zero-thickness apex. Keep at
            // least three quarters of each free run for the main flare.
            double width = Math.Min(settings.Wall, Math.Min(z - start, end - z) / 4);
            double lip = width / 2;
            double edgeA = Math.Max(radius + settings.Margin, bundle.At(z - lip) + settings.Margin);
            double edgeB = Math.Max(radius + settings.Margin, bundle.At(z + lip) + settings.Margin);
            double step = Math.Min(width / 4, (Math.Min(r, s) - radius) / 5);
            double seatA = Math.Max(edgeA + step, bundle.At(z - width) + settings.Margin);
            double seatB = Math.Max(edgeB + step, bundle.At(z + width) + settings.Margin);
            if (seatA >= r || seatB >= s) return false;
            if (start > a) path.Add((start, r));
            path.AddRange([(z-width,seatA),(z-lip,seatA),(z-lip,edgeA),(z,radius),
                (z+lip,edgeB),(z+lip,seatB),(z+width,seatB)]);
            if (end < b) path.Add((end, s));
            var info = new Diaphragm(surface, ApertureRole.SystemStop, ApertureMount.Integral, z, radius, 0,
                bundle.At(z), null, $"S{surface}")
            {
                Style = StopStyle.FixedFlare,
                MouthFrontZ = start,
                MouthRearZ = end,
                MouthRadius = Math.Max(r, s)
            };
            _rims.Add(new(rank, info, 0, 0, r, s));
            return true;
        }
    }

    private (double Start, double End) ClearSpan(int rank, double start, double end, double radius)
    {
        int k = rank / 2;
        var left = section.Interfaces[section.Groups[k - 1].Last].Profile!;
        var right = section.Interfaces[section.Groups[k].First].Profile!;
        if (radius < left.Radius) start = Math.Max(start, left.Bounds(radius, left.Radius).High + BarrelDesign.MinimumRelief);
        if (radius < right.Radius) end = Math.Min(end, right.Bounds(radius, right.Radius).Low - BarrelDesign.MinimumRelief);
        return (start, end);
    }

    // Each side of Flare has a bevel, a radial step, a land and a conical
    // run to the mouth. Only remove material at the bevel and the land.
    // The aperture datum, glass contacts and outside profile stay fixed.
    internal static IEnumerable<(IReadOnlyList<HousingPart> Parts, int Rays, double Relief)> ReliefOptions(Housing model, Diaphragm stop)
    {
        int part = stop.PartNumber!.Value - 1;
        var owner = model.Parts[part];
        var original = owner.Profile;
        int center = Array.IndexOf(original.ToArray(), (stop.Z, stop.Radius!.Value));
        if (center < 4 || center + 4 >= original.Count) throw new InvalidDataException("无法定位光阑两侧的退让台阶。");
        var indices = new[] { center - 3, center - 1, center + 1, center + 3 };
        double[] peaks = new double[original.Count];
        int rays = 0;
        ExternalScan.SampleDirectRays(model, points =>
        {
            if (points.Length < 2 || points[0].Z > original[center - 3].Z || points[^1].Z < original[center + 3].Z) return;
            var path = new ImagingBundle.Path(points[0], new(0, 0, 1), points);
            foreach (int i in indices) peaks[i] = Math.Max(peaks[i], path.RadiusAt(original[i].Z));
            rays++;
        });
        if (rays == 0) throw new NotSupportedException("未采到可用于扩口校核的直达光线。");
        if (indices.All(i => peaks[i] <= original[i].R + 1e-8))
        {
            yield return (model.Parts, rays, 0);
            yield break;
        }
        // The original minimum clearances on the sequential bundle are
        // preserved even when there is little stock for additional relief.
        bool fits = false;
        foreach (double allowance in new[] { model.Settings.Margin, model.Settings.Margin / 2, 0 }.Distinct())
        {
            var profile = original.ToArray();
            double relief = 0;
            foreach (int sign in new[] { -1, 1 })
            {
                int lip = center + sign, step = center + 2 * sign, root = center + 3 * sign, mouth = center + 4 * sign;
                if (peaks[lip] <= profile[lip].R + 1e-8 && peaks[root] <= profile[root].R + 1e-8) continue;
                double pad = Math.Max(1e-6, allowance);
                double edge = Math.Max(profile[lip].R, peaks[lip] + pad);
                double land = Math.Max(edge + (profile[step].R - profile[lip].R), peaks[root] + pad);
                if (land >= profile[mouth].R - 1e-8) { relief = 0; break; }
                relief = Math.Max(relief, land - profile[root].R);
                profile[lip].R = edge;
                profile[step].R = profile[root].R = land;
            }
            if (relief == 0) continue;
            fits = true;
            var parts = model.Parts.ToArray();
            parts[part] = owner with { Profile = Array.AsReadOnly(profile) };
            yield return (Array.AsReadOnly(parts), rays, relief);
        }
        if (!fits) throw new NotSupportedException("直达光束所需的扩口余量超过镜座空间。");
    }

    internal void Build(PartKind kind, int rank, string support, (double Z, double R)[] points,
        Func<PartKind, int, string, (double Z, double R)[], HousingPart> emit)
    {
        var rims = _rims.Where(x => x.Rank == rank).ToArray();
        bool cut = rims.Length == 1 && rims[0].Info.Style == StopStyle.FixedFlare;
        if (!cut && kind == PartKind.Barrel && rims.Length == 1 && rims[0].Info.Role == ApertureRole.SystemStop
            && rank > 0 && rank < 2 * section.Groups.Count && Recess(rims[0])) return;
        if (!cut && kind == PartKind.Spacer && rims.Length == 1 && Split(rims[0])) return;
        var owner = emit(kind, rank, support, points);
        foreach (var rim in rims)
            _installed.Add(rim.Info with
            {
                PartNumber = owner.Number,
                Support = support,
                Style = cut ? StopStyle.FixedFlare : StopStyle.Original,
                MaximumRadius = null
            });

        bool Recess(Rim rim)
        {
            if (bundle.Count == 0 || bundle.MissingBundles != 0 || bundle.Diagnostic != null) return false;
            var d = rim.Info;
            bool iris = d.Style == StopStyle.Iris;
            double front = d.FrontZ!.Value, back = d.RearZ!.Value;
            int first = Array.IndexOf(points, (front, rim.FrontSeat));
            int last = Array.IndexOf(points, (back, rim.RearSeat));
            if (first < 2 || last <= first || last + 2 >= points.Length) return false;
            int k = rank / 2;
            var a = section.Interfaces[section.Groups[k - 1].Last].Profile!;
            var b = section.Interfaces[section.Groups[k].First].Profile!;
            double start = Math.Max(points[first - 1].Z, a.Bounds(0, a.Radius).High) + BarrelDesign.MinimumRelief;
            double end = Math.Min(points[last + 1].Z, b.Bounds(0, b.Radius).Low) - BarrelDesign.MinimumRelief;
            double bevel = Math.Max(points[first + 1].R, points[last - 1].R);
            // Assemble the plate and its own retainer in the empty barrel.
            // The glass loads on the original two independent barrel shoulders.
            foreach (int sign in front - start >= end - back ? new[] { 1, -1 } : new[] { -1, 1 })
            {
                double entry = sign == 1 ? front : back, seat = sign == 1 ? back : front;
                double mouth = iris ? (sign == 1 ? start : end) : entry - sign * settings.RingWidth;
                if (iris && sign * (entry - mouth) < settings.RingWidth) continue;
                double shoulder = seat + sign * Math.Max(settings.MinimumWeb, settings.Wall);
                if (Math.Min(mouth, shoulder) < start || Math.Max(mouth, shoulder) > end) continue;
                double fit = settings.Clearance;
                double bore = Math.Max(bevel + Math.Max(.1, 2 * fit),
                    (iris ? Math.Max(bundle.At(front), bundle.At(back)) : Math.Max(bundle.At(mouth), bundle.At(shoulder))) + settings.Margin);
                // Match the nominal thread-cylinder convention of the end
                // retainers. The nose clears the register axially and radially.
                double contact = bore + settings.Wall;
                double outer = contact + fit;
                double register = outer + fit;
                double thread = register + settings.Wall * .35;
                double access = sign == 1 ? points[first - 1].R : points[last + 1].R;
                double lipRadius = sign == 1 ? points[first - 2].R : points[last + 2].R;
                if (iris)
                {
                    // Leave material at the large end of the conical seat, and a
                    // pocket outside the open pupil for the retracted leaf pack.
                    thread = Math.Max(thread, Math.Min(access, lipRadius) - fit);
                    register = thread - settings.Wall * .35;
                    outer = register - fit;
                    contact = outer - fit;
                }
                if (thread + fit > Math.Min(access, lipRadius) || bore + fit > Math.Min(points[first - 1].R, points[last + 1].R))
                {
                    // A wider glass bearing may have closed the insertion path.
                    // Try the opposite side first, then reserve the actual ring
                    // passage without reducing the original support at the rim.
                    double left = sign == 1 ? thread + fit : bore + fit;
                    double right = sign == 1 ? bore + fit : thread + fit;
                    if (left <= section.Groups[k - 1].Clear + settings.Margin &&
                        right <= section.Groups[k].Clear + settings.Margin)
                        RequiredPassage ??= (left, right);
                    continue;
                }
                RequiredPassage = null;
                double runout = Math.Min(.1, settings.RingWidth * .25);
                double neck = entry - sign * runout, lip = entry - sign * 2 * runout;
                // Work from the insertion side inwards, reversing the two
                // meridians for an image-side installation.
                double far = sign == 1 ? points[last + 1].R : points[first - 1].R;
                (double Z, double R)[] pocket = [(mouth,access),(mouth,thread),(neck,thread),(neck,register),
                    (seat,register),(seat,bore),(shoulder,bore),(shoulder,far)];
                (double Z, double R)[] ring = [(mouth,bore),(entry,bore),(entry,contact),(lip,contact),
                    (lip,thread),(mouth,thread)];
                double clamp = bore;
                if (iris)
                {
                    // Only the outer band is captured. Relieve both seats over the
                    // moving zone of the equivalent pack, including at full opening.
                    double opening = thread - settings.MinimumWeb;
                    if (opening <= bore || opening < bundle.At(mouth) + settings.Margin || far <= bore ||
                        fit >= runout || (contact - bore) / 2 < settings.MinimumWeb) continue;
                    clamp = contact - Math.Min(settings.Wall / 2, (contact - bore) / 2);
                    double farZ = sign == 1 ? end : start;
                    double u = entry - sign * fit, v = seat + sign * fit;
                    pocket = [(mouth,thread),(neck,thread),(neck,register),(seat,register),(seat,clamp),
                        (v,clamp),(v,bore),(farZ,far)];
                    ring = [(mouth,opening),(u,bore),(u,clamp),(entry,clamp),(entry,contact),(lip,contact),
                        (lip,thread),(mouth,thread)];
                }
                if (sign < 0) { Array.Reverse(pocket); Array.Reverse(ring); }
                var plate = points[(first + 1)..last].Append((back, outer)).Append((front, outer)).ToArray();
                emit(kind, rank, support, [.. points[..first], .. pocket, .. points[(last + 1)..]]);
                var part = emit(iris ? PartKind.Iris : PartKind.Diaphragm, rank, d.Support, plate);
                var retainer = emit(PartKind.StopRetainer, rank, d.Support, ring);
                _installed.Add(d with
                {
                    Mount = ApertureMount.Plate,
                    PartNumber = part.Number,
                    Support = support,
                    OuterRadius = outer,
                    ClampInnerRadius = clamp,
                    ClampOuterRadius = contact,
                    RetainerNumber = retainer.Number,
                    InstalledFrom = sign == 1 ? Loading.Front : Loading.Rear
                });
                return true;
            }
            return false;
        }

        bool Split(Rim rim)
        {
            if (Math.Min(rim.From, rim.To) < settings.MinimumWeb - 1e-9) return false;
            var info = rim.Info;
            double front = info.FrontZ!.Value, back = info.RearZ!.Value;
            int first = Array.IndexOf(points, (front, rim.FrontSeat));
            int last = Array.IndexOf(points, (back, rim.RearSeat));
            if (first < 0 || last <= first) return false;
            for (int i = last + 1; i < points.Length - 1; i++)
            {
                var p = points[i]; var q = points[i + 1];
                // No outside step through the plate or its radial support.
                if (p.Z <= back || q.Z >= front || p.R != q.R ||
                    p.R - Math.Max(rim.FrontSeat, rim.RearSeat) < .1 - 1e-9) continue;
                var left = points[..first].ToList();
                var right = new List<(double Z, double R)>();
                double bevel = Math.Max(points[first + 1].R, points[last - 1].R);
                double clamp;
                if (info.Style == StopStyle.Iris)
                {
                    double fit = settings.Clearance;
                    double bore = bevel + Math.Max(.1, 2 * fit);
                    var a = left[^1]; var b = points[last + 1];
                    var (start, end) = ClearSpan(rank, a.Z, b.Z, bore);
                    if (start >= front - fit || end <= back + fit || bore >= Math.Min(a.R, b.R) ||
                        (p.R - bore) / 2 < settings.MinimumWeb) continue;
                    clamp = p.R - Math.Min(settings.Wall / 2, (p.R - bore) / 2);
                    if (start > a.Z) left.Add((start, a.R));
                    left.AddRange([(front - fit, bore), (front - fit, clamp), (front, clamp)]);
                    right.AddRange([(back, clamp), (back + fit, clamp), (back + fit, bore)]);
                    if (end < b.Z) right.Add((end, b.R));
                }
                else clamp = AddSeats(rim, bevel, left, right);
                left.Add((front, p.R));
                left.AddRange(points[(i + 1)..]);
                right.AddRange(points[(last + 1)..(i + 1)]);
                right.Add((back, p.R));
                var plate = points[(first + 1)..last].Append((back, p.R)).Append((front, p.R)).ToArray();
                string id = info.Surface is int n ? $"S{n}" : support;
                var plateKind = info.Role == ApertureRole.GapBaffle ? PartKind.GapBaffle : PartKind.Diaphragm;
                if (info.Style == StopStyle.Iris) plateKind = PartKind.Iris;
                // Emit in actual loading order, with both seats abutting the plate.
                bool frontLoaded = rank < fixedRank;
                emit(PartKind.Spacer, rank, support, (frontLoaded ? right : left).ToArray());
                var part = emit(plateKind, rank, id, plate);
                emit(PartKind.Spacer, rank, support, (frontLoaded ? left : right).ToArray());
                _installed.Add(info with
                {
                    Mount = ApertureMount.Plate,
                    PartNumber = part.Number,
                    Support = support,
                    OuterRadius = p.R,
                    FrontWeb = rim.From,
                    RearWeb = rim.To,
                    ClampInnerRadius = clamp
                });
                return true;
            }
            return false;
        }
    }

    // Bring the spacer bores in towards a common clamping annulus instead of
    // pinching the plate between two unrelated lens diameters. Leave a short
    // cylindrical land behind each face, then flare out towards the glass.
    private double AddSeats(Rim rim, double bevel, List<(double Z, double R)> left, List<(double Z, double R)> right)
    {
        var d = rim.Info;
        double front = d.FrontZ!.Value, back = d.RearZ!.Value;
        double original = Math.Max(rim.FrontSeat, rim.RearSeat);
        if (d.Role != ApertureRole.GapBaffle && bundle.Count > 0 && bundle.MissingBundles == 0 && bundle.Diagnostic == null)
        {
            int k = rim.Rank / 2;
            var a = section.Interfaces[section.Groups[k - 1].Last].Profile!;
            var b = section.Interfaces[section.Groups[k].First].Profile!;
            // Start the tapers beyond the entire glass envelopes, even for
            // convex or aspheric surfaces protruding into the air gap.
            double start = Math.Max(front - rim.From, a.Bounds(0, a.Radius).High + BarrelDesign.MinimumRelief);
            double end = Math.Min(back + rim.To, b.Bounds(0, b.Radius).Low - BarrelDesign.MinimumRelief);
            double u = front - settings.MinimumWeb, v = back + settings.MinimumWeb;
            if (u > start + 1e-8 && v < end - 1e-8)
            {
                // A nominal 1:1 maximum taper, with clearance for the bevel,
                // the two independent radial fits and the measured beam.
                double bore = Math.Max(rim.FrontSeat - (u - start), rim.RearSeat - (end - v));
                double relief = Math.Max(.1, 2 * settings.Clearance);
                bore = Math.Max(bore, bevel + relief);
                bore = Math.Max(bore, Math.Max(bundle.At(u), bundle.At(v)) + settings.Margin);
                if (bore < Math.Min(rim.FrontSeat, rim.RearSeat) - 1e-8)
                {
                    if (start > left[^1].Z + 1e-8) left.Add((start, rim.FrontSeat));
                    left.AddRange([(u, bore), (front, bore)]);
                    right.AddRange([(back, bore), (v, bore)]);
                    if (end < back + rim.To - 1e-8) right.Add((end, rim.RearSeat));
                    return bore;
                }
            }
        }
        left.Add((front, rim.FrontSeat));
        right.Add((back, rim.RearSeat));
        return original;
    }
}
