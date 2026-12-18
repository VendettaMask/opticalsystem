using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialLensRimTests
{
    internal const string Prescription = "MODE NSC\nUNIT MM X W\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n"
        + "NSOH NSC_SRAY 0 0\nNSOP 0 0 -10 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSOD 9 0\n"
        + "NSOH NSC_SLEN 0 0\nNSOP 0 0 0 0 0 0 Air\nNSOD 1 50\nNSOD 2 0\nNSOD 3 4\nNSOD 4 6\nNSOD 5 10\nNSOD 6 -40\nNSOD 7 0\nNSOD 8 3\nNSOD 9 5\n"
        + "NSOH NSC_DETE 0 0\nNSOP 0 0 20 0 0 0 ABSORB\nNSOD 1 10\nNSOD 2 10\nNSOD 3 4\nNSOD 4 4\n";
    private static StandardLensParameters Lens => new(50, -40, 0, 0, 10, 6, "Air", 4, 3) { BackMechanicalRadius = 5 };
    private static NonSequentialDocument Scene(StandardLensParameters? lens = null) => new("lens rim control", [new("green", 550, 1, true)],
        [NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with { LocalCoordinateSystem=new(new(0, 0, -10)) },
            NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Parameters=lens ?? Lens }]);

    [Theory]
    [InlineData(2, 1, 2)]
    [InlineData(3.5, 1, 5)]
    [InlineData(4.5, 4, 5)]
    [InlineData(5.5, 4, 3)]
    public void RaysMeetCurvedCapsFlatShouldersAndTheTaperAtTheirAnalyticalLocations(double x, int firstFace, int lastFace)
    {
        var doc = Scene(); var source = doc.Objects[0];
        doc.Replace(source.Id, source with { LocalCoordinateSystem = new(new(x, 0, -10)) });
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SplitFresnelRays: false));
        var hits = trace.Branches.Single().Segments.Where(s => s.ObjectId == doc.Objects[1].Id).ToArray();
        Assert.Equal(2, hits.Length); Assert.Equal(firstFace, hits[0].FaceNumber); Assert.Equal(lastFace, hits[1].FaceNumber);
        var z1 = new StandardGeometry(50).Sag(Math.Min(x, 4), 0);
        var z2 = 10 + new StandardGeometry(-40).Sag(Math.Min(x, 3), 0);
        Assert.Equal(z1, hits[0].End.Z, 9);
        if (lastFace == 3)
        {
            z2 = z1 + (6 - x) * (z2 - z1);
            Assert.True(hits[1].SurfaceNormal.Z > .05);
        }
        Assert.Equal(z2, hits[1].End.Z, 9);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void SideEntryUsesBothMechanicalRadiiForBoundsIntersectionAndNormal(double rearRadius)
    {
        var lens = Lens with { BackMechanicalRadius = rearRadius };
        var z1 = new StandardGeometry(50).Sag(4, 0); var z2 = 10 + new StandardGeometry(-40).Sag(3, 0);
        var z = (z1 + z2) / 2; var radius = (6 + rearRadius) / 2;
        var doc = Scene(lens); var source = doc.Objects[0];
        doc.Replace(source.Id, source with { LocalCoordinateSystem = new(new(-20, 0, z)), Parameters = new SourceRayParameters(LocalDirection: new(1, 0, 0)) });
        var hits = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SplitFresnelRays: false)).Branches.Single().Segments
            .Where(s => s.ObjectId == doc.Objects[1].Id).ToArray();
        Assert.Equal(2, hits.Length); Assert.All(hits, s => Assert.Equal(3, s.FaceNumber));
        Assert.Equal(-radius, hits[0].End.X, 10); Assert.Equal(radius, hits[1].End.X, 10);
        var slope = (rearRadius - 6) / (z2 - z1);
        var expected = new Vector3D(-1, 0, -slope); expected /= expected.Length;
        Assert.InRange((hits[0].SurfaceNormal - expected).Length, 0, 1e-11);
    }

    [Fact]
    public void DisplayUsesFlatAnnuliAndBothFullRims()
    {
        var doc = Scene(); var faces = NonSequentialDisplayGeometry.LocalFaces(doc, doc.Objects[1]);
        var z1 = new StandardGeometry(50).Sag(4, 0); var z2 = 10 + new StandardGeometry(-40).Sag(3, 0);
        var points = faces.SelectMany(f => f).ToArray();
        Assert.Contains(points, p => Math.Abs(p.X - 6) < 1e-10 && Math.Abs(p.Z - z1) < 1e-10);
        Assert.Contains(points, p => Math.Abs(p.X - 5) < 1e-10 && Math.Abs(p.Z - z2) < 1e-10);
        Assert.All(points.Where(p => p.Z < 1 && Math.Sqrt(p.X * p.X + p.Y * p.Y) > 4.00001), p => Assert.Equal(z1, p.Z, 12));
    }

    [Fact]
    public void TaperIntersectionsWithTheCurvedCapAreRejectedEvenWhenTheTwoFacesDoNotOverlap()
    {
        var lens = new StandardLensParameters(-1, 0, -1, 0, 2, 10, "Air", 9, 1) { BackMechanicalRadius = 1 };
        Assert.Contains("侧壁", Assert.Throws<InvalidDataException>(() => Scene(lens)).Message);
    }

    [Fact]
    public void HighSagCapsRemainInsideTheAccelerationBounds()
    {
        var doc = Scene(new(0, 1, 0, -1, 100, 10, "Air")); var source = doc.Objects[0];
        doc.Replace(source.Id, source with { LocalCoordinateSystem = new(new(-20, 0, 145)), Parameters = new SourceRayParameters(LocalDirection: new(1, 0, 0)) });
        var hits = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SplitFresnelRays: false)).Branches.Single().Segments
            .Where(s => s.ObjectId == doc.Objects[1].Id).ToArray();
        Assert.Equal(4, hits.Length); Assert.Equal(3, hits[0].FaceNumber); Assert.Equal(-10, hits[0].End.X, 10);
        Assert.Equal(-Math.Sqrt(90), hits[1].End.X, 9); Assert.Equal(2, hits[1].FaceNumber);
    }

    [Fact]
    public void MechanicalRadiusParticipatesInSceneIdentityAndNullDefaultsRemainCanonical()
    {
        var first = Scene(); var other = first.Clone(); var lens = other.Objects[1];
        other.Replace(lens.Id, lens with { Parameters = Lens with { BackMechanicalRadius = 8 } });
        Assert.NotEqual(NonSequentialSceneHasher.Compute(first), NonSequentialSceneHasher.Compute(other));
        var json = System.Text.Json.JsonSerializer.Serialize<NonSequentialObjectParameters>(Lens with { BackMechanicalRadius = null });
        Assert.DoesNotContain("BackMechanicalRadius", json);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("domain")]
    [InlineData("thickness")]
    [InlineData("negative")]
    [InlineData("nan")]
    public void InvalidMechanicalGeometryIsRejectedBeforeTracing(string failure)
    {
        var lens = failure switch
        {
            "clear" => Lens with { BackMechanicalRadius = 2 },
            "domain" => Lens with { FrontRadiusMillimeters = 2 },
            "thickness" => Lens with { CenterThicknessMillimeters = .01 },
            "negative" => Lens with { BackMechanicalRadius = -1 },
            _ => Lens with { BackMechanicalRadius = double.NaN }
        };
        Assert.Throws<InvalidDataException>(() => Scene(lens));
    }

    [Fact]
    public void NativeLensMapsItsFourIndependentRadiiAndRetainsTheOriginalPsfMode()
    {
        var result = ZemaxNonSequentialReader.Parse(Prescription);
        Assert.True(result.CanApply, string.Join("\n", result.Diagnostics));
        var p = Assert.IsType<StandardLensParameters>(result.Document!.Objects[1].Parameters);
        Assert.Equal(6, p.SemiDiameterMillimeters); Assert.Equal(5, p.BackMechanicalRadius);
        Assert.Equal(4, p.FrontClearRadius); Assert.Equal(3, p.BackClearRadius);
        var file = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath ==
            "Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX").FilePath;
        var original = ZemaxNonSequentialReader.Read(file);
        Assert.True(original.CanApply, string.Join("\n", original.Diagnostics));
        Assert.DoesNotContain(original.Diagnostics, d => d.Code == "ObjectDefinition");
        var third = Assert.IsType<StandardLensParameters>(original.Objects[3].MappedObject!.Parameters);
        Assert.Equal(5.376996176106, third.BackMechanicalRadius!.Value, 11);
        Assert.Equal(5.304055832163, third.FrontClearRadius!.Value, 11);
        Assert.Equal(1, ((DetectorRectangleParameters)original.Document!.Objects[5].Parameters).PsfWavelengthNumber);
        Assert.DoesNotContain(original.Diagnostics, d => d.Blocking);
    }

    [Fact]
    public async Task IndependentRadiiSurviveApplicationEditsUndoAndVersionedProjectReopen()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var input = files.Path("rim.zmx"); await File.WriteAllTextAsync(input, Prescription);
        using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(input);
        var lens = app.NonSequential.GetDocument().Objects[1]; var p = Assert.IsType<Dto.StandardLensParameters>(lens.Parameters);
        Assert.Equal(5, p.BackMechanicalRadius);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(lens) with { Parameters = p with { BackMechanicalRadius = 7 } });
        Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo());
        var path = files.Path("rim.staropt"); await app.Documents.SaveAsync(path);
        // A standalone native rim only requires v43. The imported source also
        // carries the Zemax positive-time convention and requires v62.
        var standalone = files.Path("rim-without-imported-source.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: Scene()), standalone);
        NonSequentialGaussianScatteringTests.RejectDowngrade(standalone, 43);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        await app.Documents.OpenAsync(path);
        var loaded = Assert.IsType<Dto.StandardLensParameters>(app.NonSequential.GetDocument().Objects[1].Parameters);
        Assert.Equal(7, loaded.BackMechanicalRadius); Assert.Equal(4, loaded.FrontClearRadius); Assert.Equal(3, loaded.BackClearRadius);
        var doc = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.True(new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single().TotalPowerWatts > .999);
    }
}
