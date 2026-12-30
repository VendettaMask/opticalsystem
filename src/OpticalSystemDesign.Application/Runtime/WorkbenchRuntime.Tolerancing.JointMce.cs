using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;
using MceKind = OpticalSystemDesign.Core.Multiconfig.MultiConfigurationOperandKind;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    private readonly record struct MceCell(int Configuration, MultiConfigurationOperand Operand);
    private sealed record MceLink(MceCell Source, double Scale, RadiusPickup? Radius = null, bool Thermal = false);
    private sealed record MceEffect(MceCell Target, double Nominal, int Parent, MceLink? Link);

    private sealed record JointMceBinding(ToleranceMceAdjustmentDto Row, double Nominal, IReadOnlyList<MceEffect> Effects)
    {
        public string Name => $"{(Row.Compensator ? "CMCO" : "TMCO")} 配置 {Row.Configuration} 行 {Row.Row} 面 {Row.SurfaceNumber}";

        public void Apply(IReadOnlyDictionary<int, Optic> optics, double delta)
        {
            // Apply the change, preserving manufacturing errors already present in this sample.
            // A local radius pickup is affine in radius. CRVT and all MCE pickups use curvature.
            var changes = new double[Effects.Count];
            for (var i = 0; i < Effects.Count; i++)
            {
                var effect = Effects[i];
                var cell = effect.Target;
                if (effect.Link is null) changes[i] = delta;
                else
                {
                    var parent = Effects[effect.Parent];
                    var dx = changes[effect.Parent];
                    if (effect.Link.Radius is { } pickup)
                    {
                        var source = parent.Target;
                        var value = optics.TryGetValue(source.Configuration, out var origin)
                            ? source.Operand.Read(origin) - dx : parent.Nominal;
                        double Mapped(double curvature) =>
                            1 / PickupManager.EvaluateRadius(pickup, curvature == 0 ? double.PositiveInfinity : 1 / curvature);
                        changes[i] = Mapped(value + dx) - Mapped(value);
                    }
                    else changes[i] = effect.Link.Scale * dx;
                }
                if (!optics.TryGetValue(cell.Configuration, out var optic)) continue;
                var target = cell.Operand;
                if (target.Kind is MceKind.Thickness or MceKind.Curvature)
                    Core.Tolerancing.Tolerancing.OverrideLocalSolve(optic, target.SurfaceNumber, target.Kind == MceKind.Curvature);
                var updated = target.Read(optic) + changes[i];
                if (!double.IsFinite(updated)) throw new ArgumentException($"{Name} 的拾取结果不是有限值。");
                if (target.Kind == MceKind.Thickness)
                {
                    if (updated < 0 || Row.Compensator && FindSurface(optic, target.SurfaceNumber).MaterialAfter.RefractiveIndex(587.6) > 1.0001)
                        throw new ArgumentException($"{Name} 可调间隔要求非负空气厚度。");
                    SetToleranceThickness(optic, target.SurfaceNumber, updated);
                }
                else MultiConfigurationVariable.Write(target, optic, updated);
            }
        }

        public IOptimizationVariable CreateCompensator(IReadOnlyDictionary<int, Optic> optics)
        {
            double Get() => Effects[0].Target.Operand.Read(optics[Row.Configuration]);
            return new DelegateVariable(Name, Get, value => Apply(optics, value - Get()),
                Nominal + Row.Minimum, Nominal + Row.Maximum, Math.Max(1e-15, (Row.Maximum - Row.Minimum) / 10));
        }
    }

    private static JointMceBinding[] BindJointMce(JointToleranceSnapshot snapshot, Optic[] optics,
        IReadOnlyList<int> selected, IReadOnlyList<ToleranceMceAdjustmentDto> rows)
    {
        if (rows.Count == 0) return [];
        if (rows.Count > 32) throw new ArgumentException("TMCO 和 CMCO 合计最多 32 行。");
        var dependencies = new Dictionary<MceCell, MceLink>();
        var broken = snapshot.BrokenLinks.Select(link =>
            (link.ConfigurationIndex + 1, link.SurfaceNumber, link.Property)).ToHashSet();
        for (var i = 0; i < optics.Length; i++)
        {
            var number = i + 1;
            MceCell Local(MceKind kind, int surface) => new(number, new(kind, surface));
            foreach (var surface in optics[i].SurfaceGroup.Items)
            {
                if (i == 0 || !optics[0].SurfaceGroup.Items.Any(s => s.Number == surface.Number)) continue;
                foreach (var target in snapshot.OperandRows.Where(row => row.SurfaceNumber == surface.Number && !row.IsSystemParameter && row.IsNumeric)
                    .Concat(new[] { MceKind.Thickness, MceKind.Curvature, MceKind.SemiDiameter }.Select(k => new MultiConfigurationOperand(k, surface.Number))))
                    if (!broken.Contains((number, surface.Number, target.Property)))
                        dependencies[new(number, target)] = new(new(1, target), 1);
            }
            foreach (var pickup in optics[i].Pickups.ThicknessPickups)
                dependencies[Local(MceKind.Thickness, pickup.TargetSurface)] = new(Local(MceKind.Thickness, pickup.SourceSurface), pickup.Scale);
            foreach (var pickup in optics[i].Pickups.SemiDiameterPickups)
                dependencies[Local(MceKind.SemiDiameter, pickup.TargetSurface)] = new(Local(MceKind.SemiDiameter, pickup.SourceSurface), pickup.Scale);
            foreach (var pickup in optics[i].Pickups.RadiusPickups)
                dependencies[Local(MceKind.Curvature, pickup.TargetSurface)] = new(Local(MceKind.Curvature, pickup.SourceSurface), pickup.Scale, pickup);
        }
        foreach (var pickup in snapshot.Pickups)
            dependencies[new(pickup.ConfigurationIndex + 1, pickup.Operand)] =
                new(new(pickup.SourceConfigurationIndex + 1, pickup.SourceOperand), pickup.Scale, Thermal: pickup.Thermal);

        var dependents = dependencies.ToLookup(pair => pair.Value.Source);
        var claims = new HashSet<(bool Compensator, MceCell Cell)>();
        var bindings = new List<JointMceBinding>();
        foreach (var row in rows)
        {
            var label = $"{(row.Compensator ? "CMCO" : "TMCO")} 配置 {row.Configuration} 行 {row.Row}";
            if (!selected.Contains(row.Configuration) || row.Row < 1 || row.Row > snapshot.OperandRows.Length
                || !row.Kind.IsContinuous() || !Enum.TryParse<MceKind>(row.Kind.ToString(), out var kind)
                || snapshot.OperandRows[row.Row - 1] != new MultiConfigurationOperand(kind, row.SurfaceNumber, row.Parameter))
                throw new ArgumentException($"{label} 的配置、参数或行引用无效。");
            if (row.Stage is < 1 or > 8 || !Enum.IsDefined(row.Distribution) || row.Distribution == ToleranceDistribution.UserDefined
                || !double.IsFinite(row.Minimum) || !double.IsFinite(row.Maximum) || row.Minimum > row.Maximum
                || row.Compensator && (row.Minimum >= row.Maximum || row.Minimum > 0 || row.Maximum < 0))
                throw new ArgumentException($"{label} 的上下限、分布或阶段无效。");

            var source = new MceCell(row.Configuration, snapshot.OperandRows[row.Row - 1]);
            if (dependencies.ContainsKey(source))
                throw new ArgumentException($"{label} 由拾取或基准配置控制，请选其独立源。");
            var effects = new List<MceEffect>();
            var queue = new Queue<(MceCell Cell, int Parent, MceLink? Link)>();
            queue.Enqueue((source, -1, null));
            while (queue.TryDequeue(out var item))
            {
                var cell = item.Cell;
                var target = cell.Operand;
                var optic = optics[cell.Configuration - 1];
                if (!target.IsNumeric || target.IsDiscrete || item.Link?.Thermal == true
                    || !target.IsSystemParameter && (target.SurfaceNumber <= 0 || target.SurfaceNumber >= optic.SurfaceGroup.Items.Count - 1))
                    throw new ArgumentException($"{label} 包含离散、热拾取或无效的实体面。");
                if (!claims.Add((row.Compensator, cell)))
                    throw new ArgumentException($"{label} 存在循环或重复写入配置 {cell.Configuration} 的同一参数。");
                var index = effects.Count;
                effects.Add(new(cell, target.Read(optic), item.Parent, item.Link));
                foreach (var link in dependents[cell])
                    if (link.Value.Scale != 0 || link.Value.Thermal) queue.Enqueue((link.Key, index, link.Value));
            }
            var binding = new JointMceBinding(row, effects[0].Nominal, effects);
            foreach (var limit in new[] { row.Minimum, row.Maximum })
            {
                var copies = effects.Select(effect => effect.Target.Configuration).Distinct()
                    .ToDictionary(number => number, number => optics[number - 1].Clone());
                binding.Apply(copies, limit);
            }
            bindings.Add(binding);
        }
        return bindings.ToArray();
    }
}
