using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.LensDfm;
using static OpticalSystemDesign.Core.LensDfm.LensManufacturabilityAnalyzer;
using static OpticalSystemDesign.Tests.LensDfmTests;

namespace OpticalSystemDesign.Tests;

public sealed class LensDfmProcessTests
{
    [Fact]
    public void NativeDemoRequiresConfirmedDiametersAndRetainsOriginalRows()
    {
        var optic = Core.Optic.CreateDemo();
        var original = optic.SurfaceGroup.Items.Select(s => (s.Number, s.Thickness, s.Geometry, s.MechanicalSemiDiameterOverride)).ToArray();
        var missing = AnalyzeAllLenses(optic);
        Assert.Equal(2, missing.Count);
        Assert.All(missing, r => Assert.Equal(DfmStatus.Unknown, Check(r, "MechanicalDiameter").Status));
        var results = AnalyzeAllLenses(optic, configure: lens => lens with { Diameter = lens.LensNumber == 1 ? 27 : 23 });
        Assert.Equal(new[] { 2, 4 }, results.Select(r => r.FrontNumber));
        Assert.All(results, r => Assert.NotNull(r.Geometry));
        Assert.Equal(original, optic.SurfaceGroup.Items.Select(s => (s.Number, s.Thickness, s.Geometry, s.MechanicalSemiDiameterOverride)));
    }

    [Fact]
    public void FastModeRetainsTheoreticalInspectionPenaltyAndDistinctClearNA()
    {
        var cfg = DfmConfig.Load();
        cfg.Rules["TestNA"] = new(Upper: 0.3, Scale: 0.1);
        var lens = Lens() with { First = new() { TestDiameter = 19 } };
        var full = AnalyzeLens(lens, cfg);
        var fast = AnalyzeLens(lens, cfg with { Mode = DfmMode.Fast });
        Assert.Equal(full.Assessment.Penalty, fast.Assessment.Penalty, 10);
        Assert.Equal(18d / 52, fast.Checks.First(c => c.RuleId == "ClearTestNA").Value!.Value, 10);
        Assert.Equal(19d / 52, fast.Checks.First(c => c.RuleId == "TestNA").Value!.Value, 10);
        Assert.Equal(2, fast.Checks.Count(c => c.RuleId == "TestNA" && c.Penalty > 0));
        Assert.DoesNotContain(fast.Checks, c => c.RuleId == "Candidate");
    }

    [Fact]
    public void ExternalProfileDoesNotLeakIntoBundledDefaults()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {
                  "Defaults":{"Version":"test","Source":"Fixture","Scope":"Unit test","Allowance":0,
                    "WeakSag":0.1,"CenterOffset":0.001,"HardPenalty":100,"Rules":{"EdgeThickness":{"Lower":1}}},
                  "Profiles":{"Vendor":{"Rules":{"EdgeThickness":{"Lower":1.2,"Scale":0.2}},
                    "Capability":{"Class":"HighPrecision","Source":"Fixture","MaximumDiameter":19.99}}}
                }
                """);
            var cfg = DfmConfig.Load("Vendor", path);
            var r = AnalyzeLens(Lens(), cfg);
            Assert.Equal(1, Check(r, "EdgeThickness").Penalty, 10);
            Assert.True(r.Assessment.HardFailure);
            Assert.Equal(DfmStatus.Pass, Check(AnalyzeLens(Lens()), "EdgeThickness").Status);
            Assert.Equal(1, DfmConfig.Load().Allowance);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SphereRepresentedAsAnAsphereIsRecoveredByLeastSquares()
    {
        var input = Lens();
        input.Front.Geometry = new EvenAsphereGeometry(26, 0, [0, 0]);
        var fit = AnalyzeLens(input).Surfaces[0].Fit!;
        Assert.Equal(26, fit.Radius!.Value, 8);
        Assert.InRange(fit.Rms, 0, 1e-11);
        Assert.InRange(fit.MaximumAbsolute, 0, 1e-11);
        Assert.InRange(fit.MaximumSlope!.Value, 0, 1e-11);
    }

    [Fact]
    public void InvalidMaterialOrGeometryIsNotSerializedAsNonFiniteData()
    {
        var lens = Lens() with { Properties = new("Fixture") { YoungModulusMPa = double.PositiveInfinity } };
        Assert.Null(AnalyzeLens(lens).Properties);
        lens.Front.Geometry = new OddAsphereGeometry(26, 0, [0, double.NaN]);
        var r = AnalyzeLens(lens);
        Assert.True(r.Assessment.HardFailure);
        Assert.DoesNotContain("NaN", DfmExport.ToJson(r));
    }

    [Fact]
    public void StockIntersectionDoesNotInvalidateFinishedGeometry()
    {
        var r = AnalyzeLens(Lens(ct: 4.2));
        Assert.True(r.Geometry!.EdgeThickness > 0);
        Assert.True(r.Geometry.ProcessEdgeThickness < 0);
        Assert.Equal(DfmStatus.Invalid, Check(r, "AllowanceIntersection").Status);
        Assert.Equal(DfmStatus.Pass, Check(r, "FinishedGeometry").Status);
    }

    [Fact]
    public void FlatRimAndDifferentClearAperturesAreRespected()
    {
        var input = Lens(9.5, -26, 15) with
        {
            First = new() { FlatFromRadius = 9, ClearDiameter = 16 },
            Second = new() { ClearDiameter = 17 }
        };
        var r = AnalyzeLens(input);
        var m = r.Surfaces[0];
        Assert.Equal(input.Front.Geometry.Sag(9, 0), m.EdgeSag, 12);
        Assert.Equal(m.EdgeSag, m.ProcessSag);
        Assert.NotEqual(r.Geometry!.FrontClearThickness, r.Geometry.BackClearThickness);
        Assert.Equal(Math.PI / 2, m.EdgeAngleRad, 10);
    }

    [Fact]
    public void ChamfersUseSurfaceIntersectionAndDetectOverlapAndIntrusion()
    {
        var cut = new FaceOptions { Bevel = new(0.2, Math.PI / 4) };
        var input = Lens() with { First = cut, Second = cut };
        var r = AnalyzeLens(input);
        var height = 0.2 + input.Front.Geometry.Sag(9.8, 0) - 2;
        Assert.Equal(1 - 2 * height, Check(r, "RemainingLand").Value!.Value, 10);
        var overlap = AnalyzeLens(Lens(0, 0, 0.3) with { First = cut, Second = cut });
        Assert.Equal(DfmStatus.Invalid, Check(overlap, "BevelOverlap").Status);
        var intrusion = AnalyzeLens(input with { First = new() { Bevel = new(1.1, Math.PI / 4) } });
        Assert.Equal(DfmStatus.Invalid, Check(intrusion, "BevelIntrusion").Status);
    }

    [Fact]
    public void RealContactDiametersAndUncertaintyAreTraceable()
    {
        var caps = new ManufacturingCapabilityProfile
        {
            Source = "Synthetic test",
            Tolerances = new() { [ToleranceKind.CenterThickness] = 0.04 },
            Uncertainties = new() { [ToleranceKind.CenterThickness] = 0.005 }
        };
        var input = Lens() with
        {
            First = new() { ContactDiameter = 16 },
            Second = new() { ContactDiameter = 17 },
            Requirements = new()
            {
                [ToleranceKind.CenterThickness] = 0.025,
                [ToleranceKind.EdgeThickness] = 0.01,
                [ToleranceKind.Diameter] = 0.1,
                [ToleranceKind.Allowance] = 0.05,
                [ToleranceKind.FrontRadius] = 0.2,
                [ToleranceKind.BackRadius] = 0.1
            }
        };
        var original = input.Front.Geometry;
        var r = AnalyzeLens(input, DfmConfig.Load() with { Capability = caps });
        Assert.Same(original, input.Front.Geometry);
        Assert.Equal(26, input.Front.Radius);
        Assert.False(Check(r, "Karow").Estimated);
        Assert.Equal(33d / 26, Check(r, "Karow").Value!.Value, 10);
        Assert.Equal(-0.015, Check(r, "Tolerance.CenterThickness").Margin!.Value, 10);
        Assert.Equal(0.2, Check(r, "MeasurementRatio.CenterThickness").Value!.Value, 10);
        Assert.Equal("D", r.Assessment.Grade);
        Assert.Equal(DfmStatus.HighRisk, Check(r, "EdgeOverconstraint").Status);
        var expected = 4.975 - (25.8 - Math.Sqrt(25.8 * 25.8 - 10.05 * 10.05))
            - (25.9 - Math.Sqrt(25.9 * 25.9 - 10.05 * 10.05));
        Assert.Equal(expected, Check(r, "WorstEdge").Value!.Value, 10);
        Assert.Equal(0.95, Check(r, "WorstMargin").Value!.Value, 10);
        Assert.True(Check(r, "WorstProcessEdge").Value < r.Geometry!.ProcessEdgeThickness);
    }

    [Fact]
    public void OnlyCompleteCompatibleTestObjectivesAreReported()
    {
        var cfg = DfmConfig.Load() with
        {
            Capability = new()
            {
                MaximumTestNA = 0.5,
                MaximumConvexTestRadius = 35,
                Objectives = [new("ok", 0.4, 20, 30, 40), new("low-na", 0.2, 30, 80, 80),
                    new("short", 0.6, 25, 10, 60), new("missing", 0.8, 25, null, 100)]
            }
        };
        var r = AnalyzeLens(Lens() with { First = new() { TestDiameter = 19 } }, cfg);
        Assert.Equal(19d / 52, r.Checks.Single(c => c.RuleId == "TestNA" && c.SurfaceNumber == 1).Value!.Value, 10);
        Assert.Equal(2, r.Checks.Count(c => c.RuleId == "Candidate" && c.Source == "ok"));
        Assert.All(r.Checks.Where(c => c.RuleId == "TestObjectives"), c => Assert.Equal(1, c.Value));
        Assert.All(r.Checks.Where(c => c.RuleId == "FilmEdgeRatio"), c =>
        {
            Assert.True(c.Estimated);
            Assert.Equal(Math.Sqrt(1 - 81d / 676), c.Value!.Value, 10);
        });
    }

    [Fact]
    public void SuppliedMaterialControlsStiffnessAndCrystalReview()
    {
        var input = Lens() with
        {
            Properties = new("Synthetic test only", MaterialFamily.CaF2)
            { YoungModulusMPa = 90000, PoissonRatio = 0.25, Cleavage = true, Soft = true },
            Requirements = new() { [ToleranceKind.Roughness] = 0.000001 }
        };
        var cfg = DfmConfig.Load("CaF2");
        cfg.Tight[ToleranceKind.Roughness] = 0.000001;
        var r = AnalyzeLens(input, cfg);
        Assert.Equal(8000, Check(r, "MinimumPlateStiffness").Value!.Value, 6);
        Assert.Equal(1000000, Check(r, "CenterPlateStiffness").Value!.Value, 6);
        Assert.Equal(DfmStatus.Unknown, Check(r, "CrystalOrientation").Status);
        Assert.Equal(DfmStatus.HighRisk, Check(r, "SoftAndRoughness").Status);
        Assert.Equal(DfmStatus.Warning, Check(r, "Cleavage").Status);
    }

    [Fact]
    public void ConfigurationAndGroupedPenaltiesAreIndependentOfRawGeometry()
    {
        foreach (var id in new[] { "PrecisionGlass", "SmallDiameter", "LargeDiameter", "CaF2", "FusedSilica", "CustomVendor" })
            Assert.Equal(id, DfmConfig.Load(id).Id);
        var cfg = DfmConfig.Load() with
        {
            Rules = new()
            {
                ["AngleDegrees"] = new(Upper: 0, Scale: 10, Group: "curve"),
                ["RadiusDiameter"] = new(Lower: 4, Scale: 1, Group: "curve"),
                ["CenterThickness"] = new(Lower: 6, Scale: 2, Weight: 4),
                ["EdgeThickness"] = new(Lower: 2, Enabled: false)
            }
        };
        var r = AnalyzeLens(Lens(), cfg);
        Assert.Equal(1 + 2 * Math.Pow(4 - 1.3, 2), r.Assessment.Penalty, 10);
        Assert.DoesNotContain(r.Checks, c => c.RuleId == "EdgeThickness");
        Assert.Equal(1, r.Geometry!.EdgeThickness, 10);
        cfg.Rules["TestNA"] = new(Upper: 1, Scale: 0);
        Assert.Throws<ArgumentException>(() => AnalyzeLens(Lens(), cfg));
    }

    [Fact]
    public void RadialVariantsAndFastModeUseNativeSag()
    {
        IGeometry[] shapes = [new OddAsphereGeometry(45, -1, [0, 0.002, 0.00002]),
            new ForbesQGeometry(45, -1, 12, [0.005, 0.002]),
            new ForbesNormalSlopeGeometry(45, -1, 12, [0.005, 0.002]),
            new ConcentricZoneGeometry(45, -1, [], 65, 0, [], 4)];
        foreach (var shape in shapes)
        {
            var input = Lens();
            input.Front.Geometry = shape;
            var full = AnalyzeLens(input);
            var quick = AnalyzeLens(input, DfmConfig.Load() with { Mode = DfmMode.Fast });
            Assert.Equal(shape.Sag(10, 0), full.Surfaces[0].EdgeSag, 12);
            Assert.Equal(full.Geometry!.EdgeThickness, quick.Geometry!.EdgeThickness, 10);
            Assert.Empty(quick.Geometry.Distribution);
            Assert.True(quick.Assessment.Preliminary);
            Assert.NotNull(full.Surfaces[0].Fit);
        }
    }
}
