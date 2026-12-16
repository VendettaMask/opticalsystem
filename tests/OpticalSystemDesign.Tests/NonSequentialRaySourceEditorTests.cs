using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRaySourceEditorTests
{
    [Theory]
    [InlineData(Dto.NonSequentialObjectKind.SourceRay)]
    [InlineData(Dto.NonSequentialObjectKind.SourceFile)]
    public async Task RenamingAndHidingASourcePreservesImplicitPhysicsAndDetectorPixels(Dto.NonSequentialObjectKind sourceKind)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var source = app.NonSequential.AddObject(sourceKind);
            var screen = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
            Dto.NonSequentialObjectRowDto Row(Guid id) => app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(Row(screen)) with { Z = 10 });
            var initial = (Dto.SourceParameters)Row(source).Parameters;
            var service = app.NonSequentialAnalysis;
            var trace = await service.TraceAsync(new(Dto.NonSequentialTraceOutputMode.DetectorOnly));
            var query = new Dto.NonSequentialDetectorViewRequestDto(screen);
            var before = service.GetDetectorView(query);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            T Find<T>(string name) where T : Control => panel.OpenPropertyControls().OfType<T>().Single(c => c.Name == name);
            void Apply()
            {
                Find<Button>("nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            try
            {
                window.Show(); panel.SelectObjects([source]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                Find<TextBox>("nsc-field-objectName").Text = "Source B";
                Find<CheckBox>("nsc-object-visible").IsChecked = false;
                Apply();
                Assert.Equal("Source B", Row(source).Name);
                Assert.False(Row(source).Visible);
                Assert.Equal(initial.Physics, ((Dto.SourceParameters)Row(source).Parameters).Physics);
                Assert.Equal(trace.SessionId, service.GetCurrentSession()!.Id);
                Assert.False(service.GetCurrentSession()!.IsStale);
                Assert.Equal(before.Values.ToArray(), service.GetDetectorView(query).Values.ToArray());
                Find<Expander>("nsc-section-source-physics").IsExpanded = true;
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                Find<TextBox>("nsc-field-sourcePhase").Text = "45";
                Apply();
                Assert.Equal(45, ((Dto.SourceParameters)Row(source).Parameters).Physics!.PhaseDegrees);
                Assert.True(service.GetCurrentSession()!.IsStale);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task RaySourceCountFieldsApplyAndUndoInTheNativeEditor(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); panel.SelectObjects([id]);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                TextBox Text(string name) => panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == name);
                Text("nsc-field-layout").Text = "7"; Text("nsc-field-analysis").Text = "513";
                panel.OpenPropertyControls().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var p = Assert.IsType<Dto.SourceRayParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters);
                Assert.Equal(7, p.LayoutRayCount); Assert.Equal(513, p.AnalysisRayCount);
                Assert.True(app.Documents.Undo());
                Assert.Equal(1, ((Dto.SourceRayParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters).AnalysisRayCount);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}
