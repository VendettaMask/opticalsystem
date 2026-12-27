using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class SequentialEnvironmentTests
{
    private static string DoubletPath => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "src", "OpticalSystemDesign.App", "Assets", "SequentialExamples", "Objectives", "Doublet.zmx");

    private static Optic Doublet() => new ZemaxZmxImporter().Import(File.ReadAllText(DoubletPath));

    // Independently evaluated from the catalog BK7 CD/TD and the published air dispersion formula.
    // These are formula checks, not exported ray data.
    [Theory]
    [InlineData(20, 1, 589, 1.5167401204613524)]
    [InlineData(20, 0, 589, 1.517159946994428)]
    [InlineData(80, 1, 589, 1.5169164890985924)]
    [InlineData(80, .5, 589, 1.5170906803286761)]
    [InlineData(-20, .7, 486, 1.5224098630871727)]
    [InlineData(50, .8, 656, 1.5144883297040228)]
    public void SystemAirIsUnityAndGlassUsesTheReferenceWavelength(double celsius, double atm, double nm, double expected)
    {
        var optic = Doublet();
        var surfaces = optic.SurfaceGroup.Items;
        Assert.False(optic.Environment.MatchRefractiveIndexData);
        var raw = surfaces[1].MaterialAfter;
        optic.Environment.TemperatureCelsius = celsius;
        optic.Environment.PressureAtmospheres = atm;
        Assert.Same(raw, surfaces[1].MaterialAfter);
        optic.Environment.MatchRefractiveIndexData = true;
        Assert.Equal(1, surfaces[0].MaterialAfter.RefractiveIndex(nm));
        Assert.Equal(expected, surfaces[1].MaterialAfter.RefractiveIndex(nm), 12);
        Assert.Equal(expected, surfaces[2].MaterialBefore.RefractiveIndex(nm), 12);
        optic.Environment.MatchRefractiveIndexData = false;
        Assert.Same(raw, surfaces[1].MaterialAfter);
    }

    [Fact]
    public void WarmTraceAndParaxialResultsAreRecomputedWithoutChangingGeometry()
    {
        var optic = Doublet();
        var surfaces = optic.SurfaceGroup.Items;
        var dimensions = surfaces.Select(s => (s.Radius, s.Thickness)).ToArray();
        (double FocalLength, double Y, double Path) Probe()
        {
            var sample = optic.TraceGenericFinalSample(0, 0, 0, .7, .589, optic.RayAimingEnabled)!;
            return (optic.Paraxial.EstimateEffectiveFocalLength(), sample.Position.Y, sample.CumulativeOpticalPathLength);
        }
        var original = Probe();
        optic.Environment.TemperatureCelsius = 80;
        Assert.Equal(original, Probe());
        optic.Environment.MatchRefractiveIndexData = true;
        var warm = Probe();
        Assert.InRange(original.FocalLength - warm.FocalLength, .025, .027);
        Assert.InRange(original.Y - warm.Y, .0017, .0019);
        Assert.True(warm.Path > original.Path);
        optic.Environment.TemperatureCelsius = 20;
        optic.Environment.PressureAtmospheres = 0;
        Assert.InRange(original.FocalLength - Probe().FocalLength, .089, .090);
        Assert.Equal(dimensions, surfaces.Select(s => (s.Radius, s.Thickness)).ToArray());
        optic.Environment.PressureAtmospheres = 1;
        Assert.Equal(original, Probe());
    }

    [Fact]
    public void CloningAndReplacingAuxiliaryGlassNeverCompoundsOrLeaksThermalChanges()
    {
        var optic = Optic.CreateDemo();
        var glass = optic.SurfaceGroup.Items[2].MaterialAfter;
        Assert.True(Assert.IsType<CatalogGlassMaterial>(glass).HasThermalIndexData);
        optic.Environment.TemperatureCelsius = 80;
        var clone = optic.Clone();
        Assert.Equal(1.5169164890985924, clone.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(589), 12);
        clone.Environment.PressureAtmospheres = .5;
        clone.SurfaceGroup.Items[2].MaterialAfter = optic.SurfaceGroup.Items[2].MaterialAfter;
        Assert.Equal(1.5170906803286761, clone.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(589), 12);
        Assert.Equal(1.5169164890985924, optic.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(589), 12);
        Assert.Equal(1.5167401204613524, glass.RefractiveIndex(589), 12);
    }

    [Fact]
    public void MissingDataOnlyChangesTheAirReferenceAndSignedPoleUsesTheGlassReferenceTemperature()
    {
        var optic = Doublet();
        var surface = optic.SurfaceGroup.Items[1];
        optic.Environment.MatchRefractiveIndexData = true;
        optic.Environment.TemperatureCelsius = 80;
        optic.Environment.PressureAtmospheres = 0;
        var noData = new CatalogGlassMaterial("test", "test", "formula 5", 300, 800, [1.5]);
        surface.MaterialAfter = noData;
        Assert.False(noData.HasThermalIndexData);
        Assert.Equal(1.5 * 1.000272401652355, surface.MaterialAfter.RefractiveIndex(589), 12);
        surface.MaterialAfter = new CatalogGlassMaterial("test", "test", "formula 5", 300, 800, [1.5],
            zemaxData: new OpticalGlassDefinition
            {
                ThermalCoefficients = [1.86e-6, 1.31e-8, -1.37e-11, 4.34e-7, 6.27e-10, -.17, 25]
            });
        Assert.Equal(1.5004885027105828, surface.MaterialAfter.RefractiveIndex(589), 12);
        optic.Environment.PressureAtmospheres = 1;
        optic.Environment.TemperatureCelsius = 25;
        Assert.Equal(1.5, surface.MaterialAfter.RefractiveIndex(589));
    }

    [Fact]
    public async Task WorkbenchIdentifiesMaterialsWithoutThermalData()
    {
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(DoubletPath);
        var surface = app.Prescription.GetSurfaces()[1];
        app.Prescription.UpdateSurface(surface with { Material = "Fused Silica" });
        Assert.Equal("Fused Silica", app.Prescription.GetEnvironmentSettings().MaterialsWithoutThermalData);
        Assert.True(app.Documents.Undo());
        Assert.Empty(app.Prescription.GetEnvironmentSettings().MaterialsWithoutThermalData);
    }

    [Fact]
    public async Task WorkbenchSupportsUndoAndVacuumProjectRoundTrip()
    {
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(DoubletPath);
        var before = app.Prescription.GetEnvironmentSettings();
        Assert.False(before.MatchRefractiveIndexData);
        Assert.Empty(before.MaterialsWithoutThermalData);
        Assert.Throws<ArgumentOutOfRangeException>(() => app.Prescription.UpdateEnvironmentSettings(new(true, 80, -.1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.Prescription.UpdateEnvironmentSettings(new(true, double.NaN, 1)));
        Assert.Equal(before, app.Prescription.GetEnvironmentSettings());
        app.Prescription.UpdateEnvironmentSettings(new(true, 20, 0));
        Assert.True(app.Documents.Undo());
        Assert.Equal(before, app.Prescription.GetEnvironmentSettings());
        Assert.True(app.Documents.Redo());
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + StarOptProjectStore.Extension);
        try
        {
            await app.Documents.SaveAsync(path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            Assert.True(restored.Environment.MatchRefractiveIndexData);
            Assert.Equal(0, restored.Environment.PressureAtmospheres);
            Assert.Equal(1.517159946994428, restored.SurfaceGroup.Items[1].MaterialAfter.RefractiveIndex(589), 12);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string Cell = """
        MODE SEQ
        ENVD 80 0.5 1
        ENPD 2
        WAVM 1 0.589 1
        SURF 0
          DISZ INFINITY
        SURF 1
          STOP
          DIAM 1 1
          DISZ 5
        SURF 2
          DIAM 1 1
          DISZ 5
        SURF 3
          DIAM 1 1
        """;

    [Fact]
    public void EnvironmentWithoutOperandsAndFixedPerConfigurationOverridesAreRead()
    {
        var importer = new ZemaxZmxImporter();
        var source = importer.Import(Cell);
        Assert.Equal(80, source.Environment.TemperatureCelsius);
        Assert.Equal(.5, source.Environment.PressureAtmospheres);
        var rows = importer.ImportConfigurationSet(Cell + "\nMNUM 2 1\nTEMP 0 1 10\nTEMP 0 2 30\nPRES 0 1 0\nPRES 0 2 1");
        Assert.Equal(10, rows.Configurations[0].Environment.TemperatureCelsius);
        Assert.Equal(0, rows.Configurations[0].Environment.PressureAtmospheres);
        Assert.Equal(30, rows.Configurations[1].Environment.TemperatureCelsius);
        Assert.Equal(1, rows.Configurations[1].Environment.PressureAtmospheres);
        Assert.Throws<InvalidDataException>(() => importer.Import(Cell.Replace("80 0.5", "80 -1")));
        Assert.Throws<InvalidDataException>(() => importer.Import(Cell.Replace("80 0.5", "-273.15 1")));
    }

    [Fact]
    public void LocalOneAtmosphereCellSurvivesVacuumAndDisabledZmxRoundTrips()
    {
        var importer = new ZemaxZmxImporter();
        var exporter = new ZemaxZmxExporter();
        var optic = importer.Import(Cell + "\nMNUM 1 1\nPRES 0 1 1\nGLSS 2 1 \"\"\nPRES 0 1 0.5");
        Assert.Equal(1.0001130036356398, optic.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(589), 12);
        optic.Environment.TemperatureCelsius = 20;
        optic.Environment.PressureAtmospheres = 0;
        optic.Environment.MatchRefractiveIndexData = false;
        var restored = importer.Import(exporter.Export(optic));
        Assert.False(restored.Environment.MatchRefractiveIndexData);
        Assert.Equal(1, restored.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(589));
        restored.Environment.MatchRefractiveIndexData = true;
        var surfaces = restored.SurfaceGroup.Items;
        Assert.Equal(0, Assert.IsType<AirMaterial>(surfaces[1].MaterialAfter).PressureAtmospheres);
        Assert.Equal(1, surfaces[1].MaterialAfter.RefractiveIndex(589));
        Assert.Equal(1.000272401652355, surfaces[2].MaterialAfter.RefractiveIndex(589), 12);
        Assert.Equal(1.000272401652355, surfaces[3].MaterialBefore.RefractiveIndex(589), 12);
    }
}
