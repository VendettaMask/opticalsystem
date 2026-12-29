using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    private static void ValidateMechanical(Optic optic, ToleranceOperandDto row, List<string> messages)
    {
        var kind = row.Kind;
        var surfaces = optic.SurfaceGroup.Items;
        var first = row.SurfaceNumber;
        var last = row.EndSurfaceNumber;
        void Error(string text) => messages.Add($"第 {row.Index} 行 {kind.MechanicalCode() ?? kind.ToString()}，{text}");
        if (kind.MechanicalCode() is null && !kind.IsElementRange()) return;
        if (first <= 0 || first >= surfaces.Count - 1)
        {
            Error("请选择物面与像面之间的表面。");
            return;
        }
        var face = surfaces[first];
        if (kind.IsRadial() && row.Minimum < 0) Error("径向公差上下限不得为负。");
        if (kind.BreakParameter() is >= 0 and var parameter)
        {
            if (face.Placement?.Break is not { } operation || surfaces.Any(s => s.Placement is null))
                Error("目标必须是已有坐标间断，且坐标链须完整。");
            else if (operation.Pickups.Any(p => p.Parameter == parameter)
                || operation.ChiefRaySolves.Any(p => p.Parameter == parameter)
                || operation.Return is not null || operation.EditingRestriction is not null)
                Error("该坐标间断受拾取、坐标返回或求解控制，请改用独立参数。");
            return;
        }
        if (face.Placement?.Break is not null && !kind.IsElementRange())
            Error("坐标间断请使用 TUDX、TUDY 或 TUTX、TUTY、TUTZ。");
        if (kind == Kind.ClearSemiDiameter && face.SemiDiameter + row.Minimum <= 0)
            Error("公差下限使通光半径不再为正。");
        if (kind is Kind.SurfaceRunoutX or Kind.SurfaceRunoutY or Kind.SurfaceRadialDecenter)
        {
            if (face.Geometry is not (StandardGeometry or PlaneGeometry) || face.SemiDiameter <= 0)
                Error("需要具有正通光半径的标准面。");
        }
        if (!kind.IsElementRange() || last < first || last >= surfaces.Count - 1) return;
        if (!Enum.IsDefined(row.MechanicalPivot)) Error("机械支点类型无效。");
        if (row.MechanicalPivot != MechanicalPivot.FrontVertex)
        {
            var rear = surfaces[last];
            if (face.PhysicalAperture is OffsetRadialAperture || rear.PhysicalAperture is OffsetRadialAperture)
                Error("偏心口径不支持 MPVT。");
            var edge = row.MechanicalPivot switch
            {
                MechanicalPivot.FrontEdge => face, MechanicalPivot.RearEdge => rear, _ => null
            };
            if (edge is not null && (!(edge.MechanicalSemiDiameter > 0)
                || !double.IsFinite(edge.Geometry.Sag(edge.MechanicalSemiDiameter, 0))))
                Error("支点面的机械半径无效或机械边缘超出曲面。");
        }
        if (!kind.IsRoll()) return;
        if (row.ParameterIndex != first && row.ParameterIndex != last)
        {
            Error("请在参数列填写镜组首面或末面编号作为滚转支点面。");
            return;
        }
        var roll = surfaces[row.ParameterIndex];
        // Check the nominal pivot before applying any simultaneous shape errors.
        // The native report rejects conics, even aspheres and TOROIDAL (including
        // its zero-curvature axis variants) even when the binary table has values.
        if (roll.Geometry is not StandardGeometry { Conic: 0 })
        {
            Error($"第 {row.ParameterIndex} 面不能作为滚转支点，请选择球面。");
            return;
        }
        try
        {
            var pivot = RollGeometry.Center(roll);
            if (kind is Kind.RollRunoutX or Kind.RollRunoutY or Kind.RollRunoutRadial)
            {
                if (first == last) { Error("需要不同的支点面与读数面。"); return; }
                var read = surfaces[row.ParameterIndex == first ? last : first];
                if (read.Radius == roll.Radius) { Error("读数面和支点面不能等半径。"); return; }
                var azimuth = kind == Kind.RollRunoutX ? 0 : Math.PI / 2;
                RollGeometry.RunoutAngle(read, pivot, row.Minimum, azimuth);
                RollGeometry.RunoutAngle(read, pivot, row.Maximum, azimuth);
            }
        }
        catch (ArgumentException e) { Error(e.Message); }
    }
}
