using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private readonly OperationStatusBar _optimizationProgress = new();

    private async Task<T?> RunOptimizationCommandAsync<T>(string title, Func<CancellationToken, Task<T>> run) where T : class
    {
        if (_optimizationProgress.Kind == OperationStatusKind.Running) return null;
        using var source = new CancellationTokenSource();
        _statusText.Text = UiLocalization.Format("正在执行{0}…", UiLocalization.Text(title));
        _optimizationProgress.Start("正在计算…", source.Cancel, title);
        try
        {
            var result = await run(source.Token);
            _optimizationProgress.MarkSynced("已同步");
            return result;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            _statusText.Text = UiLocalization.Text("已取消计算");
            _optimizationProgress.MarkStale(_statusText.Text);
            return null;
        }
        catch (Exception error)
        {
            _optimizationProgress.MarkFailed(error.Message);
            throw;
        }
    }

    private async Task QuickFocusAsync()
    {
        var result = await RunOptimizationCommandAsync("快速聚焦", _application.Optimization.QuickFocusAsync);
        if (result is null) return;
        _statusText.Text =
            $"快速聚焦完成：面 {result.SurfaceNumber} 像方厚度 " +
            $"{NumericDisplayFormatter.Format(result.InitialThickness)} → " +
            $"{NumericDisplayFormatter.Format(result.FinalThickness)} mm，" +
            $"焦移 {NumericDisplayFormatter.Format(result.AppliedShift)} mm。";
        _panels.ShowViewer(OpticSceneViewMode.TwoDimensional);
    }

    private void ShowQuickAdjust()
    {
        if (OwnedWindows.OfType<QuickAdjustWindow>().FirstOrDefault() is { } existing)
        {
            if (existing.WindowState == Avalonia.Controls.WindowState.Minimized)
                existing.WindowState = Avalonia.Controls.WindowState.Normal;
            existing.Activate();
            return;
        }
        new QuickAdjustWindow(_application).Show(this);
    }

    private async Task ShowOptimizationSliderAsync()
    {
        await new OptimizationVariableSliderWindow(_application.Prescription)
            .ShowDialog(this);
    }

    private async Task ShowOptimizationWizardAsync()
    {
        await new OptimizationWizardWindow(
                _application.Prescription,
                _application.Optimization)
            .ShowDialog<bool>(this);
        _panels.Show(WorkspacePanelId.Optimization);
    }

    private async Task ShowLocalOptimizationAsync()
    {
        if (_optimizationProgress.Kind == OperationStatusKind.Running) return;
        var factory = _panels.Factory;
        var dialog = new LocalOptimizationWindow(_application.Optimization, factory.LocalSettings);
        await dialog.ShowDialog(this);
        factory.LocalSettings = dialog.Settings;
        if (dialog.Result is not { } result) return;
        _statusText.Text = $"{result.Message}　评价函数：{NumericDisplayFormatter.Format(result.InitialMerit)} → {NumericDisplayFormatter.Format(result.FinalMerit)}　" +
            $"迭代：{result.Iterations}　函数评价：{result.FunctionEvaluations}　停止原因：{result.StopReason}";
        _panels.Show(WorkspacePanelId.Optimization);
        _panels.Factory.OptimizationEditor.LastResult = _statusText.Text;
    }

    private async Task RunRibbonOptimizationAsync(
        string optimizer,
        int iterations,
        string displayName)
    {
        if (_optimizationProgress.Kind == OperationStatusKind.Running) return;
        if (_application.Optimization.GetMeritFunction()
            .All(operand => !operand.Enabled || operand.Type is "BLNK" or "DMFS"))
        {
            _application.Optimization.GenerateDefaultMeritFunction(
                MeritFunctionPreset.RmsSpot);
        }

        var result = await RunOptimizationCommandAsync(displayName,
            token => _application.Optimization.OptimizeVariablesAsync(optimizer, iterations, token));
        if (result is null) return;
        _statusText.Text =
            $"{displayName}完成：评价函数 " +
            $"{NumericDisplayFormatter.Format(result.InitialMerit)} → " +
            $"{NumericDisplayFormatter.Format(result.FinalMerit)}，" +
            $"迭代 {result.Iterations} 次。";
        _panels.Show(WorkspacePanelId.Optimization);
    }

    private void UpdateAllOptimizationVariables(
        OptimizationVariableUpdateMode mode,
        string actionName)
    {
        var result = _application.Optimization.UpdateAllSurfaceVariables(mode);
        _statusText.Text =
            $"{actionName}：半径变量 {result.RadiusVariableCount} 个，" +
            $"厚度变量 {result.ThicknessVariableCount} 个。";
        _panels.Show(WorkspacePanelId.LensEditor);
    }

    private async Task ShowDesignReviewAsync(bool glass)
    {
        if (_optimizationProgress.Kind == OperationStatusKind.Running) return;
        var dialog = new DesignReviewWindow(_application.Optimization, glass);
        if (await dialog.ShowDialog<bool>(this))
        {
            _panels.Show(WorkspacePanelId.LensEditor);
            _statusText.Text = UiLocalization.Text("已应用选中的光学方案。");
        }
    }

    private void OpenGlassReplacementTemplate()
    {
        if (_application.Optimization.GetMeritFunction().Count == 0)
        {
            _application.Optimization.GenerateDefaultMeritFunction(
                MeritFunctionPreset.RmsSpot);
        }

        _panels.ShowMaterialLibrary();
        _panels.Show(WorkspacePanelId.Optimization);
        _statusText.Text =
            "已打开材料库与评价函数模板；选择候选玻璃后可继续执行几何变量优化。";
    }
}
