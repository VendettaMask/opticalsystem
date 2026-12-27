using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Tolerancing;

namespace IndependentAcceptance;

internal static class WorkflowTests
{
    public static void DampedLeastSquaresSolvesBoundedLeastSquares()
    {
        var x = 5d;
        var y = -2d;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable("x", () => x, value => x = value, -10, 10));
        problem.AddVariable(new DelegateVariable("y", () => y, value => y = value, -10, 10));
        problem.AddOperand(new Operand("sum", 4d, 1d, () => x + y));
        problem.AddOperand(new Operand("difference", 2d, 1d, () => x - y));

        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 60);
        Check.True(result.Success, $"DLS reports success: {result.Message}");
        Check.True(result.FinalMerit < 1e-18, $"DLS final merit {result.FinalMerit:E3} < 1e-18");
        Check.Near(3d, x, 1e-7, "DLS solved x");
        Check.Near(1d, y, 1e-7, "DLS solved y");
        Check.True(result.FunctionEvaluations > 0, "DLS counted function evaluations");
    }

    public static void OptimizerRejectsBadIterationBudgetAndUnimplementedAlias()
    {
        var problem = new OptimizationProblem();
        problem.AddOperand(new Operand("constant", 1d, 1d, () => 1d));
        Check.Throws<ArgumentOutOfRangeException>(
            () => new DampedLeastSquaresOptimizer().Optimize(problem, 0),
            "zero iteration budget is rejected");
        Check.Throws<NotSupportedException>(
            () => OptimizerCatalog.Create("Powell"),
            "an explicitly documented unimplemented optimizer is rejected");
        Check.True(OptimizerCatalog.Names.Contains("Damped Least Squares"), "canonical DLS name is in catalog");
    }

    public static void SnapshotRoundTripPreservesPrescriptionAndRays()
    {
        var original = TestOptics.CreateSinglet();
        var snapshot = original.ToSnapshot();
        var restored = Optic.FromSnapshot(snapshot);
        Check.Equal(original.SurfaceGroup.Items.Count, restored.SurfaceGroup.Items.Count, "surface count after snapshot roundtrip");
        Check.Equal(original.Wavelengths.Count, restored.Wavelengths.Count, "wavelength count after snapshot roundtrip");
        Check.Equal(original.Fields.Count, restored.Fields.Count, "field count after snapshot roundtrip");
        for (var i = 0; i < original.SurfaceGroup.Items.Count; i++)
        {
            var a = original.SurfaceGroup.Items[i];
            var b = restored.SurfaceGroup.Items[i];
            Check.Equal(a.Label, b.Label, $"surface label {i}");
            Check.True(a.Thickness.Equals(b.Thickness), $"surface thickness {i}");
            Check.True(a.Radius.Equals(b.Radius), $"surface radius {i}");
            Check.True(a.SemiDiameter.Equals(b.SemiDiameter), $"surface semi-diameter {i}");
            Check.Equal(a.Material, b.Material, $"surface material {i}");
        }
        var options = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
        Check.Equal(JsonSerializer.Serialize(original.ToSnapshot(), options),
            JsonSerializer.Serialize(restored.ToSnapshot(), options), "snapshot JSON is stable through roundtrip");
        Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
            restored.Paraxial.EstimateEffectiveFocalLength(), 1e-12, "EFL survives snapshot roundtrip");
    }

    public static void ZmxExportImportPreservesSingletPrescription()
    {
        var original = TestOptics.CreateSinglet();
        var text = OpticalFormatCatalog.Export(original, ".zmx");
        Check.True(text.Length > 100, "ZMX export produced content");
        var imported = OpticalFormatCatalog.Import(text, ".zmx");
        Check.Equal(original.SurfaceGroup.Items.Count, imported.SurfaceGroup.Items.Count, "ZMX surface count");
        Check.Equal(1, imported.Wavelengths.Count, "ZMX wavelength count");
        Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
            imported.Paraxial.EstimateEffectiveFocalLength(), 1e-6, "ZMX roundtrip EFL");
        Check.Near(original.SurfaceGroup.Items[1].Radius, imported.SurfaceGroup.Items[1].Radius, 1e-9,
            "ZMX roundtrip front radius");
        Check.Near(original.SurfaceGroup.Items[2].Radius, imported.SurfaceGroup.Items[2].Radius, 1e-9,
            "ZMX roundtrip rear radius");
    }

    public static void MultiConfigurationCloneIsIndependent()
    {
        var baseOptic = TestOptics.CreateSinglet();
        var multi = new MultiConfiguration(baseOptic);
        Check.Equal(1, multi.Configurations.Count, "initial multi-configuration count");
        var added = multi.AddConfiguration();
        Check.Equal(1, added, "new configuration index");
        Check.Equal(2, multi.Configurations.Count, "configuration count after AddConfiguration");
        var rearNumber = multi.Configurations[0].SurfaceGroup.Items[2].Number;
        var originalRearThickness = multi.Configurations[0].SurfaceGroup.Items[2].Thickness;
        multi.SetThickness(1, rearNumber, 12d);
        Check.Near(originalRearThickness,
            multi.Configurations[0].SurfaceGroup.Items[2].Thickness, 1e-12,
            "configuration 0 keeps its own thickness");
        Check.Near(12d, multi.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
            "configuration 1 receives the requested thickness");
        Check.True(double.IsFinite(multi.Configurations[1].Paraxial.EstimateEffectiveFocalLength()),
            "changed configuration retains a finite paraxial model");
    }

    public static void ToleranceMonteCarloAppliesAndRevertsPerturbation()
    {
        var optic = TestOptics.CreateSinglet();
        var x = 1d;
        var variable = new DelegateVariable("x", () => x, value => x = value, 0d, 10d);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.AddOperand(new Operand("residual", 0d, 1d, () => x - 1d));
        tolerancing.AddPerturbation(new VariablePerturbation(
            "constant +0.25 shift", variable, new ConstantSampler(0.25d)));

        var trials = new MonteCarlo(optic, tolerancing).RunDetailed(trials: 2, seed: 1234);
        Check.Equal(2, trials.Count, "Monte Carlo trial count");
        foreach (var trial in trials)
        {
            Check.Near(0.0625d, trial.Merit, 1e-14, "perturbed squared residual");
            Check.Near(0.0625d, trial.CompensatedMerit, 1e-14, "uncompensated trial merit");
        }
        Check.Near(1d, x, 1e-14, "perturbation is reverted after each trial");
    }

    public static void SequentialExampleCatalogAll95ImportAndHashesMatch()
    {
        var directory = Path.Combine(TestPaths.RepositoryRoot(),
            "src", "OpticalSystemDesign.App", "Assets", "SequentialExamples");
        using var index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "index.json")));
        var files = index.RootElement.GetProperty("Files").EnumerateArray().ToArray();
        Check.Equal(95, files.Length, "built-in sequential example count");
        foreach (var file in files)
        {
            var relative = file.GetProperty("RelativePath").GetString()
                ?? throw new CheckFailedException("catalog entry has no RelativePath");
            var path = Path.Combine(directory, relative);
            var bytes = File.ReadAllBytes(path);
            var expected = file.GetProperty("Sha256").GetString()!;
            var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Check.Equal(expected.ToLowerInvariant(), actual, $"built-in example SHA-256 for {relative}");
            var optic = OpticalFormatCatalog.Import(File.ReadAllText(path), Path.GetExtension(path));
            Check.True(optic.SurfaceGroup.Items.Count >= 2, $"{relative}: has optical surfaces after import");
            Check.True(optic.Wavelengths.Count >= 1, $"{relative}: has at least one wavelength after import");
        }
    }

    public static void NonSequentialExampleOpensAsDocument()
    {
        var path = Path.Combine(TestPaths.RepositoryRoot(),
            "src", "OpticalSystemDesign.App", "Assets", "NonSequentialExamples",
            "Miscellaneous", "Even asphere.zmx");
        var result = OpticalSystemDesign.Core.FileIO.ZemaxNonSequentialReader.Read(path);
        Check.True(result.CanApply || result.CanOpenSource,
            "non-sequential example can open; diagnostics: "
            + string.Join(" | ", result.Diagnostics.Where(d => d.Blocking).Take(3).Select(d => d.Code + " " + d.Message)));
        var document = result.OpenDocument();
        Check.True(document.Objects.Count > 0, "non-sequential document has objects");
        Check.True(document.Wavelengths.Count > 0, "non-sequential document has wavelengths");
        Check.True(document.Objects.All(item => !string.IsNullOrWhiteSpace(item.Name)),
            "imported objects have names");
    }

    public static void NonSequentialCatalogAll106HashesMatch()
    {
        var directory = Path.Combine(TestPaths.RepositoryRoot(),
            "src", "OpticalSystemDesign.App", "Assets", "NonSequentialExamples");
        using var index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "index.json")));
        var files = index.RootElement.GetProperty("Files").EnumerateArray().ToArray();
        Check.Equal(106, files.Length, "built-in non-sequential example count");
        foreach (var file in files)
        {
            var relative = file.GetProperty("RelativePath").GetString()
                ?? throw new CheckFailedException("non-sequential catalog entry has no RelativePath");
            var path = Path.Combine(directory, relative);
            var bytes = File.ReadAllBytes(path);
            var expected = file.GetProperty("Sha256").GetString()!;
            var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Check.Equal(expected.ToLowerInvariant(), actual,
                $"built-in non-sequential example SHA-256 for {relative}");
            Check.True(bytes.Length > 0, $"built-in non-sequential example is non-empty: {relative}");
        }
    }
}
