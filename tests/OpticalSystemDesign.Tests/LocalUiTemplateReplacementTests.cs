using System.Text;
using System.Text.Json;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.Tests;

public sealed class LocalUiTemplateReplacementTests
{
    [Fact]
    public void CompiledReplacementPreservesOpaqueValuesRepeatedSlotsAndLiteralBraces()
    {
        var entries = new[] { new { Source="状态 {0} · {1} · {0}", Chinese="状态 {0} · {1} · {0}",
            English="Status {1}: {0} / {0}", Japanese="状態 {0}：{1} / {0}" } };
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entries)));
        var catalog = LocalUiCatalog.Read(stream);
        const string value = "sample {7} {{literal}} 0.000550 µm";
        Assert.True(catalog.TryTemplate($"状态 {value} · 你好 / 120 · {value}", UiLocalization.English, out var translated));
        Assert.Equal($"Status 你好 / 120: {value} / {value}", translated);
        Assert.True(catalog.TryTemplate(translated, UiLocalization.Japanese, out var japanese));
        Assert.Equal($"状態 {value}：你好 / 120 / {value}", japanese);
    }
}
