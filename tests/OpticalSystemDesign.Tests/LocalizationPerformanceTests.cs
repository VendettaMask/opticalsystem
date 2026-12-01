using System.Diagnostics;
using System.Text.Json;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.Tests;

public sealed class LocalizationPerformanceTests
{
    [Theory]
    [InlineData("zh-CN", "P")]
    [InlineData("en-US", "Result")]
    [InlineData("ja-JP", "結果")]
    public void TemplateCapturesKeepOpaqueArgumentsAndRepeatedValues(string language, string heading)
    {
        var catalog = Catalog(new("P {0} | {1} | {0} END", "P {0} | {1} | {0} END",
            "Result {0} | {1} | {0} END", "結果 {0} | {1} | {0} END"));
        const string data = @"材料 C:\project\(test){literal}";
        Assert.True(catalog.TryTemplate($"P {data} | -1.234000E-06 | {data} END", language, out var value));
        Assert.Equal($"{heading} {data} | -1.234000E-06 | {data} END", value);
        Assert.False(catalog.TryTemplate($"P {data} | -1.234000E-06 | different END", language, out _));
    }

    [Fact]
    public void NumericNearMatchesCannotBlockTheUiOnAmbiguousWildcards()
    {
        const string source = "{0} {1} {2} {3} {4} {5} A {6} B {7} C {8} FINISH";
        var catalog = Catalog(new(source, source, source, source));
        var data = string.Join(" ", Enumerable.Repeat("-0.123456789", 512)) + " C B A FINISH";
        var timer = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
        {
            Assert.False(catalog.TryTemplate(data, UiLocalization.English, out var result));
            Assert.Equal(data, result);
        }
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Numeric template misses took {timer.Elapsed}.");
    }

    [Fact]
    public void MultilineTemplatesAcceptBothLineEndingsWithoutChangingCapturedData()
    {
        var catalog = Catalog(new("文件 {0}\n值 {1}", "文件 {0}\n值 {1}", "File {0}\nValue {1}", "ファイル {0}\n値 {1}"));
        Assert.True(catalog.TryTemplate("文件 材料{raw}\r\n值 0.50000 µm", UiLocalization.English, out var result));
        Assert.Equal("File 材料{raw}\nValue 0.50000 µm", result);
    }

    private static LocalUiCatalog Catalog(LocalUiTranslation entry)
    {
        using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new[] { entry }));
        return LocalUiCatalog.Read(stream);
    }
}
