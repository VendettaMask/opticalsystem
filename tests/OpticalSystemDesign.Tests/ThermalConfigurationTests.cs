using System.Globalization;
using System.IO.Compression;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Multiconfig;
using Kind = OpticalSystemDesign.Core.Multiconfig.MultiConfigurationOperandKind;
using Parameter = OpticalSystemDesign.Application.Contracts.MultiConfigurationParameterKind;

namespace OpticalSystemDesign.Tests;

public sealed class ThermalConfigurationTests
{
    internal static string Fixture(string name)
    {
        using var zip = ZipFile.OpenRead(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation", "rechecks", "2026-12-27", "thermal-configuration", "native.zip"));
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static Optic Nominal(string name) => new ZemaxZmxImporter().Import(Fixture(name + "-base.zmx"));

    [Theory]
    [InlineData("flat", 24)]
    [InlineData("al", 24)]
    [InlineData("lowpressure", 24)]
    [InlineData("mount", 24)]
    [InlineData("zero", 24)]
    [InlineData("asphere", 32)]
    [InlineData("doublet", 19)]
    public void NativeThermalResultsFromNominalAndMce(string name, int rowCount)
    {
        var generated = new MultiConfiguration(Nominal(name)).MakeThermal(2, -40, 80);
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(Fixture(name + "-mce.zmx"));
        Assert.Equal(rowCount, generated.OperandRows.Count);
        Assert.Equal(rowCount, imported.OperandRows.Count);
        Assert.Equal((rowCount - 2) * 2, imported.OperandPickups.Count);
        Assert.All(imported.OperandPickups, p => Assert.True(p.Thermal));
        var rows = Fixture("native.csv").Split('\n').Where(line => line.StartsWith(name + ",", StringComparison.Ordinal)).ToArray();
        Assert.Equal(name == "doublet" ? 9 : 12, rows.Length);
        foreach (var line in rows)
        {
            var fields = line.Split(',');
            double Ref(int index) => double.Parse(fields[index], CultureInfo.InvariantCulture);
            void Check(Optic optic, double tolerance)
            {
                var surface = optic.SurfaceGroup.Items[(int)Ref(4)];
                void Match(int column, double actual, double limit) =>
                    Assert.True(Math.Abs(Ref(column) - actual) <= limit, $"{line} column {column}: {actual:R}");
                Match(2, optic.Environment.TemperatureCelsius, 0);
                Match(3, optic.Environment.PressureAtmospheres, 0);
                if (double.IsInfinity(Ref(5))) Assert.Equal(0, surface.Radius);
                else Match(5, surface.Radius, tolerance);
                Match(6, surface.Thickness, tolerance);
                Match(7, surface.SemiDiameter, tolerance);
                Match(8, surface.MechanicalSemiDiameter, tolerance);
                if (name == "mount")
                    Assert.Equal((surface.Number <= 2 ? .5 : .75) * (1 + 7.1e-6 * (Ref(2) - 20)), surface.ChipZone, 12);
                if (double.IsFinite(Ref(9))) Match(9, surface.ThermalExpansionPpmPerC ?? 0, 1e-13);
                Match(10, surface.MaterialAfter.RefractiveIndex(589), 1e-14);
                if (name == "asphere" && surface.Number == 2)
                    Match(13, Assert.IsType<EvenAsphereGeometry>(surface.Geometry).Coefficients[1], 1e-19);
                if (surface.Number != 1) return;
                // Plane-parallel windows have no finite EFL. Native EFFL returns a sentinel.
                if (name != "flat") Match(11, optic.Paraxial.EstimateEffectiveFocalLength(), tolerance);
                Match(12, optic.TraceGenericFinalSample(0, 0, 0, .7, .589, optic.RayAimingEnabled)!.Position.Y, tolerance);
            }
            Check(generated.Configurations[(int)Ref(1) - 1], 1e-12);
            Check(imported.Configurations[(int)Ref(1) - 1], 5e-11);
        }
    }

    [Fact]
    public void LiveEditsUseTheNominalLensAndPressureOnlyChangesIndex()
    {
        var table = new MultiConfiguration(Nominal("al")).MakeThermal(3, -40, 80, sortBySurface: true);
        int Row(Kind kind, int surface) => table.OperandRows.ToList().IndexOf(new(kind, surface)) + 1;
        var hot = table.Configurations[3];
        Assert.Equal(20, table.Configurations[2].Environment.TemperatureCelsius);
        var glass = hot.SurfaceGroup.Items[1];
        var gap = hot.SurfaceGroup.Items[2];
        var air = gap.Thickness;
        double n = glass.MaterialAfter.RefractiveIndex(589);
        table.SetOperandValue(Row(Kind.Pressure, 0), 3, .5);
        Assert.NotEqual(n, glass.MaterialAfter.RefractiveIndex(589));
        Assert.Equal(air, gap.Thickness);
        table.SetOperandValue(1, 3, 20);
        Assert.Equal(5, gap.Thickness, 12);
        table.SetOperandValue(1, 3, 80);
        Assert.Equal(air, gap.Thickness);
        table.SetOperandValue(Row(Kind.Thickness, 1), 0, 7);
        Assert.Equal(7 * (1 + 7.1e-6 * 60), glass.Thickness, 12);
        table.SetOperandValue(Row(Kind.Curvature, 2), 0, -1d / 80);
        Assert.NotEqual(air, gap.Thickness);
        int row = Row(Kind.Thickness, 2);
        Assert.Throws<InvalidOperationException>(() => table.SetOperandValue(row, 3, 4));
        table.ClearOperandPickup(row, 3);
        table.SetOperandValue(row, 3, 4);
        table.SetOperandValue(1, 3, 20);
        Assert.Equal(4, table.Configurations[3].SurfaceGroup.Items[2].Thickness);
        table.SetOperandPickup(row, 3, row, 0, thermal: true);
        Assert.Equal(5, table.Configurations[3].SurfaceGroup.Items[2].Thickness, 12);
    }

    [Fact]
    public void RetainOrRebuildPreservesTheSelectedNominalPrescription()
    {
        var bases = new MultiConfiguration(Nominal("al"));
        bases.AddConfiguration(0);
        bases.SetThickness(1, 1, 9);
        bases.Configurations[1].Environment.TemperatureCelsius = 30;
        var all = bases.MakeThermal(2, -40, 80, sortBySurface: true);
        Assert.Equal(6, all.Configurations.Count);
        Assert.Equal(9 * (1 + 7.1e-6 * 50), all.Configurations[5].SurfaceGroup.Items[1].Thickness, 12);
        all.SetThickness(1, 1, 10);
        Assert.Equal(10 * (1 + 7.1e-6 * 50), all.Configurations[5].SurfaceGroup.Items[1].Thickness, 12);
        Assert.Equal(6 * (1 + 7.1e-6 * 60), all.Configurations[4].SurfaceGroup.Items[1].Thickness, 12);
        Assert.Equal(9, bases.Configurations[1].SurfaceGroup.Items[1].Thickness);
        var single = all.MakeThermal(1, 80, 80, retainExisting: false, activeIndex: 1);
        Assert.Equal(2, single.Configurations.Count);
        Assert.Equal(10, single.Configurations[0].SurfaceGroup.Items[1].Thickness);
        Assert.Equal(all.Configurations[5].SurfaceGroup.Items[1].Thickness, single.Configurations[1].SurfaceGroup.Items[1].Thickness);
        Assert.Throws<InvalidOperationException>(() => all.MakeThermal(2, -40, 80));
        Assert.Throws<ArgumentException>(() => bases.MakeThermal(2, 80, -40));
    }

    [Fact]
    public void FixedIndexAndFlatLandRemainIndependentOfThermalCurvature()
    {
        var optic = Nominal("mount");
        optic.Environment.MatchRefractiveIndexData = false;
        var table = new MultiConfiguration(optic).MakeThermal(2, -40, 80);
        var hot = table.Configurations[2].SurfaceGroup.Items;
        Assert.Equal(5.008948708438182, hot[2].Thickness, 12);
        Assert.Equal(optic.SurfaceGroup.Items[1].MaterialAfter.RefractiveIndex(589), hot[1].MaterialAfter.RefractiveIndex(589));
        int Row(Kind kind, int surface) => table.OperandRows.ToList().IndexOf(new(kind, surface)) + 1;
        double originalGap = hot[2].Thickness;
        table.SetOperandValue(Row(Kind.ChipZone, 2), 0, .25);
        Assert.Equal(.25 * (1 + 7.1e-6 * 60), hot[2].ChipZone, 12);
        Assert.NotEqual(originalGap, hot[2].Thickness);
        Assert.Throws<InvalidOperationException>(() => table.SetOperandTextValue(Row(Kind.Material, 1), 2, "F2"));
        table.SetOperandTextValue(Row(Kind.Material, 1), 0, "F2");
        Assert.Equal(6 * (1 + 8.2e-6 * 60), table.Configurations[2].SurfaceGroup.Items[1].Thickness, 12);
        Assert.Equal("SCHOTT:F2", table.Configurations[2].SurfaceGroup.Items[1].MaterialAfter.Name);
    }

    [Fact]
    public async Task WorkbenchRoundTripKeepsPickupDependencies()
    {
        var path = Path.Combine(Path.GetTempPath(), $"thermal-{Guid.NewGuid():N}.staropt");
        string input = Path.ChangeExtension(path, ".zmx");
        try
        {
            await File.WriteAllTextAsync(input, Fixture("al-base.zmx"));
            using var app = WorkbenchApplication.Create("cooke");
            await app.Documents.OpenAsync(input);
            var mce = app.MultiConfiguration;
            mce.MakeThermal(2, -40, 80, true, false, app.Events.Revision);
            Assert.Equal(24, mce.GetOperandRows().Count);
            Assert.True(app.Documents.Undo());
            Assert.Empty(mce.GetOperandRows());
            Assert.True(app.Documents.Redo());
            var s = app.Prescription.GetSurfaces()[2];
            app.Prescription.UpdateSurface(s with { ThermalExpansionPpmPerC = 0 });
            double Air() => mce.GetOperandRows().Single(r => r.Kind == Parameter.Thickness && r.SurfaceNumber == 2).Values[2];
            Assert.Equal(5.00072858746295, Air(), 12);
            await app.Documents.SaveAsync(path);
            await app.Documents.OpenAsync(path);
            Assert.True(mce.GetOperandRows().Single(r => r.Kind == Parameter.Material && r.SurfaceNumber == 1).Pickups[2]!.Thermal);
            mce.SetOperandValue(1, 2, 20, app.Events.Revision);
            Assert.Equal(5, Air(), 12);
            Assert.True(app.Documents.Undo());
            Assert.Equal(5.00072858746295, Air(), 12);
            mce.Activate(2);
            Assert.Equal(0, app.Prescription.GetSurfaces()[2].ThermalExpansionPpmPerC);
            app.Prescription.UpdateEnvironmentSettings(new(true, 20, .5));
            Assert.Equal(5, Air(), 12);
            Assert.Equal(.5, mce.GetOperandRows()[1].Values[2]);
            Assert.Throws<InvalidOperationException>(() => app.Prescription.UpdateSurface(
                app.Prescription.GetSurfaces()[2] with { ThermalExpansionPpmPerC = 5 }));
        }
        finally { File.Delete(input); File.Delete(path); }
    }
}
