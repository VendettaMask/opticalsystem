using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    public void NewBlank()
    {
        ReplaceOptic(Optic.CreateBlank(), "已创建空白光学系统。");
    }

    public void NewDemo()
    {
        ReplaceOptic(Optic.CreateCookeTriplet(), "已创建 Cooke 三片式镜头示例。");
    }

    public void NewTessar()
    {
        ReplaceOptic(Optic.CreateTessarLens(), "已创建 Tessar F/4.5 四片式镜头示例。");
    }

    private void ReplaceOptic(Optic optic, string status)
    {
        CurrentOptic = optic;
        _multiConfiguration = new MultiConfiguration(CurrentOptic);
        _activeConfigurationIndex = 0;
        _nonSequentialDocument = StarOptProjectStore.CreateDefaultNonSequentialDocument(optic);
        _undoRedo.Clear();
        SetStatus(status);
        OpticLoaded?.Invoke(this, EventArgs.Empty);
    }

    public void CaptureCurrentState()
    {
        _undoRedo.Capture(CaptureDocument());
    }

    public void CommitSurfaceEdit(OpticalSurface? surface, string? propertyName) =>
        CommitSurfaceEdits(surface, [propertyName]);

    public void CommitSurfaceEdits(OpticalSurface? surface, IReadOnlyList<string?> propertyNames)
    {
        if (surface is null || !Surfaces.Contains(surface)) return;
        var properties = propertyNames.Select(name => name switch
        {
            nameof(OpticalSurface.Radius) => "radius",
            nameof(OpticalSurface.Thickness) => "thickness",
            nameof(OpticalSurface.Conic) => "conic",
            nameof(OpticalSurface.SemiDiameter) => "semiDiameter",
            nameof(OpticalSurface.Material) => "material",
            _ => null
        }).Where(name => name is not null).Cast<string>().Distinct().ToArray();
        foreach (var property in properties)
            if (IsMultiConfigurationPickupTarget(surface.Number, property))
                throw new InvalidOperationException("该参数由多配置拾取控制，请编辑源单元格或移除拾取。");
        if (propertyNames.Contains(nameof(OpticalSurface.Material))) ApplyMaterial(surface, surface.Material);
        if (propertyNames.Contains(nameof(OpticalSurface.IsStop)) && surface.IsStop)
            foreach (var other in Surfaces.Where(item => !ReferenceEquals(item, surface))) other.IsStop = false;

        if (_multiConfiguration.OperandPickups.Count > 0)
        {
            // Register every edited property before resolving any dependency, so a full-row edit
            // cannot have its second property overwritten while committing its first property.
            SyncActiveConfigurationFromCurrent();
            foreach (var property in properties)
            {
                if (_activeConfigurationIndex > 0) _multiConfiguration.UpdateLinkState(_activeConfigurationIndex, surface.Number, property);
                else if (property == "material") _multiConfiguration.PropagateBaseProperty(surface.Number, property);
            }
            SynchronizeConfigurationPickups();
        }
        else
        {
            CurrentOptic.Pickups.ApplyAll();
            CurrentOptic.Solves.ApplyAll();
            CurrentOptic.SurfaceGroup.Renumber();
            foreach (var property in properties) SynchronizeMultiConfigurationProperty(surface, property);
        }
        SetStatus("表面数据已更新。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CommitSystemEdit(object? editedItem = null)
    {
        SetPrimaryWavelengthGuard(editedItem as Wavelength);
        SynchronizeConfigurationPickups();
        SetStatus("系统属性已更新。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddSurface()
    {
        CaptureCurrentState();
        SyncActiveConfigurationFromCurrent();
        var insertedSurfaceNumber = _multiConfiguration.AddSurfaceBeforeImage();
        CurrentOptic.Pickups.InsertSurface(insertedSurfaceNumber);
        CurrentOptic.SurfaceGroup.AddDefaultSurface();
        InsertSurfaceKeys(insertedSurfaceNumber);
        SyncActiveConfigurationFromCurrent();
        SetStatus("已添加表面。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public int InsertSurface(int surfaceNumber, bool after)
    {
        if (surfaceNumber < 0 || surfaceNumber >= Surfaces.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(surfaceNumber), "所选表面不存在。");
        }
        var insertedSurfaceNumber = surfaceNumber + (after ? 1 : 0);
        if (insertedSurfaceNumber <= 0 || insertedSurfaceNumber >= Surfaces.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(surfaceNumber), "不能在物面之前或像面之后插入。");
        }

        CaptureCurrentState();
        SyncActiveConfigurationFromCurrent();
        _multiConfiguration.InsertSurface(insertedSurfaceNumber);
        CurrentOptic.Pickups.InsertSurface(insertedSurfaceNumber);
        CurrentOptic.SurfaceGroup.InsertDefaultSurface(insertedSurfaceNumber);
        InsertSurfaceKeys(insertedSurfaceNumber);
        SyncActiveConfigurationFromCurrent();
        SetStatus($"已在表面 {surfaceNumber} {(after ? "下方" : "上方")}插入表面。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
        return insertedSurfaceNumber;
    }

    internal void PasteSurfaces(int insertionNumber, SurfaceBlock block)
    {
        CaptureCurrentState();
        SyncActiveConfigurationFromCurrent();
        _multiConfiguration.InsertSurfaces(insertionNumber, block);
        if (!_multiConfiguration.Configurations.Any(optic => ReferenceEquals(optic, CurrentOptic)))
            block.InsertInto(CurrentOptic, insertionNumber);
        InsertSurfaceKeys(insertionNumber, block.Count);
        SyncActiveConfigurationFromCurrent();
        SetStatus("已粘贴表面。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveSurface(OpticalSurface? surface)
    {
        if (surface is null)
        {
            return;
        }

        var index = Surfaces.IndexOf(surface);
        if (Surfaces.Count <= 2 || index <= 0 || index == Surfaces.Count - 1)
        {
            SetStatus("物面和像面不能删除，系统必须至少保留两个表面。");
            return;
        }

        CaptureCurrentState();
        SyncActiveConfigurationFromCurrent();
        _multiConfiguration.RemoveSurface(index);
        CurrentOptic.Pickups.RemoveSurface(index);
        CurrentOptic.SurfaceGroup.Remove(surface);
        _surfaceKeys = Array.AsReadOnly(_surfaceKeys!.Where((_, i) => i != index).ToArray());
        SyncActiveConfigurationFromCurrent();
        SetStatus("已删除表面。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplySurfaceComponents(
        OpticalSurface? surface,
        string geometryKind,
        string physicalApertureKind,
        int gratingOrder = 1,
        double gratingPeriodMicrometers = 1,
        double grooveOrientationAngleDegrees = 0,
        double thinLensFocalLength = 50,
        bool? isStop = null,
        string? coating = null,
        bool? semiDiameterFixed = null,
        double? semiDiameter = null,
        Contracts.NormalizedPolynomialUpdateDto? polynomial = null,
        double? biconicRadiusX = null,
        double? biconicConicX = null,
        string? surfaceColor = null,
        SurfaceDrawingOptions? drawing = null)
    {
        if (surface is null)
        {
            return;
        }

        if (surface.Geometry is INonComputableGeometry)
        {
            throw new NotSupportedException("该导入面型只读，不能编辑表面属性。");
        }
        if (isStop == true && (ReferenceEquals(surface, Surfaces[0]) || ReferenceEquals(surface, Surfaces[^1])))
        {
            throw new ArgumentException("物面和像面不能设为光阑。", nameof(isStop));
        }
        if (isStop == false && surface.IsStop)
        {
            throw new ArgumentException("请选择另一个表面作为光阑，不能直接移除当前光阑。", nameof(isStop));
        }
        if (semiDiameter.HasValue && (!double.IsFinite(semiDiameter.Value) || semiDiameter.Value < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(semiDiameter), "净半径必须是非负的有限数值。");
        }

        var normalizedColor = SurfaceDisplayColor.Normalize(surfaceColor);
        var normalizedDrawing = drawing?.Validated();
        if (isStop == true)
            EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.StopSurface, 0, surface.Number);
        if (normalizedDrawing is not null)
        {
            EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.HideSurface, surface.Number, normalizedDrawing.HideSurface ? 1 : 0);
            EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.SkipRayDrawing, surface.Number, normalizedDrawing.SkipRayDrawing ? 1 : 0);
        }
        CaptureCurrentState();
        if (surfaceColor is not null) surface.SurfaceColor = normalizedColor;
        if (normalizedDrawing is not null) surface.Drawing = normalizedDrawing;
        ApplyGeometry(surface, geometryKind);
        if (polynomial is not null)
        {
            if (surface.Geometry is not NormalizedPolynomialGeometry normalized)
                throw new ArgumentException("归一化多项式参数需要扩展多项式面型。");
            surface.Geometry = new NormalizedPolynomialGeometry(surface.Radius, surface.Conic,
                polynomial.NormalizationRadius, normalized.Basis, polynomial.TermCount, polynomial.Coefficients);
        }
        if (biconicRadiusX.HasValue || biconicConicX.HasValue)
        {
            if (surface.Geometry is not BiconicGeometry biconic)
                throw new ArgumentException("X 方向曲率参数需要双圆锥面型。");
            var radiusX = biconicRadiusX ?? biconic.RadiusX;
            var conicX = biconicConicX ?? biconic.ConicX;
            if (double.IsNaN(radiusX) || !double.IsFinite(conicX))
                throw new ArgumentException("双圆锥 X 半径和圆锥系数无效。");
            surface.Geometry = new BiconicGeometry(radiusX, surface.Radius, conicX, surface.Conic);
        }
        SyncInteractionForEditedGeometry(surface, thinLensFocalLength);
        ApplyGratingParameters(
            surface,
            gratingOrder,
            gratingPeriodMicrometers,
            grooveOrientationAngleDegrees);
        if (coating is not null && coating != surface.Coating)
        {
            surface.Coating = string.IsNullOrWhiteSpace(coating) ? "None" : coating.Trim();
        }
        if (isStop == true)
        {
            foreach (var candidate in Surfaces)
            {
                candidate.IsStop = ReferenceEquals(candidate, surface);
            }
        }
        if (semiDiameterFixed.HasValue)
        {
            surface.SemiDiameterFixed = semiDiameterFixed.Value;
        }
        if (surface.SemiDiameterFixed && semiDiameter.HasValue)
        {
            surface.SemiDiameter = semiDiameter.Value;
        }
        ApplyPhysicalAperture(surface, physicalApertureKind);
        SynchronizeMultiConfigurationProperty(surface, "radius");
        SynchronizeMultiConfigurationProperty(surface, "conic");
        SetStatus($"表面 {surface.Number} 组件已更新。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplySurfaceDrawingSettings(OpticalSurface surface, SurfaceDrawingOptions drawing, string? surfaceColor)
    {
        drawing = drawing.Validated();
        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.HideSurface, surface.Number, drawing.HideSurface ? 1 : 0);
        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.SkipRayDrawing, surface.Number, drawing.SkipRayDrawing ? 1 : 0);
        if (surface.Drawing == drawing && (surfaceColor is null || surface.SurfaceColor == SurfaceDisplayColor.Normalize(surfaceColor))) return;
        CaptureCurrentState();
        surface.Drawing = drawing;
        SynchronizeConfigurationPickups();
        if (surfaceColor is not null) surface.SurfaceColor = surfaceColor;
        SetStatus($"表面 {surface.Number} 绘图设置已更新。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplySurfaceComponents(
        OpticalSurface? surface,
        string geometryKind,
        string materialName,
        string coatingKind,
        string interactionKind,
        string physicalApertureKind,
        int gratingOrder = 1,
        double gratingPeriodMicrometers = 1,
        double grooveOrientationAngleDegrees = 0,
        double thinLensFocalLength = 50)
    {
        if (surface is null)
        {
            return;
        }

        CaptureCurrentState();
        ApplyGeometry(surface, geometryKind);
        ApplyMaterial(surface, materialName);
        ApplyCoating(surface, coatingKind);
        ApplyInteraction(surface, interactionKind, thinLensFocalLength);
        ApplyGratingParameters(
            surface,
            gratingOrder,
            gratingPeriodMicrometers,
            grooveOrientationAngleDegrees);
        ApplyPhysicalAperture(surface, physicalApertureKind);
        SynchronizeMultiConfigurationProperty(surface, "radius");
        SynchronizeMultiConfigurationProperty(surface, "conic");
        SynchronizeMultiConfigurationProperty(surface, "material");
        SetStatus($"表面 {surface.Number} 组件已更新。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddField()
    {
        CaptureCurrentState();
        Fields.Add(new FieldPoint
        {
            Label = $"视场 {Fields.Count}",
            Y = Fields.Count * 4,
            Weight = 1
        });
        SetStatus("已添加视场。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveField(FieldPoint? field)
    {
        if (field is null || !Fields.Contains(field))
        {
            return;
        }

        if (Fields.Count <= 1)
        {
            SetStatus("系统必须至少保留一个视场。");
            return;
        }

        EnsureSystemTargetRemovalAllowed(Fields.IndexOf(field) + 1, false);
        CaptureCurrentState();
        Fields.Remove(field);
        SetStatus("已删除视场。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddWavelength()
    {
        CaptureCurrentState();
        Wavelengths.Add(new Wavelength
        {
            Label = $"W{Wavelengths.Count + 1}",
            Nanometers = 550,
            Weight = 1,
            IsPrimary = Wavelengths.Count == 0
        });
        SetPrimaryWavelengthGuard();
        SetStatus("已添加波长。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveWavelength(Wavelength? wavelength)
    {
        if (wavelength is null || !Wavelengths.Contains(wavelength))
        {
            return;
        }

        if (Wavelengths.Count <= 1)
        {
            SetStatus("系统必须至少保留一个波长。");
            return;
        }

        EnsureSystemTargetRemovalAllowed(Wavelengths.IndexOf(wavelength) + 1, true);
        CaptureCurrentState();
        Wavelengths.Remove(wavelength);
        SetPrimaryWavelengthGuard();
        SetStatus("已删除波长。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplySystemSettings(
        string? backendName,
        string apertureKindName,
        double apertureValue,
        string fieldDefinitionName,
        bool objectSpaceTelecentric,
        string apodizationKind,
        double firstApodizationParameter,
        double secondApodizationParameter,
        bool imageSpaceAfocal = false)
    {
        CaptureCurrentState();
        ApplyBackendValue(backendName);
        ApplySystemApertureValue(apertureKindName, apertureValue);
        ApplyFieldDefinitionValue(fieldDefinitionName, objectSpaceTelecentric);
        ApplyApodizationValue(apodizationKind, firstApodizationParameter, secondApodizationParameter);
        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.AfocalImageSpace, 0, imageSpaceAfocal ? 1 : 0);
        CurrentOptic.ImageSpaceAfocal = imageSpaceAfocal;
        SetStatus("系统设置已更新。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSystemAperture(string apertureKindName, double value)
    {
        if (!TryNormalizeApertureKind(apertureKindName, out var kind))
        {
            return;
        }

        CaptureCurrentState();
        ApplySystemApertureValue(kind, value);
        SetStatus("系统孔径已更新。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetFieldDefinition(string fieldDefinitionName, bool objectSpaceTelecentric)
    {
        CaptureCurrentState();
        ApplyFieldDefinitionValue(fieldDefinitionName, objectSpaceTelecentric);
        SetStatus("视场定义已更新。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetApodization(string apodizationKind, double firstParameter, double secondParameter)
    {
        CaptureCurrentState();
        ApplyApodizationValue(apodizationKind, firstParameter, secondParameter);
        SetStatus("光瞳切趾已更新。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetBackend(string backendName)
    {
        if (!IsValidBackend(backendName))
        {
            return;
        }

        CaptureCurrentState();
        ApplyBackendValue(backendName);
        SetStatus($"后端已切换为 {backendName}。");
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }
}
