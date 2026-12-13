using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static NonSequentialTextConfigurations? ReadTextConfigurations(string mode,
        List<ZemaxNscRecord> records, List<ZemaxNscObject> objects, List<ZemaxNscDiagnostic> issues)
    {
        var headers = records.Where(r => r.Keyword == "MNUM").ToArray();
        var entries = records.Where(r => r.Keyword == "NCOM").ToArray();
        if (entries.Length == 0 && (headers.Length == 0 ||
            headers.Length == 1 && headers[0].Values.FirstOrDefault() == "1")) return null;
        var line = headers.FirstOrDefault()?.Line ?? entries[0].Line;
        try
        {
            if (mode != "NSC" || headers.Length != 1 || headers[0].Values.Count != 2 || entries.Length == 0
                || records.Any(r => r.Keyword is "MCON" or "MOFF") || objects.Select(o => o.Surface).Distinct().Count() != 1)
                throw new InvalidDataException("需要单个非序列组和完整、独立的 NCOM 文本配置。");
            var count = Integer(headers[0].Values[0]);
            var selected = Integer(headers[0].Values[1]) - 1;
            if (count is < 1 or > StarOptProjectStore.MaximumConfigurationCount || selected < 0 || selected >= count
                || entries.Length % count != 0)
                throw new InvalidDataException("MNUM 配置数或当前列无效。");
            var rows = new Dictionary<int, NonSequentialTextRow>();
            foreach (var entry in entries)
            {
                line = entry.Line;
                var v = entry.Values;
                // NCOM surface, configuration, text, solve, object, reserved and pickup defaults.
                if (entry.Line < headers[0].Line || v.Count != 12 || v[3] != "0" || v[5] != "0" ||
                    v[6] != "1" || v[7] != "1" || Number(v[8]) != 0 || Number(v[9]) != 0 ||
                    v[10] != "" || v[11] != "0" || string.IsNullOrWhiteSpace(v[2]) || v[2].Any(char.IsControl))
                    throw new InvalidDataException("NCOM 存在未支持的求解、关联或文本。");
                var index = Integer(v[4]) - 1;
                var column = Integer(v[1]) - 1;
                if ((uint)index >= (uint)objects.Count || (uint)column >= (uint)count
                    || objects[index].Surface != Integer(v[0]) || objects[index].MappedObject is not { } item)
                    throw new InvalidDataException("NCOM 对象、表面或配置列无效。");
                var text = (objects[index].Type, item.Parameters) switch
                {
                    ("NSC_SPHE", SphereParameters) => v[2],
                    ("NSC_NATB", BooleanSolidParameters solid) => solid.WithExpression(v[2]).Expression,
                    _ => throw new InvalidDataException("该对象类型的 NCOM 文本语义尚未核验。")
                };
                if (!rows.TryGetValue(index, out var row))
                {
                    if (rows.Count >= entries.Length / count) throw new InvalidDataException("NCOM 配置列不完整。");
                    rows[index] = row = new(item.Id, item.Parameters is BooleanSolidParameters, new string[count]);
                }
                if (row.Values[column] is not null) throw new InvalidDataException("NCOM 对象配置列重复。");
                ((string[])row.Values)[column] = text;
            }
            if (rows.Any(p => p.Value.Values.Any(string.IsNullOrEmpty))) throw new InvalidDataException("NCOM 配置列缺失。");
            foreach (var (index, row) in rows)
            {
                var source = objects[index];
                objects[index] = source with { MappedObject = row.Apply(source.MappedObject!, selected) };
            }
            return new(selected, rows.Values.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or OverflowException or ArgumentException)
        {
            issues.Add(new(line, null, "ExternalDesignDefinition", $"MNUM/NCOM 配置不能自动等价迁移。{ex.Message}"));
            return null;
        }
    }
}
