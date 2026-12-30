using System.ComponentModel;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.App.Panels;

public sealed class ToleranceOperandEditorRow : INotifyPropertyChanged
{
    private int _index;
    private bool _enabled;
    private ToleranceOperandKind _kind;
    private int _surfaceNumber;
    private double _minimum;
    private double _maximum;
    private ToleranceDistribution _distribution;
    private bool _freezeSolve;
    private string? _inheritedStatistics;
    private readonly int _normalSigmaSpan;
    private readonly UserDefinedDistribution? _distributionTable;
    private string _comment = string.Empty;
    private int _endSurfaceNumber;
    private int _parameterIndex;
    private double? _testWavelengthMicrometers;
    private int _minimumZernikeTerm;
    private int _maximumZernikeTerm;
    private IsoSurfaceFormUnit _isoUnit;
    private IsoSurfaceFormStatistics _isoStatistics;

    public ToleranceOperandEditorRow(ToleranceOperandDto source)
    {
        Index = source.Index;
        Enabled = source.Enabled;
        _kind = source.Kind;
        SurfaceNumber = source.SurfaceNumber;
        Minimum = source.Minimum;
        _maximum = source.Maximum;
        Distribution = source.Distribution;
        FreezeSolve = source.FreezeSolve;
        _normalSigmaSpan = source.NormalSigmaSpan;
        _distributionTable = source.DistributionTable;
        Comment = source.Comment;
        EndSurfaceNumber = source.EndSurfaceNumber;
        ParameterIndex = source.ParameterIndex;
        TestWavelengthMicrometers = source.TestWavelengthMicrometers;
        MinimumZernikeTerm = source.MinimumZernikeTerm;
        MaximumZernikeTerm = source.MaximumZernikeTerm;
        IsoUnit = source.IsoUnit;
        IsoStatistics = source.IsoStatistics;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index
    {
        get => _index;
        set => SetField(ref _index, value, nameof(Index));
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetField(ref _enabled, value, nameof(Enabled));
    }

    public ToleranceOperandKind Kind
    {
        get => _kind;
        set
        {
            if (SetField(ref _kind, value, nameof(Kind)))
            {
                if (value.SurfaceFormModeFor().HasValue) Minimum = -Maximum;
                if (value.UsesIsoUnits()) Distribution = ToleranceDistribution.Normal;
                if (value != ToleranceOperandKind.Statistics && Distribution == ToleranceDistribution.UserDefined)
                    Distribution = ToleranceDistribution.Normal;
                if (value == ToleranceOperandKind.FringeZernikeIrregularity)
                {
                    MaximumZernikeTerm = Math.Min(MaximumZernikeTerm, OpticalSystemDesign.Core.Analysis.ZernikeFitEngine.MaximumFringeTerm);
                    MinimumZernikeTerm = Math.Min(MinimumZernikeTerm, MaximumZernikeTerm);
                }
                OnPropertyChanged(nameof(Code));
                if (!CanFreezeSolve) FreezeSolve = false;
                OnPropertyChanged(nameof(CanFreezeSolve));
                OnPropertyChanged(nameof(StatisticsCell));
                OnPropertyChanged(nameof(DistributionText));
                OnPropertyChanged(nameof(HasIsoUnit));
                OnPropertyChanged(nameof(FringeWavelength));
                OnPropertyChanged(nameof(FirstTerm));
                OnPropertyChanged(nameof(LastTerm));
            }
        }
    }

    public string Code
    {
        get => CodeFor(Kind);
        set
        {
            if (TryParseCode(value, out var kind))
            {
                Kind = kind;
                return;
            }

            OnPropertyChanged(nameof(Code));
        }
    }

    public int SurfaceNumber
    {
        get => _surfaceNumber;
        set => SetField(ref _surfaceNumber, value, nameof(SurfaceNumber));
    }

    public int EndSurfaceNumber
    {
        get => _endSurfaceNumber;
        set => SetField(ref _endSurfaceNumber, value, nameof(EndSurfaceNumber));
    }

    public int ParameterIndex
    {
        get => _parameterIndex;
        set => SetField(ref _parameterIndex, value, nameof(ParameterIndex));
    }

    public double? TestWavelengthMicrometers
    {
        get => _testWavelengthMicrometers;
        set
        {
            if (SetField(ref _testWavelengthMicrometers, value, nameof(TestWavelengthMicrometers)))
                OnPropertyChanged(nameof(FringeWavelength));
        }
    }

    public int MinimumZernikeTerm
    {
        get => _minimumZernikeTerm;
        set
        {
            if (SetField(ref _minimumZernikeTerm, value, nameof(MinimumZernikeTerm)))
                OnPropertyChanged(nameof(FirstTerm));
        }
    }

    public int MaximumZernikeTerm
    {
        get => _maximumZernikeTerm;
        set
        {
            if (SetField(ref _maximumZernikeTerm, value, nameof(MaximumZernikeTerm)))
                OnPropertyChanged(nameof(LastTerm));
        }
    }

    public IsoSurfaceFormUnit IsoUnit
    {
        get => _isoUnit;
        set
        {
            if (SetField(ref _isoUnit, value, nameof(IsoUnit)))
                OnPropertyChanged(nameof(FringeWavelength));
        }
    }

    // Mixed tables leave cells blank when the corresponding parameter does not apply.
    public bool HasIsoUnit => Kind.UsesIsoUnits();
    public double? FringeWavelength
    {
        get => UsesFringes(Kind, IsoUnit)
            ? TestWavelengthMicrometers ?? SurfaceFringePerturbation.DefaultTestWavelengthMicrometers : null;
        set { if (UsesFringes(Kind, IsoUnit)) TestWavelengthMicrometers = value; }
    }

    public int? FirstTerm
    {
        get => Kind.UsesZernikeTerms() ? MinimumZernikeTerm : null;
        set { if (Kind.UsesZernikeTerms() && value.HasValue) MinimumZernikeTerm = value.Value; }
    }

    public int? LastTerm
    {
        get => Kind.UsesZernikeTerms() ? MaximumZernikeTerm : null;
        set { if (Kind.UsesZernikeTerms() && value.HasValue) MaximumZernikeTerm = value.Value; }
    }

    public IsoSurfaceFormStatistics IsoStatistics
    {
        get => _isoStatistics;
        set
        {
            if (SetField(ref _isoStatistics, value, nameof(IsoStatistics)))
                OnPropertyChanged(nameof(DistributionText));
        }
    }

    public double Minimum
    {
        get => _minimum;
        set => SetField(ref _minimum, value, nameof(Minimum));
    }

    public double Maximum
    {
        get => _maximum;
        set
        {
            if (SetField(ref _maximum, value, nameof(Maximum)) && Kind.SurfaceFormModeFor().HasValue)
                Minimum = -value;
        }
    }

    public ToleranceDistribution Distribution
    {
        get => _distribution;
        set
        {
            if (SetField(ref _distribution, value, nameof(Distribution)))
            {
                OnPropertyChanged(nameof(DistributionText));
            }
        }
    }

    public bool CanFreezeSolve => Kind is ToleranceOperandKind.Radius or ToleranceOperandKind.Curvature or ToleranceOperandKind.Thickness
        or ToleranceOperandKind.FringePower or ToleranceOperandKind.IsoPower;

    public bool FreezeSolve
    {
        get => _freezeSolve;
        set => SetField(ref _freezeSolve, value, nameof(FreezeSolve));
    }

    public (ToleranceOperandKind Kind, string? Label) StatisticsCell => (Kind, _inheritedStatistics);

    internal void SetStatisticsSource(ToleranceOperandEditorRow? control)
    {
        string? label = control is null || Kind is ToleranceOperandKind.Statistics or ToleranceOperandKind.TestWavelength
            or ToleranceOperandKind.MechanicalPivot or ToleranceOperandKind.RandomSeed
            or ToleranceOperandKind.Unmapped or ToleranceOperandKind.Compensator or ToleranceOperandKind.ParameterCompensator || Kind.UsesIsoUnits()
            ? null : $"STAT · {DistributionName(control.Distribution, control.ParameterIndex)}";
        if (label == _inheritedStatistics) return;
        _inheritedStatistics = label;
        OnPropertyChanged(nameof(StatisticsCell));
    }

    internal static string DistributionName(ToleranceDistribution value, int? span = null) => value switch
    {
        ToleranceDistribution.Uniform => "均匀",
        ToleranceDistribution.Parabolic => "抛物线",
        ToleranceDistribution.UserDefined => "自定义 UDD",
        ToleranceDistribution.Normal when span.HasValue => $"正态 ±{(span > 0 ? Math.Min(span.Value, 10) : 2)}σ",
        _ => "正态"
    };

    public string DistributionText
    {
        get => Kind.UsesIsoStatistics()
            ? IsoStatisticsText(IsoStatistics)
            : DistributionName(Distribution);
        set
        {
            if (Kind.UsesIsoStatistics())
            {
                switch (value?.Trim().ToLowerInvariant())
                {
                    case "固定最大值" or "always use maximum" or "最大値を使用":
                        IsoStatistics = IsoSurfaceFormStatistics.AtMaximum;
                        break;
                    case "截断正态" or "truncated normal" or "切断正規分布":
                        IsoStatistics = IsoSurfaceFormStatistics.TruncatedGaussian;
                        break;
                    default:
                        OnPropertyChanged(nameof(DistributionText));
                        break;
                }
                return;
            }
            if (TryParseDistribution(value, out var distribution))
            {
                Distribution = distribution;
                return;
            }

            OnPropertyChanged(nameof(DistributionText));
        }
    }

    public string Comment
    {
        get => _comment;
        set => SetField(ref _comment, value ?? string.Empty, nameof(Comment));
    }

    public ToleranceOperandDto ToDto() => new(
        Index,
        Enabled,
        Kind,
        SurfaceNumber,
        Minimum,
        Maximum,
        Distribution,
        Comment,
        EndSurfaceNumber,
        ParameterIndex,
        UsesFringes(Kind, IsoUnit) ? TestWavelengthMicrometers : null,
        MinimumZernikeTerm, MaximumZernikeTerm, IsoUnit, IsoStatistics, _normalSigmaSpan, FreezeSolve,
        Distribution == ToleranceDistribution.UserDefined && _distributionTable?.Name == Comment.Trim() ? _distributionTable : null);

    internal static bool UsesFringes(ToleranceOperandKind kind, IsoSurfaceFormUnit unit = IsoSurfaceFormUnit.Nanometers) =>
        kind is ToleranceOperandKind.FringePower or ToleranceOperandKind.FringeIrregularity
        || (kind.SurfaceFormModeFor() is { } formMode && SurfaceFormPerturbation.UsesTestWavelength(formMode, unit));

    internal static string IsoStatisticsText(IsoSurfaceFormStatistics statistics) =>
        statistics == IsoSurfaceFormStatistics.AtMaximum ? "固定最大值" : "截断正态";

    public static string CodeFor(ToleranceOperandKind kind) => kind switch
    {
        ToleranceOperandKind.Radius => "TRAD",
        ToleranceOperandKind.Thickness => "TTHI",
        ToleranceOperandKind.Conic => "TCON",
        ToleranceOperandKind.DecenterX => "TSDX",
        ToleranceOperandKind.DecenterY => "TSDY",
        ToleranceOperandKind.TiltX => "TSTX",
        ToleranceOperandKind.TiltY => "TSTY",
        ToleranceOperandKind.ElementDecenterX => "TEDX",
        ToleranceOperandKind.ElementDecenterY => "TEDY",
        ToleranceOperandKind.ElementTiltX => "TETX",
        ToleranceOperandKind.ElementTiltY => "TETY",
        ToleranceOperandKind.AsphereCoefficient => "TPAR",
        ToleranceOperandKind.CoatingMultiplier => "TCMU",
        ToleranceOperandKind.CoatingIndexOffset => "TCIO",
        ToleranceOperandKind.CoatingExtinctionOffset => "TCEO",
        ToleranceOperandKind.InverseParameter => "TPAI",
        ToleranceOperandKind.ParameterCompensator => "CPAR",
        ToleranceOperandKind.RefractiveIndex => "TIND",
        ToleranceOperandKind.AbbeNumber => "TABB",
        ToleranceOperandKind.Compensator => "COMP",
        ToleranceOperandKind.TestWavelength => "TWAV",
        ToleranceOperandKind.Statistics => "STAT",
        ToleranceOperandKind.Unmapped => "N/A",
        ToleranceOperandKind.FringePower => "TFRN",
        ToleranceOperandKind.FringeIrregularity => "TIRR",
        ToleranceOperandKind.FringeZernikeIrregularity => "TEXI",
        ToleranceOperandKind.StandardZernikeIrregularity => "TEZI",
        ToleranceOperandKind.IsoPower => "ISOA",
        ToleranceOperandKind.IsoIrregularityPv => "ISOB",
        ToleranceOperandKind.IsoRotationalIrregularityPv => "ISOC",
        ToleranceOperandKind.IsoIrregularityRms => "ISOD",
        _ => kind.MechanicalCode() ?? kind.ToString().ToUpperInvariant()
    };

    private static bool TryParseCode(string? text, out ToleranceOperandKind kind)
    {
        kind = (text ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "TRAD" => ToleranceOperandKind.Radius,
            "TTHI" => ToleranceOperandKind.Thickness,
            "TCON" => ToleranceOperandKind.Conic,
            "TSDX" => ToleranceOperandKind.DecenterX,
            "TSDY" => ToleranceOperandKind.DecenterY,
            "TSTX" => ToleranceOperandKind.TiltX,
            "TSTY" => ToleranceOperandKind.TiltY,
            "TEDX" => ToleranceOperandKind.ElementDecenterX,
            "TEDY" => ToleranceOperandKind.ElementDecenterY,
            "TETX" => ToleranceOperandKind.ElementTiltX,
            "TETY" => ToleranceOperandKind.ElementTiltY,
            "TCUR" => ToleranceOperandKind.Curvature,
            "TSDI" => ToleranceOperandKind.ClearSemiDiameter,
            "TSDR" => ToleranceOperandKind.SurfaceRadialDecenter,
            "TIRX" => ToleranceOperandKind.SurfaceRunoutX,
            "TIRY" => ToleranceOperandKind.SurfaceRunoutY,
            "TEDR" => ToleranceOperandKind.ElementRadialDecenter,
            "TETZ" => ToleranceOperandKind.ElementTiltZ,
            "TARX" => ToleranceOperandKind.RollX,
            "TARY" => ToleranceOperandKind.RollY,
            "TARR" => ToleranceOperandKind.RollRadial,
            "TRLX" => ToleranceOperandKind.RollRunoutX,
            "TRLY" => ToleranceOperandKind.RollRunoutY,
            "TRLR" => ToleranceOperandKind.RollRunoutRadial,
            "TUDX" => ToleranceOperandKind.BreakDecenterX,
            "TUDY" => ToleranceOperandKind.BreakDecenterY,
            "TUTX" => ToleranceOperandKind.BreakTiltX,
            "TUTY" => ToleranceOperandKind.BreakTiltY,
            "TUTZ" => ToleranceOperandKind.BreakTiltZ,
            "MPVT" => ToleranceOperandKind.MechanicalPivot,
            "SEED" => ToleranceOperandKind.RandomSeed,
            "TPAR" => ToleranceOperandKind.AsphereCoefficient,
        "TCMU" => ToleranceOperandKind.CoatingMultiplier,
        "TCIO" => ToleranceOperandKind.CoatingIndexOffset,
        "TCEO" => ToleranceOperandKind.CoatingExtinctionOffset,
        "TPAI" => ToleranceOperandKind.InverseParameter,
        "CPAR" => ToleranceOperandKind.ParameterCompensator,
            "TIND" => ToleranceOperandKind.RefractiveIndex,
            "TABB" => ToleranceOperandKind.AbbeNumber,
            "COMP" => ToleranceOperandKind.Compensator,
            "TWAV" => ToleranceOperandKind.TestWavelength,
            "STAT" => ToleranceOperandKind.Statistics,
            "TFRN" => ToleranceOperandKind.FringePower,
            "TIRR" => ToleranceOperandKind.FringeIrregularity,
            "TEXI" => ToleranceOperandKind.FringeZernikeIrregularity,
            "TEZI" => ToleranceOperandKind.StandardZernikeIrregularity,
            "ISOA" => ToleranceOperandKind.IsoPower,
            "ISOB" => ToleranceOperandKind.IsoIrregularityPv,
            "ISOC" => ToleranceOperandKind.IsoRotationalIrregularityPv,
            "ISOD" => ToleranceOperandKind.IsoIrregularityRms,
            _ => default
        };
        return CodeFor(kind).Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase)
            || Enum.TryParse(text, ignoreCase: true, out kind);
    }

    private static bool TryParseDistribution(string? text, out ToleranceDistribution distribution)
    {
        var normalized = (text ?? string.Empty).Trim();
        if (normalized is "自定义 UDD" or "自定义" || normalized.Equals("UDD", StringComparison.OrdinalIgnoreCase))
        {
            distribution = ToleranceDistribution.UserDefined;
            return true;
        }
        if (normalized == "抛物线")
        {
            distribution = ToleranceDistribution.Parabolic;
            return true;
        }
        if (normalized.Contains("均", StringComparison.Ordinal)
            || normalized.Equals("uniform", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("u", StringComparison.OrdinalIgnoreCase))
        {
            distribution = ToleranceDistribution.Uniform;
            return true;
        }

        if (normalized.Contains("正", StringComparison.Ordinal)
            || normalized.Equals("normal", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("gaussian", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("n", StringComparison.OrdinalIgnoreCase))
        {
            distribution = ToleranceDistribution.Normal;
            return true;
        }

        return Enum.TryParse(text, ignoreCase: true, out distribution);
    }

    private bool SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
