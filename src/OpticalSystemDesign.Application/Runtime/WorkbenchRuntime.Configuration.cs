using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;
using MultiConfigurationOperandRowDto = OpticalSystemDesign.Application.Contracts.MultiConfigurationOperandRowDto;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    public MeritConfigurationContext CreateMeritConfigurationContext() => new(
        _multiConfiguration.Configurations.Select((optic, index) =>
            index == _activeConfigurationIndex ? CurrentOptic : optic), _activeConfigurationIndex, _multiConfiguration.OperandRows,
        CreateMeritEvaluationServices());

    public IReadOnlyList<MultiConfigurationOperand> GetMultiConfigurationOperands() => _multiConfiguration.OperandRows.ToArray();

    public void EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind kind, int oneBasedTarget, double value)
    {
        var row = new MultiConfigurationOperand(kind, oneBasedTarget);
        if (!_multiConfiguration.OperandRows.Contains(row)) return;
        row.ValidateSystemValue(CurrentOptic, value);
        if (_multiConfiguration.IsOperandPickupTarget(_activeConfigurationIndex, oneBasedTarget, row.Property)
            && row.Read(CurrentOptic) != value)
            throw new InvalidOperationException("该参数由多配置拾取控制，请先移除拾取。");
    }

    private void EnsureSystemTargetRemovalAllowed(int oneBasedTarget, bool wavelength)
    {
        if (wavelength && _multiConfiguration.OperandRows.Where(row => row.Kind == MultiConfigurationOperandKind.PrimaryWavelength)
            .Any(row => _multiConfiguration.Configurations.Any(optic => row.Read(optic) >= oneBasedTarget)))
            throw new InvalidOperationException("Remove PRWV before deleting a wavelength referenced by the primary-wavelength operand.");
        if (_multiConfiguration.OperandRows.Any(row => row.IsSystemParameter && !row.IsGlobalParameter && !row.IsSurfaceDrawing && !row.IsMountDimension && row.SurfaceNumber >= oneBasedTarget
            && (row.Kind is MultiConfigurationOperandKind.Wavelength or MultiConfigurationOperandKind.WavelengthWeight) == wavelength))
            throw new InvalidOperationException("删除会改变多配置操作数引用的编号，请先移除相关行。");
    }

    public void ReplaceMultiConfigurationOperands(IReadOnlyList<MultiConfigurationOperand> rows) =>
        MutateConfigurationOperands(candidate => candidate.ReplaceOperandRows(rows));

    // Apply the whole block to one candidate, so any rejected cell leaves every configuration intact.
    internal void PasteMultiConfigurationOperandValues(IReadOnlyList<(int Row, MultiConfigurationOperandRowDto Source)> changes) =>
        MutateConfigurationOperands(candidate =>
        {
            foreach (var (row, source) in changes)
            {
                var binding = candidate.OperandRows[row - 1];
                for (var i = 0; i < candidate.Configurations.Count; i++)
                {
                    // Keep linked columns attached if the base edit already propagated the new value.
                    var optic = candidate.Configurations[i];
                    if (binding.IsNumeric)
                    {
                        if (binding.Read(optic) != source.Values[i]) candidate.SetOperandValue(row, i, source.Values[i]);
                    }
                    else if (binding.ReadText(optic) != source.TextValues![i])
                        candidate.SetOperandTextValue(row, i, source.TextValues[i]);
                }
            }
        });

    public void SetMultiConfigurationOperandValue(int row, int configurationIndex, double value) =>
        MutateConfigurationOperands(candidate => candidate.SetOperandValue(row, configurationIndex, value));

    public void SetMultiConfigurationOperandTextValue(int row, int configurationIndex, string value) =>
        MutateConfigurationOperands(candidate => candidate.SetOperandTextValue(row, configurationIndex, value));

    public IReadOnlyList<MultiConfigurationVariable> GetMultiConfigurationVariables() => _multiConfiguration.OperandVariables.ToArray();

    public void SetMultiConfigurationOperandVariable(int row, int configurationIndex, bool enabled) =>
        MutateConfigurationOperands(candidate => candidate.SetOperandVariable(row, configurationIndex, enabled));

    public IReadOnlyList<MultiConfigurationPickup> GetMultiConfigurationPickups() => _multiConfiguration.OperandPickups.ToArray();

    public bool IsThermalThicknessTarget(int surface) => _multiConfiguration.OperandPickups.Any(p =>
        p.Thermal && p.ConfigurationIndex == _activeConfigurationIndex && p.Operand.SurfaceNumber == surface
        && p.Operand.Kind == MultiConfigurationOperandKind.Thickness);

    public bool IsMultiConfigurationPickupTarget(int surface, string property) =>
        _multiConfiguration.IsOperandPickupTarget(_activeConfigurationIndex, surface, property);

    public void SetMultiConfigurationOperandPickup(int row, int configuration, int sourceRow, int sourceConfiguration, double scale, double offset, bool thermal = false) =>
        MutateConfigurationOperands(candidate => candidate.SetOperandPickup(row, configuration, sourceRow, sourceConfiguration, scale, offset, thermal));

    public void ClearMultiConfigurationOperandPickup(int row, int configuration) =>
        MutateConfigurationOperands(candidate => candidate.ClearOperandPickup(row, configuration));

    public void SynchronizeConfigurationPickups()
    {
        if (_multiConfiguration.OperandPickups.Count == 0) return;
        // Keep live surface references while resolving; detach storage before any later structural edit.
        var alreadyLive = ReferenceEquals(_multiConfiguration.Configurations[_activeConfigurationIndex], CurrentOptic);
        _multiConfiguration.Configurations[_activeConfigurationIndex] = CurrentOptic;
        try { _multiConfiguration.ApplyOperandPickups(); }
        finally
        {
            if (!alreadyLive)
                _multiConfiguration.Configurations[_activeConfigurationIndex] = CurrentOptic.Clone();
        }
    }

    internal void ResolveMaximumSemiDiameters()
    {
        var configurations = _multiConfiguration.Configurations.Select((optic, index) =>
            index == _activeConfigurationIndex ? CurrentOptic : optic).ToArray();
        AutomaticSemiDiameterSolver.UpdateMaximum(configurations);
        if (configurations.Any(o => o.SurfaceGroup.Items.Any(s => s.SemiDiameterMaximum)))
            SyncActiveConfigurationFromCurrent();
    }

    public void ClearMultiConfigurationVariables() => _multiConfiguration.ClearOperandVariables();

    public void ClearSurfaceShapeVariables()
    {
        foreach (var optic in _multiConfiguration.Configurations.Append(CurrentOptic).Distinct())
            foreach (var surface in optic.SurfaceGroup.Items) surface.ShapeVariables = Array.Empty<string>();
    }

    public void ClearSurfaceRadiusAndThicknessVariables()
    {
        foreach (var optic in _multiConfiguration.Configurations.Append(CurrentOptic).Distinct())
            foreach (var surface in optic.SurfaceGroup.Items) { surface.RadiusVariable = false; surface.ThicknessVariable = false; }
    }

    public void ClearGradientIndexVariables()
    {
        foreach (var optic in _multiConfiguration.Configurations.Append(CurrentOptic).Distinct())
        {
            var surfaces = optic.SurfaceGroup.Items;
            for (var index = 0; index < surfaces.Count; index++)
            {
                if (surfaces[index].MaterialAfter is not GradientIndexMaterial { Variables.Count: > 0 } material) continue;
                var replacement = new GradientIndexMaterial(material.Name, material.Profile, material.MaximumPathLength, material.IntegrationOptions);
                optic.InvalidateRayTraceCache();
                surfaces[index].MaterialAfter = replacement;
                if (index + 1 < surfaces.Count) surfaces[index + 1].MaterialBefore = replacement.Clone();
            }
        }
    }

    public void ClearModelGlassVariables()
    {
        foreach (var optic in _multiConfiguration.Configurations.Append(CurrentOptic).Distinct())
            foreach (var surface in optic.SurfaceGroup.Items.Where(surface => surface.MaterialAfter is ModelGlassMaterial))
            {
                foreach (var key in ModelGlassMaterial.ParameterNames) ModelGlassParameters.SetVariable(surface, key, false);
                ModelGlassParameters.SynchronizeFollowingMedia(optic, surface.Number);
            }
    }

    private void MutateConfigurationOperands(Action<MultiConfiguration> mutation, int? insertedSurface = null)
    {
        SyncActiveConfigurationFromCurrent();
        var candidate = new MultiConfiguration(_multiConfiguration.Configurations, _multiConfiguration.BrokenLinks, _multiConfiguration.OperandRows, _multiConfiguration.OperandVariables, _multiConfiguration.OperandPickups);
        mutation(candidate);
        CaptureCurrentState();
        _multiConfiguration = candidate;
        CurrentOptic = candidate.Configurations[_activeConfigurationIndex].Clone();
        if (insertedSurface.HasValue) InsertSurfaceKeys(insertedSurface.Value);
        SetStatus("多配置操作数已更新。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public (int Count, int ActiveIndex) GetMultiConfigurationNavigation() =>
        (_multiConfiguration.Configurations.Count, _activeConfigurationIndex);

    public IReadOnlyList<MultiConfigurationRow> GetMultiConfigurationRows()
    {
        SyncActiveConfigurationFromCurrent();
        return _multiConfiguration.Configurations
            .Select((optic, index) => new MultiConfigurationRow(
                index,
                $"配置 {index + 1}",
                index == _activeConfigurationIndex,
                optic.SurfaceGroup.Items.Count,
                NumericDisplayFormatter.Format(optic.SurfaceGroup.TotalTrack),
                OpticCapabilityPreflight.Inspect(optic).Count == 0
                    ? NumericDisplayFormatter.Format(optic.Paraxial.EstimateEffectiveFocalLength())
                    : "不可计算"))
            .ToArray();
    }

    public void MakeThermal(int count, double minimum, double maximum, bool retainExisting, bool sortBySurface)
    {
        SyncActiveConfigurationFromCurrent();
        var candidate = _multiConfiguration.MakeThermal(count, minimum, maximum, retainExisting, sortBySurface, _activeConfigurationIndex);
        CaptureCurrentState();
        _multiConfiguration = candidate;
        if (!retainExisting) _activeConfigurationIndex = 0;
        CurrentOptic = candidate.Configurations[_activeConfigurationIndex].Clone();
        SetStatus("热结构已创建。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public int AddMultiConfiguration()
    {
        CaptureCurrentState();
        var index = _multiConfiguration.AddConfiguration(_activeConfigurationIndex);
        SetStatus($"已添加配置 {index + 1}。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
        return index;
    }

    public void ActivateMultiConfiguration(int configIndex)
    {
        if (configIndex < 0 || configIndex >= _multiConfiguration.Configurations.Count)
        {
            return;
        }

        if (configIndex == _activeConfigurationIndex)
        {
            return;
        }

        CaptureCurrentState();
        _activeConfigurationIndex = configIndex;
        CurrentOptic = _multiConfiguration.Configurations[configIndex].Clone();
        SetStatus($"已激活配置 {configIndex + 1}。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetMultiConfigurationThickness(int configIndex, int surfaceNumber, double thickness)
    {
        if (!double.IsFinite(thickness)) throw new ArgumentOutOfRangeException(nameof(thickness), "配置厚度必须是有限数值。");
        if (configIndex < 0 || configIndex >= _multiConfiguration.Configurations.Count)
        {
            return;
        }

        SyncActiveConfigurationFromCurrent();
        var surface = _multiConfiguration.Configurations[configIndex].SurfaceGroup.Items
            .SingleOrDefault(item => item.Number == surfaceNumber);
        if (surface is null)
        {
            throw new ArgumentOutOfRangeException(nameof(surfaceNumber));
        }

        if (_multiConfiguration.Configurations[configIndex].Pickups.ThicknessPickups.Any(pickup => pickup.TargetSurface == surfaceNumber))
            throw new InvalidOperationException("该参数由表面拾取控制，请编辑源表面或先移除拾取。");

        if (surface.Thickness.Equals(thickness))
        {
            return;
        }

        MutateConfigurationOperands(candidate =>
        {
            candidate.SetThickness(configIndex, surfaceNumber, thickness);
            if (candidate.OperandPickups.Count > 0)
            {
                candidate.ApplyOperandPickups();
                return;
            }

            var changed = candidate.Configurations[configIndex];
            changed.Pickups.ApplyAll();
            changed.Solves.ApplyAll();
            if (configIndex == 0)
            {
                candidate.PropagateBaseProperty(surfaceNumber, "thickness");
                foreach (var target in changed.Pickups.ThicknessPickups.Select(pickup => pickup.TargetSurface).Distinct())
                    candidate.PropagateBaseProperty(target, "thickness");
            }
            foreach (var configuration in candidate.Configurations)
            {
                configuration.Pickups.ApplyAll();
                configuration.Solves.ApplyAll();
                configuration.SurfaceGroup.Renumber();
            }
        });
        SetStatus($"配置 {configIndex} 表面 {surfaceNumber} 厚度已更新。");
    }
}
