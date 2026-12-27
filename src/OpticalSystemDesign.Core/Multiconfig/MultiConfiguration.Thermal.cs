using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using Kind = OpticalSystemDesign.Core.Multiconfig.MultiConfigurationOperandKind;

namespace OpticalSystemDesign.Core.Multiconfig;

public sealed partial class MultiConfiguration
{
    internal static bool IsThermalRow(MultiConfigurationOperand row) =>
        row.Kind is Kind.Curvature or Kind.Thickness or Kind.SemiDiameter or Kind.Material
            or Kind.ShapeCoefficient or Kind.Conic || row.IsMountDimension;

    /// <summary>Build a separate table. A failed thermal solve cannot alter the nominal prescription.</summary>
    public MultiConfiguration MakeThermal(int count, double minimum, double maximum,
        bool retainExisting = true, bool sortBySurface = false, int activeIndex = 0)
    {
        if (activeIndex < 0 || activeIndex >= Configurations.Count) throw new ArgumentOutOfRangeException(nameof(activeIndex));
        int nominalCount = retainExisting ? Configurations.Count : 1;
        if (count < 1 || count > StarOptProjectStore.MaximumConfigurationCount / nominalCount - 1
            || !OpticalEnvironment.IsValidTemperature(minimum) || !OpticalEnvironment.IsValidTemperature(maximum) || minimum > maximum)
            throw new ArgumentException("请检查热结构数量和最低、最高温度。");
        if (retainExisting && _operandPickups.Any(p => p.Thermal))
            throw new InvalidOperationException("已有热结构。请使用当前结构作为新基准或直接编辑 TEMP 行。");
        var table = retainExisting
            ? new MultiConfiguration(Configurations, BrokenLinks, OperandRows, OperandVariables, OperandPickups)
            : new MultiConfiguration(Configurations[activeIndex]);
        var rows = new List<MultiConfigurationOperand> { new(Kind.Temperature, 0), new(Kind.Pressure, 0) };
        var targets = new HashSet<MultiConfigurationOperand>();
        foreach (var optic in table.Configurations)
        {
            foreach (var s in optic.SurfaceGroup.Items.SkipLast(1))
            {
                if (s.Number == 0)
                {
                    if (double.IsFinite(s.Thickness)) targets.Add(new(Kind.Thickness, 0));
                    continue;
                }
                CheckThermalSurface(s);
                targets.Add(new(Kind.Curvature, s.Number));
                targets.Add(new(Kind.Thickness, s.Number));
                if (s.MaterialAfter is not AirMaterial && !s.IsReflective) targets.Add(new(Kind.Material, s.Number));
                targets.Add(new(Kind.SemiDiameter, s.Number));
                targets.Add(new(Kind.ChipZone, s.Number));
                targets.Add(new(Kind.MechanicalSemiDiameter, s.Number));
                foreach (var key in SurfaceShapeParameters.CoefficientNames(s))
                    targets.Add(new(Kind.ShapeCoefficient, s.Number, key));
            }
        }
        if ((long)targets.Count * count * nominalCount + table.OperandPickups.Count > 65536)
            throw new InvalidOperationException("热拾取数量超过工程上限，请减少温度点。");
        static int Order(MultiConfigurationOperand row) => row.Kind switch
        {
            Kind.Curvature => 1, Kind.Thickness => 2, Kind.Material => 3, Kind.SemiDiameter => 4,
            Kind.ChipZone => 5, Kind.MechanicalSemiDiameter => 6, _ => 7
        };
        rows.AddRange(table.OperandRows);
        rows.AddRange(targets.OrderBy(r => sortBySurface ? r.SurfaceNumber : Order(r))
            .ThenBy(r => sortBySurface ? Order(r) : r.SurfaceNumber));
        table.ReplaceOperandRows(rows.Distinct().ToArray());
        for (int point = 0; point < count; point++)
        for (int nominal = 0; nominal < nominalCount; nominal++)
        {
            var copy = table.Configurations[nominal].Clone();
            int target = table.Configurations.Count;
            copy.Environment.TemperatureCelsius = count == 1 || point == 0 ? minimum :
                point == count - 1 ? maximum : minimum + (maximum - minimum) * point / (count - 1);
            table.Configurations.Add(copy);
            foreach (var link in table._brokenLinks.Where(l => l.Config == nominal).ToArray())
                table._brokenLinks.Add((target, link.Surface, link.Property));
            foreach (var row in targets)
            {
                var pickup = new MultiConfigurationPickup(target, row, nominal, row, Thermal: true);
                table._operandPickups.Add(pickup);
                table.PinPickupTarget(pickup);
            }
        }
        table.ApplyOperandPickups();
        return table;
    }

    private static void CheckThermalSurface(OpticalSurface surface)
    {
        if (surface.Geometry is not (PlaneGeometry or StandardGeometry or EvenAsphereGeometry or OddAsphereGeometry
                or NormalizedPolynomialGeometry) || surface.Placement?.Break is not null)
            throw new NotSupportedException($"S{surface.Number} 的面型尚未支持热拾取。");
    }

    private static bool IsMount(IMaterial material) => material is AirMaterial
        or CatalogGlassMaterial { ZemaxData.IgnoreThermalExpansion: true };

    private static double Expansion(IMaterial material, int number) =>
        material is CatalogGlassMaterial { ExpansionPpmPerK: double ppm } && double.IsFinite(ppm)
            ? ppm : throw new NotSupportedException($"S{number} 的 {material.Name} 缺少线膨胀系数。");

    private static double Factor(double ppm, double dt)
    {
        double factor = 1 + ppm * 1e-6 * dt;
        return factor > 0 && double.IsFinite(factor) ? factor
            : throw new InvalidOperationException("热膨胀后的尺寸比例必须是正有限值。");
    }

    private static double FaceFactor(OpticalSurface face, double dt)
    {
        // A cemented interface belongs to the following glass. An exit face
        // belongs to the preceding glass. A bare mirror uses its own TCE.
        var solid = face.IsReflective || IsMount(face.MaterialAfter) ? face.MaterialBefore : face.MaterialAfter;
        return Factor(IsMount(solid) ? face.ThermalExpansionPpmPerC ?? 0 : Expansion(solid, face.Number), dt);
    }

    private static int Dimension(OpticalSurface face, Cell cell)
    {
        if (cell.Kind == Kind.Conic) return 0;
        if (cell.Kind != Kind.ShapeCoefficient) return 1;
        int term = int.Parse(cell.Parameter!.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture) + 1;
        return face.Geometry switch
        {
            EvenAsphereGeometry => 1 - 2 * term,
            OddAsphereGeometry => 1 - term,
            NormalizedPolynomialGeometry => 1,
            _ => throw new NotSupportedException($"S{face.Number} 的面型参数不支持热拾取。")
        };
    }

    // A thermal cell depends on the reference prescription, not the result of
    // the last temperature step. Include both sags in the dependency graph.
    private CellRule ThermalRule(Cell cell, Cell source, IReadOnlyDictionary<(int, int), OpticalSurface> surfaces)
    {
        var face = surfaces[(source.Configuration, source.Surface)];
        CheckThermalSurface(face);
        var from = new Cell(source.Configuration, 0, Kind.Temperature);
        var to = new Cell(cell.Configuration, 0, Kind.Temperature);
        var inputs = new HashSet<Cell> { source };
        bool tempRow = _operandRows.Contains(from.Row);
        if (tempRow) { inputs.Add(from); inputs.Add(to); }
        var gap = cell.Kind == Kind.Thickness && (face.IsReflective || IsMount(face.MaterialAfter));
        if (gap)
        {
            foreach (var n in new[] { source.Surface, source.Surface + 1 })
            {
                var surface = surfaces[(source.Configuration, n)];
                CheckThermalSurface(surface);
                foreach (int config in new[] { source.Configuration, cell.Configuration })
                {
                    inputs.Add(new(config, n, Kind.Curvature));
                    inputs.Add(new(config, n, Kind.Conic));
                    inputs.Add(new(config, n, Kind.SemiDiameter));
                    if (_operandRows.Contains(new(Kind.ChipZone, n)))
                        inputs.Add(new(config, n, Kind.ChipZone));
                    foreach (string key in SurfaceShapeParameters.CoefficientNames(surface))
                        inputs.Add(new(config, n, Kind.ShapeCoefficient, key));
                }
                if (_operandRows.Contains(new(Kind.MechanicalSemiDiameter, n)))
                    inputs.Add(new(source.Configuration, n, Kind.MechanicalSemiDiameter));
            }
        }
        return new(cell, inputs.ToArray(), state =>
        {
            double Temperature(Cell c) => tempRow ? state[c] : Configurations[c.Configuration].Environment.TemperatureCelsius;
            double dt = Temperature(to) - Temperature(from);
            double nominal = state[source];
            if (cell.Kind != Kind.Thickness)
            {
                double scale = FaceFactor(face, dt);
                return nominal * Math.Pow(scale, Dimension(face, cell));
            }
            if (!gap) return nominal * Factor(Expansion(face.MaterialAfter, face.Number), dt);
            double mount = Factor(face.ThermalExpansionPpmPerC ?? 0, dt);
            double ContactShift(int number)
            {
                var original = surfaces[(source.Configuration, number)];
                double r = state.TryGetValue(new(source.Configuration, number, Kind.MechanicalSemiDiameter), out double m)
                    ? m : original.MechanicalSemiDiameter;
                double Sag(int config, double height)
                {
                    var staged = surfaces[(config, number)].Clone();
                    staged.Radius = state[new(config, number, Kind.Curvature)];
                    staged.Conic = state[new(config, number, Kind.Conic)];
                    foreach (string key in SurfaceShapeParameters.CoefficientNames(staged))
                        SurfaceShapeParameters.Write(staged, key, state[new(config, number, Kind.ShapeCoefficient, key)]);
                    return staged.Geometry.Sag(0, height);
                }
                double Edge(int config) => state[new(config, number, Kind.SemiDiameter)]
                    + state.GetValueOrDefault(new(config, number, Kind.ChipZone), surfaces[(config, number)].ChipZone);
                // A flat annulus holds the sag at the end of the curved profile.
                // With no annulus the mounting cylinder moves along the curve.
                double edge = Edge(source.Configuration);
                bool flat = r > edge;
                return Sag(cell.Configuration, flat ? Edge(cell.Configuration) : r * mount)
                    - mount * Sag(source.Configuration, flat ? edge : r);
            }
            double thickness = nominal * mount + ContactShift(source.Surface) - ContactShift(source.Surface + 1);
            if (!double.IsFinite(thickness))
                throw new InvalidOperationException($"S{cell.Surface} 隔圈接触位置超出曲面有效范围。");
            return thickness;
        });
    }
}
