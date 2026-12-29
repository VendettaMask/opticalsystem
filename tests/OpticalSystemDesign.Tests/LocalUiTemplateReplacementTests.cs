using System.Text;
using System.Text.Json;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.Tests;

public sealed class LocalUiTemplateReplacementTests
{
    [Fact]
    public void ReportSeparatorsAllowBothLineEndingsWithoutChangingMultilineArguments()
    {
        const string source = "公差\r\n镜片 {0}\r\n结果 {1}\r\n结束";
        var entries = new[] { new LocalUiTranslation(source, source, "Tolerance\nLens {0}\nResult {1}\nEnd", source) };
        using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(entries));
        var catalog = LocalUiCatalog.Read(stream);
        const string lens = "材料 {12}\r\nF/8\r\nS5";
        Assert.True(catalog.TryTemplate($"公差\n镜片 {lens}\r\n结果 0.025 µm\n结束", UiLocalization.English, out var text));
        Assert.Equal($"Tolerance\nLens {lens}\nResult 0.025 µm\nEnd", text);
    }

    [Fact]
    public void ToleranceCaptionKeepsUnitsAndEmptyAdjacentSlotsWithoutSwallowingAnotherLine()
    {
        var entries = new[] { new { Source="公差 {0}{1}，误差 {2} µm", Chinese="公差 {0}{1}，误差 {2} µm",
            English="Tolerance [{0}]{1}, error {2} µm", Japanese="公差 {0}{1}、誤差 {2} µm" } };
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entries)));
        var catalog = LocalUiCatalog.Read(stream);
        Assert.True(catalog.TryTemplate("公差 TSDI，误差 −0.012 µm", UiLocalization.English, out var text));
        Assert.Equal("Tolerance []TSDI, error −0.012 µm", text);
        Assert.False(catalog.TryTemplate("公差 TSDI，误差 0.012 µm\n下一行 µm", UiLocalization.English, out _));
        Assert.False(catalog.TryTemplate("公差 TSDI，误差 0.012 mm", UiLocalization.English, out _));
    }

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
