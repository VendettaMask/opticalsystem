using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

public sealed class StrayLightLabCatalogTests
{
    [Fact]
    public async Task MountingAndClearanceDependOnGeometryAcrossTheCatalog()
    {
        var output = Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
        var paths = SequentialExampleCatalog.Examples.Where(e => e.Category == "Objectives").Select(e => e.FilePath);
        if (Environment.GetEnvironmentVariable("STRAY_LIGHT_PHOTOGRAPHIC") == "1")
            paths = paths.Concat(Directory.EnumerateFiles(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "samples", "lenses"),
                "*-Exchange-photographic-*.staropt").Order(StringComparer.Ordinal));
        if (!string.IsNullOrWhiteSpace(output)) Directory.CreateDirectory(output);
        using var log = string.IsNullOrWhiteSpace(output) ? null : new StreamWriter(Path.Combine(output, "assemblies.jsonl")) { AutoFlush = true };
        var types = new HashSet<ApertureMount>();
        foreach (string path in paths)
        {
            var reader = new WorkbenchRuntime(Optic.CreateBlank());
            await reader.LoadAsync(path);
            var optic = reader.CurrentOptic;
            var copy = optic.Clone();
            copy.Name = "Untitled";
            var settings = new HousingSettings();
            var a = TryBuild(optic);
            var b = TryBuild(copy);
            Assert.Equal(a.Issue, b.Issue);
            string name = Path.GetFileNameWithoutExtension(path);
            if (a.Model == null)
            {
                Assert.Null(b.Model);
                log?.WriteLine(JsonSerializer.Serialize(new { name, ok = false, a.Issue }));
                continue;
            }
            var original = a.Model;
            var renamed = Assert.IsType<Housing>(b.Model);
            Assert.Equal(original.FrontCount, renamed.FrontCount);
            Assert.Equal(original.Mounts.ToArray(), renamed.Mounts.ToArray());
            Assert.Equal(original.Diaphragms.ToArray(), renamed.Diaphragms.ToArray());
            Assert.Equal(original.Parts.Select(p => (p.Kind, p.Rank, p.Support, p.Profile.Count)),
                renamed.Parts.Select(p => (p.Kind, p.Rank, p.Support, p.Profile.Count)));
            Assert.Equal(original.Parts.SelectMany(p => p.Profile), renamed.Parts.SelectMany(p => p.Profile));
            Assert.Equal((original.BundleRays, original.OutsideStop, original.MissingBundles, original.BlockedRays),
                (renamed.BundleRays, renamed.OutsideStop, renamed.MissingBundles, renamed.BlockedRays));
            Assert.Equal(original.BundleIssue, renamed.BundleIssue);
            Assert.Equal(original.Obstructions, renamed.Obstructions);
            Assert.Equal(original.BlockedRays, original.Obstructions.Values.Sum());
            foreach (var d in original.Diaphragms)
            {
                types.Add(d.Mount);
                if (d.PartNumber is not int number || d.Surface is not int surface) continue;
                var f = original.Section.Interfaces[surface - 1];
                Assert.Equal(f.ApertureRadius, d.Radius);
                Assert.Equal(f.VertexZMillimeters, d.Z);
                var part = original.Parts[number - 1];
                Assert.Contains((d.Z, d.Radius!.Value), part.Profile);
                if (d.RetainerNumber is not int retainer) continue;
                Assert.Equal(PartKind.Diaphragm, part.Kind);
                Assert.True(d.InstalledFrom is Loading.Front or Loading.Rear);
                Assert.True(d.ClampWidth > 0 && d.ClampInnerRadius > d.Radius && d.ClampOuterRadius < part.MaxRadius);
                var ring = original.Parts[retainer - 1];
                Assert.Equal(PartKind.StopRetainer, ring.Kind);
                var barrel = Assert.Single(original.Parts, p => p.Kind == PartKind.Barrel);
                bool front = d.InstalledFrom == Loading.Front;
                var entrance = front ? original.Mounts[original.FrontCount - 1].Back : original.Mounts[original.FrontCount].Front;
                Assert.True(entrance.Inner >= ring.MaxRadius + settings.Clearance - 1e-9);
                Assert.Contains((front ? part.Z1 : part.Z0, d.ClampInnerRadius!.Value), barrel.Profile);
                Assert.Contains((front ? part.Z0 : part.Z1, d.ClampInnerRadius.Value), ring.Profile);
                Assert.Equal(front ? part.Z0 : part.Z1, front ? ring.Z1 : ring.Z0, 9);
            }
            log?.WriteLine(JsonSerializer.Serialize(new
            {
                name,
                ok = true,
                original.FrontCount,
                groups = original.Mounts.Count,
                original.BundleRays,
                original.MissingBundles,
                original.OutsideStop,
                original.BlockedRays,
                original.BundleComplete,
                original.BundleIssue,
                original.Obstructions,
                seats = original.Mounts.SelectMany(m => new[] { m.Front, m.Back }).Select(s => new { s.Surface, s.Inner, s.Outer, s.BearingWidth }),
                mounts = original.Diaphragms.Select(d => d.RetainerNumber == null ? d.Mount.ToString() : "Recess" + d.InstalledFrom)
            }));

            (Housing? Model, string? Issue) TryBuild(Optic lens)
            {
                try { return (new Housing(lens, settings), null); }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
                { return (null, ex.Message); }
            }
        }
        Assert.Contains(ApertureMount.Plate, types);
        Assert.Contains(ApertureMount.Integral, types);
        Assert.Contains(ApertureMount.Surface, types);
    }
}
