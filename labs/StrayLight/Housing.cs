using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

public enum Finish { Bare, Black, Matte, Mirror }
public enum PartKind { Barrel, Spacer, Retainer, Sleeve, Hood, Baffle, RearRetainer, Diaphragm, GapBaffle, StopRetainer, Iris }
public enum Loading { Auto, Front, Rear, Both }
public enum StopStyle { Original, FixedFlare, Iris }
public sealed record HousingSettings(double Wall = 2, double Clearance = .025, double Margin = .1,
    double Hood = 0, int Baffles = 2, double Reflectance = .04, Finish Finish = Finish.Matte,
    double? FieldDegrees = null, int Pixels = 96, double RingWidth = 1.5, double MountLand = .35,
    Loading Loading = Loading.Auto, bool FitUnmasked = false,
    double MinimumEdge = .2, double MinimumWeb = .2, double DiaphragmThickness = .2, bool GapBaffles = false,
    StopStyle StopStyle = StopStyle.Original, double IrisPercent = 100);

/// <summary>Closed counterclockwise meridian of a solid of revolution in lens coordinates.</summary>
public sealed record HousingPart(PartKind Kind, int Number, IReadOnlyList<(double Z, double R)> Profile,
    string Support)
{
    public string Id => $"{Kind} {Number}";
    // Axial rank in the stack: even numbers are seats, odd numbers blanks or sleeves.
    internal int Rank { get; init; }
    public double Z0 => Profile.Min(p => p.Z);
    public double Z1 => Profile.Max(p => p.Z);
    public double MinRadius => Profile.Min(p => p.R);
    public double MaxRadius => Profile.Max(p => p.R);
}

public sealed record LightingDirection(double Theta, double Phi);
public sealed class Housing
{
    public Optic Lens { get; }
    private readonly NonSequentialDocument? _scene;
    public NonSequentialDocument Scene => _scene ?? throw new NotSupportedException(ScanIssue);
    public string? ScanIssue { get; }
    public LensSection Section { get; }
    public bool FieldResolved { get; }
    public bool Refit { get; }
    public int FrontCount { get; }
    public int BundleRays { get; }
    public int BaffleReferenceRays { get; }
    public IReadOnlyList<IrisCheck> IrisChecks { get; } = [];
    public string? IrisFitIssue { get; }
    public int FlareReferenceRays { get; }
    public double FlareRelief { get; }
    public string? FlareIssue { get; }
    public int OutsideStop { get; }
    public int MissingBundles { get; }
    public bool BundleComplete => BundleRays > 0 && MissingBundles == 0 && BundleIssue == null;
    public int BlockedRays { get; }
    public IReadOnlyDictionary<string, int> Obstructions { get; }
    public string? BundleIssue { get; }
    public IReadOnlyList<double> RayRadii { get; }
    public IReadOnlyList<double> OriginalRadii { get; }
    public IEnumerable<int> InsertionOrder => Enumerable.Range(0, FrontCount).Reverse()
        .Concat(Enumerable.Range(FrontCount, Mounts.Count - FrontCount));
    public HousingSettings Settings { get; }
    public double HalfField { get; }
    public double EntryZ { get; }
    public double EntryRadius { get; }
    public double SensorZ { get; }
    public double SensorWidth { get; }
    public OpticalAssemblyParameters Assembly => (OpticalAssemblyParameters)Scene.Objects[0].Parameters;
    public IReadOnlyList<HousingPart> Parts { get; }
    public IReadOnlyList<Diaphragm> Diaphragms { get; }
    public IReadOnlyDictionary<Guid, HousingPart> Surfaces { get; }
    public IReadOnlyList<LensMount> Mounts { get; }
    public IEnumerable<MountGap> Gaps => Mounts.Zip(Mounts.Skip(1), (m, n) => (a: m.Back, b: n.Front))
        .Select((s, i) => new MountGap($"S{s.a.Surface} / S{s.b.Surface}", i + 1 == FrontCount,
            s.b.Z - s.a.Z, s.a.Relief - s.a.Z, s.b.Z - s.b.Relief, s.b.Relief - s.a.Relief, Settings.MinimumWeb));
    internal CoordinateSystem Frame => Scene.Objects[0].LocalCoordinateSystem;

    public Housing(Optic lens, HousingSettings settings) : this(lens, settings, null) { }

    private Housing(Optic lens, HousingSettings settings, ImagingBundle? existingBundle)
    {
        Settings = settings;
        if (settings.StopStyle == StopStyle.Iris && settings.IrisPercent is not (> 0 and <= 100))
            throw new ArgumentException("开口直径占全开的比例必须大于 0 且不超过 100%。");
        if (!(settings.Wall is >= .3 and <= 1000 && settings.Clearance is > 0 and <= 100
            && settings.Margin is >= 0 and <= 100 && settings.Hood is >= 0 and <= 10000
            && settings.MountLand is >= 0 and <= 100 && settings.Baffles is >= 0 and <= 32
            && settings.MinimumEdge is > 0 and <= 100 && settings.MinimumWeb is > 0 and <= 100
            && settings.DiaphragmThickness is >= .01 and <= 100
            && Enum.IsDefined(settings.StopStyle)
            && settings.Reflectance is >= 0 and <= 1 && settings.RingWidth is >= .1 and <= 100
            && settings.Pixels is >= 8 and <= 512 && Enum.IsDefined(settings.Finish) && Enum.IsDefined(settings.Loading)
            && (settings.FieldDegrees == null || settings.FieldDegrees is >= 0 and < 89)))
            throw new ArgumentException("请检查机械尺寸、半视场、反射率和像素数。");
        LensSection.Validate(lens);
        OriginalRadii = Array.AsReadOnly(lens.SurfaceGroup.Items.Select(s => s.SemiDiameter).ToArray());
        var input = lens.Clone();
        if (input.Apodization is Core.Apodization.ZemaxApodization { Type: Core.Apodization.ZemaxApodizationType.Uniform })
            input.Apodization = new Core.Apodization.UniformApodization();
        var bundle = existingBundle ?? new ImagingBundle(input);
        var field = settings.FieldDegrees ?? (input.FieldDefinition == FieldDefinitionKind.Angle
            ? input.Fields.Select(f => Math.Max(Math.Abs(f.X), Math.Abs(f.Y)) >= 89 ? double.NaN :
                Math.Atan(Math.Sqrt(Math.Pow(Math.Tan(f.X * Math.PI / 180), 2) + Math.Pow(Math.Tan(f.Y * Math.PI / 180), 2))) * 180 / Math.PI)
                .DefaultIfEmpty(0).Max() : bundle.ChiefAngle ?? double.NaN);
        FieldResolved = field is >= 0 and < 89 && (settings.FieldDegrees.HasValue || input.FieldDefinition != FieldDefinitionKind.Angle
            || input.Fields.All(f => Math.Max(Math.Abs(f.X), Math.Abs(f.Y)) < 89));
        if (!FieldResolved && settings.Hood > 0) throw new NotSupportedException("计算遮光罩前请指定有效半视场。");
        HalfField = FieldResolved ? field : double.NaN;
        double slopeField = FieldResolved ? field : 0;
        var bare = settings.Finish == Finish.Bare;
        if (settings.GapBaffles && !bare && bundle.Count > 0 && bundle.MissingBundles == 0 && bundle.Diagnostic == null)
        {
            var baseline = new Housing(lens, settings with { GapBaffles = false, IrisPercent = 100 }, bundle);
            if (baseline.ScanIssue == null && baseline.Mounts.Count > 1)
                ExternalScan.SampleMountedRays(baseline, bundle);
            BaffleReferenceRays = bundle.MountedCount;
        }
        var candidate = Fit(input, settings, bundle, slopeField);
        if (existingBundle == null && candidate.Design?.Stops.SingleOrDefault(d => d.Style == StopStyle.Iris) is { } open)
        {
            var sweep = new IrisSweep(input, open, bundle, settings.IrisPercent);
            try
            {
                var common = Fit(input, settings, sweep.Envelope, slopeField);
                var checks = sweep.Check(common.Section, common.Design!);
                // Never trade a previously clear opening for a smaller total
                // count at another one. Keep the best feasible full-open fit
                // and report any remaining conflicts when the union won't fit.
                if (checks.Any(c => c.Blocked != 0 || !c.Complete))
                {
                    var prior = sweep.Check(candidate.Section, candidate.Design);
                    if (checks.Zip(prior).Any(p => p.First.DiameterPercent % 5 == 0 &&
                        (p.First.Blocked > p.Second.Blocked || !p.First.Complete && p.Second.Complete)))
                    {
                        common = candidate;
                        checks = prior;
                    }
                }
                candidate = common;
                IrisChecks = Array.AsReadOnly(checks);
            }
            catch (Exception ex) when (IsDesignConstraint(ex))
            {
                IrisFitIssue = ex.Message;
                IrisChecks = Array.AsReadOnly(sweep.Check(candidate.Section, candidate.Design!));
            }
            bundle = sweep.Active;
        }
        Lens = candidate.Lens; Section = candidate.Section; Refit = candidate.Refit;
        SensorZ = Section.SensorZ; SensorWidth = 2 * Lens.SurfaceGroup.Items[^1].SemiDiameter;
        Parts = candidate.Design?.Parts ?? []; Mounts = candidate.Design?.Mounts ?? [];
        BlockedRays = IrisChecks.FirstOrDefault(c => c.DiameterPercent == settings.IrisPercent)?.Blocked ?? candidate.Blocked;
        var stops = candidate.Design?.Stops ?? [];
        // Closing the iris moves only the inner edge of the equivalent leaf pack.
        if (stops.SingleOrDefault(d => d.Style == StopStyle.Iris) is { } iris && settings.IrisPercent < 100)
        {
            int index = iris.Surface!.Value;
            double maximum = iris.Radius!.Value, radius = maximum * settings.IrisPercent / 100;
            Section.SetIris(Lens, index, radius);
            Parts = IrisSweep.At(Parts, iris, settings.IrisPercent);
            stops = stops.Select(d => d == iris ? d with { Radius = radius } : d).ToArray();
            SectionCheck.Verify(Section, Parts);
        }
        BundleRays = bundle.Count; OutsideStop = bundle.OutsideStop; MissingBundles = bundle.MissingBundles; BundleIssue = bundle.Diagnostic;
        RayRadii = Array.AsReadOnly(bundle.SurfaceRadii);
        Diaphragms = Diaphragm.Collect(Section, stops, bundle);
        if (settings.GapBaffles && !bare && Diaphragms.All(d => d.Role != ApertureRole.GapBaffle))
            throw new NotSupportedException("没有可增设挡光环的空闲组间位置。");
        FrontCount = candidate.Design?.FrontCount ?? 0;
        var causes = new Dictionary<string, int>();
        if (BlockedRays > 0) bundle.Blocked(Parts, Section, causes);
        Obstructions = causes;
        EntryZ = candidate.Design?.EntryZ ?? Section.MinimumZ - settings.RingWidth - settings.Hood;
        EntryRadius = candidate.Design?.EntryRadius ?? Section.Interfaces.Max(f => f.MechanicalSemiDiameterMillimeters)
            + settings.Clearance + settings.Hood * Math.Tan(slopeField * Math.PI / 180);
        var surfaces = new Dictionary<Guid, HousingPart>();
        Surfaces = surfaces;
        try
        {
            if (!FieldResolved) throw new NotSupportedException("无法确定外光扫描角域，请输入有效半视场。");
            var original = Section.HasLands
                ? SequentialOpticalAssemblyConverter.ConvertMounted(Lens, Section.Interfaces
                    .Where(f => f.Profile is { } p && p.CapRadius < p.Radius)
                    .ToDictionary(f => f.SourceSurfaceNumber, f => f.Profile!.CapRadius))
                : SequentialOpticalAssemblyConverter.Convert(Lens);
            var optical = original.Objects[0];
            var detector = original.Objects[1];
            var port = (DetectorRectangleParameters)detector.Parameters;
            detector = detector with { Parameters = port with { PixelsX = settings.Pixels, PixelsY = settings.Pixels } };
            var frame = optical.LocalCoordinateSystem;
            NonSequentialDocument Assemble(IReadOnlyList<HousingPart> pieces)
            {
                surfaces.Clear();
                var objects = new List<NonSequentialObjectDefinition> { optical, detector };
                foreach (var piece in pieces)
                {
                    ComputationCancellation.ThrowIfCancellationRequested();
                    var profile = piece.Profile;
                    for (int j = 0; j < profile.Count - 1; j++)
                    {
                        var p = profile[j]; var q = profile[j + 1];
                        var shape = new ConeShellParameters(p.Z, p.R, q.Z, q.R, settings.Finish == Finish.Mirror
                            ? NonSequentialSurfaceBehavior.Reflective : NonSequentialSurfaceBehavior.Absorbing);
                        var id = Guid.NewGuid();
                        objects.Add(new(id, $"{piece.Id} / {j + 1}", NonSequentialObjectKind.ConeShell, true, true,
                            frame, null, null, shape, settings.Finish == Finish.Matte && settings.Reflectance > 0
                                ? new NonSequentialSurfaceBsdf(NonSequentialBsdfKind.LambertianReflection, settings.Reflectance) : null));
                        surfaces.Add(id, piece);
                    }
                }
                return new(original.Name, original.Wavelengths, objects, original.AmbientMaterial, original.TraceSettings);
            }

            if (existingBundle == null && stops.SingleOrDefault(d => d.Style == StopStyle.FixedFlare) is { } flare)
            {
                // Measure the direct bundle with the entire barrel removed.
                // Reject a relief that cannot pass the same mounted-power check.
                _scene = Assemble([]);
                try
                {
                    foreach (var option in StopBuilder.ReliefOptions(this, flare))
                    {
                        FlareReferenceRays = option.Rays;
                        if (option.Relief == 0) break;
                        try
                        {
                            SectionCheck.Verify(Section, option.Parts);
                            SectionCheck.VerifySeats(Section, option.Parts, Mounts);
                            _scene = Assemble(option.Parts);
                            var checks = ExternalScan.CheckClearance(this, 2048);
                            if (checks.Any(c => c.Loss is null or > 1e-8))
                            {
                                FlareIssue = "扩口试算未通过直达光校核，已保留原剖面。";
                                continue;
                            }
                            Parts = option.Parts;
                            FlareRelief = option.Relief;
                            FlareIssue = null;
                            causes.Clear();
                            BlockedRays = bundle.Blocked(Parts, Section, causes);
                            break;
                        }
                        catch (Exception ex) when (IsProbeFailure(ex)) { FlareIssue = ex.Message; }
                    }
                }
                catch (Exception ex) when (IsProbeFailure(ex)) { FlareIssue = ex.Message; }
            }
            if (FlareRelief == 0) _scene = Assemble(Parts);
        }
        catch (Exception ex) when (!bare && IsDesignConstraint(ex))
        {
            _scene = null;
            surfaces.Clear();
            ScanIssue = ex.Message;
        }
    }

    private static bool IsDesignConstraint(Exception ex) => ex is NotSupportedException or InvalidDataException or ArgumentException;
    private static bool IsProbeFailure(Exception ex) => IsDesignConstraint(ex) || ex is InvalidOperationException or ArithmeticException;
    private sealed record Candidate(Optic Lens, LensSection Section, BarrelDesign? Design, bool Refit, int Blocked);

    private static Candidate Fit(Optic input, HousingSettings settings, ImagingBundle bundle, double field)
    {
        Exception? firstError = null;
        Exception? lastError = null;
        bool bare = settings.Finish == Finish.Bare;
        bool allowRefit = settings.FitUnmasked && settings.MountLand > 0 && bundle.Count > 0 &&
            bundle.MissingBundles == 0 && bundle.Diagnostic == null;
        Candidate? result = null;
        foreach (var flat in !bare && settings.MountLand > 0 ? new[] { false, true } : new[] { false })
            foreach (var refit in allowRefit && !bare ? new[] { false, true } : new[] { false })
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var lens = input.Clone();
                LensSection section;
                try { section = new(lens, settings, bundle, flat, refit); }
                catch (Exception ex) when (IsDesignConstraint(ex)) { firstError ??= ex; lastError = ex; continue; }
                if (bare) return new(lens, section, null, false, 0);
                if (settings.StopStyle == StopStyle.Iris && !section.Interfaces.Any(f => f.IsStop && f.Profile == null))
                    throw new NotSupportedException("可变光圈需要有足够安装空间的组间独立光阑。");
                Candidate? best = null;
                foreach (int split in BarrelDesign.Orders(section, settings))
                {
                    try
                    {
                        var design = BarrelDesign.Build(section, settings, field, bundle, split);
                        if (settings.StopStyle == StopStyle.Iris && design.Stops.All(d => d.Style != StopStyle.Iris))
                            throw new NotSupportedException("可变光圈需要有足够安装空间的组间独立光阑。");
                        SectionCheck.Verify(section, design.Parts);
                        SectionCheck.VerifySeats(section, design.Parts, design.Mounts);
                        int blocked = bundle.Blocked(design.Parts, section);
                        if (best == null || blocked < best.Blocked) best = new(lens, section, design, refit, blocked);
                        if (blocked == 0) break;
                    }
                    catch (Exception ex) when (IsDesignConstraint(ex)) { firstError ??= ex; lastError = ex; }
                }
                if (best != null && (result == null || best.Blocked < result.Blocked)) result = best;
                if (result?.Blocked == 0) return result;
            }
        if (result != null) return result;
        if (firstError != null && lastError?.Message != firstError.Message)
            throw new NotSupportedException($"{firstError.Message} · {lastError?.Message}");
        throw firstError ?? new NotSupportedException("双向装入至少需要两组镜片。");
    }

    public NonSequentialDocument Illuminate(LightingDirection point, double irradiance, int count)
        => Beam(point, irradiance, count, EntryRadius);

    internal NonSequentialDocument Beam(LightingDirection point, double irradiance, int count, double radius)
    {
        if (!(point.Theta is >= 0 and < 90 && double.IsFinite(point.Phi) && Math.Abs(point.Phi) <= 360
            && irradiance is > 0 and <= 1e12 && count is >= 1 and <= 1000000))
            throw new ArgumentException("离轴角须在 0° 至 90° 之间（不含 90°），请检查方位角、辐照度和光线数。");
        var rotation = new CoordinateSystem(Vector3D.Zero, 0, point.Theta, point.Phi);
        var direction = rotation.ToGlobalDirection(new(0, 0, 1));
        // Project a circular entrance onto the plane normal to propagation.
        // Back off far enough that even the nearest edge lies before the hood.
        var distance = radius * Math.Sin(point.Theta * Math.PI / 180) + .01;
        var pose = rotation with { Origin = new Vector3D(0, 0, EntryZ) - direction * distance };
        var power = irradiance * Math.PI * radius * radius * 1e-6 * direction.Z;
        var source = new SourceEllipseParameters(2 * radius * direction.Z, 2 * radius, 0, power, 0,
            Math.Min(count, 20), count, NonSequentialSurfaceSourceAngularDistribution.VirtualPoint)
        { Physics = new() { UseSobolSampling = true } };
        var doc = Scene.Clone();
        doc.Insert(doc.Objects.Count, new(Guid.NewGuid(), "External beam", NonSequentialObjectKind.SourceEllipse,
            true, true, pose.MoveWithFrame(CoordinateSystem.Global, Frame), null, null, source));
        return doc;
    }
}
