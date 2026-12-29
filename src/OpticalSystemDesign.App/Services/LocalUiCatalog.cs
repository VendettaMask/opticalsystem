using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpticalSystemDesign.App.Services;

internal sealed record LocalUiTranslation(string Source, string Chinese, string English, string Japanese)
{
    public string In(string language) => language switch { UiLocalization.English => English, UiLocalization.Japanese => Japanese, _ => Chinese };
}

/// <summary>Immutable shipped resources. No network, model, user-file lookup, or numeric conversion.</summary>
internal sealed partial class LocalUiCatalog
{
    internal const string ResourceName = "OpticalSystemDesign.App.Localization.ui.catalog.json";
    private readonly IReadOnlyDictionary<string, LocalUiTranslation> _entries;
    private readonly IReadOnlyDictionary<string, LocalUiTranslation[]> _aliases;
    private readonly HashSet<string> _invariants;
    private sealed record Template(LocalUiTranslation Entry, (string Literal, int? Index)[] Parts, bool Multiline,
        string Prefix, string RequiredLiteral);
    private readonly Template[] _templates;
    private readonly Dictionary<string, (string Literal, int? Index)[]> _replacements = new(StringComparer.Ordinal);
    // Only the immutable, embedded catalog goes through this scanner. A short wall-clock
    // deadline here can poison UiLocalization's type initializer under CPU contention.
    // Runtime matching of dynamic captions below retains its own limits.
    [GeneratedRegex(@"(?<!\{)\{(\d+)(?:,[^{}:]+)?(?::[^{}]+)?\}(?!\})", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogSlots();
    private static Regex Slots => CatalogSlots();
    [GeneratedRegex(@"\A(?:结构 |配置 |Configuration |構成 )[0-9]+(?:/[0-9]+)?\*?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigurationNumberCaption();

    private LocalUiCatalog(LocalUiTranslation[] entries, IEnumerable<string>? invariants = null)
    {
        _invariants = new HashSet<string>(invariants ?? [], StringComparer.Ordinal);
        var dictionary = new Dictionary<string, LocalUiTranslation>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Source) || new[] { entry.Chinese, entry.English, entry.Japanese }.Any(string.IsNullOrWhiteSpace)
                || !dictionary.TryAdd(entry.Source, entry)) throw new InvalidDataException("Invalid or duplicate local UI translation.");
            var expected = PlaceholderIndices(entry.Source);
            foreach (var value in new[] { entry.Chinese, entry.English, entry.Japanese })
                if (!expected.SequenceEqual(PlaceholderIndices(value))) throw new InvalidDataException($"UI placeholder mismatch: {entry.Source}");
        }
        _entries = dictionary;
        _aliases = entries.SelectMany(entry => new[] { entry.Chinese, entry.English, entry.Japanese }.Distinct()
            .Select(value => (Value: value, Entry: entry))).GroupBy(x => x.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(x => x.Entry).ToArray(), StringComparer.Ordinal);
        var templates = new List<Template>();
        foreach (var entry in entries)
            foreach (var sourceTemplate in new[] { entry.Source, entry.Chinese, entry.English, entry.Japanese }.Distinct())
            {
                var matches = Slots.Matches(sourceTemplate);
                if (matches.Count == 0) continue;
                if (!_replacements.ContainsKey(sourceTemplate))
                {
                    var parts = new List<(string Literal, int? Index)>(); var position = 0;
                    foreach (Match slot in matches)
                    {
                        parts.Add((sourceTemplate[position..slot.Index], int.Parse(slot.Groups[1].Value, CultureInfo.InvariantCulture)));
                        position = slot.Index + slot.Length;
                    }
                    parts.Add((sourceTemplate[position..], null));
                    _replacements.Add(sourceTemplate, parts.ToArray());
                }
                // Only fixed UI sentences are candidates. A bare value or unit is never a template.
                var fixedText = Slots.Replace(sourceTemplate, "");
                if (!fixedText.Any(c => c is >= '\u4e00' and <= '\u9fff') && fixedText.Count(char.IsAsciiLetter) < 3) continue;
                var literals = _replacements[sourceTemplate];
                if (sourceTemplate.Contains("\r\n", StringComparison.Ordinal))
                    literals = literals.Select(p => (p.Literal.Replace("\r\n", "\n", StringComparison.Ordinal), p.Index)).ToArray();
                var requiredLiteral = literals.Select(part => part.Literal)
                    .Where(literal => !literal.Contains('\r') && !literal.Contains('\n'))
                    .OrderByDescending(literal => literal.Length).FirstOrDefault() ?? string.Empty;
                templates.Add(new(entry, literals, sourceTemplate.Contains('\n'),
                    literals[0].Literal.Split('\n')[0], requiredLiteral));
            }
        _templates = templates.OrderByDescending(x => x.Prefix.Length)
            .ThenByDescending(x => Slots.Replace(x.Entry.Source, string.Empty).Length).ToArray();
    }

    public static LocalUiCatalog Load()
    {
        using var stream = typeof(LocalUiCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The bundled local UI catalog is missing.");
        using var invariantStream = typeof(LocalUiCatalog).Assembly.GetManifestResourceStream("OpticalSystemDesign.App.Localization.ui.invariants.json")
            ?? throw new InvalidDataException("The bundled UI data declarations are missing.");
        return new(JsonSerializer.Deserialize<LocalUiTranslation[]>(stream)
            ?? throw new InvalidDataException("The bundled local UI catalog is empty."), JsonSerializer.Deserialize<string[]>(invariantStream));
    }

    internal static LocalUiCatalog Read(Stream stream) => new(JsonSerializer.Deserialize<LocalUiTranslation[]>(stream)
        ?? throw new InvalidDataException("The bundled local UI catalog is empty."));

    internal IReadOnlyCollection<LocalUiTranslation> Entries => _entries.Values.ToArray();
    internal static int[] PlaceholderIndices(string text) => Slots.Matches(text).Select(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().Order().ToArray();

    internal bool TryGet(string source, string language, out string result)
    {
        if (_invariants.Contains(source)) { result = source; return true; }
        if (_entries.TryGetValue(source, out var entry)) { result = entry.In(language); return true; }
        if (_aliases.TryGetValue(source, out var aliases))
        {
            var translations = aliases.Select(value => value.In(language)).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (translations.Length == 1) { result = translations[0]; return true; }
        }
        result = source;
        return false;
    }

    internal bool TryTemplate(string source, string language, out string result)
    {
        result = source;
        if (source.Length > 32768) return false;
        var hasNewline = source.Contains('\n');
        string? normalized = null;
        int[]? offsets = null;
        foreach (var (entry, parts, multiline, prefix, requiredLiteral) in _templates)
        {
            if (multiline != hasNewline) continue;
            if (!source.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (!source.Contains(requiredLiteral, StringComparison.Ordinal)) continue;
            // These short system captions overlap arbitrary user-entered names.
            // Only their numeric forms are UI; keep the original name opaque.
            if (entry.Source is "结构 {0}" or "结构 {0}{1}" or "结构 {0}/{1}" or "配置 {0}"
                && !ConfigurationNumberCaption().IsMatch(source)) continue;
            if (normalized is null)
            {
                // Match both Windows and Unix report separators, but slice the original
                // string so CRLF inside an argument survives translation byte for byte.
                normalized = multiline ? source.Replace("\r\n", "\n", StringComparison.Ordinal) : source;
                if (normalized.Length != source.Length)
                {
                    offsets = new int[normalized.Length + 1];
                    var original = 0;
                    for (int i = 0; i < normalized.Length; i++)
                    {
                        offsets[i] = original;
                        original += source[original] == '\r' && normalized[i] == '\n' ? 2 : 1;
                    }
                    offsets[^1] = source.Length;
                }
            }
            if (!normalized.StartsWith(parts[0].Literal, StringComparison.Ordinal)
                || !normalized.EndsWith(parts[^1].Literal, StringComparison.Ordinal)) continue;
            int start = parts[0].Literal.Length;
            var values = new Dictionary<int, string>();
            var valid = true;
            for (var index = 0; index < parts.Length - 1; index++)
            {
                // Fixed separators, lazy captures, anchored suffix. Each separator is
                // consumed once, including adjacent empty slots. Never backtrack.
                var literal = parts[index + 1].Literal;
                int end = index + 2 == parts.Length ? normalized.Length - literal.Length
                    : normalized.IndexOf(literal, start, StringComparison.Ordinal);
                if (end < start) { valid = false; break; }
                var value = offsets is null ? source[start..end] : source[offsets[start]..offsets[end]];
                start = end + literal.Length;
                var slot = parts[index].Index!.Value;
                if (values.TryGetValue(slot, out var previous) && previous != value) { valid = false; break; }
                values[slot] = value;
            }
            if (!valid) continue;
            // Captures already contain the original formatting: never parse/reformat/translate them.
            var builder = new StringBuilder();
            foreach (var (literal, index) in _replacements[entry.In(language)])
            {
                builder.Append(literal);
                if (index is { } argument) builder.Append(values[argument]);
            }
            result = builder.ToString();
            return true;
        }
        return false;
    }
}
