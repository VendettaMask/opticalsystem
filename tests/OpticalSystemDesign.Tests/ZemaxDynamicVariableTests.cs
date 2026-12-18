using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ZemaxDynamicVariableTests
{
    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "OpticalSystemDesign.App", "Assets", "SequentialExamples"))) root = root.Parent;
        return root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
    private static string Evidence(string name) => Path.Combine(Root(), "validation", "rechecks", "2026-11-21", "zemax-variable-import", "last-six", name);
    private static string Corpus(string name) => Directory.GetFiles(Path.Combine(Root(), "src", "OpticalSystemDesign.App", "Assets", "SequentialExamples"), name, SearchOption.AllDirectories).Single();
    public static IEnumerable<object[]> ModelReferenceCases()
    {
        using var data = JsonDocument.Parse(File.ReadAllText(Evidence("model-glass-native-holdout.json")));
        return data.RootElement.GetProperty("Cases").EnumerateArray().Select(value => new object[] { value.GetRawText() }).ToArray();
    }
    [Theory]
    [MemberData(nameof(ModelReferenceCases))]
    public void ModelGlassMatchesIndependentNativeReferenceAcrossDescriptorsAndWavelengths(string json)
    {
        using var document = JsonDocument.Parse(json); var value = document.RootElement;
        var material = new ModelGlassMaterial("Native model reference", value.GetProperty("Nd").GetDouble(), value.GetProperty("Vd").GetDouble(), value.GetProperty("DPgF").GetDouble());
        var maximum = 0d;
        foreach (var sample in value.GetProperty("Values").EnumerateArray())
        {
            Assert.Equal(1, sample.GetProperty("Count").GetInt32());
            var expected = sample.GetProperty("Index").GetDouble();
            var actual = material.RefractiveIndex(sample.GetProperty("WavelengthNanometers").GetDouble());
            maximum = Math.Max(maximum, Math.Abs(expected - actual)); Near(expected, actual, 2e-13);
        }
        var again = ComponentSnapshotFactory.ToMaterial(ComponentSnapshotFactory.FromMaterial(material), "", new MaterialRegistry());
        Near(material.RefractiveIndex(550), again.RefractiveIndex(550), 0);
        File.WriteAllText(Evidence($"index-metric-{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)))[..12]}.json"),
            JsonSerializer.Serialize(new { material.Nd, material.Vd, material.DPgF, Samples = value.GetProperty("Values").GetArrayLength(), MaximumAbsoluteIndexDifference = maximum, Limit = 2e-13 }));
    }

    [Fact]
    public async Task SampleGlassSelectionStaysExplicitAndDynamicCoordinatesReopenWithTheirDependencies()
    {
        foreach (var name in new[] { "Apochromat_prism.zmx", "Apochromat.zmx" })
        {
            var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(Corpus(name));
            if (name.Contains("prism", StringComparison.Ordinal)) Assert.Empty(imported.ActiveOptic.ImportVariableWarnings);
            else
            {
                Assert.NotEmpty(imported.ActiveOptic.ImportVariableWarnings);
                Assert.All(imported.ActiveOptic.ImportVariableWarnings, warning => Assert.Contains("GLAS 0:", warning));
            }
            var runtime = Runtime(Document(imported));
            Assert.Equal(name.Contains("prism", StringComparison.Ordinal) ? 3 : 0, runtime.GetMarkedOptimizationVariables().Count(variable => name.Contains("prism", StringComparison.Ordinal)
                ? variable.Parameter == "f2" : variable.Kind == OptimizationVariableKind.ModelGlassCoefficient));
            var restored = await Reopen(runtime.CaptureDocument());
            Assert.Equal(Variables(runtime), Variables(Runtime(restored)));
            if (name.Contains("prism", StringComparison.Ordinal)) Assert.Equal(2, restored.ActiveOptic.SurfaceGroup.Items[14].Placement!.Break!.ChiefRaySolves.Count);
            else Assert.IsNotType<ModelGlassMaterial>(restored.ActiveOptic.SurfaceGroup.Items[3].MaterialAfter);
        }
    }

    [Fact]
    public async Task ModelGlassThreeDescriptorsOptimizeUsingActualSpectralIndexOperandsAndReopen()
    {
        const string source = "MODE SEQ\nUNIT MM\nENPD 1\nWAVM 1 .4358343 1\nWAVM 2 .5875618 1\nWAVM 3 .7065188 1\n"
            + "SURF 0\nDISZ INFINITY\nSURF 1\nSTOP\nCURV .02 0\nGLAS NativeModel 1 0 1.61340067698 44.2947763681 -.0086 1 1 1 0 0\nDISZ 5\nDIAM 2 1\n"
            + "SURF 2\nCURV -.02 0\nGLAS AIR\nDISZ 10\nDIAM 2 1\nSURF 3\nDISZ 0\nDIAM 2 1";
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(source);
        var runtime = Runtime(Document(imported));
        var target = new ModelGlassMaterial("Target", 1.63, 47, -.006);
        runtime.ReplaceMeritFunction(new[] { 435.8343, 587.5618, 706.5188 }.Select((wavelength, index) => new MeritOperandDefinition
        { Type = "INDX", Surface = 1, Wavelength = index + 1, Target = target.RefractiveIndex(wavelength), Weight = 1e8 }).ToArray());
        var initialBlue = runtime.Surfaces[1].MaterialAfter.RefractiveIndex(435.8343);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 120);
        Assert.True(result.FinalMerit < 1e-8, result.FinalMerit.ToString("R", CultureInfo.InvariantCulture));
        Assert.NotEqual(initialBlue, runtime.Surfaces[1].MaterialAfter.RefractiveIndex(435.8343));
        var model = Assert.IsType<ModelGlassMaterial>(runtime.Surfaces[1].MaterialAfter);
        Near(target.Nd, model.Nd, 1e-6); Near(target.Vd, model.Vd, 1e-4); Near(target.DPgF, model.DPgF, 1e-6);
        Near(model.RefractiveIndex(486.1327), runtime.Surfaces[2].MaterialBefore.RefractiveIndex(486.1327), 0);
        var restored = await Reopen(runtime.CaptureDocument());
        Assert.Equal(Variables(runtime), Variables(Runtime(restored)));
        var exported = OpticalFormatCatalog.Export(restored.ActiveOptic, ".zmx");
        var again = new ZemaxZmxImporter().Import(exported);
        Assert.Equal(new[] { "nd", "vd", "dpgf" }, Assert.IsType<ModelGlassMaterial>(again.SurfaceGroup.Items[1].MaterialAfter).Variables);
        Near(model.RefractiveIndex(435.8343), again.SurfaceGroup.Items[1].MaterialAfter.RefractiveIndex(435.8343), 1e-14);
    }

    [Fact]
    public async Task PrismTiltChangesRecomputeBothChiefDecenterAndChiefTiltAfterReopening()
    {
        var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(Corpus("Apochromat_prism.zmx"));
        var optic = (await Reopen(Document(imported))).ActiveOptic;
        var previous = optic.SurfaceGroup.Items[14].Placement!.Break!;
        SurfaceShapeParameters.Write(optic.SurfaceGroup.Items[2], "f2", SurfaceShapeParameters.Read(optic.SurfaceGroup.Items[2], "f2") + .025);
        optic.SurfaceGroup.Renumber();
        var updated = optic.SurfaceGroup.Items[14].Placement!.Break!;
        Assert.NotEqual(previous.Y, updated.Y); Assert.NotEqual(previous.TiltX, updated.TiltX);
        Near(-SurfaceShapeParameters.Read(optic.SurfaceGroup.Items[2], "f2"), SurfaceShapeParameters.Read(optic.SurfaceGroup.Items[4], "f2"), 1e-12);
        AssertChiefCentered(optic);
        var restored = await Reopen(new LoadedOpticalDocument(optic, [optic], 0));
        AssertChiefCentered(restored.ActiveOptic);
        Near(updated.Y, restored.ActiveOptic.SurfaceGroup.Items[14].Placement!.Break!.Y, 1e-10);
    }

    public static IEnumerable<object[]> PrismReferenceCases()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Evidence("prism-chief-native.json")));
        return document.RootElement.GetProperty("Cases").EnumerateArray().Select(value => new object[] { value.GetRawText() }).ToArray();
    }
    [Theory]
    [MemberData(nameof(PrismReferenceCases))]
    public async Task DynamicPrismCoordinatesAndSolvedValuesMatchNativePerturbations(string json)
    {
        using var document = JsonDocument.Parse(json); var reference = document.RootElement;
        var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(Corpus("Apochromat_prism.zmx"));
        var optic = imported.ActiveOptic; var variables = new[] { 2, 5, 11 };
        var delta = reference.GetProperty("Delta").EnumerateArray().Select(value => value.GetDouble()).ToArray();
        for (var index = 0; index < variables.Length; index++)
            SurfaceShapeParameters.Write(optic.SurfaceGroup.Items[variables[index]], "f2", SurfaceShapeParameters.Read(optic.SurfaceGroup.Items[variables[index]], "f2") + delta[index]);
        optic.SurfaceGroup.Renumber();
        CompareNative(reference, optic);
        CompareNative(reference, (await Reopen(Document(imported))).ActiveOptic);
        var originError = 0d; var rotationError = 0d;
        foreach (var row in reference.GetProperty("Surfaces").EnumerateArray())
        {
            var pose = optic.SurfaceGroup.Items[row.GetProperty("Surface").GetInt32()].CoordinateSystem;
            var point = row.GetProperty("Origin").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            originError = Math.Max(originError, (pose.Origin - new Vector3D(point[0], point[1], point[2])).Length);
            var matrix = row.GetProperty("Rotation").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            foreach (var (axis, column) in new[] { (new Vector3D(1, 0, 0), 0), (new Vector3D(0, 1, 0), 1), (new Vector3D(0, 0, 1), 2) })
                rotationError = Math.Max(rotationError, (pose.ToGlobalDirection(axis) - new Vector3D(matrix[column], matrix[column + 3], matrix[column + 6])).Length);
        }
        File.WriteAllText(Evidence($"prism-metric-{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)))[..12]}.json"),
            JsonSerializer.Serialize(new { Cases = 1, Surfaces = reference.GetProperty("Surfaces").GetArrayLength(), MaximumOriginDifferenceMm = originError, MaximumDirectionCosineDifference = rotationError }));
    }

    [Fact]
    public async Task AllThreePrismTiltsJointlyOptimizeWithDynamicChiefSolvesInSnapshotEvaluation()
    {
        var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(Corpus("Apochromat_prism.zmx"));
        imported.ActiveOptic.SurfaceGroup.Items[14].ThicknessVariable = false;
        var variables = new[] { 2, 5, 11 }; var delta = new[] { .02, -.015, .01 };
        var targets = variables.Select((surface, index) => SurfaceShapeParameters.Read(imported.ActiveOptic.SurfaceGroup.Items[surface], "f2") + delta[index]).ToArray();
        var targetOptic = imported.ActiveOptic.Clone();
        for (var index = 0; index < variables.Length; index++) SurfaceShapeParameters.Write(targetOptic.SurfaceGroup.Items[variables[index]], "f2", targets[index]);
        targetOptic.SurfaceGroup.Renumber();
        var definitions = new List<MeritOperandDefinition>();
        for (var index = 0; index < variables.Length; index++)
        {
            var definition = new MeritOperandDefinition { Type = "RAID", Surface = variables[index] + 1, Field = 1, Wavelength = 1, Weight = 1 };
            var angle = MeritFunctionCatalog.Evaluate(targetOptic, definition);
            Assert.True(string.IsNullOrEmpty(angle.Error), angle.Error);
            definition.Target = angle.Value;
            definitions.Add(definition);
        }
        var runtime = Runtime(await Reopen(Document(imported)));
        runtime.ReplaceMeritFunction(definitions);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 80);
        Assert.True(result.FinalMerit < 1e-10, result.FinalMerit.ToString("R", CultureInfo.InvariantCulture));
        for (var index = 0; index < variables.Length; index++) Near(targets[index], SurfaceShapeParameters.Read(runtime.Surfaces[variables[index]], "f2"), 1e-7);
        AssertChiefCentered(runtime.CurrentOptic);
        var restored = await Reopen(runtime.CaptureDocument());
        AssertChiefCentered(restored.ActiveOptic);
        Assert.Equal(Variables(runtime), Variables(Runtime(restored)));
    }

    [Theory]
    [InlineData("Apochromat_prism.zmx")]
    [InlineData("Apochromat.zmx")]
    public async Task ClearUndoAndSavingThroughTheDocumentServicePreserveAllSixVariableFamilies(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dynamic-service-{Guid.NewGuid():N}.staropt");
        try
        {
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(Corpus(name));
            var before = app.Optimization.GetMarkedVariables().Select(variable => (variable.Kind, variable.Parameter, variable.FinalValue)).ToArray();
            app.Optimization.UpdateAllSurfaceVariables(OptimizationVariableUpdateMode.ClearAll);
            Assert.Empty(app.Optimization.GetMarkedVariables());
            Assert.True(app.Documents.Undo());
            await app.Documents.SaveAsync(path); await app.Documents.OpenAsync(path);
            Assert.Equal(before, app.Optimization.GetMarkedVariables().Select(variable => (variable.Kind, variable.Parameter, variable.FinalValue)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task InactiveConfigurationModelGlassVariablesKeepTheirOwnMaterialAndBindingIdentity()
    {
        // This fixture deliberately selects Model rather than the sample's Substitute solve.
        var source = await File.ReadAllTextAsync(Corpus("Apochromat.zmx"));
        var modelSource = source.Replace("GLAS N-SF66 3 0", "GLAS N-SF66 1 0", StringComparison.Ordinal);
        Assert.NotEqual(source, modelSource);
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(modelSource);
        var basis = imported.ActiveOptic;
        foreach (var surface in basis.SurfaceGroup.Items) { surface.RadiusVariable = false; surface.ThicknessVariable = false; }
        foreach (var key in ModelGlassMaterial.ParameterNames) ModelGlassParameters.SetVariable(basis.SurfaceGroup.Items[3], key, false);
        var variant = basis.Clone(); var original = Assert.IsType<ModelGlassMaterial>(basis.SurfaceGroup.Items[3].MaterialAfter);
        variant.SurfaceGroup.Items[3].MaterialAfter = new ModelGlassMaterial(original.Name, original.Nd + .01, original.Vd + 1, original.DPgF + .001, true, true, true);
        ModelGlassParameters.SynchronizeFollowingMedia(variant, 3);
        var rows = ModelGlassMaterial.ParameterNames.Select(key => new MultiConfigurationOperand(MultiConfigurationOperandKind.ModelGlassCoefficient, 3, key)).ToArray();
        var document = new LoadedOpticalDocument(basis, [basis, variant], 0, OperandRows: rows, OperandVariables: rows.Select(row => new MultiConfigurationVariable(1, row)).ToArray());
        var runtime = Runtime(await Reopen(document));
        Assert.All(runtime.GetMarkedOptimizationVariables(), variable => Assert.Equal(1, variable.ConfigurationIndex));
        var targets = new[] { original.Nd + .02, original.Vd + 2, original.DPgF + .002 };
        runtime.ReplaceMeritFunction(targets.Select((target, index) => new MeritOperandDefinition
        { Type = "MCOV", ZemaxIntegerParameters = [index + 1, 2], Target = target, Weight = 1 }).ToArray());
        Assert.True(runtime.OptimizeMarkedVariables("Damped Least Squares", 80).FinalMerit < 1e-10);
        var saved = await Reopen(runtime.CaptureDocument());
        Near(original.Nd, ModelGlassParameters.Read(saved.Configurations[0].SurfaceGroup.Items[3], "nd"), 0);
        for (var index = 0; index < rows.Length; index++) Near(targets[index], rows[index].Read(saved.Configurations[1]), 1e-6);
        Assert.Equal(Variables(runtime), Variables(Runtime(saved)));
    }

    [Fact]
    public async Task NewProtocolsAndInvalidSolveReferencesCannotPassLegacySnapshotValidation()
    {
        var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(Corpus("Apochromat_prism.zmx"));
        var snapshot = imported.ActiveOptic.ToSnapshot();
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 10 }));
        var surfaces = snapshot.Surfaces.ToList(); var placement = surfaces[14].Placement!;
        surfaces[14] = surfaces[14] with
        {
            Placement = placement with
            {
                Break = placement.Break! with
                { ChiefRaySolves = [new(1, snapshot.Fields.Count + 1, 0)] }
            }
        };
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { Surfaces = surfaces }));
        var model = ComponentSnapshotFactory.FromMaterial(new ModelGlassMaterial("Test", 1.6, 50, .01, true, true, true));
        model.Text["protocol"] = "unknown/999";
        Assert.Throws<InvalidDataException>(() => ComponentSnapshotFactory.ToMaterial(model, "", new MaterialRegistry()));
    }

    private static void CompareNative(JsonElement reference, Optic optic)
    {
        foreach (var row in reference.GetProperty("Surfaces").EnumerateArray())
        {
            var surface = optic.SurfaceGroup.Items[row.GetProperty("Surface").GetInt32()];
            var origin = row.GetProperty("Origin").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            Assert.True((surface.CoordinateSystem.Origin - new Vector3D(origin[0], origin[1], origin[2])).Length < 1e-8, $"Surface {surface.Number} native origin differs.");
            var rotation = row.GetProperty("Rotation").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            foreach (var (axis, column) in new[] { (new Vector3D(1, 0, 0), 0), (new Vector3D(0, 1, 0), 1), (new Vector3D(0, 0, 1), 2) })
                Assert.True((surface.CoordinateSystem.ToGlobalDirection(axis) - new Vector3D(rotation[column], rotation[column + 3], rotation[column + 6])).Length < 1e-10, $"Surface {surface.Number} native rotation differs.");
            if (surface.Placement?.Break is { } operation)
            {
                var parameters = row.GetProperty("Parameters").EnumerateArray().Select(value => value.GetDouble()).ToArray();
                for (var index = 0; index < parameters.Length; index++) Near(parameters[index], operation.Value(index), index < 2 ? 1e-8 : 1e-8);
            }
        }
    }

    private static void AssertChiefCentered(Optic optic)
    {
        var wave = optic.Wavelengths.First(wavelength => wavelength.IsPrimary);
        var field = optic.Fields[0];
        var ray = optic.SequentialRayTracer.RayGenerator.GenerateAtPhysicalField(field.X, field.Y, 0, 0, wave.Micrometers, optic.RayAimingEnabled).Rays.Single();
        var hit = optic.SequentialRayTracer.TraceToSurface(ray, 14);
        Assert.NotNull(hit); Assert.False(hit.Vignetted);
        var coordinates = optic.SurfaceGroup.Items[14].CoordinateSystem;
        Near(0, coordinates.ToLocalPoint(hit.Position).Y, 1e-9);
        Near(0, coordinates.ToLocalDirection(hit.Direction).Y, 1e-10);
    }
    private static void Near(double expected, double actual, double tolerance) => Assert.True(Math.Abs(expected - actual) <= tolerance, $"{expected:R} != {actual:R}; limit {tolerance:R}");
    private static string[] Variables(WorkbenchRuntime runtime) => runtime.GetMarkedOptimizationVariables().Select(variable =>
        $"{variable.ConfigurationIndex}/{variable.SurfaceNumber}/{variable.Kind}/{variable.Parameter}/{variable.FinalValue.ToString("R", CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal).ToArray();
    private static LoadedOpticalDocument Document(ZemaxZmxImportResult imported) => new(imported.ActiveOptic, imported.Configurations, imported.ActiveConfigurationIndex,
        imported.BrokenLinks, OperandRows: imported.OperandRows, OperandVariables: imported.OperandVariables, OperandPickups: imported.OperandPickups);
    private static WorkbenchRuntime Runtime(LoadedOpticalDocument document)
    { var runtime = new WorkbenchRuntime(document.ActiveOptic); runtime.ApplyLoadedDocument(document, "dynamic.staropt"); return runtime; }
    private static async Task<LoadedOpticalDocument> Reopen(LoadedOpticalDocument document)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dynamic-{Guid.NewGuid():N}.staropt");
        try { await WorkbenchRuntime.SaveDocumentAsync(document, path); return await WorkbenchRuntime.ReadDocumentAsync(path); }
        finally { File.Delete(path); }
    }
}
