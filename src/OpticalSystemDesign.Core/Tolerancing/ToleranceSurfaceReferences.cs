using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.Tolerancing;

internal static class ToleranceSurfaceReferences
{
    internal static bool IsControl(string code) => code is "TWAV" or "STAT" or "SEED" or "MPVT" or "TMCO" or "CMCO";
    internal static bool IsRoll(string code) => code is "TARX" or "TARY" or "TARR" or "TRLX" or "TRLY" or "TRLR";
    internal static bool HasSecondSurface(string code) => IsRoll(code) ||
        code is "TTHI" or "TEDX" or "TEDY" or "TEDR" or "TETX" or "TETY" or "TETZ";

    // Imported rows use sequential numbers, even after the original source file has gone away.
    // Control arguments, polynomial indices, and Zernike term bounds are not surface numbers.
    internal static void Remap(Optic optic, Func<int, int> map, int? removed = null)
    {
        if (optic.ImportedTolerances.Count == 0) return;
        optic.ImportedTolerances = optic.ImportedTolerances.Select(Update).ToArray();

        ImportedToleranceRow Update(ImportedToleranceRow row)
        {
            if (row.UnmappedSource is not null || IsControl(row.Code)) return row;
            var hasEnd = HasSecondSurface(row.Code) && row.Second >= 0;
            var roll = IsRoll(row.Code);
            if (row.First == removed || (hasEnd && row.Second == removed) || (roll && row.Third == removed))
            {
                // Do not drop the row or silently assign it to the next lens. Preserve the
                // normalized definition so the user can repair it or undo the surface edit.
                var text = FormattableString.Invariant(
                    $"TOL {row.Code} {row.First} {row.Second} {row.Minimum:R} {row.Maximum:R} {row.Third} 0 0 0 0");
                return row with { UnmappedSource = $"引用的表面 {removed} 已删除。原定义（长度单位 mm） {text}" };
            }
            return row with
            {
                First = map(row.First),
                Second = hasEnd ? map(row.Second) : row.Second,
                Third = roll ? map(row.Third) : row.Third
            };
        }
    }
}
