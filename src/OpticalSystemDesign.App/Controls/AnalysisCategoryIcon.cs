using Avalonia.Controls;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Maps the historical analysis menu IDs to the approved scientific drawings.</summary>
internal sealed class AnalysisCategoryIcon : Decorator
{
    private static readonly IReadOnlyDictionary<string, string> Assets = new Dictionary<string, string>
    {
        ["chart-scatter"] = "ray-spots",
        ["file-text"] = "engineering-report",
        ["chart-spline"] = "aberration",
        ["waves-horizontal"] = "wavefront",
        ["focus"] = "point-spread",
        ["chart-no-axes-combined"] = "mtf-transfer",
        ["chart-line"] = "rms-curve",
        ["circle-dot"] = "encircled-energy",
        ["image"] = "image-analysis"
    };

    internal string SemanticName { get; }

    internal static bool Supports(string name) => Assets.ContainsKey(name) ||
        name is "polarization-settings" or "coating-stack" or "ray-single-trace" or "surface-sag";

    internal AnalysisCategoryIcon(string semanticName)
    {
        if (!Supports(semanticName)) throw new ArgumentOutOfRangeException(nameof(semanticName));
        SemanticName = semanticName;
        IsHitTestVisible = false;
        Child = new LocalIcon
        {
            IconName = Assets.TryGetValue(semanticName, out var asset) ? "analysis-" + asset : semanticName
        };
    }
}
