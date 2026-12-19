using System.ComponentModel;
using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using LensLengthUnit = OpticalSystemDesign.Application.Contracts.LensLengthUnitDto;

namespace OpticalSystemDesign.App.ViewModels;

public sealed class SurfaceEditorRow
{
    public SurfaceEditorRow(SurfaceRowDto source, bool isLastSurface = false)
    {
        Number = source.Number;
        LensLengthUnit = source.LensLengthUnit;
        Label = source.Label;
        Radius = source.Radius;
        Thickness = source.Thickness;
        Material = source.Material;
        Coating = source.Coating;
        SemiDiameter = source.SemiDiameter;
        SemiDiameterFixed = source.SemiDiameterFixed;
        Conic = source.Conic;
        IsStop = source.IsStop;
        GeometryKind = source.GeometryKind;
        CoatingKind = source.CoatingKind;
        InteractionKind = source.InteractionKind;
        ApertureKind = source.ApertureKind;
        GratingOrder = source.GratingOrder;
        GratingPeriodMicrometers = source.GratingPeriodMicrometers;
        GrooveOrientationAngleDegrees = source.GrooveOrientationAngleDegrees;
        ThinLensFocalLength = source.ThinLensFocalLength;
        RadiusVariable = source.RadiusVariable;
        RadiusSolve = source.RadiusSolve ?? new RadiusSolveDto(
            source.RadiusVariable ? RadiusSolveKind.Variable : RadiusSolveKind.Fixed);
        ThicknessVariable = source.ThicknessVariable;
        ShapeVariables = source.ShapeVariables ?? Array.Empty<string>();
        ThicknessSolve = source.ThicknessSolve ?? new ThicknessSolveDto(
            source.ThicknessVariable ? ThicknessSolveKind.Variable : ThicknessSolveKind.Fixed);
        SemiDiameterSolve = source.SemiDiameterSolve ?? new SemiDiameterSolveDto(
            source.SemiDiameterFixed ? SemiDiameterSolveKind.Fixed : SemiDiameterSolveKind.Automatic);
        SurfaceRole = Number == 0
            ? "物面"
            : isLastSurface
                ? "像面"
                : IsStop
                    ? "光阑"
                    : "普通面";
        ParaxialLens = source.ParaxialLens;
        Birefringent = source.Birefringent;
        DiffractiveSurfaceType = source.DiffractiveSurfaceType;
        GradientIndexSurfaceType = source.GradientIndexSurfaceType;
        SurfaceType = source.IsCoordinateReference ? source.InteractionKind == "忽略面" ? "忽略面" : "坐标间断"
            : Birefringent is { } crystal ? crystal.IsExit ? "双折射输出" : "双折射输入"
            : ParaxialLens is { } paraxial
            ? paraxial.PowerXPerMillimeter == paraxial.PowerYPerMillimeter ? "近轴面" : "近轴 XY 面"
            : DiffractiveSurfaceType ?? GradientIndexSurfaceType ?? SurfaceTypeForGeometry(GeometryKind);
        GeometryComputable = source.GeometryComputable;
        Inspection = source.Inspection;
        GeometryDefinition = source.GeometryDefinition;
        MechanicalSemiDiameter = source.MechanicalSemiDiameter ?? SemiDiameter;
        ExtensionZone = source.ChipZone ?? 0;
        ThermalExpansionPpmPerC = source.ThermalExpansionPpmPerC;
        CanOptimize = Number > 0 && !isLastSurface;
        IsLastSurface = isLastSurface;
        IsCoordinateReference = source.IsCoordinateReference;
        IsReflective = source.IsReflective;
        SurfaceColor = source.SurfaceColor;
        Drawing = source.Drawing ?? new();
    }

    public int Number { get; }
    public LensLengthUnit LensLengthUnit { get; }
    public string LengthUnitSymbol => LensLengthUnit.Symbol();
    private double MillimetersPerUnit => LensLengthUnit.Millimeters();
    private double ParseLength(string text, string error)
    {
        var value = ParseNumber(text, error) * MillimetersPerUnit;
        if (!double.IsFinite(value)) throw new FormatException(error);
        return value;
    }
    public bool IsCoordinateReference { get; }
    public bool IsReflective { get; }
    public string? SurfaceColor { get; }
    public SurfaceDrawingOptionsDto Drawing { get; }

    internal static string SurfaceTypeForGeometry(string geometryKind) =>
        geometryKind is "平面" or "标准球面/圆锥" ? "标准面" : geometryKind;

    public string Label { get; set; }
    public double Radius { get; set; }
    public double Thickness { get; set; }
    public bool IsLastSurface { get; }
    public string RadiusDisplay
    {
        get => !double.IsFinite(Radius) || Math.Abs(Radius) <= 1e-15
            ? NumericDisplayFormatter.Format(double.PositiveInfinity)
            : NumericDisplayFormatter.Format(Radius / MillimetersPerUnit);
        set
        {
            var text = value?.Trim() ?? string.Empty;
            if (text.Length == 0
                || text.Equals("无限", StringComparison.OrdinalIgnoreCase)
                || text.Equals("∞", StringComparison.OrdinalIgnoreCase)
                || text.Equals("inf", StringComparison.OrdinalIgnoreCase)
                || text.Equals("infinity", StringComparison.OrdinalIgnoreCase))
            {
                Radius = 0;
                return;
            }

            var current = ParseLength(text, "曲率半径请输入有限数值；平面可输入 ∞。");
            Radius = Math.Abs(current) <= 1e-15 ? 0 : current;
        }
    }

    public string ThicknessDisplay
    {
        get => IsLastSurface
            ? "-"
            : NumericDisplayFormatter.Format(Thickness / MillimetersPerUnit);
        set
        {
            if (IsLastSurface)
            {
                return;
            }

            var text = value?.Trim() ?? string.Empty;
            if (Number == 0 && (text is "∞" or "无限"
                || text.Equals("inf", StringComparison.OrdinalIgnoreCase)
                || text.Equals("infinity", StringComparison.OrdinalIgnoreCase)))
            {
                Thickness = double.PositiveInfinity;
                return;
            }
            Thickness = ParseLength(text, Number == 0
                ? "物面厚度请输入有限数值或 ∞。"
                : "厚度请输入有限数值。");
        }
    }
    public string Material { get; set; }
    public string MaterialDisplay
    {
        get => HasOpticalMaterial ? Material : string.Empty;
        set => Material = string.IsNullOrWhiteSpace(value) ? "Air" : value.Trim();
    }

    public bool HasOpticalMaterial =>
        !string.IsNullOrWhiteSpace(Material)
        && !string.Equals(Material, "Air", StringComparison.OrdinalIgnoreCase);
    public string Coating { get; set; }
    public double SemiDiameter { get; set; }
    public bool SemiDiameterFixed { get; set; }
    public string SemiDiameterDisplay
    {
        get => NumericDisplayFormatter.Format(SemiDiameter / MillimetersPerUnit);
        set
        {
            var text = value?.Trim() ?? string.Empty;
            var error = LensLengthUnit == LensLengthUnit.Millimeter ? "净口径请输入不小于 0.1 的有限数值。"
                : $"净半径请输入不小于 {0.1 / MillimetersPerUnit:G6} {LengthUnitSymbol} 的有限数值。";
            var current = ParseLength(text, error);
            if (current < 0.1) throw new FormatException(error);
            SemiDiameter = current;
        }
    }

    private static double ParseNumber(string text, string error)
    {
        if ((double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            && double.IsFinite(value))
        {
            return value;
        }
        throw new FormatException(error);
    }
    public double Conic { get; set; }
    public bool IsStop { get; set; }
    public string GeometryKind { get; set; }
    public string CoatingKind { get; set; }
    public string InteractionKind { get; set; }
    public string ApertureKind { get; set; }
    public int GratingOrder { get; set; }
    public double GratingPeriodMicrometers { get; set; }
    public double GrooveOrientationAngleDegrees { get; set; }
    public double ThinLensFocalLength { get; set; }
    public bool RadiusVariable { get; set; }
    public RadiusSolveDto RadiusSolve { get; }
    public bool ThicknessVariable { get; set; }
    public IReadOnlyList<string> ShapeVariables { get; }
    public bool ConicVariable => ShapeVariables.Contains("conic");
    public ThicknessSolveDto ThicknessSolve { get; }
    public SemiDiameterSolveDto SemiDiameterSolve { get; }
    public bool CanOptimize { get; }
    public bool GeometryComputable { get; }
    public SurfaceInspectionDto? Inspection { get; }
    public SurfaceGeometryDefinitionDto? GeometryDefinition { get; }
    public string SurfaceRole { get; }
    public bool ShowSurfaceRole => Number == 0 || IsLastSurface || IsStop;
    public string SurfaceType { get; }
    public ParaxialLensSurfaceDto? ParaxialLens { get; }
    public BirefringentSurfaceDto? Birefringent { get; }
    public string? DiffractiveSurfaceType { get; }
    public string? GradientIndexSurfaceType { get; }
    public double ExtensionZone { get; private set; }
    public string ExtensionZoneDisplay
    {
        get => NumericDisplayFormatter.Format(ExtensionZone / MillimetersPerUnit);
        set
        {
            var error = $"延伸区请输入有限非负数值，单位为 {LengthUnitSymbol}。";
            var current = ParseLength(value?.Trim() ?? string.Empty, error);
            if (current < 0 || !double.IsFinite(SemiDiameter + current)) throw new FormatException(error);
            ExtensionZone = current;
        }
    }
    public double MechanicalSemiDiameter { get; set; }
    public string MechanicalSemiDiameterDisplay => NumericDisplayFormatter.Format(MechanicalSemiDiameter / MillimetersPerUnit);
    public double? ThermalExpansionPpmPerC { get; private set; }
    public string ThermalExpansionDisplay
    {
        get => ThermalExpansionPpmPerC is { } value ? NumericDisplayFormatter.Format(value) : "未提供";
        set
        {
            if (value?.Trim() == "未提供" && ThermalExpansionPpmPerC is null) return;
            ThermalExpansionPpmPerC = ParseNumber(value?.Trim() ?? string.Empty, "TCE 请输入有限数值，单位为 10⁻⁶/°C；允许负值。");
        }
    }

    public SurfaceRowDto ToDto() => new(
        Number,
        Label,
        Radius,
        Thickness,
        Material,
        Coating,
        SemiDiameter,
        Conic,
        IsStop,
        GeometryKind,
        CoatingKind,
        InteractionKind,
        ApertureKind,
        GratingOrder,
        GratingPeriodMicrometers,
        GrooveOrientationAngleDegrees,
        ThinLensFocalLength,
        RadiusVariable,
        ThicknessVariable,
        SemiDiameterFixed,
        GeometryComputable,
        Inspection,
        RadiusSolve,
        ThermalExpansionPpmPerC: ThermalExpansionPpmPerC,
        ChipZone: ExtensionZone,
        IsCoordinateReference: IsCoordinateReference,
        IsReflective: IsReflective,
        SurfaceColor: SurfaceColor,
        Drawing: Drawing,
        LensLengthUnit: LensLengthUnit,
        ParaxialLens: ParaxialLens,
        Birefringent: Birefringent,
        DiffractiveSurfaceType: DiffractiveSurfaceType,
        GradientIndexSurfaceType: GradientIndexSurfaceType);

    public override string ToString() => $"{Number}: {Label}";
}

public sealed class MeritOperandEditorRow : INotifyPropertyChanged
{
    private MeritOperandTypeDto? _typeMetadata;
    private string _type = string.Empty;
    private string _error = string.Empty;
    public event PropertyChangedEventHandler? PropertyChanged;

    public MeritOperandEditorRow(MeritOperandRowDto source, MeritOperandTypeDto? typeMetadata = null)
    {
        Index = source.Index;
        Enabled = source.Enabled;
        Type = source.Type;
        Surface = source.Surface;
        Field = source.Field;
        Wavelength = source.Wavelength;
        Hx = source.Hx;
        Hy = source.Hy;
        Px = source.Px;
        Py = source.Py;
        Target = source.Target;
        Weight = source.Weight;
        Value = source.Value;
        Contribution = source.Contribution;
        Comment = source.Comment;
        Error = source.Error;
        PupilRings = source.PupilRings;
        PupilArms = source.PupilArms;
        PupilObscuration = source.PupilObscuration;
        PupilSampling = source.PupilSampling;
        SpatialFrequency = source.SpatialFrequency;
        IgnoreLateralColor = source.IgnoreLateralColor;
        PolychromaticReference = source.PolychromaticReference;
        CompatibilityOnly = source.CompatibilityOnly;
        ApplyTypeMetadata(typeMetadata);
        CompatibilityOnly |= source.CompatibilityOnly;
        _preserveMissingData5 = CompatibilityOnly && !source.ZemaxData5.HasValue;
        _preserveMissingData6 = CompatibilityOnly && !source.ZemaxData6.HasValue;
        if (HasZemaxParameters)
        {
            Parameter1 = source.ZemaxInt1 ?? source.Surface;
            Parameter2 = source.ZemaxInt2 ?? source.Wavelength;
            Parameter3 = source.ZemaxData1 ?? source.Hx;
            Parameter4 = source.ZemaxData2 ?? source.Hy;
            Parameter5 = source.ZemaxData3 ?? source.Px;
            Parameter6 = source.ZemaxData4 ?? source.Py;
            Parameter7 = source.ZemaxData5 ?? 0;
            Parameter8 = source.ZemaxData6 ?? 0;
        }
        else
        {
            Parameter1 = source.Surface;
            Parameter2 = source.Field;
            Parameter3 = source.Wavelength;
            Parameter4 = source.Hx;
            Parameter5 = source.Hy;
            Parameter6 = source.Px;
            Parameter7 = source.Py;
        }
    }

    public int Index { get; set; }
    public bool Enabled { get; set; }
    public string Type
    {
        get => _type;
        set { if (_type == value) return; _type = value; PropertyChanged?.Invoke(this, new(nameof(Type))); }
    }
    public int Surface { get; set; }
    public int Field { get; set; }
    public int Wavelength { get; set; }
    public double Hx { get; set; }
    public double Hy { get; set; }
    public double Px { get; set; }
    public double Py { get; set; }
    public double Target { get; set; }
    public double Weight { get; set; }
    public double Value { get; set; }
    public double Contribution { get; set; }
    public string Comment { get; set; }
    public string Error
    {
        get => _error;
        set { if (_error == value) return; _error = value; PropertyChanged?.Invoke(this, new(nameof(Error))); }
    }
    public int PupilRings { get; set; }
    public int PupilArms { get; set; }
    public double PupilObscuration { get; set; }
    public string PupilSampling { get; set; }
    public double SpatialFrequency { get; set; }
    public bool IgnoreLateralColor { get; set; }
    public bool PolychromaticReference { get; set; }
    public bool CompatibilityOnly { get; set; }
    public double Parameter1 { get; set; }
    public double Parameter2 { get; set; }
    public double Parameter3 { get; set; }
    public double Parameter4 { get; set; }
    public double Parameter5 { get; set; }
    public double Parameter6 { get; set; }
    public double Parameter7 { get; set; }
    public double Parameter8 { get; set; }

    private readonly bool _preserveMissingData5;
    private readonly bool _preserveMissingData6;
    public bool HasZemaxParameters => _typeMetadata?.Parameters is { Count: >= 6 and <= 8 };

    // The integer slots can also hold surface, configuration and wavelength
    // numbers. Only remap references into this merit table.
    private bool IsRowReference(string slot) => !CompatibilityOnly && HasZemaxParameters &&
        _typeMetadata!.Parameters!.Any(p => p.Slot == slot && p.ValueKind is "RowReference" or "RowRangeEnd");

    internal IEnumerable<int> ReferencedRows()
    {
        if (IsRowReference("Int1") && Parameter1 > 0) yield return CheckedInteger(Parameter1);
        if (IsRowReference("Int2") && Parameter2 > 0) yield return CheckedInteger(Parameter2);
    }

    internal void RemapRowReferences(Func<int, int> map)
    {
        if (IsRowReference("Int1")) Parameter1 = map(CheckedInteger(Parameter1));
        if (IsRowReference("Int2")) Parameter2 = map(CheckedInteger(Parameter2));
    }

    public void ApplyTypeMetadata(MeritOperandTypeDto? metadata)
    {
        _typeMetadata = metadata;
        if (metadata is not null)
        {
            CompatibilityOnly = metadata.CompatibilityOnly;
        }
    }

    public string ParameterLabel(int index)
    {
        if (HasZemaxParameters && index >= 0 && index < _typeMetadata!.Parameters!.Count)
        {
            var parameter = _typeMetadata!.Parameters![index];
            return string.IsNullOrWhiteSpace(parameter.Unit)
                ? parameter.DisplayName
                : $"{parameter.DisplayName} ({parameter.Unit})";
        }

        if (HasZemaxParameters)
        {
            return "Unused";
        }

        return index switch
        {
            0 => "Surface",
            1 => "Field",
            2 => "Wavelength",
            3 => "Hx",
            4 => "Hy",
            5 => "Px",
            6 => "Py",
            _ => string.Empty
        };
    }

    public bool IsParameterEditable(int index) =>
        HasZemaxParameters
            ? index >= 0 && index < _typeMetadata!.Parameters!.Count && _typeMetadata.Parameters[index].IsEditable && !CompatibilityOnly
            : index is >= 0 and < 7;

    public bool IsDirective => Type.Equals("DMFS", StringComparison.OrdinalIgnoreCase);

    public bool IsComment => Type.Equals("BLNK", StringComparison.OrdinalIgnoreCase);

    public bool IsBlank => IsDirective || IsComment;

    public string ValueDisplay => double.IsFinite(Value) ? NumericDisplayFormatter.Format(Value) : "-";

    public string ContributionDisplay => double.IsFinite(Contribution) ? NumericDisplayFormatter.Format(Contribution) : "-";

    public MeritOperandRowDto ToDto()
    {
        var surface = HasZemaxParameters ? Surface : CheckedInteger(Parameter1);
        var field = HasZemaxParameters ? Field : CheckedInteger(Parameter2);
        var wavelength = HasZemaxParameters ? Wavelength : CheckedInteger(Parameter3);
        var hx = HasZemaxParameters ? Hx : Parameter4;
        var hy = HasZemaxParameters ? Hy : Parameter5;
        var px = HasZemaxParameters ? Px : Parameter6;
        var py = HasZemaxParameters ? Py : Parameter7;
        return new MeritOperandRowDto(
            Index,
            Enabled,
            Type,
            surface,
            field,
            wavelength,
            hx,
            hy,
            px,
            py,
            Target,
            Weight,
            Value,
            Contribution,
            Comment,
            Error,
            PupilRings,
            PupilArms,
            PupilObscuration,
            PupilSampling,
            SpatialFrequency,
            IgnoreLateralColor,
            PolychromaticReference,
            CompatibilityOnly,
            HasZemaxParameters ? CheckedInteger(Parameter1) : null,
            HasZemaxParameters ? CheckedInteger(Parameter2) : null,
            HasZemaxParameters ? Parameter3 : null,
            HasZemaxParameters ? Parameter4 : null,
            HasZemaxParameters ? Parameter5 : null,
            HasZemaxParameters ? Parameter6 : null,
            HasZemaxParameters && _typeMetadata!.Parameters!.Count > 6 && !(CompatibilityOnly && _preserveMissingData5) ? Parameter7 : null,
            HasZemaxParameters && _typeMetadata!.Parameters!.Count > 7 && !(CompatibilityOnly && _preserveMissingData6) ? Parameter8 : null);
    }

    private static int CheckedInteger(double value)
    {
        if (!double.IsFinite(value) || value < int.MinValue || value > int.MaxValue || value != Math.Truncate(value))
        {
            throw new InvalidOperationException($"Zemax integer parameter must be an integer, but was {value}.");
        }

        return checked((int)value);
    }
}

public sealed class FieldEditorRow
{
    public FieldEditorRow(FieldRowDto source)
    {
        Index = source.Index;
        Label = source.Label;
        X = source.X;
        Y = source.Y;
        VignetteFactorX = source.VignetteFactorX;
        VignetteFactorY = source.VignetteFactorY;
        VignetteDecenterX = source.VignetteDecenterX;
        VignetteDecenterY = source.VignetteDecenterY;
        VignetteAngleDegrees = source.VignetteAngleDegrees;
        Weight = source.Weight;
    }

    public int Index { get; }
    public string Label { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double VignetteFactorX { get; set; }
    public double VignetteFactorY { get; set; }
    public double VignetteDecenterX { get; set; }
    public double VignetteDecenterY { get; set; }
    public double VignetteAngleDegrees { get; set; }
    public double Weight { get; set; }

    public FieldRowDto ToDto() => new(Index, Label, X, Y, VignetteFactorX, VignetteFactorY, Weight, VignetteDecenterX, VignetteDecenterY, VignetteAngleDegrees);
}

public sealed class WavelengthEditorRow
{
    public WavelengthEditorRow(WavelengthRowDto source)
    {
        Index = source.Index;
        Label = source.Label;
        Nanometers = source.Nanometers;
        Weight = source.Weight;
        IsPrimary = source.IsPrimary;
    }

    public int Index { get; }
    public string Label { get; set; }
    public double Nanometers { get; set; }
    public double Weight { get; set; }
    public bool IsPrimary { get; set; }

    public WavelengthRowDto ToDto() => new(Index, Label, Nanometers, Weight, IsPrimary);
}
