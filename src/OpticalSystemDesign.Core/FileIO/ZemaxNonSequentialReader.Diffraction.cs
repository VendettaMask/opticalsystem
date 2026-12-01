using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static (bool Enabled, IReadOnlyList<NonSequentialDiffractionOrder> Orders, HashSet<ZemaxNscRecord> Rows)
        ReadGratingTable(string type, IReadOnlyList<ZemaxNscRecord> rows)
    {
        var mapped = new HashSet<ZemaxNscRecord>();
        if (type != "NSC_DGRL") return (false, [], mapped);
        var properties = rows.Where(r => r.Keyword == "NSOF").ToArray();
        if (properties.Length == 0) return (false, [], mapped);
        var header = properties.Single(r => r.Values.FirstOrDefault() == "0");
        if (header.Values.Count != 4 || Integer(header.Values[1]) is < 0 or > 1)
            throw new InvalidDataException("光栅的外部 DLL 衍射或扩展表格式尚未映射。");
        var start = Integer(header.Values[2]); var stop = Integer(header.Values[3]);
        if (start < -300 || stop > 300 || stop < start || stop - start >= 40)
            throw new InvalidDataException("该衍射表的级次范围不在当前导入格式内。");
        mapped.Add(header);
        var fractions = new Dictionary<int, double>();
        foreach (var row in properties.Where(r => !ReferenceEquals(r, header)))
        {
            var v = row.Values;
            if (v.Count != 2 || Integer(v[0]) is not ((>= 101 and <= 140) or (>= 201 and <= 240)))
                throw new InvalidDataException("光栅的衍射表包含未知数据槽。");
            var value = Number(v[1]);
            if (!double.IsFinite(value) || value is < 0 or > 1 || !fractions.TryAdd(Integer(v[0]), value))
                throw new InvalidDataException("衍射能量份额无效或重复。");
            mapped.Add(row);
        }
        return (Integer(header.Values[1]) == 1, Enumerable.Range(start, stop - start + 1)
            .Select(order => new NonSequentialDiffractionOrder(order, fractions.GetValueOrDefault(101 + order - start),
                fractions.GetValueOrDefault(201 + order - start))).ToArray(), mapped);
    }
}
