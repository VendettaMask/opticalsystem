using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.LensDfm;

public enum Rating { Excellent, Good, Normal, Attention, Warning, HighRisk, Critical }

public sealed record DfmRule(double? Lower = null, double? Upper = null, double Scale = 1, double Weight = 1,
    bool Enabled = true, string? Group = null, double[]? Boundaries = null, Rating[]? Ratings = null)
{
    internal void Validate(string key)
    {
        var edges = Boundaries ?? [];
        if (!(Scale > 0) || !double.IsFinite(Scale) || !double.IsFinite(Weight) || Weight < 0
            || Lower > Upper || !double.IsFinite(Lower ?? 0) || !double.IsFinite(Upper ?? 0)
            || (Lower is null && Upper is null) || edges.Any(x => !double.IsFinite(x))
            || !edges.SequenceEqual(edges.Distinct().Order())
            || (Ratings == null) != (Boundaries == null)
            || Ratings != null && Ratings.Length != edges.Length + 1)
            throw new ArgumentException($"Invalid DFM rule: {key}");
    }

    public double Violation(double value) =>
        Math.Max(0, Math.Max((Lower ?? value) - value, value - (Upper ?? value))) / Scale;

    internal Rating Rate(double value)
    {
        if (Ratings == null) return Violation(value) > 0 ? Rating.Warning : Rating.Normal;
        var index = 0;
        while (index < Boundaries!.Length && (Lower.HasValue ? value >= Boundaries[index] : value > Boundaries[index]))
            index++;
        return Ratings[index];
    }
}

public sealed record DfmConfig
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Source { get; init; }
    public required string Scope { get; init; }
    public required double Allowance { get; init; }
    public required double CenterOffset { get; init; }
    public required double WeakSag { get; init; }
    public required double HardPenalty { get; init; }
    public required Dictionary<string, DfmRule> Rules { get; init; }
    public Dictionary<string, MaterialManufacturingProperties> Materials { get; init; } = [];
    public ManufacturingCapabilityProfile Capability { get; init; } = new();
    public MaterialFamily[] Families { get; init; } = [];
    public double? FromDiameter { get; init; }
    public double? ToDiameter { get; init; }
    public bool AreaWeighted { get; init; } = true;
    public bool FreeVertex { get; init; } = true;
    public DfmMode Mode { get; init; }
    public Dictionary<ToleranceKind, double> Tight { get; init; } = [];

    public static DfmConfig Load(string profile = "PrecisionGlass", string? path = null)
    {
        using var stream = path is null
            ? typeof(DfmConfig).Assembly.GetManifestResourceStream("OpticalSystemDesign.Core.LensDfm.profiles.json")!
            : File.OpenRead(path);
        var root = JsonNode.Parse(stream)!;
        var node = root["Defaults"]!.AsObject();
        var overlay = root["Profiles"]?[profile]?.AsObject() ?? throw new ArgumentException($"Unknown DFM profile: {profile}");
        Merge(node, overlay);
        node["Id"] = profile;
        var result = node.Deserialize<DfmConfig>(Json)!;
        result.Validate();
        return result;

        static void Merge(JsonObject target, JsonObject patch)
        {
            foreach (var (key, value) in patch)
                if (value is JsonObject fields && target[key] is JsonObject nested) Merge(nested, fields);
                else target[key] = value?.DeepClone();
        }
    }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Version) || string.IsNullOrWhiteSpace(Source)
            || string.IsNullOrWhiteSpace(Scope) || FromDiameter > ToDiameter || HardPenalty <= 0
            || new[] { Allowance, WeakSag, CenterOffset, HardPenalty }.Any(v => v < 0 || !double.IsFinite(v)))
            throw new ArgumentException("Invalid DFM profile metadata or dimensions.");
        foreach (var (id, rule) in Rules) rule.Validate(id);
        if (Materials.Values.Any(p => !p.Valid)) throw new ArgumentException("Invalid or unsourced material properties.");
        var c = Capability;
        if (c.MinimumDiameter > c.MaximumDiameter || new[] { c.MinimumDiameter, c.MaximumDiameter,
            c.MinimumToolRadius, c.ToolSafety, c.MaximumSlope, c.MaximumSag, c.RadialTravel, c.MaximumTestNA,
            c.MaximumConvexTestRadius, FromDiameter, ToDiameter }
            .Concat(c.Objectives.SelectMany(o => new[] { o.NA, o.Diameter, o.WorkingDistance, o.Travel }))
            .Any(x => x < 0 || !double.IsFinite(x ?? 0)) || c.MaximumTestNA > 1 || c.Objectives.Any(o => o.NA > 1)
            || c.Tolerances.Values.Concat(c.Uncertainties.Values).Concat(Tight.Values).Any(x => x < 0 || !double.IsFinite(x)))
            throw new ArgumentException("Invalid DFM capability or tolerance limit.");
    }
}
