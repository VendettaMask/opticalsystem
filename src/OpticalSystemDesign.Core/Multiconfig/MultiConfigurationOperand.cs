using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Multiconfig;

public enum MultiConfigurationOperandKind
{
    Thickness,
    Curvature,
    Conic,
    SemiDiameter,
    ShapeCoefficient,
    GradientIndexCoefficient,
    ModelGlassCoefficient,
    Material,
    FieldX,
    FieldY,
    FieldWeight,
    Wavelength,
    WavelengthWeight,
    VignetteDecenterX,
    VignetteDecenterY,
    VignetteCompressionX,
    VignetteCompressionY,
    PrimaryWavelength,
    StopSurface,
    FieldDefinition,
    AfocalImageSpace,
    ObjectSpaceTelecentric,
    ApodizationType,
    ApodizationFactor,
    ApertureType,
    HideSurface,
    SkipRayDrawing,
    Temperature,
    Pressure,
    ChipZone,
    MechanicalSemiDiameter
}

/// <summary>One editor row; numeric or material values belong to the corresponding configuration surfaces.</summary>
public sealed record MultiConfigurationOperand(MultiConfigurationOperandKind Kind, int SurfaceNumber,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Parameter = null)
{
    public static string Code(MultiConfigurationOperandKind kind) => kind switch
    {
        MultiConfigurationOperandKind.Temperature => "TEMP",
        MultiConfigurationOperandKind.Pressure => "PRES",
        MultiConfigurationOperandKind.ChipZone => "CHZN",
        MultiConfigurationOperandKind.MechanicalSemiDiameter => "MCSD",
        MultiConfigurationOperandKind.Thickness => "THIC",
        MultiConfigurationOperandKind.Curvature => "CRVT",
        MultiConfigurationOperandKind.Conic => "CONN",
        MultiConfigurationOperandKind.SemiDiameter => "SDIA",
        MultiConfigurationOperandKind.ShapeCoefficient or MultiConfigurationOperandKind.GradientIndexCoefficient => "PRAM",
        MultiConfigurationOperandKind.ModelGlassCoefficient => "GLAS",
        MultiConfigurationOperandKind.Material => "GLSS",
        MultiConfigurationOperandKind.FieldX => "XFIE",
        MultiConfigurationOperandKind.FieldY => "YFIE",
        MultiConfigurationOperandKind.FieldWeight => "FLWT",
        MultiConfigurationOperandKind.Wavelength => "WAVE",
        MultiConfigurationOperandKind.WavelengthWeight => "WLWT",
        MultiConfigurationOperandKind.VignetteDecenterX => "FVDX",
        MultiConfigurationOperandKind.VignetteDecenterY => "FVDY",
        MultiConfigurationOperandKind.VignetteCompressionX => "FVCX",
        MultiConfigurationOperandKind.VignetteCompressionY => "FVCY",
        MultiConfigurationOperandKind.PrimaryWavelength => "PRWV",
        MultiConfigurationOperandKind.StopSurface => "STPS",
        MultiConfigurationOperandKind.FieldDefinition => "FLTP",
        MultiConfigurationOperandKind.AfocalImageSpace => "AFOC",
        MultiConfigurationOperandKind.ObjectSpaceTelecentric => "TELE",
        MultiConfigurationOperandKind.ApodizationType => "APDT",
        MultiConfigurationOperandKind.ApodizationFactor => "APDF",
        MultiConfigurationOperandKind.ApertureType => "SATP",
        MultiConfigurationOperandKind.HideSurface => "SDRW",
        MultiConfigurationOperandKind.SkipRayDrawing => "SRTS",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNumeric => Kind != MultiConfigurationOperandKind.Material;

    // Field/wavelength bindings use a one-based target in SurfaceNumber. Global
    // bindings use zero. Drawing rows keep a real surface target; only these
    // system-backed rows participate in surface remapping.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSystemParameter => Kind is MultiConfigurationOperandKind.FieldX or MultiConfigurationOperandKind.FieldY
        or MultiConfigurationOperandKind.FieldWeight or MultiConfigurationOperandKind.Wavelength or MultiConfigurationOperandKind.WavelengthWeight
        or MultiConfigurationOperandKind.VignetteDecenterX or MultiConfigurationOperandKind.VignetteDecenterY
        or MultiConfigurationOperandKind.VignetteCompressionX or MultiConfigurationOperandKind.VignetteCompressionY || IsGlobalParameter || IsSurfaceDrawing || IsMountDimension;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsGlobalParameter => Kind is MultiConfigurationOperandKind.Temperature or MultiConfigurationOperandKind.Pressure or MultiConfigurationOperandKind.PrimaryWavelength or MultiConfigurationOperandKind.StopSurface
        or MultiConfigurationOperandKind.FieldDefinition or MultiConfigurationOperandKind.AfocalImageSpace
        or MultiConfigurationOperandKind.ObjectSpaceTelecentric or MultiConfigurationOperandKind.ApodizationType
        or MultiConfigurationOperandKind.ApodizationFactor or MultiConfigurationOperandKind.ApertureType;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDiscrete => IsGlobalParameter && Kind is not (MultiConfigurationOperandKind.ApodizationFactor
        or MultiConfigurationOperandKind.Temperature or MultiConfigurationOperandKind.Pressure) || IsSurfaceDrawing;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsMountDimension => Kind is MultiConfigurationOperandKind.ChipZone or MultiConfigurationOperandKind.MechanicalSemiDiameter;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSurfaceDrawing => Kind is MultiConfigurationOperandKind.HideSurface or MultiConfigurationOperandKind.SkipRayDrawing;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Property => Kind switch
    {
        MultiConfigurationOperandKind.Thickness => "thickness",
        MultiConfigurationOperandKind.Curvature => "radius",
        MultiConfigurationOperandKind.Conic => "conic",
        MultiConfigurationOperandKind.SemiDiameter => "semiDiameter",
        MultiConfigurationOperandKind.ShapeCoefficient => SurfaceShapeParameters.Property(Parameter!),
        MultiConfigurationOperandKind.GradientIndexCoefficient => GradientIndexParameters.Property(Parameter!),
        MultiConfigurationOperandKind.ModelGlassCoefficient => ModelGlassParameters.Property(Parameter!),
        MultiConfigurationOperandKind.Material => "material",
        _ when IsSystemParameter => "system:" + Code(Kind).ToLowerInvariant(),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    public double Read(Optic optic)
    {
        if (!IsNumeric) throw new InvalidOperationException("材料行使用材料名称，请读取或编辑文本值。");
        if (IsSystemParameter)
        {
            ValidateSystemTarget(optic);
            return Kind switch
            {
                MultiConfigurationOperandKind.Temperature => optic.Environment.TemperatureCelsius,
                MultiConfigurationOperandKind.Pressure => optic.Environment.PressureAtmospheres,
                MultiConfigurationOperandKind.ChipZone => ValidateSurface(optic).ChipZone,
                MultiConfigurationOperandKind.MechanicalSemiDiameter => ValidateSurface(optic).MechanicalSemiDiameter,
                MultiConfigurationOperandKind.FieldX => optic.Fields[SurfaceNumber - 1].X,
                MultiConfigurationOperandKind.FieldY => optic.Fields[SurfaceNumber - 1].Y,
                MultiConfigurationOperandKind.FieldWeight => optic.Fields[SurfaceNumber - 1].Weight,
                MultiConfigurationOperandKind.Wavelength => optic.Wavelengths[SurfaceNumber - 1].Micrometers,
                MultiConfigurationOperandKind.VignetteDecenterX => optic.Fields[SurfaceNumber - 1].VignetteDecenterX,
                MultiConfigurationOperandKind.VignetteDecenterY => optic.Fields[SurfaceNumber - 1].VignetteDecenterY,
                MultiConfigurationOperandKind.VignetteCompressionX => optic.Fields[SurfaceNumber - 1].VignetteFactorX,
                MultiConfigurationOperandKind.VignetteCompressionY => optic.Fields[SurfaceNumber - 1].VignetteFactorY,
                MultiConfigurationOperandKind.PrimaryWavelength => PrimaryWavelengthNumber(optic),
                MultiConfigurationOperandKind.StopSurface => optic.SurfaceGroup.Items.Single(s => s.IsStop).Number,
                MultiConfigurationOperandKind.FieldDefinition => (int)optic.FieldDefinition,
                MultiConfigurationOperandKind.AfocalImageSpace => optic.ImageSpaceAfocal ? 1 : 0,
                MultiConfigurationOperandKind.ObjectSpaceTelecentric => optic.ObjectSpaceTelecentric ? 1 : 0,
                MultiConfigurationOperandKind.ApertureType => ApertureCode(optic.Aperture.Kind),
                MultiConfigurationOperandKind.ApodizationType => ApodizationState(optic).Type,
                MultiConfigurationOperandKind.ApodizationFactor => ApodizationState(optic).Factor,
                MultiConfigurationOperandKind.HideSurface => ValidateSurface(optic).Drawing.HideSurface ? 1 : 0,
                MultiConfigurationOperandKind.SkipRayDrawing => ValidateSurface(optic).Drawing.SkipRayDrawing ? 1 : 0,
                _ => optic.Wavelengths[SurfaceNumber - 1].Weight
            };
        }
        var surface = ValidateSurface(optic);
        var value = Kind switch
        {
            MultiConfigurationOperandKind.Thickness => surface.Thickness,
            MultiConfigurationOperandKind.Curvature => SurfaceCurvatureParameter.Read(surface),
            MultiConfigurationOperandKind.Conic => surface.Conic,
            MultiConfigurationOperandKind.SemiDiameter => surface.SemiDiameter,
            MultiConfigurationOperandKind.ShapeCoefficient => SurfaceShapeParameters.Read(surface, Parameter!),
            MultiConfigurationOperandKind.GradientIndexCoefficient => GradientIndexParameters.Read(surface, Parameter!),
            MultiConfigurationOperandKind.ModelGlassCoefficient => ModelGlassParameters.Read(surface, Parameter!),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind))
        };
        if (!double.IsFinite(value)) throw new InvalidOperationException("多配置数值行必须是有限值。");
        return value;
    }

    public string ReadText(Optic optic)
    {
        if (IsNumeric) throw new InvalidOperationException("数值行使用数值读取接口。");
        return ValidateSurface(optic).Material;
    }

    public void ValidateSystemValue(Optic optic, double value)
    {
        ValidateSystemTarget(optic);
        if (Kind == MultiConfigurationOperandKind.Temperature && !Domain.OpticalEnvironment.IsValidTemperature(value)
            || (Kind == MultiConfigurationOperandKind.Pressure || IsMountDimension) && value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), Code(Kind));
        if (IsDiscrete)
        {
            var maximum = Kind switch
            {
                MultiConfigurationOperandKind.PrimaryWavelength => optic.Wavelengths.Count,
                MultiConfigurationOperandKind.StopSurface => optic.SurfaceGroup.Items.Count - 2,
                MultiConfigurationOperandKind.FieldDefinition => 3,
                MultiConfigurationOperandKind.ApodizationType => 2,
                MultiConfigurationOperandKind.ApertureType => 5,
                _ => 1
            };
            var minimum = Kind is MultiConfigurationOperandKind.PrimaryWavelength or MultiConfigurationOperandKind.StopSurface ? 1 : 0;
            if (!double.IsFinite(value) || value != Math.Truncate(value) || value < minimum || value > maximum)
                throw new ArgumentOutOfRangeException(nameof(value), $"{Code(Kind)} requires an integer in [{minimum}, {maximum}].");
        }
        if (Kind == MultiConfigurationOperandKind.ApertureType) _ = ApertureKindFromCode(value);
        if (!double.IsFinite(value) || Kind == MultiConfigurationOperandKind.Wavelength && value < .001
            || Kind is MultiConfigurationOperandKind.FieldWeight or MultiConfigurationOperandKind.WavelengthWeight or MultiConfigurationOperandKind.ApodizationFactor && value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "波长必须至少为 0.001 µm，权重不能为负数，所有值必须有限。");
    }

    public void WriteSystemValue(Optic optic, double value)
    {
        ValidateSystemValue(optic, value);
        switch (Kind)
        {
            case MultiConfigurationOperandKind.Temperature: optic.Environment.TemperatureCelsius = value; break;
            case MultiConfigurationOperandKind.Pressure: optic.Environment.PressureAtmospheres = value; break;
            case MultiConfigurationOperandKind.ChipZone: ValidateSurface(optic).ChipZone = value; break;
            case MultiConfigurationOperandKind.MechanicalSemiDiameter: ValidateSurface(optic).MechanicalSemiDiameter = value; break;
            case MultiConfigurationOperandKind.PrimaryWavelength:
                for (var i = 0; i < optic.Wavelengths.Count; i++) optic.Wavelengths[i].IsPrimary = i + 1 == value;
                break;
            case MultiConfigurationOperandKind.StopSurface:
                foreach (var surface in optic.SurfaceGroup.Items) surface.IsStop = surface.Number == value;
                if (optic.Aperture.Kind == Apertures.ApertureKind.FloatByStopSize)
                    optic.Aperture.Value = optic.SurfaceGroup.Items.Single(s => s.IsStop).SemiDiameter;
                break;
            case MultiConfigurationOperandKind.FieldDefinition: optic.FieldDefinition = (Domain.FieldDefinitionKind)(int)value; break;
            case MultiConfigurationOperandKind.AfocalImageSpace: optic.ImageSpaceAfocal = value == 1; break;
            case MultiConfigurationOperandKind.ObjectSpaceTelecentric:
                optic.ObjectSpaceTelecentric = optic.Aperture.ObjectSpaceTelecentric = value == 1; break;
            case MultiConfigurationOperandKind.HideSurface:
                var hidden = ValidateSurface(optic);
                hidden.Drawing = hidden.Drawing with { HideSurface = value == 1 };
                return;
            case MultiConfigurationOperandKind.SkipRayDrawing:
                var skipped = ValidateSurface(optic);
                skipped.Drawing = skipped.Drawing with { SkipRayDrawing = value == 1 };
                return;
            case MultiConfigurationOperandKind.ApertureType:
                optic.Aperture.Kind = ApertureKindFromCode(value);
                if (optic.Aperture.Kind == Apertures.ApertureKind.FloatByStopSize)
                    optic.Aperture.Value = optic.SurfaceGroup.ApertureRadius();
                break;
            case MultiConfigurationOperandKind.ApodizationType:
                optic.Apodization = new Apodization.ZemaxApodization((Apodization.ZemaxApodizationType)(int)value, ApodizationState(optic).Factor);
                break;
            case MultiConfigurationOperandKind.ApodizationFactor:
                optic.Apodization = new Apodization.ZemaxApodization((Apodization.ZemaxApodizationType)ApodizationState(optic).Type, value);
                break;
            case MultiConfigurationOperandKind.FieldX: optic.Fields[SurfaceNumber - 1].X = value; break;
            case MultiConfigurationOperandKind.FieldY: optic.Fields[SurfaceNumber - 1].Y = value; break;
            case MultiConfigurationOperandKind.FieldWeight: optic.Fields[SurfaceNumber - 1].Weight = value; break;
            case MultiConfigurationOperandKind.Wavelength: optic.Wavelengths[SurfaceNumber - 1].Micrometers = value; break;
            case MultiConfigurationOperandKind.WavelengthWeight: optic.Wavelengths[SurfaceNumber - 1].Weight = value; break;
            case MultiConfigurationOperandKind.VignetteDecenterX: optic.Fields[SurfaceNumber - 1].VignetteDecenterX = value; break;
            case MultiConfigurationOperandKind.VignetteDecenterY: optic.Fields[SurfaceNumber - 1].VignetteDecenterY = value; break;
            case MultiConfigurationOperandKind.VignetteCompressionX: optic.Fields[SurfaceNumber - 1].VignetteFactorX = value; break;
            case MultiConfigurationOperandKind.VignetteCompressionY: optic.Fields[SurfaceNumber - 1].VignetteFactorY = value; break;
        }
        optic.InvalidateRayTraceCache();
    }

    private void ValidateSystemTarget(Optic optic)
    {
        if (IsSurfaceDrawing || IsMountDimension) { _ = ValidateSurface(optic); return; }
        if (IsGlobalParameter)
        {
            if (SurfaceNumber != 0 || Parameter is not null)
                throw new ArgumentException("Global configuration operands use target 0 and no surface parameter.");
            return;
        }
        if (!IsSystemParameter || Parameter is not null || SurfaceNumber < 1 || SurfaceNumber >
            (Kind is MultiConfigurationOperandKind.Wavelength or MultiConfigurationOperandKind.WavelengthWeight
                ? optic.Wavelengths.Count : optic.Fields.Count))
            throw new ArgumentException("多配置行必须引用有效的一基视场号或波长号，且不能附带表面参数。");
    }

    // Keep the existing enum ordinals for saved native projects. SATP has its own numbering.
    public static int ApertureCode(Apertures.ApertureKind kind) => kind switch
    {
        Apertures.ApertureKind.ParaxialWorkingFNumber => 4,
        Apertures.ApertureKind.ObjectConeAngle => 5,
        _ => (int)kind
    };

    public static Apertures.ApertureKind ApertureKindFromCode(double value) => value switch
    {
        0 => Apertures.ApertureKind.EntrancePupilDiameter,
        1 => Apertures.ApertureKind.FNumber,
        2 => Apertures.ApertureKind.NumericalAperture,
        3 => Apertures.ApertureKind.FloatByStopSize,
        4 => Apertures.ApertureKind.ParaxialWorkingFNumber,
        5 => Apertures.ApertureKind.ObjectConeAngle,
        _ => throw new ArgumentOutOfRangeException(nameof(value), "Unknown system aperture type.")
    };

    private static (int Type, double Factor) ApodizationState(Optic optic) => optic.Apodization switch
    {
        null => (0, 0),
        Apodization.ZemaxApodization model => ((int)model.Type, model.Factor),
        _ => throw new NotSupportedException("APDT/APDF require the system's Zemax pupil apodization model.")
    };

    private static int PrimaryWavelengthNumber(Optic optic)
    {
        var primary = optic.Wavelengths.Select((wave, index) => (wave, index)).FirstOrDefault(p => p.wave.IsPrimary);
        return primary.wave is null ? 1 : primary.index + 1;
    }

    private Domain.OpticalSurface ValidateSurface(Optic optic)
    {
        if (!Enum.IsDefined(Kind) || SurfaceNumber < 0 || SurfaceNumber == 0 && Kind != MultiConfigurationOperandKind.Thickness && !IsSurfaceDrawing)
            throw new ArgumentException("多配置行类型或表面号无效；物面仅支持有限物距。");
        var surface = optic.SurfaceGroup.Items.SingleOrDefault(surface => surface.Number == SurfaceNumber)
            ?? throw new ArgumentOutOfRangeException(nameof(SurfaceNumber), "多配置行引用的表面不存在。");
        if (SurfaceNumber == 0 && Kind == MultiConfigurationOperandKind.Thickness && !double.IsFinite(surface.Thickness))
            throw new ArgumentException("物面多配置行仅支持有限物距。");
        if (Kind is MultiConfigurationOperandKind.ShapeCoefficient or MultiConfigurationOperandKind.GradientIndexCoefficient or MultiConfigurationOperandKind.ModelGlassCoefficient
            ? string.IsNullOrWhiteSpace(Parameter) : Parameter is not null)
            throw new ArgumentException("多配置参数行必须保留其实际系数身份。");
        return surface;
    }

    public static void ValidateRows(IReadOnlyList<MultiConfigurationOperand>? rows, IReadOnlyList<Optic> configurations)
    {
        if (rows is null) return;
        if (rows.Count > 4096) throw new ArgumentException("多配置操作数行数不能超过 4096。");
        if (rows.Distinct().Count() != rows.Count) throw new ArgumentException("同一参数和表面不能重复定义多配置行。");
        foreach (var row in rows)
        {
            if (row is null) throw new ArgumentException("多配置操作数行不能为空。");
            foreach (var optic in configurations)
                if (row.IsNumeric) row.Read(optic); else row.ReadText(optic);
        }
    }
}
