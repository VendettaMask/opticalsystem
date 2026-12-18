using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    // Targets may appear after the scattering surface. Resolve once, after mapping
    // every object, and persist the stable IDs instead of the editor's row numbers.
    private static void MapImportanceTargets(List<ZemaxNscObject> objects, List<ZemaxNscRecord> records,
        List<ZemaxNscDiagnostic> issues)
    {
        var unit = records.FirstOrDefault(r => r.Keyword == "UNIT")?.Values.FirstOrDefault() ?? "MM";
        for (var i = 0; i < objects.Count; i++)
        {
            var source = objects[i];
            var rows = source.Records.Where(r => r.Keyword == "NSCS" && r.Values.FirstOrDefault() == "24").ToArray();
            if (rows.Length == 0) continue;
            try
            {
                var mode = rows.Single(r => r.Values is ["24", "0", "0" or "1"]);
                var enabled = mode.Values[2] == "1";
                var slots = new SortedDictionary<int, NonSequentialImportanceTarget?>();
                foreach (var row in rows.Where(r => r != mode))
                {
                    var v = row.Values;
                    if (v.Count != 5 || Integer(v[1]) is not (>= 1 and <= 6))
                        throw new InvalidDataException("目标球记录的列数或序号无效。");
                    var id = Integer(v[2]);
                    var radius = Number(v[3]);
                    var limit = Number(v[4]);
                    if (id == 0 && radius == 0 && limit == 1) slots.Add(Integer(v[1]), null);
                    else
                    {
                        var target = objects.SingleOrDefault(o => o.Number == id)?.MappedObject
                            ?? throw new InvalidDataException($"目标球对象 {id} 不存在或未映射。");
                        slots.Add(Integer(v[1]), new(target.Id, radius * ZemaxZmxReader.MillimetersPerUnit(unit), limit));
                    }
                }
                var active = slots.Where(p => p.Value is not null).ToArray();
                if (active.Length == 0 && !enabled) continue;
                if (!active.Select(p => p.Key).SequenceEqual(Enumerable.Range(1, active.Length)))
                    throw new InvalidDataException("目标球槽位不连续，无法保持逐支分配。");
                var item = source.MappedObject ?? throw new InvalidDataException("目标球所属对象未映射。");
                var settings = new NonSequentialImportanceSampling(enabled, active.Select(p => p.Value!).ToArray());
                objects[i] = source with { MappedObject = item with { Parameters = item.Parameters with { ImportanceSampling = settings } } };
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or OverflowException or FormatException or NotSupportedException)
            {
                issues.Add(new(rows[0].Line, source.Number, "ImportanceSampling", e.Message));
            }
        }
    }
}
