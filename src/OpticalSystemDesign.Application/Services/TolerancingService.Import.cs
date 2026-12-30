using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Serialization;
using ParameterKind = OpticalSystemDesign.Application.Contracts.MultiConfigurationParameterKind;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    public IReadOnlyList<int> GetSurfaceKeys()
    {
        lock (Gate) return Runtime.SurfaceKeys;
    }

    public IReadOnlyList<ToleranceOperandDto> GetImportedOperands()
    {
        lock (Gate) return ToToleranceRows(Runtime.CurrentOptic.ImportedTolerances);
    }

    public ToleranceTableImportDto GetImportedTable()
    {
        lock (Gate) return BindConfigurationRows(Runtime.CurrentOptic.ImportedTolerances);
    }

    public async Task<IReadOnlyList<ToleranceOperandDto>> ReadToleranceTableAsync(string path,
        CancellationToken cancellationToken = default) =>
        (await ReadTable(path, false, cancellationToken).ConfigureAwait(false)).Operands;

    public Task<ToleranceTableImportDto> ReadTableWithConfigurationsAsync(string path,
        CancellationToken cancellationToken = default) => ReadTable(path, true, cancellationToken);

    private async Task<ToleranceTableImportDto> ReadTable(string path, bool configurations, CancellationToken cancellationToken)
    {
        Core.Optic snapshot;
        long revision;
        lock (Gate)
        {
            snapshot = Runtime.CurrentOptic.Clone();
            revision = Workspace.Revision;
        }
        var rows = await new Core.FileIO.ZemaxZmxImporter().ReadToleranceTableAsync(path, snapshot, cancellationToken)
            .ConfigureAwait(false);
        lock (Gate)
        {
            if (Workspace.Revision != revision) throw new InvalidOperationException("读取 TOL 时处方已变更，请重新载入。");
            return configurations ? BindConfigurationRows(rows) : new(ToToleranceRows(rows));
        }
    }

    // Int1 and Int2 are an MCE row and a configuration, never surface numbers.
    // Resolve once against the imported prescription. The binding keeps its physical
    // identity so subsequent MCE reordering is caught by the usual joint validation.
    private ToleranceTableImportDto BindConfigurationRows(IReadOnlyList<ImportedToleranceRow> source)
    {
        if (!source.Any(row => row.Code is "TMCO" or "CMCO")) return new(ToToleranceRows(source));
        var context = Runtime.CreateMeritConfigurationContext();
        var length = Runtime.CurrentOptic.LensLengthUnit.Millimeters();
        var shared = new List<ImportedToleranceRow>();
        var adjustments = new List<ToleranceMceAdjustmentDto>();
        var distribution = ToleranceDistribution.Normal;
        var supportedDistribution = true;
        var hasSeed = false;
        var previousCompensator = (0, 0);
        foreach (var row in source)
        {
            if (row.Code == "STAT")
            {
                distribution = (ToleranceDistribution)row.First;
                supportedDistribution = distribution is ToleranceDistribution.Uniform or ToleranceDistribution.Parabolic
                    || distribution == ToleranceDistribution.Normal && row.Second is 0 or 2;
            }
            if (row.Code == "SEED") hasSeed = true;
            bool compensate = row.Code == "CMCO";
            if (row.Code is not ("TMCO" or "CMCO") || row.UnmappedSource is not null
                || !compensate && (!supportedDistribution || hasSeed)
                || row.First < 1 || row.First > context.OperandRows.Count || row.Second < 1 || row.Second > context.Configurations.Count
                || compensate && (row.First, row.Second).CompareTo(previousCompensator) <= 0)
            {
                shared.Add(row);
                continue;
            }
            var operand = context.OperandRows[row.First - 1];
            var kind = (ParameterKind)operand.Kind;
            var scale = kind switch
            {
                ParameterKind.Thickness or ParameterKind.SemiDiameter or ParameterKind.MechanicalSemiDiameter
                    or ParameterKind.ChipZone => length,
                ParameterKind.Curvature => 1 / length,
                ParameterKind.FieldX or ParameterKind.FieldY =>
                    context.Configurations[row.Second - 1].FieldDefinition == FieldDefinitionKind.Angle ? 1 : length,
                ParameterKind.ShapeCoefficient or ParameterKind.GradientIndexCoefficient when length != 1 => double.NaN,
                _ => 1
            };
            if (!operand.IsNumeric || !kind.IsContinuous() || !double.IsFinite(scale * row.Minimum)
                || !double.IsFinite(scale * row.Maximum))
            {
                shared.Add(row);
                continue;
            }
            adjustments.Add(new(row.Second, row.First, operand.SurfaceNumber, row.Minimum * scale, row.Maximum * scale,
                Compensator: compensate, Distribution: compensate ? ToleranceDistribution.Normal : distribution,
                Kind: kind, Parameter: operand.Parameter));
            if (compensate) previousCompensator = (row.First, row.Second);
        }
        return new(ToToleranceRows(shared), adjustments.Count == 0 ? null
            : new(ToleranceConfigurationScope.All, MceRows: adjustments));
    }

    private static ToleranceOperandDto[] ToToleranceRows(IEnumerable<Core.Serialization.ImportedToleranceRow> rows) =>
        rows.Select((row, index) =>
        {
            var kind = row.UnmappedSource is not null ? Kind.Unmapped : row.Code switch
            {
                "TWAV" => Kind.TestWavelength,
                "STAT" => Kind.Statistics,
                "COMP" => Kind.Compensator,
                "CPAR" => Kind.ParameterCompensator,
                "TCMU" => Kind.CoatingMultiplier,
                "TCIO" => Kind.CoatingIndexOffset,
                "TCEO" => Kind.CoatingExtinctionOffset,
                "TPAI" => Kind.InverseParameter,
                "TRAD" => Kind.Radius,
                "TCON" => Kind.Conic,
                "TTHI" => Kind.Thickness,
                "TEDX" => Kind.ElementDecenterX,
                "TEDY" => Kind.ElementDecenterY,
                "TETX" => Kind.ElementTiltX,
                "TETY" => Kind.ElementTiltY,
                "TSDX" => Kind.DecenterX,
                "TSDY" => Kind.DecenterY,
                "TSTX" => Kind.TiltX,
                "TSTY" => Kind.TiltY,
                "ISOA" => Kind.IsoPower,
                "ISOB" => Kind.IsoIrregularityPv,
                "ISOC" => Kind.IsoRotationalIrregularityPv,
                "ISOD" => Kind.IsoIrregularityRms,
                "TPAR" => Kind.AsphereCoefficient,
                "TCUR" => Kind.Curvature,
                "TSDI" => Kind.ClearSemiDiameter,
                "TSDR" => Kind.SurfaceRadialDecenter,
                "TIRX" => Kind.SurfaceRunoutX,
                "TIRY" => Kind.SurfaceRunoutY,
                "TEDR" => Kind.ElementRadialDecenter,
                "TETZ" => Kind.ElementTiltZ,
                "TARX" => Kind.RollX,
                "TARY" => Kind.RollY,
                "TARR" => Kind.RollRadial,
                "TRLX" => Kind.RollRunoutX,
                "TRLY" => Kind.RollRunoutY,
                "TRLR" => Kind.RollRunoutRadial,
                "TUDX" => Kind.BreakDecenterX,
                "TUDY" => Kind.BreakDecenterY,
                "TUTX" => Kind.BreakTiltX,
                "TUTY" => Kind.BreakTiltY,
                "TUTZ" => Kind.BreakTiltZ,
                "MPVT" => Kind.MechanicalPivot,
                "SEED" => Kind.RandomSeed,
                "TIND" => Kind.RefractiveIndex,
                "TABB" => Kind.AbbeNumber,
                "TFRN" => Kind.FringePower,
                "TIRR" => Kind.FringeIrregularity,
                "TEXI" => Kind.FringeZernikeIrregularity,
                "TEZI" => Kind.StandardZernikeIrregularity,
                _ => Kind.Unmapped
            };
            if (kind == Kind.Statistics)
                return new ToleranceOperandDto(index + 1, true, kind, 0, 0, 0,
                    (ToleranceDistribution)row.First, Comment: row.Comment, ParameterIndex: row.Second,
                    DistributionTable: row.DistributionTable);
            if (kind is Kind.MechanicalPivot or Kind.RandomSeed)
                return new ToleranceOperandDto(index + 1, true, kind, 0, 0, 0, Comment: row.Comment, ParameterIndex: row.First);
            bool zernike = kind is Kind.StandardZernikeIrregularity or Kind.FringeZernikeIrregularity;
            return new ToleranceOperandDto(index + 1, kind != Kind.Unmapped, kind, row.First, row.Minimum, row.Maximum,
                Comment: row.UnmappedSource ?? (kind == Kind.Unmapped
                    ? FormattableString.Invariant($"TOL {row.Code} {row.First} {row.Second} {row.Minimum:R} {row.Maximum:R} {row.Third}") : row.Comment),
                EndSurfaceNumber: IsElementOperand(kind) || kind is Kind.Thickness or Kind.Unmapped ? row.Second : -1,
                ParameterIndex: kind.UsesParameter() || kind == Kind.Compensator ? row.Second : kind.IsRoll() || kind == Kind.Unmapped ? row.Third : 0,
                IsoUnit: kind.UsesIsoUnits() ? (IsoSurfaceFormUnit)row.Second : default,
                IsoStatistics: kind.UsesIsoStatistics() ? (IsoSurfaceFormStatistics)row.Third : default,
                MinimumZernikeTerm: zernike ? row.Third : 2, MaximumZernikeTerm: zernike ? row.Second : 11);
        }).ToArray();

    // Re-evaluate ordered TDE controls on each run. Keep their original positions in the editor.
    private string? DesignDirectory => string.IsNullOrEmpty(Workspace.CurrentPath) ? null : Path.GetDirectoryName(Workspace.CurrentPath);

    internal static IReadOnlyList<ToleranceOperandDto> ResolveControlRows(IReadOnlyList<ToleranceOperandDto> rows) =>
        ResolveControls(rows, null);

    private static IReadOnlyList<ToleranceOperandDto> ResolveControls(IReadOnlyList<ToleranceOperandDto> rows, string? directory)
    {
        if (rows.Count > MaximumOperandCount)
            throw new ArgumentException($"公差操作数不能超过 {MaximumOperandCount:N0} 行。");
        if (!rows.Any(r => r.Kind is Kind.TestWavelength or Kind.Statistics or Kind.MechanicalPivot or Kind.RandomSeed or Kind.Unmapped)) return rows;
        var result = new List<ToleranceOperandDto>(rows.Count);
        double? wavelength = null;
        ToleranceOperandDto? statistics = null;
        var pivot = MechanicalPivot.FrontVertex;
        int? seed = null;
        int block = 0;
        foreach (var row in rows)
        {
            if (row.Kind == Kind.RandomSeed)
            {
                if (!row.Enabled) continue;
                if (row.ParameterIndex < 0) throw new ArgumentException($"第 {row.Index} 行 SEED 的参数应为非负整数。");
                // Freeze a random seed once, before workers or sample replay see the request.
                seed = row.ParameterIndex == 0 ? Random.Shared.Next(1, int.MaxValue) : row.ParameterIndex;
                block++;
                continue;
            }
            if (row.Kind == Kind.MechanicalPivot)
            {
                if (!row.Enabled) continue;
                pivot = (MechanicalPivot)row.ParameterIndex;
                if (!Enum.IsDefined(pivot)) throw new ArgumentException($"第 {row.Index} 行 MPVT 的支点参数应为 0 至 4。");
                continue;
            }
            if (row.Kind == Kind.Unmapped && row.Comment?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                is [var tol, var code, ..] && tol.Equals("TOL", StringComparison.OrdinalIgnoreCase)
                && code.Equals("STAT", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"第 {row.Index} 行的 STAT 格式无效，请先替换该行。");
            if (row.Kind == Kind.Statistics)
            {
                if (!row.Enabled) continue;
                if (!Enum.IsDefined(row.Distribution))
                    throw new ArgumentException($"第 {row.Index} 行的 STAT 分布无效。");
                statistics = row;
                if (row.Distribution == ToleranceDistribution.UserDefined)
                {
                    var name = row.Comment?.Trim() ?? "";
                    if (row.DistributionTable?.Name != name)
                    {
                        try { statistics = row with { DistributionTable = UserDefinedDistribution.Load(name, directory) }; }
                        catch (ArgumentException e) { throw new ArgumentException($"第 {row.Index} 行 STAT 3，{e.Message}", e); }
                    }
                }
                continue;
            }
            if (row.Kind == Kind.TestWavelength)
            {
                if (!row.Enabled) continue;
                if (!SurfaceFringePerturbation.IsValidTestWavelength(row.Minimum))
                    throw new ArgumentException($"第 {row.Index} 行的条纹检测波长须为 0.001–1000 µm。");
                wavelength = row.Minimum;
                continue;
            }
            bool fringes = IsFringeOperand(row.Kind) || row.Kind.SurfaceFormModeFor() is { } mode
                && SurfaceFormPerturbation.UsesTestWavelength(mode, row.IsoUnit);
            var effective = fringes && wavelength.HasValue ? row with { TestWavelengthMicrometers = wavelength } : row;
            if (statistics is not null && row.Kind is not (Kind.Compensator or Kind.ParameterCompensator or Kind.Unmapped) && !row.Kind.UsesIsoUnits())
                effective = effective with
                {
                    Distribution = statistics.Distribution,
                    DistributionTable = statistics.Distribution == ToleranceDistribution.UserDefined
                        ? statistics.DistributionTable : null,
                    NormalSigmaSpan = statistics.Distribution == ToleranceDistribution.Normal && statistics.ParameterIndex > 0
                        ? Math.Min(statistics.ParameterIndex, 10) : 2
                };
            if (row.Kind.IsElementRange() && !row.Kind.IsRoll())
                effective = effective with { MechanicalPivot = pivot };
            if (seed.HasValue) effective = effective with { SamplingSeed = seed, SeedBlock = block };
            result.Add(effective);
        }
        if (result.Count == 0) throw new ArgumentException("至少需要一个启用的公差操作数。");
        return result;
    }
}
