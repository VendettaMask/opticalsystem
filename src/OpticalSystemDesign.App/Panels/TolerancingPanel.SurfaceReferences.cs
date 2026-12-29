using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingPanel
{
    private IReadOnlyList<int> _surfaceKeys;
    private readonly List<int> _deletedSurfaceKeys = [];

    private void UpdateSurfaceReferences()
    {
        var next = _tolerancing.GetSurfaceKeys();
        var previous = _surfaceKeys;
        if (ReferenceEquals(previous, next) || previous.SequenceEqual(next)) return;
        _surfaceKeys = next;
        var numbers = next.Select((key, index) => (key, index)).ToDictionary(p => p.key, p => p.index);
        var changed = false;
        var missing = false;
        int Map(int number)
        {
            // -1 means no adjustment. Other negative values represent missing targets until
            // the user chooses a replacement or restores the same surface with Undo.
            if (number is 0 or -1 || number >= previous.Count) return number;
            if (number < 0 && (uint)(-2 - number) >= (uint)_deletedSurfaceKeys.Count) return number;
            var key = number < 0 ? _deletedSurfaceKeys[-2 - number] : previous[number];
            if (!numbers.TryGetValue(key, out var mapped))
            {
                var index = _deletedSurfaceKeys.IndexOf(key);
                if (index < 0) { index = _deletedSurfaceKeys.Count; _deletedSurfaceKeys.Add(key); }
                mapped = -2 - index;
                missing = true;
            }
            changed |= mapped != number;
            return mapped;
        }

        bool HasTarget(Kind kind) => kind is not (Kind.Statistics or Kind.TestWavelength or Kind.MechanicalPivot
            or Kind.RandomSeed or Kind.Unmapped);
        ToleranceOperandDto MapOperand(ToleranceOperandDto row) => !HasTarget(row.Kind) ? row : row with
        {
            SurfaceNumber = Map(row.SurfaceNumber),
            EndSurfaceNumber = row.Kind.IsElementRange() || row.Kind == Kind.Thickness
                ? Map(row.EndSurfaceNumber) : row.EndSurfaceNumber,
            ParameterIndex = row.Kind.IsRoll() ? Map(row.ParameterIndex) : row.ParameterIndex
        };
        _copiedOperands = _copiedOperands.Select(MapOperand).ToArray();
        changed = missing = false;
        // A clean imported table is owned by the prescription, including its unmapped rows.
        // Preserve independent tables, settings and manual edits across undo and redo.
        if (!_hasUnsavedChanges && _currentTolerancePath is null && _tolerancing.GetImportedOperands().Count > 0)
        {
            _suppressDirtyTracking = true;
            try { _operands.Clear(); LoadInitialOperands(); }
            finally { _suppressDirtyTracking = false; }
            return;
        }
        foreach (var row in _operands)
        {
            var mapped = MapOperand(row.ToDto());
            row.SurfaceNumber = mapped.SurfaceNumber;
            row.EndSurfaceNumber = mapped.EndSurfaceNumber;
            row.ParameterIndex = mapped.ParameterIndex;
        }
        _additionalCompensators = _additionalCompensators.Select(row => row with
        {
            SurfaceNumber = Map(row.SurfaceNumber),
            EndSurfaceNumber = row.Kind.IsElement() ? Map(row.EndSurfaceNumber) : row.EndSurfaceNumber
        }).ToArray();
        if (_configurationSettings?.MceRows is { } adjustments)
            _configurationSettings = _configurationSettings with
            {
                MceRows = adjustments.Select(row => row with { SurfaceNumber = Map(row.SurfaceNumber) }).ToArray()
            };
        _meritTable = MapTable(_meritTable);
        _stageObjectives = _stageObjectives?.Select(s => s with { MeritTable = MapTable(s.MeritTable) }).ToArray();
        if (changed) MarkDirty();
        if (missing) _summary.Text = "公差引用的表面已删除，负号标记缺失的面号。请重新指定、删除相关行或撤销处方修改。";
        else if (changed) _summary.Text = "已按处方调整公差引用的面号，请重新运行分析。";

        ToleranceMeritTableDto? MapTable(ToleranceMeritTableDto? table) =>
            table is null ? null : table with { Rows = table.Rows.Select(MapMerit).ToArray() };
        MeritOperandSnapshot MapMerit(MeritOperandSnapshot row)
        {
            if (!ZemaxOperandRegistry.TryGet(row.Type, out var descriptor)) return row;
            var slots = row.ZemaxIntegerParameters?.ToList();
            for (var slot = 0; slot < Math.Max(1, slots?.Count ?? 0); slot++)
            {
                if (!descriptor.UsesSlotAs($"Int{slot + 1}", ZemaxOperandParameterValueKind.Surface)
                    && !descriptor.UsesSlotAs($"Int{slot + 1}", ZemaxOperandParameterValueKind.EndSurface)) continue;
                var mapped = Map(slots is { Count: > 0 } ? slots[slot] : row.Surface);
                if (slots is { Count: > 0 }) slots[slot] = mapped;
                if (slot == 0) row = row with { Surface = mapped };
                if (slot == 1) row = row with { Wavelength = mapped };
            }
            return row with { ZemaxIntegerParameters = slots };
        }
    }
}
