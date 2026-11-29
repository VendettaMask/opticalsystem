using System.Reflection;
using System.Text.Json;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Tests;

var evidence = Path.GetFullPath(args[0]);
using var session = SafeHeadlessUnitTestSession.StartNew(typeof(App));
await session.Dispatch(() =>
{
    using var application = WorkbenchApplication.Create();
    // The isolated constructor registers real product actions without opening a native desktop window.
    var shell = new MainWindow(new AppSettings { Theme = "Light", Language = UiLocalization.Chinese },
        application, new WorkspaceSessionStore(Path.Combine(evidence, "settings-complete")));
    try
    {
        var actions = (ActionManager)typeof(MainWindow).GetField("_actions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
        if (actions.Find("scale-lens") is null) throw new InvalidOperationException("Scale Lens is not registered.");
        var panel = new UserGuidePanel(actions.Actions);
        if (panel.CoveredCommandIds.Count != actions.Actions.Count) throw new InvalidOperationException("Missing command coverage.");
        var chapters = panel.ChaptersForPdf(UserGuidePdfScope.CompleteGuide);
        var calculations = panel.ChaptersForPdf(UserGuidePdfScope.Calculations);
        var formulaIds = calculations.SelectMany(c => c.Sections).Where(s => s.Formula is not null)
            .Select(s => s.Formula!).Distinct().ToArray();
        if (calculations.Count != 27 || formulaIds.Length != 39 || WorkbenchAnalysisCatalog.Descriptors.Count != 80)
            throw new InvalidOperationException("Calculation coverage changed.");
        if (!calculations.Single(c => c.Id == "calculation-spot-aberrations").Sections
            .Any(s => s.Title.English == "Afocal image-space units"))
            throw new InvalidOperationException("The concurrent afocal units documentation is missing.");
        var exports = new List<object>();
        foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
        {
            UiLocalization.Apply(language);
            var path = Path.Combine(evidence, "pdf", $"Optical-System-Design-Complete-Guide-{language}.pdf");
            var result = UserGuidePdfExporter.Export(path, chapters, language);
            exports.Add(new { language, result });
            Console.WriteLine($"Exported {language}: {result.Chapters} chapters, {result.Pages} pages, {actions.Actions.Count} commands.");
        }
        File.WriteAllText(Path.Combine(evidence, "complete-guide-content.json"), JsonSerializer.Serialize(new {
            registeredCommands = actions.Actions.Select(action => new { action.Id, action.Category, action.Text }),
            chapterIds = chapters.Select(c => c.Id), calculationChapters = calculations.Count,
            formulaIds, analysisEntries = WorkbenchAnalysisCatalog.Descriptors.Count,
            includedConcurrentSection = "Afocal image-space units", exports
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    finally { shell.Close(); }
}, CancellationToken.None);
