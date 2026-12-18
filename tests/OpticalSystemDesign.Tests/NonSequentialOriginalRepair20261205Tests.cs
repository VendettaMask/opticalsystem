using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialOriginalRepair20261205Tests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Diffractives/Diffraction grating multiple orders.zmx")]
    [InlineData("Colorimetry/Example 2 Black Body and Grating.ZMX")]
    [InlineData("LightningTrace/Lightning Trace Demonstration 1.ZMX")]
    [InlineData("Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX")]
    [InlineData("Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX")]
    [InlineData("Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX")]
    [InlineData("Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx")]
    public async Task NewlySupportedOriginalsTraceEverySavedRayAndReopenTheEditedGeometry(string relative)
    {
        var path = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "src/OpticalSystemDesign.App/Assets/NonSequentialExamples", relative);
        var imported = ZemaxNonSequentialReader.Read(path);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.Equal(File.ReadAllBytes(path), imported.OriginalBytes());
        var doc = imported.Document!; var count = NonSequentialDocumentTracer.SourceRayCount(doc);
        var progress = new Progress();
        NonSequentialDocumentTraceResult Full(NonSequentialDocument scene) => new NonSequentialDocumentTracer().Trace(scene, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Progress = progress });
        var before = Full(doc);
        Assert.Equal(count, progress.Last!.LaunchedRays);
        Assert.True(before.Detectors.Sum(d => d.TotalPowerWatts) > 0);
        Assert.InRange(Math.Abs(before.EnergyBalance.SourcePowerWatts - before.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        foreach (var item in doc.Objects.Where(o => o.Parameters is not SourceParameters and not DetectorRectangleParameters and not NullObjectParameters))
            Assert.NotEmpty(NonSequentialDisplayGeometry.LocalFaces(doc, item));
        var target = doc.Objects.First(o => o.Parameters is not SourceParameters and not DetectorRectangleParameters);
        var pose = target.LocalCoordinateSystem;
        doc.Replace(target.Id, target with
        {
            LocalCoordinateSystem = pose.MoveWithFrame(Core.Coordinates.CoordinateSystem.Global,
            new Core.Coordinates.CoordinateSystem(new(.01, 0, 0)))
        });
        var edited = Full(doc); Assert.Equal(count, progress.Last!.LaunchedRays);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var saved = files.Path("original.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), saved);
        var reopened = (await StarOptProjectStore.LoadAsync(saved)).NonSequentialDocument!;
        var after = Full(reopened); Assert.Equal(count, progress.Last!.LaunchedRays);
        Assert.Equal(JsonSerializer.Serialize(edited.Detectors), JsonSerializer.Serialize(after.Detectors));
        Assert.Equal(edited.EnergyBalance, after.EnergyBalance);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            File = relative,
            SourceRays = count,
            before.TotalBranchCount,
            before.TotalSegmentCount,
            before.EnergyBalance,
            OriginalDetectors = before.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts }),
            SavedAndReopenedExactly = true
        }));
    }

    private sealed class Progress : IProgress<NonSequentialTraceProgress>
    { public NonSequentialTraceProgress? Last; public void Report(NonSequentialTraceProgress value) => Last = value; }

    [Fact]
    public async Task IncidentPowerOrdersMatchDeterministicNativeControlAndRetainTheirDefinitionOnReopen()
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        const string name = "Diffraction grating multiple orders";
        var doc = ZemaxNonSequentialReader.Read(Path.Combine(root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Diffractives", name + ".zmx")).Document!;
        // Independent propagation control: retain all original optics/settings,
        // replace only the extended stochastic emitter with the captured +Z ray.
        var source = doc.Objects.First();
        doc.Replace(source.Id, source with
        {
            Kind = NonSequentialObjectKind.SourceRay,
            Parameters = new SourceRayParameters(PowerWatts: 1, WavelengthNumber: 1, LayoutRayCount: 1, AnalysisRayCount: 1)
        });
        var lens = doc.Objects.Single(o => o.Parameters.Grating is not null);
        Assert.True(lens.Parameters.Grating!.EfficienciesIncludeInterfaceLoss);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("orders.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        // The original has a face coating that is conditional on polarization.
        Assert.Contains(doc.Objects, o => o.Parameters.IdealCoatings?.RequiresPolarizedTracing == true);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 63);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Contains(reopened.Objects, o => o.Parameters.IdealCoatings?.RequiresPolarizedTracing == true);
        Assert.True(reopened.FindObject(lens.Id).Parameters.Grating!.EfficienciesIncludeInterfaceLoss);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var after = new NonSequentialDocumentTracer().Trace(reopened, Optic.CreateBlank().Materials);
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(after.Detectors));
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "validation/rechecks/2026-12-05/software-repair/native-grating-source-ray-control.json")));
        foreach (var detector in trace.Detectors)
        {
            var number = doc.Objects.ToList().FindIndex(o => o.Id == detector.DetectorId) + 1;
            var target = reference.RootElement.GetProperty("detectors").EnumerateArray().Single(d => d.GetProperty("number").GetInt32() == number);
            Assert.Equal(target.GetProperty("hits").GetInt64(), detector.HitCountByWavelength!.Values.Sum(h => h.Sum()));
            var expected = target.GetProperty("flux").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            var actual = Enumerable.Range(0, expected.Length).Select(i => detector.PowerByWavelength.Values.Sum(p => p[i])).ToArray();
            var maximum = actual.Zip(expected, (a, b) => Math.Abs(a - b)).Max();
            output.WriteLine($"Detector {number}: max pixel error {maximum:R} W");
            // The control checks order transport, independently of the small
            // difference in bulk-transmission implementations. Keep the raw
            // absolute error above; it is not promoted to a total-power pass.
            var actualTotal = actual.Sum(); var expectedTotal = expected.Sum();
            var shapeError = actual.Zip(expected, (a, b) => Math.Abs(a / actualTotal - b / expectedTotal)).Max();
            Assert.InRange(shapeError, 0, 1e-10);
            if (number == 4) Assert.InRange(maximum, 0, 1e-10);
            else Assert.InRange(actualTotal, .94, .95);
        }
        // Keep a separate v59 check for the grating without the later coating
        // and transport flags. This copy is never used in the reference trace.
        foreach (var o in reopened.Objects.Where(o => o.Parameters.IdealCoatings is not null).ToArray())
            reopened.Replace(o.Id, o with { Parameters = o.Parameters with { IdealCoatings = null } });
        reopened.TraceSettings = reopened.TraceSettings with { ApplyBulkAbsorption = true };
        var gratingPath = files.Path("orders-only.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: reopened), gratingPath);
        NonSequentialGaussianScatteringTests.RejectDowngrade(gratingPath, 59);
        var gratingOnly = (await StarOptProjectStore.LoadAsync(gratingPath)).NonSequentialDocument!;
        Assert.True(gratingOnly.FindObject(lens.Id).Parameters.Grating!.EfficienciesIncludeInterfaceLoss);
    }

    [Fact]
    public void IncidentPowerGainIsPreservedExplicitlyAndLegacyChannelTablesKeepTheirMeaning()
    {
        Assert.True(new NonSequentialRuledGrating(.2, 1, true, [new(0, .6, .6)], true).EfficienciesIncludeInterfaceLoss);
        Assert.False(new NonSequentialRuledGrating(.2, 1, true, [new(0, .6, .6)]).EfficienciesIncludeInterfaceLoss);
    }

    [Fact]
    public async Task OverUnityOriginalTableRemainsEditableAndReportsDeclaredGainInsteadOfRenormalizing()
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        var doc = ZemaxNonSequentialReader.Read(Path.Combine(root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Diffractives/Diffraction grating fringes.zmx")).Document!;
        var source = doc.Objects.First();
        doc.Replace(source.Id, source with
        {
            Kind = NonSequentialObjectKind.SourceRay,
            Parameters = new SourceRayParameters(PowerWatts: 1, WavelengthNumber: 1, LayoutRayCount: 1, AnalysisRayCount: 1)
        });
        var reflector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, -30)), Parameters = new DetectorRectangleParameters(100, 100, 25, 25, FrontOnly: false) };
        doc.Insert(doc.Objects.Count, reflector);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        output.WriteLine(JsonSerializer.Serialize(trace.EnergyBalance));
        Assert.Equal(1, trace.EnergyBalance.SourcePowerWatts, 12);
        Assert.True(trace.EnergyBalance.DetectorPowerWatts > 1.99);
        Assert.True(trace.EnergyBalance.DeclaredPowerGainWatts > 1);
        Assert.InRange(Math.Abs(1 + trace.EnergyBalance.DeclaredPowerGainWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var file = files.Path("gain.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), file);
        using var app = OpticalSystemDesign.Application.Services.WorkbenchApplication.Create();
        await app.Documents.OpenAsync(file);
        app.Modes.SwitchTo(OpticalSystemDesign.Application.Contracts.OpticalWorkbenchMode.NonSequential);
        var result = await app.NonSequentialAnalysis.TraceAsync(new(OpticalSystemDesign.Application.Contracts.NonSequentialTraceOutputMode.RayDatabase,
            RayDatabasePath: files.Path("gain.starrdb")));
        Assert.True(result.DeclaredPowerGainWatts > 1);
        Assert.Equal(OpticalSystemDesign.Application.Contracts.NonSequentialTraceSessionState.Warning, result.SessionState);
        Assert.Contains(result.Warnings!, w => w.Contains("衍射效率表"));
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(0, 2, 2)]
    [InlineData(-2, 1, 2)]
    [InlineData(2, 1, 1)]
    public void MechanicalApertureConstraintIsAppliedAfterTheActualPickup(double conic, double clear, double expected)
    {
        var text = FormattableString.Invariant($"MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\nNSOH NSC_SLEN 0 0 lens\nNSOP 0 0 0 0 0 0 N-BK7\nNSOD 1 0\nNSOD 2 0\nNSOD 3 1\nNSOD 4 3\nNSOD 5 2\nNSOD 6 0\nNSOD 7 {conic}\nNSOD 8 {clear}\nNSOD 9 999 2 1 -1 0 13\n");
        var imported = ZemaxNonSequentialReader.Parse(text);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var lens = Assert.IsType<StandardLensParameters>(Assert.Single(imported.Document!.Objects).Parameters);
        Assert.Equal(expected, lens.BackMechanicalRadius);
        Assert.Equal(clear, lens.BackClearRadius ?? lens.BackMechanicalRadius);
    }
}
