using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    public IReadOnlyList<ToleranceOperandDto> GetImportedOperands()
    {
        lock (Gate)
        {
            return Runtime.CurrentOptic.ImportedTolerances.Select((row, index) =>
            {
                var kind = row.UnmappedSource is not null ? Kind.Unmapped : row.Code switch
                {
                    "TWAV" => Kind.TestWavelength,
                    "STAT" => Kind.Statistics,
                    "COMP" => Kind.Compensator,
                    "TRAD" => Kind.Radius,
                    "TCON" => Kind.Conic,
                    "TTHI" => Kind.Thickness,
                    "TEDX" => Kind.ElementDecenterX,
                    "TEDY" => Kind.ElementDecenterY,
                    "TETX" => Kind.ElementTiltX,
                    "TETY" => Kind.ElementTiltY,
                    "TSDX" => Kind.DecenterX,
                    "TSDY" => Kind.DecenterY,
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
                bool zernike = kind is Kind.StandardZernikeIrregularity or Kind.FringeZernikeIrregularity;
                return new ToleranceOperandDto(index + 1, kind != Kind.Unmapped, kind, row.First, row.Minimum, row.Maximum,
                    Comment: row.UnmappedSource ?? (kind == Kind.Unmapped ? row.Code : row.Comment),
                    EndSurfaceNumber: IsElementOperand(kind) || kind is Kind.Thickness or Kind.Unmapped ? row.Second : -1,
                    ParameterIndex: kind == Kind.Unmapped ? row.Third : 0,
                    MinimumZernikeTerm: zernike ? row.Third : 2, MaximumZernikeTerm: zernike ? row.Second : 11);
            }).ToArray();
        }
    }

    // Re-evaluate ordered TDE controls on each run. Keep their original positions in the editor.
    private string? DesignDirectory => string.IsNullOrEmpty(Workspace.CurrentPath) ? null : Path.GetDirectoryName(Workspace.CurrentPath);

    internal static IReadOnlyList<ToleranceOperandDto> ResolveControlRows(IReadOnlyList<ToleranceOperandDto> rows) =>
        ResolveControls(rows, null);

    private static IReadOnlyList<ToleranceOperandDto> ResolveControls(IReadOnlyList<ToleranceOperandDto> rows, string? directory)
    {
        if (rows.Count > MaximumOperandCount)
            throw new ArgumentException($"公差操作数不能超过 {MaximumOperandCount:N0} 行。");
        if (!rows.Any(r => r.Kind is Kind.TestWavelength or Kind.Statistics or Kind.Unmapped)) return rows;
        var result = new List<ToleranceOperandDto>(rows.Count);
        double? wavelength = null;
        ToleranceOperandDto? statistics = null;
        foreach (var row in rows)
        {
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
            if (statistics is not null && row.Kind is not (Kind.Compensator or Kind.Unmapped) && !row.Kind.UsesIsoUnits())
                effective = effective with
                {
                    Distribution = statistics.Distribution,
                    DistributionTable = statistics.Distribution == ToleranceDistribution.UserDefined
                        ? statistics.DistributionTable : null,
                    NormalSigmaSpan = statistics.Distribution == ToleranceDistribution.Normal && statistics.ParameterIndex > 0
                        ? Math.Min(statistics.ParameterIndex, 10) : 2
                };
            result.Add(effective);
        }
        if (result.Count == 0) throw new ArgumentException("至少需要一个启用的公差操作数。");
        return result;
    }
}
