using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.LensDfm;
using static OpticalSystemDesign.Core.LensDfm.LensManufacturabilityAnalyzer;

namespace OpticalSystemDesign.Tests;

public sealed class LensDfmTests
{
    internal static LensManufacturabilityInput Lens(double r1 = 26, double r2 = -26, double ct = 5, double d = 20, double ca = 18) =>
        new(new OpticalSurface { Number = 1, Material = "N-BK7", Radius = r1, Thickness = ct, SemiDiameter = ca / 2, MechanicalSemiDiameter = d / 2 },
            new OpticalSurface { Number = 2, Radius = r2, SemiDiameter = ca / 2, MechanicalSemiDiameter = d / 2 });

    internal static DfmCheck Check(LensManufacturabilityResult r, string id) => Assert.Single(r.Checks, c => c.RuleId == id);

    [Fact]
    public void ClearFinishedAndStockDiametersStayDistinct()
    {
        var result = AnalyzeLens(Lens());
        var g = result.Geometry!;
        Assert.Equal(1, g.EdgeThickness, 12);
        Assert.Equal(0.57099957, g.ProcessEdgeThickness!.Value, 8);
        Assert.Equal(1.78524367, g.FrontClearThickness, 8);
        Assert.Equal(4, g.CenterAspect);
        Assert.Equal(47, Check(result, "CenterDistance").Value);
        Assert.Equal(1.38461538, Check(result, "Karow").Value!.Value, 8);
        Assert.True(Check(result, "Karow").Estimated);
        Assert.Equal("Normal", Check(result, "EdgeThickness").Band);
        Assert.Equal(DfmStatus.Warning, Check(result, "ProcessEdge").Status);
        Assert.True(Check(result, "ProcessEdge").Estimated);
        Assert.Equal(0.70531333, Check(result, "AllowanceAtLimit").Value!.Value, 8);
        Assert.Equal(0.12900043, Check(result, "RequiredCenterIncrease").Value!.Value, 8);
        Assert.False(result.Assessment.HardFailure);
    }

    [Fact]
    public void MeniscusIsNearConcentricAndBellChuckRiskIsNotAHardFailure()
    {
        var r = AnalyzeLens(Lens(25.3, 20));
        Assert.Equal(5.619328, r.Geometry!.EdgeThickness, 6);
        Assert.Equal(0.3, Check(r, "CenterDistance").Value!.Value, 10);
        Assert.Equal(0.188538, Check(r, "Karow").Value!.Value, 6);
        Assert.Equal(DfmStatus.HighRisk, Check(r, "Karow").Status);
        Assert.Equal(11.459113, r.Checks.Single(c => c.Unit == "arcmin").Value!.Value, 6);
        Assert.Equal("C", r.Assessment.Grade);
        Assert.False(r.Assessment.HardFailure);
    }

    [Fact]
    public void ThinBiconcaveLensHasMinimumAtVertex()
    {
        var r = AnalyzeLens(Lens(-15, 20, 1.5, 18, 16));
        Assert.Equal(0, r.Geometry!.Minimum.Radius);
        Assert.Equal(12, Check(r, "CenterAspect").Value);
        Assert.Equal(DfmStatus.Critical, Check(r, "CenterAspect").Status);
        Assert.False(r.Assessment.HardFailure);
    }

    [Theory]
    [InlineData(0, 35)]
    [InlineData(0, -35)]
    [InlineData(-35, 0)]
    [InlineData(35, 0)]
    public void FlatHasNoWeakCurvatureOrSphereCenter(double front, double back)
    {
        var r = AnalyzeLens(Lens(front, back));
        Assert.Equal(0, r.Surfaces.Single(f => f.SignedRadius == null).EdgeSag);
        Assert.Equal(DfmStatus.NotApplicable, Check(r, "CenterDistance").Status);
        Assert.DoesNotContain(r.Checks, c => c.RuleId == "WeakCurvature");
        Assert.Equal(18.0 / 35, Check(r, "Karow").Value!.Value, 12);
    }

    [Fact]
    public void HemisphereHasVerticalTangentAndSeparateInvalidAllowance()
    {
        var lens = Lens(10, 0, 14);
        var r = AnalyzeLens(lens);
        Assert.Equal(90, r.Surfaces[0].MaxAngleDegrees, 10);
        Assert.Null(r.Surfaces[0].MaxSlope);
        Assert.Equal(200 * Math.PI, r.Surfaces[0].Area, 8);
        Assert.Null(r.Geometry!.ProcessEdgeThickness);
        Assert.Equal(DfmStatus.Invalid, Check(r, "ProcessDomain").Status);
        Assert.Equal(DfmStatus.Pass, Check(r, "FinishedGeometry").Status);
        Assert.False(AnalyzeLens(lens with { Allowance = 0 }).Assessment.HardFailure);
        Assert.DoesNotContain("Infinity", DfmExport.ToJson(r));
        var close = AnalyzeLens(Lens(10.000001, 0, 14) with { Allowance = 0 });
        Assert.InRange(close.Surfaces[0].MaxAngleDegrees, 89.9, 90);
    }

    [Fact]
    public void InvalidFinishedGeometryAndConicDomainAreRejected()
    {
        var input = Lens(9.99, 0, 14);
        Assert.Equal(DfmStatus.Invalid, Check(AnalyzeLens(input), "FinishedDomain").Status);
        input.Front.Geometry = new EvenAsphereGeometry(11, 1, [0, 1e-7]);
        Assert.Null(AnalyzeLens(input).Geometry);
        Assert.True(AnalyzeLens(Lens(ct: 0)).Assessment.HardFailure);
        Assert.True(AnalyzeLens(Lens(ca: 21)).Assessment.HardFailure);
        Assert.True(AnalyzeLens(Lens() with { Diameter = double.NaN }).Assessment.HardFailure);
    }

    [Theory]
    [InlineData(4.4, -0.1)]
    [InlineData(4, 0)]
    [InlineData(4.00000001, -0.0000000025)]
    public void FindsInternalAnnulusAndTangencyBetweenGridSamples(double factor, double minimum)
    {
        var input = Lens(0, 0, 1);
        input.Back.Geometry = new EvenAsphereGeometry(0, 0, [-factor / 100, factor / 10000]);
        var r = AnalyzeLens(input);
        var g = r.Geometry!;
        Assert.Equal(1, g.EdgeThickness, 10);
        Assert.Equal(minimum, g.Minimum.Thickness, 10);
        Assert.Equal(Math.Sqrt(50), g.Minimum.Radius, 8);
        Assert.Equal(DfmStatus.Invalid, Check(r, "FinishedIntersection").Status);
        Assert.NotEmpty(g.Intersections);
        Assert.True(double.IsFinite(r.Assessment.Penalty));
        Assert.True(AnalyzeLens(input, DfmConfig.Load() with { Mode = DfmMode.Fast }).Assessment.HardFailure);
    }

    [Fact]
    public void ExactlyConcentricDoesNotInferAxis()
    {
        var r = AnalyzeLens(Lens(25, 20));
        Assert.Equal(0, Check(r, "Concentric").Value);
        Assert.Equal(DfmStatus.NotApplicable, Check(r, "AxisSensitivity").Status);
    }

    [Fact]
    public void LargeRadiusRetainsNonzeroSag()
    {
        var r = AnalyzeLens(Lens(1e14, 0));
        Assert.InRange(r.Surfaces[0].EdgeSag, 4.999999e-13, 5.000001e-13);
        Assert.Equal(1, Check(r, "WeakCurvature").SurfaceNumber);
    }

    [Fact]
    public void MissingPropertiesDoNotSuppressGeometryOrPretendSuccess()
    {
        var r = AnalyzeLens(Lens());
        Assert.NotNull(r.Geometry);
        Assert.Equal(DfmStatus.Unknown, Check(r, "Properties").Status);
        Assert.All(r.Checks.Where(c => c.RuleId is "MachiningDiameter" or "TestObjectives" or "Bevel"),
            c => Assert.Equal(DfmStatus.Unknown, c.Status));
        Assert.True(r.Assessment.Preliminary);
        var noDiameter = AnalyzeLens(new(new() { Radius = 24 }, new() { Radius = -30 }));
        Assert.Equal(DfmStatus.Unknown, Check(noDiameter, "MechanicalDiameter").Status);
        Assert.Null(noDiameter.Assessment.Grade);
    }

    [Fact]
    public void EachBandUsesItsSpecifiedInclusiveBoundary()
    {
        foreach (var rule in DfmConfig.Load().Rules.Values.Where(x => x.Boundaries != null))
            for (var i = 0; i < rule.Boundaries!.Length; i++)
            {
                var x = rule.Boundaries[i];
                Assert.Equal(rule.Ratings![i], rule.Rate(double.BitDecrement(x)));
                Assert.Equal(rule.Ratings[i + 1], rule.Rate(double.BitIncrement(x)));
                Assert.Equal(rule.Ratings[rule.Lower.HasValue ? i + 1 : i], rule.Rate(x));
            }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void AsphereInflectionAndFitAreIndependentOfVertexRadius(bool area, bool free)
    {
        var lens = Lens(0, 0);
        lens.Front.Geometry = new EvenAsphereGeometry(0, 0, [-0.01, 0.0001]);
        var config = DfmConfig.Load() with { AreaWeighted = area, FreeVertex = free };
        var r = AnalyzeLens(lens, config);
        var s = r.Surfaces[0];
        Assert.Equal(Math.Sqrt(0.02 / 0.0012), Assert.Single(s.Inflections), 8);
        Assert.Equal(Math.Sqrt(50), Assert.Single(s.TurningPoints), 8);
        Assert.True(s.MinConcaveRadius > 0 && s.MinConvexRadius > 0);
        Assert.True(s.Fit!.PV > 0 && s.Fit.MaximumSlope > 0);
        Assert.Equal(area, s.Fit.AreaWeighted);
        if (!free) Assert.Equal(0, s.Fit.VertexOffset);
        Assert.Equal(DfmStatus.NotApplicable, Check(r, "Karow").Status);
        Assert.Equal(DfmStatus.Unsupported, Check(r, "AsphereInspection").Status);
    }

    [Fact]
    public void ReversalPreservesGeometryAndCentration()
    {
        var one = AnalyzeLens(Lens(25.3, 20));
        var two = AnalyzeLens(Lens(-20, -25.3));
        Assert.Equal(one.Geometry!.Minimum.Thickness, two.Geometry!.Minimum.Thickness, 12);
        Assert.Equal(one.Geometry.EdgeThickness, two.Geometry.EdgeThickness, 12);
        Assert.Equal(one.Geometry.CenterAspect, two.Geometry.CenterAspect);
        foreach (var key in new[] { "Karow", "CenterDistance", "MinimumMaterialAngle" })
            Assert.Equal(Check(one, key).Value, Check(two, key).Value);
    }

    [Fact]
    public void BatchPreservesCementedPiecesIdentifiersUnitsAndPrescription()
    {
        var optic = new Optic("DFM");
        var input = Lens();
        input.Back.Material = "F2";
        input.Back.Thickness = 4;
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity }, input.Front, input.Back,
            new() { Radius = -40, MechanicalSemiDiameter = 10, SemiDiameter = 9 }, new()]);
        var mm = AnalyzeAllLenses(optic);
        Assert.Equal(2, mm.Count);
        Assert.Equal(mm[0].BackNumber, mm[1].FrontNumber);
        Assert.Equal("F2", mm[1].Material);
        Assert.Equal(2, mm[1].LensNumber);
        Assert.NotEqual(mm[0].ObjectId, mm[1].ObjectId);
        foreach (var unit in Enum.GetValues<LensLengthUnit>())
        {
            optic.LensLengthUnit = unit;
            var results = AnalyzeAllLenses(optic, configure: l => l with { Diameter = 20 / unit.Millimeters() * unit.Millimeters() });
            Assert.Equal(1, results[0].Geometry!.EdgeThickness, 10);
            Assert.Equal(26, optic.SurfaceGroup.Items[1].Radius);
            Assert.Equal(unit, optic.LensLengthUnit);
        }
        Assert.Equal(2, JsonDocument.Parse(DfmExport.ToJson(mm)).RootElement.GetArrayLength());
        Assert.Contains("ProcessEdge", DfmExport.ToCsv(mm));
    }

    [Fact]
    public void UnmodelledFacesAndDecentersNeverBecomeSpheres()
    {
        var lens = Lens();
        lens.Front.Geometry = new ToroidalGeometry(26, 28);
        Assert.Equal(DfmStatus.Unsupported, Check(AnalyzeLens(lens), "SurfaceType").Status);
        lens = Lens();
        lens.Back.CoordinateSystem = new CoordinateSystem(new(0.1, 0, 0));
        Assert.Null(AnalyzeSurface(lens.Back).Geometry);
        Assert.Null(AnalyzeLens(lens).Geometry);
    }
}
