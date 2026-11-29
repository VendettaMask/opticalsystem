using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Tests;

var evidence = System.IO.Path.GetFullPath(args[0]);
Directory.CreateDirectory(System.IO.Path.Combine(evidence, "captures"));
Directory.CreateDirectory(System.IO.Path.Combine(evidence, "pdf"));
using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
await session.Dispatch(() =>
{
    var chapters = new UserGuidePanel([]).ChaptersForPdf(UserGuidePdfScope.CompleteGuide);
    var targets = new[] {
        ("sequential-model", "Scale Lens and length units", "scale"),
        ("sequential-model", "Surface drawing and row colors", "drawing"),
        ("libraries", "Glass formulas and Nd/Vd calculation", "materials"),
        ("calculation-mtf-energy", "FFT sampling policies and convergence", "sampling")
    };
    var calculations = chapters.Where(c => c.Id.StartsWith("calculation-", StringComparison.Ordinal)).ToArray();
    var formulaIds = calculations.SelectMany(c => c.Sections).Where(s => s.Formula is not null)
        .Select(s => s.Formula!).Distinct().Order().ToArray();
    var exports = new List<object>();
    foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
    {
        UiLocalization.Apply(language);
        ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
        var path = System.IO.Path.Combine(evidence, "pdf", $"Optical-System-Design-User-Guide-{language}.pdf");
        exports.Add(new { language, result = UserGuidePdfExporter.Export(path, chapters, language) });
        foreach (var width in new[] { 1440, 520 })
        {
            var theme = width == 1440 ? "Light" : "Dark";
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            var panel = new UserGuidePanel([]);
            var window = new Window { Width = width, Height = 920, Content = panel };
            try
            {
                window.Show(); Tick(window);
                foreach (var (id, sectionTitle, slug) in targets)
                {
                    Named<ComboBox>(panel, "UserGuideKindFilter").SelectedIndex = 0;
                    Named<TextBox>(panel, "UserGuideSearch").Text = id; Tick(window);
                    var tree = Named<TreeView>(panel, "UserGuideTree");
                    tree.SelectedItem = tree.ItemsSource!.Cast<TreeViewItem>()
                        .SelectMany(root => root.ItemsSource!.Cast<TreeViewItem>())
                        .Single(item => item.Tag is UserGuidePanel.GuideChapter chapter && chapter.Id == id);
                    Tick(window);
                    var selected = chapters.Single(c => c.Id == id);
                    if (Named<TextBlock>(panel, "UserGuideTitle").Text != selected.Title.Value(language))
                        throw new InvalidOperationException("Wrong selected chapter: " + id);
                    Named<TextBox>(panel, "UserGuideSearch").Text = ""; Tick(window);
                    if (width < 760) Named<Expander>(panel, "UserGuideInlineContents").IsExpanded = true;
                    Tick(window);
                    var section = selected.Sections.Single(s => s.Title.English == sectionTitle);
                    var index = selected.Sections.ToList().IndexOf(section);
                    Named<StackPanel>(panel, "UserGuideSectionLinks").Children.OfType<Button>().ElementAt(index)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick(window);
                    var scroller = Named<ScrollViewer>(panel, "UserGuideReaderScroll");
                    if (scroller.Extent.Width > scroller.Viewport.Width + 1)
                        throw new InvalidOperationException("Horizontal overflow: " + id);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 920), new Vector(96, 96));
                    bitmap.Render(window);
                    using var output = File.Create(System.IO.Path.Combine(evidence, "captures", $"{slug}-{language}-{theme}-{width}.png"));
                    bitmap.Save(output, new PngBitmapEncoderOptions());
                }
            }
            finally { window.Close(); }
        }
    }
    File.WriteAllText(System.IO.Path.Combine(evidence, "guide-content.json"), JsonSerializer.Serialize(new {
        calculationChapters = calculations.Length, formulaCount = formulaIds.Length,
        analysisCount = WorkbenchAnalysisCatalog.Descriptors.Count, formulaIds,
        updatedChapters = chapters.Where(c => targets.Any(t => t.Item1 == c.Id)), exports,
        captures = 24
    }, new JsonSerializerOptions { WriteIndented = true }));
    UiLocalization.Apply(UiLocalization.Chinese);
    Console.WriteLine($"Exported three complete guides and captured 24 reader views; retained {calculations.Length} calculation chapters, {formulaIds.Length} formula groups and {WorkbenchAnalysisCatalog.Descriptors.Count} analysis entries.");
}, CancellationToken.None);

static T Named<T>(Control root, string name) where T : Control =>
    root.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
static void Tick(Window window)
{
    Avalonia.Threading.Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
}
