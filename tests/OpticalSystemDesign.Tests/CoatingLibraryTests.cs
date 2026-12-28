using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.CoatingDesign.Engine;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;

namespace OpticalSystemDesign.Tests;

public sealed class CoatingLibraryTests
{
    internal static string Examples => Path.Combine(ExampleDirectories.Sequential, "Coatings");

    [Fact]
    public void EveryPortableAndLaboratoryCoatingMatchesTheSurfaceReader()
    {
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var entries = new CoatingLibrary(temp.Path("library"), Examples).Catalog(null, [], []);
        Assert.Equal(6, entries.Count(e => e.Source == CoatingSource.Example));
        Assert.Equal(5, entries.Count(e => e.Source == CoatingSource.Laboratory));
        foreach (var entry in entries)
        {
            var d = entry.Open();
            var options = d.Defaults;
            var probe = d.CenterNm;
            var data = d.Sample(options, probe, []).Spectrum;
            var sample = data.Average.Single(p => p.WavelengthNanometers == probe);
            var ts = data.S.Single(p => p.WavelengthNanometers == probe).Power.Transmittance;
            var tp = data.P.Single(p => p.WavelengthNanometers == probe).Power.Transmittance;
            Assert.Equal((ts + tp) / 2, sample.Power.Transmittance, 10);
            Assert.Equal(1, sample.Power.Reflectance + sample.Power.Transmittance + sample.Power.Absorptance, 10);
            if (entry.Source == CoatingSource.Example)
            {
                var reference = DesignService.ReadSurfaceResponse(entry.Location, options.MinimumNm, options.MaximumNm);
                Assert.Equal(reference.Power(probe, options.AnglesDegrees[0], ThinFilmPolarization.S).Transmittance, ts, 12);
            }
            else
            {
                var lab = new DesignService().EvaluateAnalysisDisplay(d.Design!, options);
                Assert.Equal(lab[0].Spectrum.P[0].Power.Transmittance, data.P[0].Power.Transmittance, 12);
                Assert.Equal(d.Design!.Layers.Length, d.Films.Length);
            }
        }
    }

    [Fact]
    public void ImportedTablesRespectAngleRangeAndNamedProjectPrecedence()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var library = new CoatingLibrary(files.Path("library"), Examples);
        var input = files.Path("FP.coating.json");
        File.WriteAllText(input, """
        {"Format":"CoatingLab.PowerSpectrum","Version":1,"Name":"Custom","AngleDegrees":15,"Rows":[
        {"WavelengthNm":450,"Rs":0.2,"Rp":0.1,"Ts":0.4,"Tp":0.5},
        {"WavelengthNm":650,"Rs":0.1,"Rp":0.1,"Ts":0.8,"Tp":0.7}]}
        """);
        var path = library.Import(input);
        Assert.Throws<IOException>(() => library.Import(input));
        var reference = new ProjectCoating("s1", "FP", "S1", "", Reference: "FP");
        var project = files.Path("design.zmx");
        var initial = library.Catalog(project, [reference], []);
        Assert.Equal("FP", initial[0].Open().Name);
        var imported = initial.Single(e => e.Id == path).Open();
        var data = imported.Sample(imported.Defaults, 550, [430, 512.33, 660]).Spectrum;
        var view = Modules.CoatingPresentation.AnalysisPlot([new(15, data)]);
        var csv = App.Panels.CoatingLibraryPanel.BuildTable(view, imported, default).Delimited(',').Split(Environment.NewLine);
        Assert.EndsWith("angle_deg,is_source_sample", csv[0]);
        Assert.EndsWith(",15,1", csv[1]);
        Assert.EndsWith(",15,0", csv[3]);
        Assert.Equal(60, double.Parse(csv[3].Split(',')[1], System.Globalization.CultureInfo.InvariantCulture), 10);
        Assert.Equal(new[] { 450d, 512.33, 550, 650 }, data.S.Select(r => r.WavelengthNanometers));
        Assert.Equal(.6, data.Average[2].Power.Transmittance, 12);
        Assert.Equal(.275, data.Average[2].Power.Absorptance, 12);
        Assert.Throws<ArgumentException>(() => imported.Sample(imported.Defaults, 440, []));
        Assert.Throws<ArgumentException>(() => imported.Sample(imported.Defaults with { AnglesDegrees = [10] }, 500, []));
        Directory.CreateDirectory(files.Path("Coatings"));
        File.Copy(input, files.Path("Coatings/FP.coating.json"));
        Assert.Equal("Custom", library.Catalog(project, [reference], [])[0].Open().Name);
        File.WriteAllText(files.Path("broken.coating.json"), File.ReadAllText(input).Replace("0.8", "1.8"));
        Assert.Throws<InvalidDataException>(() => library.Import(files.Path("broken.coating.json")));
        Assert.Single(Directory.GetFiles(library.DirectoryPath));
    }

    [Fact]
    public async Task ActiveSurfaceReferencesAndNscDiscreteFacesAreReadWithoutModifyingTheProject()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var library = new CoatingLibrary(files.Path("library"), Examples);
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(SequentialExampleCatalog.Examples.Single(e => e.Name == "Etalon").FilePath);
        var seq = app.Prescription.CaptureCoatings(OpticalWorkbenchMode.Sequential);
        var entry = library.Catalog(app.Documents.CurrentPath, seq.Entries, seq.WavelengthsNm).First(e => e.Source == CoatingSource.Project);
        Assert.Equal("ETALON", entry.Open().Name);
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var id = app.NonSequential.AddObject(NonSequentialObjectKind.Box);
        var waves = app.NonSequential.GetDocument().Wavelengths.Select(w => w.Nanometers).Distinct().Order().ToArray();
        var box = new BoxParameters(10, 10, 1, "N-BK7", NonSequentialSurfaceBehavior.Refractive)
        {
            SpectralCoating = new("Dichroic", 1, waves.Select(w => new Core.NonSequential.NonSequentialSpectralTransmission(w, .73)).ToArray())
        };
        app.NonSequential.UpdateObject(new(id, true, true, NonSequentialObjectKind.Box, "Filter",
            null, null, 0, 0, 0, 0, 0, 0, box));
        var revision = app.Events.Revision;
        var assigned = app.Prescription.CaptureCoatings(OpticalWorkbenchMode.NonSequential);
        var filter = library.Catalog(null, assigned.Entries, waves).First(e => e.Name == "Dichroic").Open();
        var spectrum = filter.Sample(filter.Defaults, waves[0], [413.37]);
        Assert.True(filter.Discrete);
        Assert.Equal(waves, spectrum.Spectrum.Average.Select(s => s.WavelengthNanometers));
        Assert.Equal(.73, spectrum.Spectrum.Average[0].Power.Transmittance);
        Assert.Equal(0, spectrum.Spectrum.Average[0].Power.Absorptance);
        Assert.Throws<NotSupportedException>(() => filter.Sample(filter.Defaults, waves[^1] + 10, waves));
        Assert.Equal(revision, app.Events.Revision);
    }

    [Fact]
    public void SequentialCoatingSnapshotPreservesLayerEditsAndPolarization()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("cooke");
        var library = new CoatingLibrary(files.Path("library"), Examples);
        app.Prescription.UpdateCoatingLayers(1, [new("N-BK7", 80, 1.25, .2, .01)], app.Events.Revision);
        var snapshot = app.Prescription.CaptureCoatings(OpticalWorkbenchMode.Sequential);
        var d = library.Catalog(null, snapshot.Entries, snapshot.WavelengthsNm)[0].Open();
        Assert.Equal(100, Assert.Single(d.Films).ThicknessNm);
        Assert.Equal(.2, d.Films[0].IndexOffset);
        var grid = d.Defaults with { AnglesDegrees = [43] };
        var old = d.Sample(grid, 512.123, snapshot.WavelengthsNm).Spectrum;
        var probe = Array.FindIndex(old.S, s => s.WavelengthNanometers == 512.123);
        Assert.NotEqual(old.S[probe].Power.Transmittance, old.P[probe].Power.Transmittance);
        Assert.True(old.Average[probe].Power.Absorptance > 0);
        app.Prescription.UpdateCoatingLayers(1, [], app.Events.Revision);
        Assert.Equal(old.S[probe], d.Sample(grid, 512.123, snapshot.WavelengthsNm).Spectrum.S[probe]);
        Assert.Empty(app.Prescription.CaptureCoatings(OpticalWorkbenchMode.Sequential).Entries);
    }

    [Fact]
    public void NscStandardLensUsesTheCoatedFaceAndRealOpticalThickness()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var kind = NonSequentialObjectKind.StandardLens;
        var id = app.NonSequential.AddObject(kind);
        var lens = new StandardLensParameters(50, -50, 0, 0, 5, 8, "N-BK7")
        {
            LayeredCoating = new(1, "AR", 550, [new("MgF2", .25, [new(400, 1.4), new(700, 1.35)])]),
            IdealCoatings = new([new(2, .93)])
        };
        app.NonSequential.UpdateObject(new(id, true, true, kind, "Lens", null, null, 0, 0, 0, 0, 0, 0, lens));
        var snapshot = app.Prescription.CaptureCoatings(OpticalWorkbenchMode.NonSequential);
        var library = new CoatingLibrary(files.Path("library"), Examples);
        var entries = library.Catalog(null, snapshot.Entries, snapshot.WavelengthsNm);
        var ar = entries.Single(e => e.Name == "AR").Open();
        Assert.Equal(100, Assert.Single(ar.Films).ThicknessNm, 10);
        var power = ar.Sample(ar.Defaults, 550, []).Spectrum.Average.Single(s => s.WavelengthNanometers == 550).Power;
        Assert.InRange(power.Transmittance, .98, 1);
        Assert.Equal(0, power.Absorptance, 10);
        var ideal = entries.Single(e => e.Location.EndsWith("F2")).Open();
        Assert.Equal(.93, ideal.Sample(ideal.Defaults, 500, []).Spectrum.Average[0].Power.Transmittance);
    }

    [Fact]
    public void OpaqueAndInvalidSimpleModelsNeverImplySpuriousTransmissionOrAbsorption()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var library = new CoatingLibrary(files.Path("library"), Examples);
        var surface = PolarizationAnalysisIntegrationTests.Plate().SurfaceGroup.Items[1];
        surface.IsReflective = true;
        ProjectCoating mirror = new("s1", "Al", "S1", "", () => SurfaceCoatingAnalysis.FromSurface(surface));
        var d = library.Catalog(null, [mirror], [])[0].Open();
        var power = d.Sample(d.Defaults, 550, []).Spectrum.Average[0].Power;
        Assert.Equal(0, power.Transmittance);
        Assert.Equal(1 - power.Reflectance, power.Absorptance, 12);
        surface.CoatingModel = new SimpleCoatingModel(.8, .5);
        d = library.Catalog(null, [mirror], [])[0].Open();
        Assert.Throws<InvalidDataException>(() => d.Sample(d.Defaults, 550, []));
    }
}
