using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

public sealed class StrayLightLabMountTests
{
    private static async Task<Optic> LoadPhotographicExample(string suffix)
    {
        var folder = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "samples", "lenses");
        string file = Assert.Single(Directory.EnumerateFiles(folder, $"*-Exchange-photographic-*-{suffix}.staropt"));
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(file);
        return reader.CurrentOptic;
    }

    [Fact]
    public async Task IntermediatePupilSamplesSizeTheSameHousingAtEveryOpening()
    {
        var input = await LoadPhotographicExample("US06239919-2");
        var before = input.SurfaceGroup.Items.Select(s => (s.SemiDiameter, s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray();
        var model = new Housing(input, new(StopStyle: StopStyle.Iris, IrisPercent: 75));
        Assert.Null(model.IrisFitIssue);
        Assert.Equal(20, model.IrisChecks.Count);
        Assert.All(model.IrisChecks, c => { Assert.True(c.Complete); Assert.Equal(0, c.Blocked); });
        Assert.Equal(model.BundleRays, model.IrisChecks.Single(c => c.DiameterPercent == 75).Rays);
        Assert.True(model.Section.Interfaces[10].SemiDiameterMillimeters > before[11].SemiDiameter);
        var other = new Housing(input, new(StopStyle: StopStyle.Iris, IrisPercent: 72.5));
        Assert.Equal(21, other.IrisChecks.Count);
        Assert.Equal(other.BlockedRays, other.IrisChecks.Single(c => c.DiameterPercent == 72.5).Blocked);
        Assert.Equal(model.Mounts.ToArray(), other.Mounts.ToArray());
        Assert.Equal(model.Parts.Where(p => p.Kind != PartKind.Iris).SelectMany(p => p.Profile),
            other.Parts.Where(p => p.Kind != PartKind.Iris).SelectMany(p => p.Profile));
        Assert.Equal(before, input.SurfaceGroup.Items.Select(s => (s.SemiDiameter, s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray());
        await SaveSection(model, [], "iris-sweep-131");
    }

    [Theory]
    [InlineData("US02827835-1", 8192)]
    [InlineData("Note31-Fig1", 2048)]
    public async Task DirectBeamRelievesFixedStopWithoutMovingTheThroat(string suffix, int samples)
    {
        var input = await LoadPhotographicExample(suffix);
        var nominal = new Housing(input, new());
        var m = new Housing(input, new(StopStyle: StopStyle.FixedFlare));
        var d = Assert.Single(m.Diaphragms, x => x.Role == ApertureRole.SystemStop);
        var reference = Assert.Single(nominal.Diaphragms, x => x.Role == ApertureRole.SystemStop);
        Assert.Equal(StopStyle.FixedFlare, d.Style);
        Assert.Equal(reference.Z, d.Z);
        Assert.Equal(reference.Radius, d.Radius);
        Assert.Equal(0, m.BlockedRays);
        Assert.Null(m.FlareIssue);
        Assert.True(m.FlareReferenceRays > 0 && m.FlareRelief > 0);
        Assert.Contains((d.Z, d.Radius!.Value), m.Parts[d.PartNumber!.Value - 1].Profile);
        var original = m.Scene.Objects.ToArray();
        var checks = ExternalScan.CheckClearance(m, samples);
        Assert.Equal(3, checks.Length);
        Assert.All(checks, c => Assert.Equal(0, c.Loss!.Value, 10));
        Assert.Equal(original, m.Scene.Objects.ToArray());
        Assert.All(m.Scene.Objects.Where(o => m.Surfaces.ContainsKey(o.Id)), o => Assert.NotNull(o.SurfaceBsdf));
        Assert.Equal(m.Parts.Sum(p => p.Profile.Count - 1), m.Surfaces.Count);
        await SaveSection(m, checks, "flare-" + suffix);
    }

    [Fact]
    public void SurfaceStopsStayOnGlassAndRejectAnIrisWithoutASpace()
    {
        var input = Optic.CreateCookeTriplet();
        var original = new Housing(input, new());
        var fixedStop = new Housing(input, new(StopStyle: StopStyle.FixedFlare));
        Assert.Equal(Assert.Single(original.Diaphragms), Assert.Single(fixedStop.Diaphragms));
        Assert.Equal(ApertureMount.Surface, fixedStop.Diaphragms[0].Mount);
        Assert.Throws<NotSupportedException>(() => new Housing(input, new(StopStyle: StopStyle.Iris)));
        foreach (double percent in new[] { 0, 101, double.NaN })
            Assert.Throws<ArgumentException>(() => new Housing(input, new(StopStyle: StopStyle.Iris, IrisPercent: percent)));
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field", Loading.Both)]
    [InlineData("Relay lens", Loading.Both)]
    [InlineData("Double Gauss 28 degree field", Loading.Front)]
    [InlineData("Relay lens", Loading.Front)]
    public async Task FlaredStopsKeepDatumAndSizeTheSeatsAtFullOpening(string example, Loading loading)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.Name == example && e.Category == "Objectives").FilePath);
        var input = reader.CurrentOptic;
        var nominal = new Housing(input, new(Loading: loading));
        var reference = Assert.Single(nominal.Diaphragms);
        var face = input.SurfaceGroup.Items[reference.Surface!.Value];
        var original = face.PhysicalAperture;
        var initial = face.SemiDiameter;
        var fixedStop = new Housing(input, new(Loading: loading, StopStyle: StopStyle.FixedFlare));
        var d = Assert.Single(fixedStop.Diaphragms);
        Assert.Equal(StopStyle.FixedFlare, d.Style);
        Assert.Equal(ApertureMount.Integral, d.Mount);
        Assert.Equal(reference.Z, d.Z);
        Assert.Equal(reference.Radius, d.Radius);
        var profile = fixedStop.Parts[d.PartNumber!.Value - 1].Profile;
        int i = profile.ToList().IndexOf((d.Z, d.Radius!.Value));
        foreach (int sign in new[] { -1, 1 })
        {
            var edge = profile[i + sign]; var step = profile[i + 2 * sign];
            var root = profile[i + 3 * sign]; var mouth = profile[i + 4 * sign];
            Assert.True(edge.R > d.Radius && edge.Z == step.Z && step.R > edge.R);
            Assert.Equal(step.R, root.R);
            Assert.True(mouth.R > root.R && (mouth.Z - root.Z) * sign > 0);
        }
        Assert.Equal(0, fixedStop.BlockedRays);
        Assert.DoesNotContain(fixedStop.Parts, p => p.Kind is PartKind.StopRetainer or PartKind.Diaphragm);
        var settings = new HousingSettings(Loading: loading, StopStyle: StopStyle.Iris);
        var full = new Housing(input, settings);
        var closed = new Housing(input, settings with { IrisPercent = 75 });
        var iris = Assert.Single(closed.Diaphragms);
        Assert.Equal(StopStyle.Iris, iris.Style);
        Assert.Equal(reference.Z, iris.Z);
        Assert.Equal(reference.Radius, iris.MaximumRadius);
        Assert.True(closed.BundleRays < full.BundleRays);
        Assert.Equal(.75 * d.Radius.Value, iris.Radius!.Value, 10);
        Assert.Equal(iris.Radius, closed.Section.Interfaces[iris.Surface!.Value - 1].ApertureRadius);
        Assert.Equal(iris.Radius, Assert.Single(closed.Parts, p => p.Kind == PartKind.Iris).MinRadius);
        Assert.Equal(iris.Radius, Assert.IsType<OpticalSystemDesign.Core.Apertures.CircularAperture>(
            closed.Lens.SurfaceGroup.Items[iris.Surface.Value].PhysicalAperture).Radius);
        Assert.True(iris.ClampInnerRadius > iris.MaximumRadius && iris.ClampWidth >= settings.MinimumWeb);
        foreach (var piece in full.Parts.Where(p => p.Kind != PartKind.Iris))
            Assert.Equal(piece.Profile, closed.Parts[piece.Number - 1].Profile);
        Assert.True(closed.BundleComplete);
        Assert.Equal(0, closed.BlockedRays);
        Assert.Equal(0, full.BlockedRays);
        Assert.Same(original, face.PhysicalAperture);
        Assert.Equal(initial, face.SemiDiameter);
        foreach (var (model, name) in new[] { (fixedStop, "fixed"), (closed, "iris") })
        {
            if (example == "Relay lens") Assert.Null(model.ScanIssue);
            var checks = model.ScanIssue == null ? ExternalScan.CheckClearance(model, 2048) : [];
            await SaveSection(model, checks, example + "-" + loading + "-" + name);
            Assert.All(checks, c => Assert.Equal(0, c.Loss!.Value, 10));
        }
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field")]
    [InlineData("Relay lens")]
    public async Task CentralStopCanSeparateTwoIndependentStacks(string example)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.Name == example && e.Category == "Objectives").FilePath);
        var settings = new HousingSettings(Loading: Loading.Both);
        var model = new Housing(reader.CurrentOptic, settings);
        var d = Assert.Single(model.Diaphragms);
        var face = model.Section.Interfaces[d.Surface!.Value - 1];
        Assert.Equal(ApertureMount.Plate, d.Mount);
        Assert.Equal(face.VertexZMillimeters, d.Z);
        Assert.Equal(face.ApertureRadius, d.Radius);
        Assert.Equal(model.Gaps.Single(g => g.Integral).Span, d.Support);
        Assert.DoesNotContain(model.Mounts, m => m.HasSleeve);
        var carrier = Assert.Single(model.Parts, p => p.Kind == PartKind.Barrel);
        var plate = Assert.Single(model.Parts, p => p.Kind == PartKind.Diaphragm);
        var ring = Assert.Single(model.Parts, p => p.Kind == PartKind.StopRetainer);
        Assert.Equal(plate.Number, d.PartNumber);
        Assert.Equal(ring.Number, d.RetainerNumber);
        Assert.Equal(settings.DiaphragmThickness, plate.Z1 - plate.Z0, 9);
        Assert.Equal(d.Radius!.Value, plate.MinRadius);
        Assert.Contains((d.Z, d.Radius.Value), plate.Profile);
        double seat = d.InstalledFrom == Loading.Front ? plate.Z1 : plate.Z0;
        double entry = d.InstalledFrom == Loading.Front ? plate.Z0 : plate.Z1;
        Assert.Contains((seat, d.ClampInnerRadius!.Value), carrier.Profile);
        Assert.Contains((seat, plate.MaxRadius + settings.Clearance), carrier.Profile);
        Assert.Contains((entry, d.ClampInnerRadius.Value), ring.Profile);
        Assert.Contains((entry, d.ClampOuterRadius!.Value), ring.Profile);
        Assert.Equal(settings.RingWidth, ring.Z1 - ring.Z0, 9);
        Assert.True(model.BundleComplete);
        Assert.Equal(0, model.BlockedRays);
        SectionCheck.Verify(model.Section, model.Parts);
        var rays = new ImagingBundle(reader.CurrentOptic);
        foreach (var spacer in model.Parts.Where(p => p.Kind == PartKind.Spacer))
            foreach (var corner in spacer.Profile)
                Assert.True(corner.R >= rays.At(corner.Z) + settings.Margin - 1e-8);
        var checks = model.ScanIssue == null ? ExternalScan.CheckClearance(model, 4096) : [];
        if (model.ScanIssue == null)
        {
            Assert.Equal(ring.Profile.Count - 1, model.Surfaces.Values.Count(p => p == ring));
            Assert.Equal(plate.Profile.Count - 1, model.Surfaces.Values.Count(p => p == plate));
            Assert.Equal(3, checks.Length);
            Assert.All(checks, c => Assert.Equal(0, c.Loss!.Value, 10));
        }
        await SaveSection(model, checks, example + "-central");
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(2)]
    public async Task ShouldersUseEachGroundAnnulusAndRejectAnAxialGap(double wall)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        var path = SequentialExampleCatalog.Examples.Single(e => e.RelativePath == "Objectives/Double Gauss 28 degree field.zmx").FilePath;
        await reader.LoadAsync(path);
        var lens = reader.CurrentOptic.Clone();
        lens.Name = "Untitled";
        var model = new Housing(lens, new(Wall: wall, Loading: Loading.Both));
        var rays = new ImagingBundle(lens);
        var barrel = Assert.Single(model.Parts, p => p.Kind == PartKind.Barrel);
        var left = model.Mounts[model.FrontCount - 1].Back;
        var right = model.Mounts[model.FrontCount].Front;
        var stop = Assert.Single(model.Diaphragms);
        Assert.True(left.Surface < stop.Surface && right.Surface > stop.Surface);
        Assert.True(model.BundleComplete);
        Assert.Equal(0, model.BlockedRays);
        foreach (var seat in new[] { left, right })
        {
            var glass = model.Section.Interfaces[seat.Surface - 1].Profile!;
            Assert.Equal(wall, seat.BearingWidth, 9);
            Assert.Equal(wall, seat.Outer - seat.Inner, 9);
            Assert.True(seat.Inner >= Math.Max(glass.CapRadius, rays.At(seat.Z)) + model.Settings.Margin);
            Assert.True(seat.Outer < glass.Radius);
            for (int i = 0; i <= 8; i++)
                Assert.Equal(seat.Z, glass.Z(seat.Inner + seat.BearingWidth * i / 8), 10);
            Assert.Contains(barrel.Profile.Zip(barrel.Profile.Skip(1)), edge =>
                edge.First.Z == seat.Z && edge.Second.Z == seat.Z &&
                Math.Min(edge.First.R, edge.Second.R) == seat.Inner && Math.Max(edge.First.R, edge.Second.R) == seat.Outer);

            // Retract only this shoulder. There is no interference, but
            // the glass is no longer axially located by the barrel.
            var recessed = barrel with
            {
                Profile = barrel.Profile.Select(p => p.Z == seat.Z
                ? (p.Z + Math.CopySign(.03, seat.Relief - seat.Z), p.R) : p).ToArray()
            };
            var parts = model.Parts.Select(p => p == barrel ? recessed : p).ToArray();
            SectionCheck.Verify(model.Section, parts);
            var error = Assert.Throws<NotSupportedException>(() => SectionCheck.VerifySeats(model.Section, parts, model.Mounts));
            Assert.Contains($"S{seat.Surface} ", error.Message);
        }
    }

    private static async Task SaveSection(Housing model, ClearanceCheck[] checks, string name)
    {
        var folder = Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, name + ".json"), LabOutput.Calculations(model, checks));
        await File.WriteAllBytesAsync(Path.Combine(folder, name + ".stl"), LabOutput.Stl(model.Parts));
    }

    [Fact]
    public void RearSeatStopsAtGlassAndEveryBlankHasTwoContactCirclesAndARadialDatum()
    {
        var optic = Optic.CreateCookeTriplet();
        var original = optic.SurfaceGroup.Items.Select(s => (s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray();
        var model = new Housing(optic, new());
        Assert.Equal(original, optic.SurfaceGroup.Items.Select(s => (s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray());
        var barrel = Assert.Single(model.Parts, p => p.Kind == PartKind.Barrel);
        Assert.InRange(barrel.Z1 - model.Assembly.MaximumZ, 0, 2);
        Assert.DoesNotContain(model.Parts, p => p.Kind is PartKind.Baffle or PartKind.Hood);
        Assert.Equal(2, model.Parts.Count(p => p.Kind == PartKind.Spacer));
        Assert.Equal("S3–S4", Assert.Single(model.Parts, p => p.Kind == PartKind.Sleeve).Support);
        Assert.Equal(3, model.Mounts.Count);
        double upstream = double.PositiveInfinity;
        foreach (var m in model.Mounts)
        {
            Assert.True(m.Bore <= upstream && m.Bore >= m.Radius + model.Settings.Clearance);
            upstream = m.Bore;
            Assert.True(m.EdgeThickness >= .2);
            foreach (var seat in new[] { m.Front, m.Back })
            {
                var f = model.Assembly.Interfaces[seat.Surface - 1];
                Assert.Equal(m.Radius, f.MechanicalSemiDiameterMillimeters, 10);
                Assert.NotNull(f.Aperture);
                Assert.True(seat.Radius > f.SemiDiameterMillimeters && seat.Radius < m.Radius);
                var p = model.Assembly.EvaluateSurfacePoint(seat.Surface - 1, seat.Radius / m.Radius, 0);
                Assert.Equal(p.Z, seat.Z, 9);
                Assert.Single(model.Parts, p => p.Profile.Contains((seat.Z, seat.Radius)));
            }
        }
        // Changing either the detector diagonal or the last air gap cannot change a mount.
        optic.SurfaceGroup.Items[^1].SemiDiameter = 42;
        optic.SurfaceGroup.Items[^2].Thickness += 70;
        optic.SurfaceGroup.Renumber();
        var other = new Housing(optic, new());
        Assert.NotEqual(model.SensorWidth, other.SensorWidth);
        Assert.NotEqual(model.SensorZ, other.SensorZ);
        Assert.Equal(model.Parts.SelectMany(p => p.Profile).ToArray(), other.Parts.SelectMany(p => p.Profile).ToArray());
    }

    [Theory]
    [InlineData(0, Loading.Auto)]
    [InlineData(20, Loading.Front)]
    [InlineData(0, Loading.Rear)]
    [InlineData(20, Loading.Both)]
    public void MeridiansDoNotOverlapEachOtherOrGlass(double hood, Loading loading)
    {
        var model = new Housing(Optic.CreateCookeTriplet(), new(Hood: hood, Loading: loading));
        if (loading == Loading.Front) Assert.Equal(3, model.FrontCount);
        if (loading == Loading.Rear) Assert.Equal(0, model.FrontCount);
        if (loading == Loading.Both) Assert.InRange(model.FrontCount, 1, 2);
        Assert.Equal(model.FrontCount > 0, model.Parts.Any(p => p.Kind == PartKind.Retainer));
        Assert.Equal(model.FrontCount < 3, model.Parts.Any(p => p.Kind == PartKind.RearRetainer));
        Assert.Equal(loading == Loading.Both, model.Gaps.Any(g => g.Integral));
        Assert.Equal(3, model.InsertionOrder.Distinct().Count());
        foreach (int k in model.InsertionOrder)
        {
            var path = k < model.FrontCount ? model.Mounts.Take(k + 1) : model.Mounts.Skip(k);
            Assert.All(path, p => Assert.True(p.Bore >= model.Mounts[k].Radius + model.Settings.Clearance - 1e-9));
        }
        foreach (var gap in model.Gaps)
        {
            Assert.Equal(gap.ContactDistance, gap.FrontRelief + gap.Web + gap.RearRelief, 9);
            Assert.True(gap.Web >= gap.MinimumWeb - 1e-9);
        }
        foreach (var p in model.Parts)
        {
            Assert.Equal(p.Profile[0], p.Profile[^1]);
            Assert.True(p.Profile.Zip(p.Profile.Skip(1)).Sum(t => t.First.Z * t.Second.R - t.First.R * t.Second.Z) > 0);
        }
        // Slice every part radially, including the narrow lands and the change of bore.
        for (double r = .003; r < model.Parts.Max(p => p.MaxRadius); r += .007)
        {
            var spans = new List<(double A, double B, string Id)>();
            foreach (var p in model.Parts)
            {
                var hits = p.Profile.Zip(p.Profile.Skip(1)).Where(t => (t.First.R > r) != (t.Second.R > r))
                    .Select(t => t.First.Z + (t.Second.Z - t.First.Z) * (r - t.First.R) / (t.Second.R - t.First.R)).Order().ToArray();
                Assert.Equal(0, hits.Length % 2);
                for (int i = 0; i < hits.Length; i += 2) spans.Add((hits[i], hits[i + 1], p.Id));
            }
            foreach (var m in model.Mounts.Where(m => m.Radius > r))
            {
                double At(Seat seat) => model.Section.EvaluateSurfacePoint(seat.Surface - 1, r / m.Radius, 0).Z;
                spans.Add((At(m.Front), At(m.Back), m.Span));
            }
            var ordered = spans.OrderBy(t => t.A).ToArray();
            foreach (var (a, b) in ordered.Zip(ordered.Skip(1)))
                Assert.True(a.B <= b.A + 1e-9, $"r={r}: {a} overlaps {b}");
        }
    }

    [Fact]
    public void RefitIsOptInAndCannotOverrideAStopOrAnExplicitMask()
    {
        var lens = Optic.CreateCookeTriplet();
        var first = lens.SurfaceGroup.Items[1];
        first.SemiDiameter = 30;
        Assert.Throws<InvalidDataException>(() => new Housing(lens, new()));
        var m = new Housing(lens, new(FitUnmasked: true));
        Assert.True(m.Refit && m.BundleComplete);
        Assert.Equal(30, first.SemiDiameter);
        Assert.Equal(m.RayRadii[1] + m.Settings.Margin, m.Section.Interfaces[0].SemiDiameterMillimeters, 9);
        Assert.Equal(4.6, m.Section.Interfaces[3].SemiDiameterMillimeters, 9);
        first.PhysicalAperture = new Core.Apertures.CircularAperture(30);
        Assert.Throws<InvalidDataException>(() => new Housing(lens, new(FitUnmasked: true)));
    }

    [Fact]
    public void FlatLandsPreserveTheSpecifiedCurvedChipZone()
    {
        var lens = Optic.CreateCookeTriplet();
        lens.SurfaceGroup.Items[1].ChipZone = .03;
        var m = new Housing(lens, new(MinimumEdge: .34));
        Assert.True(m.Section.HasLands);
        Assert.True(m.Section.Interfaces[0].Profile!.CapRadius >= 9.88 - 1e-9);
        Assert.True(m.Section.EdgeAfter(4) >= .34);
        lens.SurfaceGroup.Items[1].IsReflective = true;
        Assert.Throws<NotSupportedException>(() => new Housing(lens, new()));
    }

    [Fact]
    public void AThinCementedElementCannotHideBehindTotalGroupThickness()
    {
        var lens = OpticalAssemblyTests.Prescription();
        lens.SurfaceGroup.Items[1].Thickness = .12;
        lens.SurfaceGroup.Renumber();
        Assert.Contains("边厚", Assert.Throws<NotSupportedException>(() => new Housing(lens, new())).Message);
        var m = new Housing(lens, new(MinimumEdge: .1));
        Assert.Equal(.12, m.Section.EdgeAfter(0)!.Value, 9);
        Assert.Equal(4, m.Section.EdgeAfter(1)!.Value, 9);
        Assert.Equal(4.12, Assert.Single(m.Mounts).EdgeThickness, 9);
        Assert.Throws<NotSupportedException>(() => new Housing(lens, new(MinimumEdge: .1, Loading: Loading.Both)));
    }

    [Fact]
    public void InteriorAsphericOverlapIsDetectedEvenWhenCenterAndRimClear()
    {
        var a = new RadialProfile(new EvenAsphereGeometry(0, 0, [4, -4]), 0, 1, 1.2);
        var b = new RadialProfile(new PlaneGeometry(), .9, 1.2, 1.2);
        Assert.True(a.Z(0) < b.Z(0) && a.Z(1.2) < b.Z(1.2));
        Assert.True(a.Z(Math.Sqrt(.5)) > b.Z(Math.Sqrt(.5)));
        Assert.False(a.Clears(b));
        Assert.True(a.Clears(new(new PlaneGeometry(), 1.01, 1.2, 1.2)));
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field", true)]
    [InlineData("Even Asphere", true)]
    [InlineData("Cooke 40 degree field", false)]
    [InlineData("Tessar lens using vignetting factors", true)]
    public async Task PrescriptionDeterminesTheSectionAndCalculationsIndependentOfTitle(string example, bool flat)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.Category == "Objectives" && e.Name == example).FilePath);
        var lens = reader.CurrentOptic;
        var before = lens.SurfaceGroup.Items.Select(s => (s.SemiDiameter, s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray();
        var model = new Housing(lens, new());
        lens.Name = "Unlabelled";
        var other = new Housing(lens, new());
        Assert.Equal(model.Parts.SelectMany(p => p.Profile), other.Parts.SelectMany(p => p.Profile));
        Assert.Equal(before, lens.SurfaceGroup.Items.Select(s => (s.SemiDiameter, s.MechanicalSemiDiameter, s.PhysicalAperture)).ToArray());
        Assert.Equal(flat, model.Section.HasLands);
        Assert.True(model.BundleComplete);
        Assert.Equal(0, model.BlockedRays);
        Assert.False(model.Refit);
        Assert.True(LabOutput.Stl(model.Parts).Length > 84);
        using var report = JsonDocument.Parse(LabOutput.Calculations(model, []));
        Assert.Equal(model.Mounts.Count, report.RootElement.GetProperty("InsertionOrder").GetArrayLength());
        Assert.Equal(model.Section.Interfaces.Count, report.RootElement.GetProperty("Faces").GetArrayLength());
        if (flat)
        {
            Assert.True(model.ScanIssue == null, model.ScanIssue);
            Assert.True(model.Assembly.HasFlatLands);
            foreach (var f in model.Section.Interfaces.Where(f => f.Profile != null))
            {
                int index = f.SourceSurfaceNumber - 1;
                var profile = f.Profile!;
                foreach (double fraction in new[] { 0, .5, profile.CapRadius / profile.Radius, 1 })
                    Assert.Equal(profile.Z(fraction * profile.Radius), model.Assembly.EvaluateSurfacePoint(index, fraction, 0).Z, 9);
            }
            Assert.All(model.Mounts.SelectMany(m => new[] { m.Front, m.Back }), seat =>
            {
                var p = model.Section.Interfaces[seat.Surface - 1].Profile!;
                Assert.Equal(p.Z(seat.Inner), seat.Z, 8);
                Assert.Equal(p.Z(seat.Outer), seat.Z, 8);
            });
        }
        else Assert.Null(model.ScanIssue);
    }

    [Fact]
    public void ACurvedSurfaceStopIsLocatedBySagAndGapBafflesUseRealRays()
    {
        var lens = Optic.CreateCookeTriplet();
        var ordinary = new Housing(lens, new());
        var stop = Assert.Single(ordinary.Diaphragms);
        Assert.Equal(ApertureMount.Surface, stop.Mount);
        Assert.Equal(4, stop.Surface);
        Assert.Null(stop.PartNumber);
        var f = ordinary.Section.Interfaces[3];
        Assert.Equal(f.Profile!.Z(4.6), stop.Z, 10);
        Assert.NotEqual(f.VertexZMillimeters, stop.Z);
        var model = new Housing(lens, new(GapBaffles: true, DiaphragmThickness: .16));
        var rings = model.Diaphragms.Where(d => d.Role == ApertureRole.GapBaffle).ToArray();
        Assert.Equal(2, rings.Length);
        Assert.Equal(0, model.BlockedRays);
        Assert.True(model.BaffleReferenceRays > 0);
        Assert.All(ExternalScan.CheckClearance(model, 4096), c => Assert.Equal(0, c.Loss!.Value, 10));
        foreach (var d in rings)
        {
            Assert.Equal(.16, d.Thickness, 9);
            Assert.Equal(model.Settings.Margin, d.RadialMargin!.Value, 9);
            var p = model.Parts[d.PartNumber!.Value - 1];
            Assert.Contains((d.Z, d.Radius!.Value), p.Profile);
            Assert.Contains(p, model.Surfaces.Values);
        }
        Assert.Contains("光阑空间不足", Assert.Throws<NotSupportedException>(() =>
            new Housing(lens, new(GapBaffles: true, DiaphragmThickness: 10))).Message);
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field")]
    [InlineData("Relay lens")]
    public async Task PlateThroatIsFixedAndBothSidesAreSeated(string name)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.Category == "Objectives" && e.Name == name).FilePath);
        var m = new Housing(reader.CurrentOptic, new(Loading: Loading.Front));
        var d = Assert.Single(m.Diaphragms);
        var face = m.Section.Interfaces[d.Surface!.Value - 1];
        Assert.Equal(ApertureMount.Plate, d.Mount);
        Assert.Equal(face.VertexZMillimeters, d.Z, 10);
        Assert.Equal(face.SemiDiameterMillimeters, d.Radius!.Value, 10);
        var plate = Assert.Single(m.Parts, p => p.Kind == PartKind.Diaphragm);
        Assert.Equal(d.PartNumber, plate.Number);
        Assert.Equal(m.Settings.DiaphragmThickness, plate.Z1 - plate.Z0, 10);
        Assert.Equal(d.Radius.Value, plate.MinRadius, 10);
        Assert.Contains((d.Z, d.Radius.Value), plate.Profile);
        Assert.True(d.FrontWeb >= m.Settings.MinimumWeb && d.RearWeb >= m.Settings.MinimumWeb);
        var seats = m.Parts.Where(p => p.Kind == PartKind.Spacer && p.Support == d.Support).OrderBy(p => p.Z0).ToArray();
        Assert.Equal(2, seats.Length);
        Assert.Equal(seats[0].Z1, plate.Z0, 9);
        Assert.Equal(seats[1].Z0, plate.Z1, 9);
        // Compare the two actual contact faces, not just the outside diameter.
        Assert.True(m.BundleComplete);
        Assert.Equal(0, m.BlockedRays);
        Assert.True(d.ClampWidth > m.Settings.MountLand);
        foreach (var (seat, z) in new[] { (seats[0], plate.Z0), (seats[1], plate.Z1) })
        {
            var faceRadii = seat.Profile.Where(p => p.Z == z).Select(p => p.R).Distinct().Order().ToArray();
            Assert.Equal(2, faceRadii.Length);
            Assert.Equal(d.ClampInnerRadius!.Value, faceRadii[0], 10);
            Assert.Equal(plate.MaxRadius, faceRadii[1], 10);
            Assert.Equal(d.ClampWidth!.Value, faceRadii[1] - faceRadii[0], 10);
            Assert.True(faceRadii[0] > plate.Profile.Where(p => p.Z == z).Min(p => p.R));
            Assert.Contains(seat.Profile, p => p.R == faceRadii[0] && Math.Abs(Math.Abs(p.Z - z) - m.Settings.MinimumWeb) < 1e-8);
        }
        var checks = m.ScanIssue == null ? ExternalScan.CheckClearance(m, 4096) : [];
        await SaveSection(m, checks, name + "-stack");
        Assert.Equal(m.Gaps.Single(g => g.Span == d.Support).Web, d.FrontWeb.Value + d.RearWeb.Value + d.Thickness, 9);
        if (m.ScanIssue == null)
        {
            Assert.Equal(plate.Profile.Count - 1, m.Surfaces.Values.Count(p => p == plate));
            Assert.Contains(m.Scene.Objects, o => o.Name.StartsWith(plate.Id + " /", StringComparison.Ordinal));
            Assert.Equal(3, checks.Length);
            Assert.All(checks, c => Assert.Equal(0, c.Loss!.Value, 10));
        }
    }

    [Fact]
    public async Task ShortSpacerRetainsItsBoreAndReportsOnlyTheActualOverlap()
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.RelativePath == "Objectives/Relay lens.zmx").FilePath);
        var ordinary = Assert.Single(new Housing(reader.CurrentOptic, new()).Diaphragms);
        double web = Math.Min(ordinary.FrontWeb!.Value, ordinary.RearWeb!.Value);
        var limited = new Housing(reader.CurrentOptic, new(MinimumWeb: web));
        var d = Assert.Single(limited.Diaphragms);
        Assert.Equal(ApertureMount.Plate, d.Mount);
        Assert.Equal(ordinary.Z, d.Z);
        Assert.Equal(ordinary.Radius, d.Radius);
        Assert.Equal(0, limited.BlockedRays);
        var seats = limited.Parts.Where(p => p.Kind == PartKind.Spacer && p.Support == d.Support).ToArray();
        Assert.Equal(2, seats.Length);
        double inner = seats.Max(p => p.Profile.Where(v => v.Z == d.FrontZ || v.Z == d.RearZ).Min(v => v.R));
        Assert.Equal(d.OuterRadius!.Value - inner, d.ClampWidth!.Value, 10);
        Assert.True(d.ClampWidth > 0 && d.ClampWidth < ordinary.ClampWidth);
    }

    [Fact]
    public void UnseatableLensAndInsufficientAirGapFailInsteadOfFloatingAPart()
    {
        var lens = Optic.CreateCookeTriplet();
        Assert.Throws<NotSupportedException>(() => new Housing(lens, new(MountLand: 0)));
        Assert.Throws<NotSupportedException>(() => new Housing(lens, new(MountLand: .4, Margin: .35)));
        var model = new Housing(OpticalAssemblyTests.Prescription(), new(MountLand: 0));
        Assert.Single(model.Mounts);
        Assert.Equal(12, model.Mounts[0].Radius);
        Assert.DoesNotContain(model.Parts, p => p.Kind == PartKind.Spacer);
        var demo = Optic.CreateDemo();
        foreach (var s in demo.SurfaceGroup.Items) s.CoatingModel = new Core.Coatings.NoneCoatingModel();
        var stopped = new Housing(demo, new());
        var stop = Assert.Single(stopped.Diaphragms);
        Assert.Equal(ApertureMount.Integral, stop.Mount);
        Assert.Equal(PartKind.Retainer, stopped.Parts[stop.PartNumber!.Value - 1].Kind);
        Assert.Equal(7, Assert.Single(stopped.Parts, p => p.Kind == PartKind.Retainer).MinRadius);
        demo.SurfaceGroup.Items[3].Radius = 0;
        demo.SurfaceGroup.Items[4].Radius = 0;
        demo.SurfaceGroup.Items[3].Thickness = .1;
        demo.SurfaceGroup.Renumber();
        Assert.Contains("隔圈实体厚度", Assert.Throws<NotSupportedException>(() => new Housing(demo, new())).Message);
    }

    [Fact]
    public void DirectPowerIsComparedToTheSameBeamWithTheCellRemoved()
    {
        var housing = new Housing(Optic.CreateCookeTriplet(), new(Finish: Finish.Black));
        var checks = ExternalScan.CheckClearance(housing, 4096);
        Assert.Equal(3, checks.Length);
        foreach (var c in checks)
        {
            Assert.True(c.ReferenceWatts > 0);
            Assert.Equal(0, c.Loss!.Value, 10);
        }
        var plate = OpticalAssemblyTests.Prescription(glasses: 1);
        var longCap = new Housing(plate, new(RingWidth: 8, FieldDegrees: 40, Finish: Finish.Black));
        var control = ExternalScan.CheckClearance(longCap);
        Assert.Equal(0, control[0].Loss!.Value, 9);
        Assert.True(control[^1].Loss > .05);
    }
}
