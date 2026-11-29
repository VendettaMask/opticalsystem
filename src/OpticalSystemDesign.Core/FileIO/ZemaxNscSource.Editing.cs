using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpticalSystemDesign.Core.FileIO;

public sealed record ZemaxNscNumericCell(int Column, string Label, double Value, bool Driven);

public sealed partial class ZemaxNscSource
{
    private static readonly string[] PoseLabels = ["X", "Y", "Z", "倾斜 X (°)", "倾斜 Y (°)", "倾斜 Z (°)"];

    public IReadOnlyList<ZemaxNscNumericCell> NumericCells(int number)
    {
        var obj = Design.Objects.Single(o => o.Number == number);
        var pose = obj.Records.Single(r => r.Keyword == "NSOP");
        var solve = obj.Records.FirstOrDefault(r => r.Keyword == "NSOV");
        var cells = new List<ZemaxNscNumericCell>();
        for (var i = 0; i < 6; i++)
            cells.Add(new(i + 1, PoseLabels[i], Parse(pose.Values[i]), Driven(solve?.Values.ElementAtOrDefault(i))));
        foreach (var row in obj.Records.Where(r => r.Keyword == "NSOD"))
        {
            if (row.Values.Count < 2 || !int.TryParse(row.Values[0], CultureInfo.InvariantCulture, out var parameter)
                || parameter < 1 || parameter > int.MaxValue - 6 || !double.TryParse(row.Values[1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parameterValue) || !double.IsFinite(parameterValue)) continue;
            cells.Add(new(6 + parameter, $"P{parameter}", parameterValue, Driven(row.Values.ElementAtOrDefault(2))));
        }
        return cells;

        static double Parse(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static bool Driven(string? mode) => mode is not (null or "0" or "1");
    }

    public ZemaxNscImportResult EditNumericCell(int number, int column, double value, string? assetDirectory = null)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var cell = NumericCells(number).Single(c => c.Column == column);
        if (cell.Driven) throw new InvalidOperationException("该数值由求解控制，请修改驱动参数。");
        var obj = Design.Objects.Single(o => o.Number == number);
        var row = column <= 6 ? obj.Records.Single(r => r.Keyword == "NSOP")
            : obj.Records.Single(r => r.Keyword == "NSOD" && int.Parse(r.Values[0], CultureInfo.InvariantCulture) == column - 6);
        var token = Regex.Matches(row.Original, @"\S+")[column <= 6 ? column : 2];
        var start = 0;
        for (var line = 1; line < row.Line; line++) start = Text.IndexOf('\n', start) + 1;
        start += token.Index;
        var replacement = value.ToString("R", CultureInfo.InvariantCulture);
        var edited = string.Concat(Text.AsSpan(0, start), replacement, Text.AsSpan(start + token.Length));
        var original = Convert.FromBase64String(OriginalFileBase64);
        // Keep the original BOM, line endings and byte order, including legacy Latin-1 and BOM-less UTF-16.
        var encoding = OriginalEncoding(original, out var prefix);
        var offset = prefix + encoding.GetByteCount(Text.AsSpan(0, start));
        var oldLength = encoding.GetByteCount(token.Value);
        var insert = encoding.GetBytes(replacement);
        var bytes = new byte[checked(original.Length - oldLength + insert.Length)];
        original.AsSpan(0, offset).CopyTo(bytes);
        insert.CopyTo(bytes, offset);
        original.AsSpan(offset + oldLength).CopyTo(bytes.AsSpan(offset + insert.Length));
        if (ZemaxZmxReader.Decode(bytes) != edited) throw new InvalidDataException("无法安全更新源文件编码。");
        var result = ZemaxNonSequentialReader.ParseCore(edited, FileName, assetDirectory, bytes, default, false, AssetContents);
        var newError = result.Diagnostics.FirstOrDefault(d => d.Blocking &&
            !Blockers.Any(existing => existing.Code == d.Code && existing.Line == d.Line && existing.Message == d.Message));
        if (newError is not null) throw new InvalidDataException(newError.Message);
        return result;
    }

    private Encoding OriginalEncoding(byte[] bytes, out int prefix)
    {
        foreach (var encoding in new[] { Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF8 })
        {
            if (bytes.AsSpan().StartsWith(encoding.GetPreamble()))
            {
                prefix = encoding.GetPreamble().Length;
                return encoding;
            }
        }
        prefix = 0;
        if (bytes.Contains((byte)0))
        {
            if (Encoding.Unicode.GetString(bytes) == Text) return Encoding.Unicode;
            if (Encoding.BigEndianUnicode.GetString(bytes) == Text) return Encoding.BigEndianUnicode;
        }
        return Encoding.UTF8.GetString(bytes) == Text ? Encoding.UTF8 : Encoding.Latin1;
    }
}
