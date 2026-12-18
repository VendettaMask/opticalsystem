using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AdaptiveCaptionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", 1)]
    [InlineData("Dark", 1.25)]
    [InlineData("Pixel", 1.5)]
    [InlineData("Lumen", 2)]
    [InlineData("Isekai", 1)]
    public async Task WavefrontUsesAvailableSpaceWithoutMovingPlotOrLogo(string theme, double scale)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AdaptiveCaptionTests));
        await session.Dispatch(() =>
        {
            DisplayTypography.Configure(new() { Theme = theme });
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            var footer = Footer(AnalysisPresentationKind.WavefrontMap);
            var page = new UniformDiagramPage(new Border(), footer) { Width = 1600 };
            var window = new Window { Width = 1600, Height = 900, Content = page };
            try
            {
                window.Show();
                Render(window);
                var grid = Assert.IsType<ResponsiveAnalysisFooterGrid>(footer.Child);
                var labels = grid.Children[0].GetVisualDescendants().OfType<TextBlock>().ToArray();
                var body = labels[^1];
                output.WriteLine($"{theme} title {labels[0].FontSize}, date {labels[1].FontSize}, body {body.FontSize}, bottom {body.TranslatePoint(new Point(0, body.Bounds.Height), footer)}");
                Assert.False(page.HasOverflow);
                Assert.Equal(UniformDiagramPage.PlotHeight, page.Plot.Bounds.Height);
                Assert.Equal(UniformDiagramPage.CaptionHeight, footer.Bounds.Height);
                Assert.Equal(4, body.TextLayout.TextLines.Count);
                Assert.True(body.FontSize > DisplayTypography.CompactBody * 1.1);
                Assert.True(labels[0].FontSize > body.FontSize && body.FontSize > labels[1].FontSize);
                Assert.True(labels[1].FontSize > DisplayTypography.Caption);
                Assert.Equal(labels[1].FontSize, labels[2].FontSize);
                Assert.Equal(180, Assert.Single(grid.GetVisualDescendants().OfType<CompanyLogoControl>()).Bounds.Width);
                Assert.Contains(grid.Children[1].GetVisualDescendants().OfType<TextBlock>(),
                    label => label.FontSize == DisplayTypography.CompactBody);
                AssertInside(footer);
                page.ValidateForExport();
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)(footer.Bounds.Width * scale),
                    (int)(footer.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
                bitmap.Render(footer);
                if (Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_CAPTION_CAPTURE_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    bitmap.Save(Path.Combine(directory, $"wavefront-{theme}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new()); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongSummaryRefitsAcrossSheetChangesAndRestoresTheOriginalScale()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AdaptiveCaptionTests));
        await session.Dispatch(() =>
        {
            DisplayTypography.Configure(new());
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var footer = Footer(AnalysisPresentationKind.WavefrontMap);
            var grid = Assert.IsType<ResponsiveAnalysisFooterGrid>(footer.Child);
            var label = grid.Children[0].GetVisualDescendants().OfType<TextBlock>().Last();
            var window = new Window { Width = 1600, Height = 160, Content = footer };
            try
            {
                window.Show();
                Render(window);
                var shortSize = label.FontSize;
                var original = label.Text;
                label.Text = original + "\n" + new string('长', 64);
                Render(window);
                var wideSize = label.FontSize;
                AssertInside(footer);
                window.Width = 1200;
                Render(window);
                var narrowSize = label.FontSize;
                output.WriteLine($"Short {shortSize}, long at 1600 {wideSize}, long at 1200 {narrowSize}");
                Assert.True(narrowSize < wideSize && wideSize <= shortSize);
                Assert.True(narrowSize >= DisplayTypography.CompactBody);
                AssertInside(footer);
                window.Width = 1600;
                Render(window);
                Assert.Equal(wideSize, label.FontSize, 7);
                label.Text = original;
                Render(window);
                Assert.Equal(shortSize, label.FontSize, 7);
                DisplayTypography.Configure(new() { FontSize = 11 });
                DisplayTypography.ApplyRecursively(footer, 13);
                Render(window);
                Assert.True(label.FontSize < shortSize);
                AssertInside(footer);
            }
            finally { window.Close(); DisplayTypography.Configure(new()); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ALongSingleLineTitleKeepsItsFullTextAndGrowsAgainWhenWidened()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AdaptiveCaptionTests));
        await session.Dispatch(() =>
        {
            DisplayTypography.Configure(new());
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var label = new TextBlock
            {
                Text = new string('光', 50),
                FontSize = DisplayTypography.CardTitle,
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
            };
            var summary = new StackPanel { Margin = new Thickness(16, 8), Children = { label } };
            var footer = PlotCaption.Create(summary, "example.staropt", "Detector", "Logo");
            var window = new Window { Width = 1200, Height = 160, Content = footer };
            try
            {
                window.Show();
                Render(window);
                Assert.DoesNotContain(label.TextLayout.TextLines, line => line.HasCollapsed);
                var narrow = label.FontSize;
                window.Width = 1600;
                Render(window);
                Assert.True(label.FontSize > narrow);
                Assert.DoesNotContain(label.TextLayout.TextLines, line => line.HasCollapsed);
                AssertInside(footer);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PupilFooterUsesTheSameAdaptiveSizingWithoutABrandColumn()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AdaptiveCaptionTests));
        await session.Dispatch(() =>
        {
            DisplayTypography.Configure(new());
            var footer = Footer(AnalysisPresentationKind.PupilAberration);
            var window = new Window { Width = 1200, Height = 160, Content = footer };
            try
            {
                window.Show();
                Render(window);
                Assert.True(footer.GetVisualDescendants().OfType<TextBlock>().First().FontSize > DisplayTypography.SectionTitle);
                AssertInside(footer);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void AssertInside(Border footer)
    {
        foreach (var label in footer.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            var origin = label.TranslatePoint(default, footer)!.Value;
            Assert.InRange(origin.Y + label.Bounds.Height, 0, footer.Bounds.Height + .5);
            Assert.InRange(origin.X + label.Bounds.Width, 0, footer.Bounds.Width + .5);
            Assert.True(label.TextLayout.Height <= label.Bounds.Height + 1, label.Text);
            Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1, label.Text);
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static Border Footer(AnalysisPresentationKind kind)
    {
        var view = new AnalysisViewDto("光瞳像差", [
            new("分析波长", "0.266"), new("归一化视场 Hy", "0"), new("波峰到波谷", "0.033"),
            new("RMS 波数", "0.009"), new("表面标注", "掩模图形面"), new("出瞳直径", "503.851")
        ], "", [], new(), [], 1, PresentationKind: kind, ConfigurationScope: kind == AnalysisPresentationKind.WavefrontMap
            ? new("Current", 4, [1], AnalysisConfigurationDisplay.Single) : null);
        var document = new OpticalDocumentSnapshot("Wavefront", "Wavefront.staropt", 0, "", false, false,
            0, 0, 0, 0, 17, 3, 3);
        return Assert.IsType<Border>(typeof(AnalysisPanel).GetMethod("BuildAnalysisTitleBlock",
            BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [view, document, new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero)]));
    }
}
