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
                bool zernike = kind is Kind.StandardZernikeIrregularity or Kind.FringeZernikeIrregularity;
                return new ToleranceOperandDto(index + 1, kind != Kind.Unmapped, kind, row.First, row.Minimum, row.Maximum,
                    Comment: row.UnmappedSource ?? (kind == Kind.Unmapped ? row.Code : ""),
                    EndSurfaceNumber: IsElementOperand(kind) || kind is Kind.Thickness or Kind.Unmapped ? row.Second : -1,
                    ParameterIndex: kind == Kind.Unmapped ? row.Third : 0,
                    MinimumZernikeTerm: zernike ? row.Third : 2, MaximumZernikeTerm: zernike ? row.Second : 11);
            }).ToArray();
        }
    }

    // TWAV is an ordered instruction, not a fabrication error. Resolve on every validation
    // and run so moving, editing or disabling a control changes the following fringe rows.
    internal static IReadOnlyList<ToleranceOperandDto> ResolveControlRows(IReadOnlyList<ToleranceOperandDto> rows)
    {
        if (rows.Count > MaximumOperandCount)
            throw new ArgumentException($"公差操作数不能超过 {MaximumOperandCount:N0} 行。");
        if (!rows.Any(r => r.Kind == Kind.TestWavelength)) return rows;
        var result = new List<ToleranceOperandDto>(rows.Count);
        double? wavelength = null;
        foreach (var row in rows)
        {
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
            result.Add(fringes && wavelength.HasValue ? row with { TestWavelengthMicrometers = wavelength } : row);
        }
        if (result.Count == 0) throw new ArgumentException("至少需要一个启用的公差操作数。");
        return result;
    }
}
