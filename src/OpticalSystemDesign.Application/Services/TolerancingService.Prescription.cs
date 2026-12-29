using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    private static void ValidateThicknessRanges(Optic optic, ToleranceOperandDto[] enabled, List<string> messages)
    {
        var surfaces = optic.SurfaceGroup.Items;
        var changes = new Dictionary<int, List<(int Row, double Decrease)>>();
        foreach (var row in enabled.Where(r => r.Kind == Kind.Thickness))
        {
            // A sensitivity run moves one row at a time. Include zero for all other rows,
            // even if their Monte Carlo intervals are one-sided and exclude the nominal.
            Add(row.SurfaceNumber, row.Index, -row.Minimum);
            if (row.EndSurfaceNumber >= 0 && row.EndSurfaceNumber != row.SurfaceNumber)
                Add(row.EndSurfaceNumber, row.Index, row.Maximum);
        }
        foreach (var (number, contributions) in changes)
        {
            var minimum = surfaces[number].Thickness - contributions.Sum(item => item.Decrease);
            if (minimum < 0)
            {
                var rows = string.Join("、", contributions.Where(c => c.Decrease > 0).Select(c => c.Row));
                messages.Add($"第 {rows} 行 TTHI 会使表面 {number} 产生负的厚度/间隔，最小值为 {minimum:G8} mm。");
            }
        }

        void Add(int number, int index, double decrease)
        {
            if (number < 0 || number >= surfaces.Count) return; // reported by the surface checks
            if (number == surfaces.Count - 1 || !double.IsFinite(surfaces[number].Thickness))
            {
                messages.Add($"第 {index} 行 TTHI 的表面 {number} 必须对应像面之前的有限间隔。");
                return;
            }
            if (!changes.TryGetValue(number, out var list)) changes[number] = list = [];
            list.Add((index, Math.Max(0, decrease)));
        }
    }

    internal static IReadOnlyList<string> SolveWarnings(Optic optic, IReadOnlyList<ToleranceOperandDto> rows, int? iterations)
    {
        var messages = new List<string>();
        var controlled = rows.Where(r => r.Enabled && r.Kind == Kind.Compensator && iterations != 0)
            .Select(r => r.SurfaceNumber).ToHashSet();
        foreach (var row in rows.Where(r => r.Enabled))
        {
            if (row.Kind is Kind.Radius or Kind.Curvature or Kind.FringePower or Kind.IsoPower)
                Check(row, row.SurfaceNumber, true);
            if (row.Kind != Kind.Thickness) continue;
            Check(row, row.SurfaceNumber, false);
            if (row.EndSurfaceNumber >= 0 && row.EndSurfaceNumber != row.SurfaceNumber)
                Check(row, row.EndSurfaceNumber, false);
        }
        return messages;

        void Check(ToleranceOperandDto row, int number, bool radius)
        {
            var solve = Tolerancing.ActivePrescriptionSolve(optic, number, radius);
            if (solve is null || (!radius && controlled.Contains(number))) return;
            var action = row.FreezeSolve ? "本次试算冻结此求解" : "求解可能抵消公差，可勾选“冻结求解”试算";
            messages.Add($"第 {row.Index} 行，表面 {number} 的{solve}。{action}。");
        }
    }
}
