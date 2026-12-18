namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Only NCOM fields vary by column. Geometry, object identity and references remain shared.</summary>
public sealed record NonSequentialTextRow(Guid ObjectId, bool BooleanExpression, IReadOnlyList<string> Values)
{
    internal string Read(NonSequentialObjectDefinition item) => (BooleanExpression, item.Parameters) switch
    {
        (true, BooleanSolidParameters { AnalyticCadReconstruction: false } solid) => solid.Expression,
        (false, SphereParameters) => item.Name,
        _ => throw new InvalidDataException("非序列配置的文本字段与对象类型不匹配。")
    };

    internal NonSequentialObjectDefinition Apply(NonSequentialObjectDefinition item, int index) =>
        BooleanExpression ? item with { Parameters = ((BooleanSolidParameters)item.Parameters).WithExpression(Values[index]) }
                          : item with { Name = Values[index] };
}

public sealed record NonSequentialTextConfigurations(int ActiveIndex, IReadOnlyList<NonSequentialTextRow> Rows)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => Rows[0].Values.Count;

    internal NonSequentialTextConfigurations Freeze()
    {
        if (Rows is not { Count: > 0 and <= NonSequentialDocument.MaximumObjectCount }
            || Rows.Any(r => r is null || r.Values is null)
            || Count is < 1 or > Serialization.StarOptProjectStore.MaximumConfigurationCount
            || (long)Count * Rows.Count > 200_000 || ActiveIndex < 0 || ActiveIndex >= Count
            || Rows.Any(r => r.Values.Count != Count) || Rows.Select(r => r.ObjectId).Distinct().Count() != Rows.Count)
            throw new InvalidDataException("非序列配置表缺少有效列或包含重复对象。");
        return this with
        {
            Rows = Array.AsReadOnly(Rows.Select(row =>
            row with { Values = Array.AsReadOnly(row.Values.ToArray()) }).ToArray())
        };
    }

    internal void Validate(IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objects)
    {
        foreach (var row in Rows)
        {
            if (!objects.TryGetValue(row.ObjectId, out var item) || row.Read(item) != row.Values[ActiveIndex])
                throw new InvalidDataException("非序列配置与当前对象值不一致。");
            foreach (var text in row.Values)
            {
                if (string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl))
                    throw new InvalidDataException("非序列配置包含无效文本。");
                if (row.BooleanExpression && ((BooleanSolidParameters)item.Parameters).WithExpression(text).Expression != text)
                    throw new InvalidDataException("非序列配置中的布尔表达式无效。");
            }
        }
    }

    internal NonSequentialTextConfigurations Update(IReadOnlyList<NonSequentialObjectDefinition> replacements)
    {
        var changed = replacements.ToDictionary(o => o.Id);
        return this with
        {
            Rows = Array.AsReadOnly(Rows.Select(row =>
        {
            if (!changed.TryGetValue(row.ObjectId, out var item)) return row;
            var values = row.Values.ToArray();
            values[ActiveIndex] = row.Read(item);
            return row with { Values = Array.AsReadOnly(values) };
        }).ToArray())
        };
    }

    internal NonSequentialTextConfigurations? Without(IReadOnlySet<Guid> removed)
    {
        var rows = Rows.Where(r => !removed.Contains(r.ObjectId)).ToArray();
        return rows.Length == 0 ? null : this with { Rows = Array.AsReadOnly(rows) };
    }
}
