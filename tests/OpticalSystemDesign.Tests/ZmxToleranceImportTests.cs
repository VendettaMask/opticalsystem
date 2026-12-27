using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

public sealed class ZmxToleranceImportTests
{
    internal static string Examples => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "src", "OpticalSystemDesign.App", "Assets", "SequentialExamples");
    internal static string Manufacturing => Path.Combine(Examples, "Manufacturing", "Apochromatic_for_Cost_3_TDE_defaults.zmx");

    [Fact]
    public async Task ImportedRowsPreserveSourceOrderUnitsAndNativeRoundTrip()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        Assert.Equal(50, rows.Count);
        Assert.All(rows, row => Assert.True(row.Enabled, row.Comment));
        Assert.Equal(Enumerable.Range(1, 50), rows.Select(r => r.Index));
        Assert.Equal(Kind.Compensator, rows[0].Kind);
        Assert.Equal(5, rows[0].SurfaceNumber);
        Assert.Equal(-5, rows[0].Minimum);
        Assert.Equal(Kind.TestWavelength, rows[1].Kind);
        Assert.Equal(.6328, rows[1].Minimum);
        Assert.Equal(Kind.Radius, rows[2].Kind);
        Assert.Equal(.2, rows[2].Maximum);
        Assert.Equal(new[] { 2, 5, 5, 5 }, rows.Where(r => r.Kind == Kind.Thickness).Select(r => r.EndSurfaceNumber));
        Assert.Equal(.2, rows.First(r => r.Kind == Kind.ElementDecenterX).Maximum);
        Assert.Equal(.2, rows.First(r => r.Kind == Kind.ElementTiltX).Maximum);
        Assert.Equal(12, rows.Count(r => r.Kind == Kind.ElementTiltY));
        Assert.Equal(5, rows.Count(r => r.Kind == Kind.StandardZernikeIrregularity));
        Assert.All(rows.Where(r => r.Kind == Kind.StandardZernikeIrregularity), row =>
        {
            Assert.Equal(2, row.MinimumZernikeTerm);
            Assert.Equal(45, row.MaximumZernikeTerm);
            Assert.Equal(.00006328, row.Maximum, 12);
        });
        Assert.Equal(.001, rows.First(r => r.Kind == Kind.RefractiveIndex).Maximum);
        Assert.Equal(.310754501, rows[^1].Maximum, 10);
        var validation = app.Tolerancing.ValidateOperands(rows);
        Assert.True(validation.IsValid, string.Join("\n", validation.Messages));
        var path = files.Path("tolerances.staropt");
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(Path.Combine(Examples, "Objectives", "Doublet.zmx"));
        Assert.Empty(app.Tolerancing.GetImportedOperands());
        await app.Documents.OpenAsync(path);
        Assert.Equal(rows, app.Tolerancing.GetImportedOperands());
        var optic = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
        Assert.Equal(8d, optic.SurfaceGroup.Items[5].ParaxialSolves!.FNumber);
        Assert.Equal(0d, optic.SurfaceGroup.Items[5].ParaxialSolves!.MarginalHeight);
        Assert.Equal(18, optic.ToSnapshot().SchemaVersion);
        Assert.Throws<InvalidDataException>(() => OpticalSystemDesign.Core.Optic.FromSnapshot(
            optic.ToSnapshot() with { SchemaVersion = 17 }));
    }

    [Fact]
    public void ThicknessToleranceMovesTheAdjustmentGapInTheOppositeDirection()
    {
        var optic = new ZemaxZmxImporter().Import(File.ReadAllText(Manufacturing));
        var faces = optic.SurfaceGroup.Items;
        var target = faces[3].Thickness;
        var adjustment = faces[5].Thickness;
        var rear = faces[6].CoordinateSystem.Origin.Z;
        var next = faces[4].CoordinateSystem.Origin.Z;
        var row = new ToleranceOperandDto(1, true, Kind.Thickness, 3, -.2, .2, EndSurfaceNumber: 5);
        var variable = WorkbenchRuntime.ThicknessVariable(optic, row, -100, 100);
        variable.Value = target + .15;
        Assert.Equal(adjustment - .15, faces[5].Thickness, 11);
        Assert.Equal(rear, faces[6].CoordinateSystem.Origin.Z, 11);
        Assert.Equal(next + .15, faces[4].CoordinateSystem.Origin.Z, 11);
        variable.Value = target;
        Assert.Equal(adjustment, faces[5].Thickness, 11);
        variable = WorkbenchRuntime.ThicknessVariable(optic, row with { EndSurfaceNumber = 3 }, -100, 100);
        variable.Value = target - .1;
        Assert.Equal(adjustment, faces[5].Thickness, 11);
        Assert.Equal(rear - .1, faces[6].CoordinateSystem.Origin.Z, 11);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ManufacturingSensitivityMatchesBothOpticStudioEndpoints(int cycles)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var rev = app.Events.Revision;
        var study = new TolerancingRequestDto(1, 0, 0, 0, 1234, cycles,
            rows.Where(r => cycles > 0 || r.Kind != Kind.Compensator).ToArray(), MaxDegreeOfParallelism: 2);
        var validation = app.Tolerancing.ValidateStudy(study);
        Assert.True(validation.IsValid, string.Join("\n", validation.Messages));
        var result = await app.Tolerancing.RunAsync(study);
        Assert.Equal(48, result.SensitivityRows.Count);
        Assert.DoesNotContain(result.SensitivityRows, row => row.Perturbation.Contains("TWAV"));
        // ZTD viewer values are in cm. Match by TDE row, including repeated TETY
        // terms on the same surface, never the ranking of the result table.
        var reference = File.ReadAllLines(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "tests", "OpticalSystemDesign.Tests", "Fixtures", "manufacturing-sensitivity", $"zos-3-{cycles}.csv"));
        Assert.Equal(49, reference.Length);
        var byName = result.SensitivityRows.ToDictionary(r => r.Perturbation);
        static double Parse(string value) => double.Parse(value, CultureInfo.InvariantCulture);
        var nominal = Parse(result.SensitivityStatistics!.Nominal);
        foreach (var line in reference.Skip(1))
        {
            var cells = line.Split(',');
            var input = rows[int.Parse(cells[0], CultureInfo.InvariantCulture) + 2];
            var actual = byName[WorkbenchRuntime.ToleranceOperandName(input)];
            Assert.StartsWith(cells[1], actual.Perturbation);
            Assert.InRange(Math.Abs(nominal - Parse(cells[5]) * 10), 0, 1e-9);
            Check(actual.NegativeMerit, cells[6]);
            Check(actual.PositiveMerit, cells[7]);

            void Check(string endpoint, string expectedDelta)
            {
                var errorUm = (Parse(endpoint) - nominal) * 1000 - Parse(expectedDelta) * 10000;
                Assert.True(Math.Abs(errorUm) < .0001, $"TDE {input.Index} {actual.Perturbation}: {errorUm:G12} µm");
            }
        }
        Assert.Equal(rev, app.Events.Revision);
    }

    [Fact]
    public void GlassOffsetsComposeOnTheCatalogAndRestoreItsOriginalSpectrum()
    {
        var optic = new ZemaxZmxImporter().Import(File.ReadAllText(Manufacturing));
        var glass = Assert.IsType<CatalogGlassMaterial>(optic.SurfaceGroup.Items[3].MaterialAfter);
        var baseline = ToleranceGlass.Describe(glass);
        var index = ToleranceGlass.WithParameters(glass, baseline.Nd + .001, baseline.Vd, true);
        var both = ToleranceGlass.WithParameters(index, baseline.Nd + .001, baseline.Vd - .4, true);
        var tiny = ToleranceGlass.WithParameters(glass, baseline.Nd, baseline.Vd + 1e-9, true);
        var outside = ToleranceGlass.WithParameters(glass, baseline.Nd + .001, baseline.Vd - .4, false);
        Assert.Same(glass, ToleranceGlass.WithParameters(both, baseline.Nd, baseline.Vd, true));
        Assert.Same(glass, ToleranceGlass.WithParameters(glass, baseline.Nd, baseline.Vd - .4, false));
        foreach (var wavelength in optic.Wavelengths.Select(w => w.Nanometers))
        {
            var n = glass.RefractiveIndex(wavelength);
            Assert.Equal(n, tiny.RefractiveIndex(wavelength), 11);
            Assert.Equal(n + .001, outside.RefractiveIndex(wavelength), 13);
            Assert.Equal(glass.ExtinctionCoefficient(wavelength), both.ExtinctionCoefficient(wavelength));
            Assert.Equal(both.RefractiveIndex(wavelength), both.Clone().RefractiveIndex(wavelength));
        }
        Assert.NotEqual(index.RefractiveIndex(460), both.RefractiveIndex(460));
    }

    [Fact]
    public void TolerancePupilDoesNotFoldTheNominalOrDisturbedField()
    {
        var optic = new ZemaxZmxImporter().Import(File.ReadAllText(Manufacturing));
        foreach (var wavefront in new[] { false, true })
        {
            var definitions = MeritFunctionCatalog.CreateToleranceRms(optic, wavefront);
            foreach (var group in definitions.Where(d => d.Enabled).GroupBy(d => (d.Field, d.Wavelength, d.Type)))
            {
                Assert.Equal(18, group.Count());
                Assert.InRange(Math.Abs(group.Sum(d => d.Px * d.Weight)), 0, 1e-14);
                Assert.InRange(Math.Abs(group.Sum(d => d.Py * d.Weight)), 0, 1e-14);
            }
        }
        Assert.Equal(3, MeritFunctionCatalog.CreateDefaultRmsSpot(optic)
            .Count(d => d.Enabled && d.Field == 1 && d.Wavelength == 1 && d.Type == "TRCX"));
    }

    [Fact]
    public async Task ControlsAreOrderedAndUnknownRecordsRemainInactive()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("control.zmx");
        var original = File.ReadAllText(Manufacturing);
        var start = original.IndexOf("TOL COMP", StringComparison.Ordinal);
        File.WriteAllText(path, original[..start] + """
            TOL TWAV 0 0 0.546 0 0 0 0 0 0
            TOL TFRN 1 0 -1 1 0 0 0 0 0
            TOL TWAV 0 0 0.633 0 0 0 0 0 0
            TOL TFRN 2 0 -2 2 0 0 0 0 0
            TOL TEST 2 3 -4 5 6 0 0 0 0
            TOL TRAD 1 0 bad 2 0
            """);
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(path);
        var rows = app.Tolerancing.GetImportedOperands();
        Assert.Equal(6, rows.Count);
        Assert.All(rows.Skip(4), r => { Assert.Equal(Kind.Unmapped, r.Kind); Assert.False(r.Enabled); });
        Assert.Contains("TOL TEST", rows[4].Comment);
        Assert.False(app.Tolerancing.ValidateOperands([rows[0]]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([rows[4] with { Enabled = true }]).IsValid);
        var resolved = TolerancingService.ResolveControlRows(rows);
        Assert.Equal(.546, resolved[0].TestWavelengthMicrometers);
        Assert.Equal(.633, resolved[1].TestWavelengthMicrometers);
        Assert.Single(new ZemaxZmxImporter().Import(original[..start] + "TOL TTHI 1 2 -0.02 0.02 0").ImportedTolerances);
    }
}
