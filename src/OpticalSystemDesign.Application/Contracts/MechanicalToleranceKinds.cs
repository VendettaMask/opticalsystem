using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Application.Contracts;

public static class MechanicalToleranceKinds
{
    public static bool IsRoll(this Kind kind) => kind is Kind.RollX or Kind.RollY or Kind.RollRadial
        or Kind.RollRunoutX or Kind.RollRunoutY or Kind.RollRunoutRadial;
    public static bool IsRadial(this Kind kind) => kind is Kind.ElementRadialDecenter or Kind.SurfaceRadialDecenter
        or Kind.RollRadial or Kind.RollRunoutRadial;
    public static bool IsElementRange(this Kind kind) => kind.IsRoll() || kind is Kind.ElementDecenterX or Kind.ElementDecenterY
        or Kind.ElementRadialDecenter or Kind.ElementTiltX or Kind.ElementTiltY or Kind.ElementTiltZ;
    public static int BreakParameter(this Kind kind) => kind switch
    {
        Kind.BreakDecenterX => 0, Kind.BreakDecenterY => 1,
        Kind.BreakTiltX => 2, Kind.BreakTiltY => 3, Kind.BreakTiltZ => 4, _ => -1
    };
    public static ElementAlignmentAxis AlignmentAxis(this Kind kind) => kind switch
    {
        Kind.ElementDecenterX => ElementAlignmentAxis.DecenterX,
        Kind.ElementDecenterY => ElementAlignmentAxis.DecenterY,
        Kind.ElementRadialDecenter => ElementAlignmentAxis.Radial,
        Kind.SurfaceRadialDecenter => ElementAlignmentAxis.SurfaceRadial,
        Kind.ElementTiltX => ElementAlignmentAxis.TiltX,
        Kind.ElementTiltY => ElementAlignmentAxis.TiltY,
        Kind.ElementTiltZ => ElementAlignmentAxis.TiltZ,
        Kind.RollX => ElementAlignmentAxis.RollX,
        Kind.RollY => ElementAlignmentAxis.RollY,
        Kind.RollRadial => ElementAlignmentAxis.RollRadial,
        Kind.RollRunoutX => ElementAlignmentAxis.RollRunoutX,
        Kind.RollRunoutY => ElementAlignmentAxis.RollRunoutY,
        Kind.RollRunoutRadial => ElementAlignmentAxis.RollRunoutRadial,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    public static string? MechanicalCode(this Kind kind) => kind switch
    {
        Kind.Curvature => "TCUR",
        Kind.ClearSemiDiameter => "TSDI",
        Kind.SurfaceRadialDecenter => "TSDR",
        Kind.SurfaceRunoutX => "TIRX",
        Kind.SurfaceRunoutY => "TIRY",
        Kind.ElementRadialDecenter => "TEDR",
        Kind.ElementTiltZ => "TETZ",
        Kind.RollX => "TARX",
        Kind.RollY => "TARY",
        Kind.RollRadial => "TARR",
        Kind.RollRunoutX => "TRLX",
        Kind.RollRunoutY => "TRLY",
        Kind.RollRunoutRadial => "TRLR",
        Kind.BreakDecenterX => "TUDX",
        Kind.BreakDecenterY => "TUDY",
        Kind.BreakTiltX => "TUTX",
        Kind.BreakTiltY => "TUTY",
        Kind.BreakTiltZ => "TUTZ",
        Kind.MechanicalPivot => "MPVT",
        Kind.RandomSeed => "SEED",
        _ => null
    };
}
