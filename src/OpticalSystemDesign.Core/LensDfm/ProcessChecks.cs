using OpticalSystemDesign.Core.Materials;
using static OpticalSystemDesign.Core.LensDfm.DfmCategory;
using static OpticalSystemDesign.Core.LensDfm.DfmStatus;

namespace OpticalSystemDesign.Core.LensDfm;

internal static class ProcessChecks
{
    internal static void Face(RadialFace f, SurfaceManufacturabilityMetrics m, RadialSample[] samples, DfmEvaluation e)
    {
        var n = f.Number;
        var c = e.Config.Capability;
        var estimated = e.AssumedAllowance || e.EstimatedDiameter;
        e.Capability("MachiningDiameter", Tool, m.ProcessDiameter, "mm", n, c.MinimumDiameter, c.MaximumDiameter,
            e.EstimatedDiameter || e.AssumedAllowance && !(m.Diameter > c.MaximumDiameter));
        e.Capability("ToolTravel", Tool, f.Process, "mm", n, upper: c.RadialTravel, preliminary: estimated);
        e.Capability("MachiningDepth", Tool, samples.Max(x => x.Sag) - samples.Min(x => x.Sag),
            "mm", n, upper: c.MaximumSag, preliminary: estimated);
        if (m.MaxSlope is null && c.MaximumSlope.HasValue)
            e.Add("SlopeLimit", Tool, Critical, face: n, hard: !estimated, estimated: estimated);
        else e.Capability("SlopeLimit", Tool, m.MaxSlope, "1", n, upper: c.MaximumSlope, preliminary: estimated);
        if (m.MinConcaveRadius is double concave)
            e.Capability("LocalToolClearance", Tool, concave, "mm", n, c.MinimumToolRadius + c.ToolSafety, preliminary: true);
        else e.Add("LocalToolClearance", Tool, NotApplicable, face: n);

        var coat = f.Options.CoatingDiameter / 2 ?? f.Clear;
        var coating = f.Options.CoatingRequirement ?? f.Surface.Coating;
        if (!string.IsNullOrWhiteSpace(coating) && !coating.Equals("None", StringComparison.OrdinalIgnoreCase))
            e.Add("CoatingSpecification", Coating, Unknown, face: n, source: coating);
        if (!(coat > 0 && coat <= Math.Min(f.Edge, f.Flat)))
            e.Add("CoatingDiameter", Coating, Unknown, face: n);
        else
        {
            e.Add("CoatingDiameter", Coating, coat * 2 < m.ClearDiameter ? Warning : Pass, coat * 2, "mm", n,
                estimated: f.Options.CoatingDiameter == null);
            var peak = samples.Where(p => p.Radius <= coat).Max(s => Math.Abs(s.AngleRad));
            var center = Math.Cos(samples[0].AngleRad);
            e.Metric("FilmEdgeRatio", Coating, Math.Cos(Math.Atan(f.Differential(coat).Slope)) / center, "1", n,
                estimated: true, source: "ParallelDirectionalDeposition");
            e.Metric("FilmVariation", Coating, 1 - Math.Cos(peak), "1", n, estimated: true, source: "ParallelDirectionalDeposition");
            var available = f.Edge - coat - f.Options.Bevel?.Width;
            e.Metric("CoatingMargin", Coating, available, "mm", n);
            if (f.Options.CoatingGripWidth is double grip && available.HasValue && grip >= 0)
                e.Add("CoatingGrip", Coating, available < grip ? Warning : Pass, available - grip, "mm", n);
            else e.Add("CoatingGrip", Coating, Unknown, face: n);
        }
    }

    internal static void InspectionRequirements(RadialFace f, SurfaceManufacturabilityMetrics m, DfmEvaluation e)
    {
        var n = f.Number;
        var c = e.Config.Capability;
        if (!f.Sphere)
        {
            e.Add("SphereTest", Inspection, NotApplicable, face: n);
            if (f.Aspheric) e.Add("AsphereInspection", Inspection, Unsupported, face: n);
            else e.Add("PlaneInspection", Inspection, Unknown, face: n);
            return;
        }

        var r = Math.Abs(f.Radius!.Value);
        var convex = f.Side * f.Radius > 0;
        var diameter = f.Options.TestDiameter ?? m.ClearDiameter;
        if (!(diameter > 0 && diameter <= 2 * Math.Min(f.Edge, f.Flat)))
        {
            e.Add("TestDiameter", Inspection, Unknown, face: n);
            return;
        }
        var na = diameter / (2 * r);
        e.Metric("ClearTestNA", Inspection, m.ClearDiameter / (2 * r), "1", n);
        e.Metric("ClearTestRNumber", Inspection, r / m.ClearDiameter, "1", n);
        e.Metric("TestNA", Inspection, na, "1", n);
        e.Metric("TestRNumber", Inspection, r / diameter, "1", n);
        if (e.Fast) return;
        e.Add("TestCenterLocalZ", Inspection, Pass, f.Radius, "mm", n);
        e.Add("TestCoverage", Inspection, diameter < m.ClearDiameter ? Warning : Pass, diameter, "mm", n);
        e.Capability("InstrumentNA", Inspection, na, "1", n, upper: c.MaximumTestNA);
        if (convex) e.Capability("ConvexTestRadius", Inspection, r, "mm", n, upper: c.MaximumConvexTestRadius);
        var candidates = 0;
        var incomplete = c.Objectives.Length == 0;
        foreach (var objective in c.Objectives)
        {
            if (objective.NA == null || objective.Diameter == null || objective.Travel == null ||
                convex && objective.WorkingDistance == null)
            {
                incomplete = true;
                continue;
            }
            if (objective.NA < na || objective.Diameter < diameter || objective.Travel < r ||
                convex && objective.WorkingDistance < r || diameter < m.ClearDiameter
                || c.MaximumTestNA < na || convex && c.MaximumConvexTestRadius < r) continue;
            candidates++;
            e.Add("Candidate", Inspection, Pass, face: n, source: objective.Id);
        }
        e.Add("TestObjectives", Inspection, candidates > 0 ? Pass : incomplete ? Unknown : Critical,
            candidates, "1", n, hard: candidates == 0 && !incomplete, source: c.Source);
    }

    internal static MaterialManufacturingProperties? Resolve(LensManufacturabilityInput lens, DfmConfig cfg)
    {
        var name = lens.Front.Material;
        var properties = lens.Properties ?? cfg.Materials.GetValueOrDefault(name);
        if (properties != null) return properties.Valid ? properties : null;
        if (lens.Front.MaterialAfter is CatalogGlassMaterial glass && glass.ZemaxData?.ThermalExpansionLow is double alpha
            && double.IsFinite(alpha) && glass.CatalogName.Equals(name.Split(':')[^1], StringComparison.OrdinalIgnoreCase)
            && (!name.Contains(':') || name.Split(':')[0].Equals(glass.Manufacturer, StringComparison.OrdinalIgnoreCase)))
            return new($"{glass.Manufacturer}:{glass.Name}") { ExpansionPpmPerK = alpha };
        return null;
    }

    internal static void MaterialChecks(LensManufacturabilityInput input, LensGeometryMetrics g,
        MaterialManufacturingProperties? p, DfmEvaluation e)
    {
        var family = p?.Family ?? MaterialFamily.Unknown;
        var name = input.Front.Material.Split(':')[^1];
        if (family == MaterialFamily.Unknown && name.Equals("CaF2", StringComparison.OrdinalIgnoreCase))
            family = MaterialFamily.CaF2;
        if (e.Config.Families.Length > 0 && !e.Config.Families.Contains(family))
            e.Add("ProfileMaterial", Material, family == MaterialFamily.Unknown ? Unknown : Warning);
        if (g.Diameter < e.Config.FromDiameter || g.Diameter > e.Config.ToDiameter)
            e.Add("ProfileDiameter", Material, Warning, g.Diameter, "mm");
        e.Add("Properties", Material, p == null ? Unknown : Pass, source: p?.Source);
        e.Metric("Expansion", Material, p?.ExpansionPpmPerK, "ppm/K", source: p?.Source);
        e.Metric("ThermalConductivity", Material, p?.ThermalConductivity, "W/(m K)", source: p?.Source);
        e.Metric("Knoop", Material, p?.KnoopHardness, "HK", source: p?.Source);
        e.Metric("FractureToughness", Material, p?.FractureToughness, "MPa sqrt(m)", source: p?.Source);
        Risk("Cleavage", p?.Cleavage);
        Risk("ScratchSensitivity", p?.ScratchSensitive);
        Risk("SubsurfaceSensitivity", p?.SubsurfaceDamageSensitive);
        Risk("ThermalStress", p?.ThermalStressSensitive);
        Risk("Anisotropy", p?.Anisotropic);
        foreach (var (id, property) in new[] { ("ChemicalResistance", p?.ChemicalResistance),
            ("WaterResistance", p?.WaterResistance), ("Grindability", p?.Grindability), ("Polishability", p?.Polishability) })
            e.Add(id, Material, string.IsNullOrWhiteSpace(property) ? Unknown : Pass, source: property);
        void Risk(string id, bool? risk) => e.Add(id, Material, risk switch { null => Unknown, true => Warning, false => Pass }, source: p?.Source);
        if (family == MaterialFamily.CaF2 || p?.Anisotropic == true)
            e.Add("CrystalOrientation", Material, string.IsNullOrWhiteSpace(input.CrystalOrientation) ? Unknown : Pass,
                source: input.CrystalOrientation);
        if (family == MaterialFamily.CaF2)
        {
            e.Add("CaF2ProcessReview", Material, Warning, source: "CleavageThermalScratchReview");
            e.Add("CaF2SubsurfaceRequirement", Material, input.Requirements.ContainsKey(ToleranceKind.SubsurfaceDamage) ? Pass : Unknown);
            if (e.Config.Rules.GetValueOrDefault("EdgeThickness") is { Enabled: true, Lower: double threshold })
                e.Add("CaF2ThinEdge", Material, g.EdgeThickness < threshold ? HighRisk : Pass, g.EdgeThickness, "mm");
        }
        var elastic = p?.YoungModulusMPa is > 0 && p.PoissonRatio is > -1 and < 0.5;
        if (elastic && g.Minimum.Thickness > 0)
        {
            var factor = p!.YoungModulusMPa!.Value / (12 * (1 - Math.Pow(p.PoissonRatio!.Value, 2)));
            e.Metric("CenterPlateStiffness", Material, factor * Math.Pow(g.CenterThickness, 3), "N mm", estimated: true, source: p.Source);
            e.Metric("MinimumPlateStiffness", Material, factor * Math.Pow(g.Minimum.Thickness, 3), "N mm", estimated: true, source: p.Source);
        }
        else e.Add("PlateStiffness", Material, Unknown);
        var doubleCoat = input.First.FilmThickness.HasValue && input.Second.FilmThickness.HasValue;
        foreach (var (face, n) in new[] { (input.First, input.Front.Number), (input.Second, input.Back.Number) })
        {
            if (elastic && face.FilmThickness is > 0 && face.FilmStressMPa is double stress && !doubleCoat && g.Range == 0
                && input.Front.Geometry is Geometries.PlaneGeometry && input.Back.Geometry is Geometries.PlaneGeometry)
                e.Metric("StoneyCurvature", Coating, 6 * (1 - p!.PoissonRatio) * stress * face.FilmThickness /
                    (p.YoungModulusMPa * g.CenterThickness * g.CenterThickness), "1/mm", n, estimated: true, source: "FlatThinFilmOnly");
            else e.Add("StoneyCurvature", Coating, doubleCoat || g.Range != 0 ? NotApplicable : Unknown, face: n);
        }
    }
}
