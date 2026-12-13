using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Visualization;

namespace OpticalSystemDesign.Tests;

public sealed class MultiConfigurationExtendedSystemTests
{
    [Theory]
    [InlineData("FVDX", MultiConfigurationOperandKind.VignetteDecenterX)]
    [InlineData("FVDY", MultiConfigurationOperandKind.VignetteDecenterY)]
    [InlineData("FVCX", MultiConfigurationOperandKind.VignetteCompressionX)]
    [InlineData("FVCY", MultiConfigurationOperandKind.VignetteCompressionY)]
    public void ImportedVignettingRowsUseFieldTargetsAndKeepTheirVariables(string code, MultiConfigurationOperandKind kind)
    {
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(
            MultiConfigurationSystemOperandTests.ImportText + $"\n{code} 1 1 .1 0\n{code} 1 2 .3 1");
        var row = Assert.Single(imported.OperandRows!, r => r.Kind == kind);
        Assert.Equal(1, row.SurfaceNumber);
        Assert.Equal(.1, row.Read(imported.Configurations[0]));
        Assert.Equal(.3, row.Read(imported.Configurations[1]));
        Assert.Contains(imported.OperandVariables!, v => v.ConfigurationIndex == 1 && v.Operand == row);
    }

    [Theory]
    [InlineData("FVDX 0 2 .1")]
    [InlineData("FVCY 99 2 .1")]
    [InlineData("PRWV 0 2 1.5")]
    [InlineData("PRWV 0 2 99")]
    [InlineData("STPS 0 2 1.5")]
    [InlineData("STPS 0 2 0")]
    [InlineData("STPS 0 2 3")]
    [InlineData("FLTP 0 2 4")]
    [InlineData("FLTP 0 2 .5")]
    [InlineData("TELE 0 2 2")]
    [InlineData("AFOC 0 2 2")]
    [InlineData("APDT 0 2 3")]
    [InlineData("APDT 0 2 .5")]
    [InlineData("APDF 0 2 -1")]
    [InlineData("SATP 0 2 6")]
    [InlineData("SATP 0 2 1.5")]
    [InlineData("SDRW 1 2 .5")]
    [InlineData("SRTS 1 2 2")]
    public void ImportRejectsInvalidTargetsAndDiscreteValues(string command) =>
        Assert.ThrowsAny<Exception>(() => new ZemaxZmxImporter().ImportConfigurationSet(
            MultiConfigurationSystemOperandTests.ImportText + "\n" + command));

    [Fact]
    public void GlobalRowsKeepZeroTargetsAndReadActualConfigurationState()
    {
        var text = MultiConfigurationSystemOperandTests.ImportText.Replace("MNUM", "WAVM 2 .7 1\nMNUM")
            .Replace("FTYP 0 0 1 1", "FTYP 0 0 1 2")
            .Replace("UNIT MM", "UNIT CM") + """

            PRWV 0 1 1 0
            PRWV 0 2 2 0
            STPS 0 1 1 0
            STPS 0 2 2 0
            FLTP 0 1 0 0
            FLTP 0 2 1 0
            AFOC 0 1 0 0
            AFOC 0 2 1 0
            TELE 0 1 0 0
            TELE 0 2 1 0
            """;
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(text);
        var globals = imported.OperandRows!.Where(row => row.IsGlobalParameter).ToArray();
        Assert.Equal(5, globals.Length);
        Assert.All(globals, row => Assert.Equal(0, row.SurfaceNumber));
        var second = imported.Configurations[1];
        Assert.Equal(.7, second.Wavelengths.Single(w => w.IsPrimary).Micrometers);
        Assert.Equal(2, second.SurfaceGroup.Items.Single(s => s.IsStop).Number);
        Assert.Equal(FieldDefinitionKind.ObjectHeight, second.FieldDefinition);
        Assert.Equal(40, second.Fields[0].X);
        Assert.True(second.ImageSpaceAfocal); Assert.True(second.ObjectSpaceTelecentric);
    }

    [Theory]
    [InlineData(MultiConfigurationOperandKind.PrimaryWavelength, 2)]
    [InlineData(MultiConfigurationOperandKind.StopSurface, 2)]
    [InlineData(MultiConfigurationOperandKind.FieldDefinition, 1)]
    [InlineData(MultiConfigurationOperandKind.AfocalImageSpace, 1)]
    [InlineData(MultiConfigurationOperandKind.ObjectSpaceTelecentric, 1)]
    [InlineData(MultiConfigurationOperandKind.ApodizationType, 2)]
    [InlineData(MultiConfigurationOperandKind.ApertureType, 1)]
    public void DiscreteRowsSupportAtomicPickupsAndRejectContinuousVariables(MultiConfigurationOperandKind kind, int value)
    {
        var row = new MultiConfigurationOperand(kind, 0);
        var model = new MultiConfiguration([MultiConfigurationSystemOperandTests.OpticWithNineTargets(),
            MultiConfigurationSystemOperandTests.OpticWithNineTargets()], operandRows: [row]);
        var original = row.Read(model.Configurations[1]);
        model.SetOperandValue(1, 0, value);
        Assert.Equal(original, row.Read(model.Configurations[1]));
        model.SetOperandPickup(1, 1, 1, 0);
        Assert.Equal(value, row.Read(model.Configurations[1]));
        Assert.ThrowsAny<Exception>(() => model.SetOperandValue(1, 0, value + .5));
        Assert.Equal(value, row.Read(model.Configurations[0]));
        Assert.Equal(value, row.Read(model.Configurations[1]));
        model.ClearOperandPickup(1, 1);
        Assert.Throws<NotSupportedException>(() => model.SetOperandVariable(1, 1, true));
        Assert.Empty(model.OperandVariables);
        model.InsertSurface(1); model.RemoveSurface(1);
        Assert.Equal(row, Assert.Single(model.OperandRows));
    }

    [Fact]
    public void VignettingConfigurationRowsChangePhysicalPupilLaunches()
    {
        var optic = new Optic("Configuration pupil");
        optic.Aperture.Value = 10;
        optic.Fields.Add(new FieldPoint());
        optic.Wavelengths.Add(new Wavelength { Nanometers = 550 });
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = double.PositiveInfinity, SemiDiameter = 50 },
            new() { Thickness = 10, SemiDiameter = 5, IsStop = true },
            new() { Thickness = 0, SemiDiameter = 50 }]);
        var kinds = new[] { MultiConfigurationOperandKind.VignetteDecenterX, MultiConfigurationOperandKind.VignetteDecenterY,
            MultiConfigurationOperandKind.VignetteCompressionX, MultiConfigurationOperandKind.VignetteCompressionY };
        var model = new MultiConfiguration(optic);
        model.ReplaceOperandRows(kinds.Select(kind => new MultiConfigurationOperand(kind, 1)).ToArray());
        foreach (var (value, row) in new[] { (.1, 1), (-.1, 2), (.5, 3), (.25, 4) })
            model.SetOperandValue(row, 0, value);
        var configured = model.Configurations[0];
        var rays = configured.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, .4, -.3, .55, false);
        using var trace = configured.SequentialRayTracer.Trace(rays, TraceRequest.FullHistory());
        Assert.True(trace.TryGetSample(0, 1, out var sample));
        Assert.Equal(1.5, sample.Position.X, 10);
        Assert.Equal(-1.625, sample.Position.Y, 10);
    }

    [Fact]
    public void ConfiguredApodizationUsesItsActualAmplitudeFactor()
    {
        var text = MultiConfigurationSystemOperandTests.ImportText + """

            APDT 0 1 1 0
            APDT 0 2 1 0
            APDF 0 1 .25 0
            APDF 0 2 .75 1
            """;
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(text);
        var factor = Assert.Single(imported.OperandRows!, r => r.Kind == MultiConfigurationOperandKind.ApodizationFactor);
        Assert.Equal(.25, factor.Read(imported.Configurations[0]));
        Assert.Equal(.75, factor.Read(imported.Configurations[1]));
        Assert.Equal(Math.Exp(-.5), imported.Configurations[0].Apodization!.Intensity(1, 0), 12);
        Assert.Equal(Math.Exp(-1.5), imported.Configurations[1].Apodization!.Intensity(1, 0), 12);
        Assert.Contains(imported.OperandVariables!, v => v.Operand == factor && v.ConfigurationIndex == 1);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(1, 2.8)]
    [InlineData(2, .2)]
    [InlineData(3, 50)]
    [InlineData(4, 10)]
    [InlineData(5, 10)]
    public void ConfiguredApertureTypeUsesItsActualUnitsAndFloatingStop(int nativeType, double expected)
    {
        var value = nativeType switch { 0 => 5, 1 => 2.8, 2 => .2, 3 => 99, _ => 10 };
        var text = MultiConfigurationSystemOperandTests.ImportText.Replace("UNIT MM", "UNIT CM")
            + $"\nSATP 0 2 {nativeType}\nAPER 0 2 {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(text);
        var row = Assert.Single(imported.OperandRows!, r => r.Kind == MultiConfigurationOperandKind.ApertureType);
        Assert.Equal(nativeType, row.Read(imported.Configurations[1]));
        Assert.Equal(expected, imported.Configurations[1].Aperture.Value, 12);
    }

    [Fact]
    public void FloatingStopToFNumberRetainsTheSourceUnitValue()
    {
        var text = MultiConfigurationSystemOperandTests.ImportText.Replace("UNIT MM", "UNIT CM")
            .Replace("ENPD 5", "FLOA") + "\nSATP 0 2 1";
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(text);
        Assert.Equal(50, imported.Configurations[0].Aperture.Value);
        Assert.Equal(5, imported.Configurations[1].Aperture.Value);
    }

    [Theory]
    [InlineData("SDRW", MultiConfigurationOperandKind.HideSurface)]
    [InlineData("SRTS", MultiConfigurationOperandKind.SkipRayDrawing)]
    public void SurfaceDrawingRowsKeepTheirSurfaceIdentityAndPhysicalTrace(string code, MultiConfigurationOperandKind kind)
    {
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(
            MultiConfigurationSystemOperandTests.ImportText + $"\n{code} 2 1 0\n{code} 2 2 1");
        var binding = Assert.Single(imported.OperandRows!, r => r.Kind == kind);
        Assert.Equal(2, binding.SurfaceNumber);
        Assert.Equal(1, binding.Read(imported.Configurations[1]));
        var row = new MultiConfigurationOperand(kind, 2);
        var model = new MultiConfiguration([Optic.CreateDemo(), Optic.CreateDemo()], operandRows: [row]);
        var optic = model.Configurations[0];
        var wave = optic.Wavelengths.First(w => w.IsPrimary).Micrometers;
        var rays = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, .2, .1, wave);
        using var before = optic.SequentialRayTracer.Trace(rays, TraceRequest.FullHistory());
        model.SetOperandValue(1, 0, 1);
        Assert.Equal(0, row.Read(model.Configurations[1]));
        using var after = optic.SequentialRayTracer.Trace(rays, TraceRequest.FullHistory());
        Assert.Equal(before.GetRaySamples(0), after.GetRaySamples(0));
        var scene = new Layout2DBuilder(optic).Build3D();
        if (kind == MultiConfigurationOperandKind.HideSurface)
            Assert.True(scene.Surfaces.Single(s => s.SurfaceNumber == 2).HideSurface);
        else
            Assert.All(scene.Rays, ray => Assert.DoesNotContain(ray.Segments, segment => segment.TargetSurfaceNumber == 2));
        model.SetOperandPickup(1, 1, 1, 0);
        Assert.Equal(1, row.Read(model.Configurations[1]));
        Assert.ThrowsAny<Exception>(() => model.SetOperandValue(1, 0, .5));
        Assert.Equal(1, row.Read(model.Configurations[0]));
        model.InsertSurface(1);
        Assert.Equal(3, Assert.Single(model.OperandRows).SurfaceNumber);
        Assert.Throws<InvalidOperationException>(() => model.RemoveSurface(3));
    }

    [Fact]
    public void TelecentricSettingsCannotOverrideAnApertureTypePickup()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.MultiConfiguration.Add();
        app.MultiConfiguration.ReplaceOperandRows([new(MultiConfigurationParameterKind.ApertureType, 0)], app.Events.Revision);
        app.MultiConfiguration.SetOperandPickup(1, 1, new(1, 0, 1, 0), app.Events.Revision);
        app.MultiConfiguration.Activate(1);
        var settings = app.Prescription.GetSystemSettings();
        var revision = app.Events.Revision;
        Assert.Throws<InvalidOperationException>(() => app.Prescription.UpdateSystemSettings(settings with
            { FieldDefinition = "物高", ObjectSpaceTelecentric = true }));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(settings, app.Prescription.GetSystemSettings());
    }

    [Theory]
    [InlineData(MultiConfigurationParameterKind.HideSurface)]
    [InlineData(MultiConfigurationParameterKind.SkipRayDrawing)]
    [InlineData(MultiConfigurationParameterKind.StopSurface)]
    public void SurfacePropertiesCannotOverrideControlledConfigurationCells(MultiConfigurationParameterKind kind)
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.MultiConfiguration.Add();
        app.MultiConfiguration.ReplaceOperandRows([new(kind, kind == MultiConfigurationParameterKind.StopSurface ? 0 : 2)], app.Events.Revision);
        app.MultiConfiguration.SetOperandPickup(1, 1, new(1, 0, 1, 0), app.Events.Revision);
        app.MultiConfiguration.Activate(1);
        var surface = app.Prescription.GetSurfaces()[2];
        var original = app.MultiConfiguration.GetOperandRows()[0].Values[1];
        var revision = app.Events.Revision;
        var drawing = surface.Drawing! with
        {
            HideSurface = kind == MultiConfigurationParameterKind.HideSurface,
            SkipRayDrawing = kind == MultiConfigurationParameterKind.SkipRayDrawing
        };
        var update = new SurfaceComponentUpdateDto(surface.GeometryKind, surface.ApertureKind, 1, 1, 0, 50,
            IsStop: kind == MultiConfigurationParameterKind.StopSurface ? true : null, Drawing: drawing);
        Assert.Throws<InvalidOperationException>(() => app.Prescription.UpdateSurfaceComponents(2, update));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(original, app.MultiConfiguration.GetOperandRows()[0].Values[1]);
        Assert.Equal(surface, app.Prescription.GetSurfaces()[2]);
    }

    [Fact]
    public async Task NewRowsRoundTripAndCannotMasqueradeAsAnOlderProject()
    {
        var path = Path.Combine(Path.GetTempPath(), "extended-mce-" + Guid.NewGuid().ToString("N") + ".staropt");
        using var app = WorkbenchApplication.Create("cooke");
        try
        {
            app.MultiConfiguration.Add();
            var cases = new (MultiConfigurationParameterKind Kind, int Target, double Value)[]
            {
                (MultiConfigurationParameterKind.VignetteDecenterX, 1, .1),
                (MultiConfigurationParameterKind.VignetteDecenterY, 1, .2),
                (MultiConfigurationParameterKind.VignetteCompressionX, 1, .3),
                (MultiConfigurationParameterKind.VignetteCompressionY, 1, .4),
                (MultiConfigurationParameterKind.PrimaryWavelength, 0, 3),
                (MultiConfigurationParameterKind.StopSurface, 0, 2),
                (MultiConfigurationParameterKind.FieldDefinition, 0, 1),
                (MultiConfigurationParameterKind.AfocalImageSpace, 0, 1),
                (MultiConfigurationParameterKind.ObjectSpaceTelecentric, 0, 1),
                (MultiConfigurationParameterKind.ApodizationType, 0, 1),
                (MultiConfigurationParameterKind.ApodizationFactor, 0, .5),
                (MultiConfigurationParameterKind.ApertureType, 0, 2),
                (MultiConfigurationParameterKind.HideSurface, 2, 1),
                (MultiConfigurationParameterKind.SkipRayDrawing, 2, 1)
            };
            app.MultiConfiguration.ReplaceOperandRows(cases.Select(c => new MultiConfigurationOperandBindingDto(c.Kind, c.Target)).ToArray(), app.Events.Revision);
            for (var i = 0; i < cases.Length; i++)
            {
                var before = app.MultiConfiguration.GetOperandRows()[i].Values[1];
                app.MultiConfiguration.SetOperandValue(i + 1, 1, cases[i].Value, app.Events.Revision);
                Assert.True(app.Documents.Undo());
                Assert.Equal(before, app.MultiConfiguration.GetOperandRows()[i].Values[1]);
                Assert.True(app.Documents.Redo());
                Assert.Equal(cases[i].Value, app.MultiConfiguration.GetOperandRows()[i].Values[1]);
            }
            app.MultiConfiguration.SetOperandVariable(11, 1, true, app.Events.Revision);
            app.MultiConfiguration.SetOperandPickup(14, 1, new(13, 1, 1, 0), app.Events.Revision);
            await app.Documents.SaveAsync(path);
            var restored = await StarOptProjectStore.LoadAsync(path);
            Assert.Equal(cases.Length, restored.OperandRows!.Count);
            for (var i = 0; i < cases.Length; i++)
            {
                Assert.Equal((int)cases[i].Kind, (int)restored.OperandRows[i].Kind);
                Assert.Equal(cases[i].Target, restored.OperandRows[i].SurfaceNumber);
                Assert.Equal(cases[i].Value, restored.OperandRows[i].Read(restored.Configurations[1]));
            }
            Assert.Equal(MultiConfigurationOperandKind.ApodizationFactor, Assert.Single(restored.OperandVariables!).Operand.Kind);
            Assert.Equal(MultiConfigurationOperandKind.SkipRayDrawing, Assert.Single(restored.OperandPickups!).Operand.Kind);
            var native = await File.ReadAllBytesAsync(path);
            using var source = new MemoryStream(native, 52, BinaryPrimitives.ReadInt32LittleEndian(native.AsSpan(16, 4)));
            using var inflater = new BrotliStream(source, CompressionMode.Decompress);
            var payload = JsonNode.Parse(inflater)!;
            Assert.Equal(38, payload["FormatVersion"]!.GetValue<int>());
            payload["FormatVersion"] = 37;
            var json = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString());
            using var compressed = new MemoryStream();
            using (var deflater = new BrotliStream(compressed, CompressionLevel.Optimal, true)) deflater.Write(json);
            var forged = new byte[52 + compressed.Length]; native.AsSpan(0, 52).CopyTo(forged);
            BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(12, 4), json.Length);
            BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(16, 4), (int)compressed.Length);
            SHA256.HashData(json).CopyTo(forged, 20); compressed.ToArray().CopyTo(forged, 52);
            await File.WriteAllBytesAsync(path, forged);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
    }
}
