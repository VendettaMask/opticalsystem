using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private Button? _fdtdExport;
    private readonly Dictionary<NanoFdtdTable, MenuItem> _fdtdTables = [];
    private CancellationTokenSource? _exportCancellation;

    private Button BuildFdtdExport()
    {
        const string key = "nano-tool-export-fdtd";
        var button = MainWindow.CreateRibbonCommand(key, "file-export-text", Text("导出 FDTD CSV"), true);
        button.Name = key;
        var menu = new MenuFlyout();
        void Entry(NanoFdtdTable table, string label, string icon)
        {
            var item = new MenuItem
            {
                Name = "nano-export-" + table.ToString().ToLowerInvariant(),
                Header = Text(label),
                Icon = DropDownIcons.Create(icon)
            };
            BindLanguage(item, () => item.Header = Text(label));
            item.Click += async (_, _) => await ExportFdtdAsync(table);
            _fdtdTables.Add(table, item);
            menu.Items.Add(item);
        }
        Entry(NanoFdtdTable.Spectrum, "光谱与探测功率", "coating-spectrum");
        Entry(NanoFdtdTable.Orders, "衍射级次与角度", "detector-view");
        menu.Items.Add(new Separator());
        Entry(NanoFdtdTable.Diagnostics, "原始功率与诊断", "table");
        Entry(NanoFdtdTable.Field, "原始复数场与折射率", "wavefront-map");
        Entry(NanoFdtdTable.Trace, "时域探针与衰减", "activity");
        Entry(NanoFdtdTable.Resonances, "共振频率与 Q 值", "coating-spectrum");
        button.Flyout = menu;
        return _fdtdExport = button;
    }

    private bool CanExportFdtd => !_closed && !_inGrating && !IsRunning && _exportCancellation == null &&
        _scene.Solver == NanoSolver.Fdtd && (_finiteField != null || _spectrum.Data.Count != 0);

    private void UpdateFdtdExport()
    {
        if (_fdtdExport == null) return;
        _fdtdExport.IsEnabled = CanExportFdtd;
        _fdtdTables[NanoFdtdTable.Diagnostics].Header = Text(_scene.Finite == null ?
            "原始功率与诊断" : "近远场、通量与光学力");
        foreach (var (table, item) in _fdtdTables)
            item.IsEnabled = _fdtdExport.IsEnabled && (_finiteField != null
                ? NanoFdtdCsv.Available(table, _finiteField) : NanoFdtdCsv.Available(table, _spectrum.Data));
    }

    private async Task ExportFdtdAsync(NanoFdtdTable table)
    {
        var data = _spectrum.Data;
        var field = _finiteField;
        if (!CanExportFdtd || !(field != null ? NanoFdtdCsv.Available(table, field) : NanoFdtdCsv.Available(table, data))) return;
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        UpdateFdtdExport();
        bool Current() => !_closed && !_inGrating && !IsRunning && ReferenceEquals(data, _spectrum.Data) && ReferenceEquals(field, _finiteField);
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Text("导出 FDTD CSV"),
                DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
                SuggestedFileName = $"fdtd-{table.ToString().ToLowerInvariant()}.csv"
            });
            if (file == null || !Current()) return;
            await WindowLoadingOperations.RunAsync(this, "正在导出 FDTD 数据", () =>
                field != null ? NanoFdtdCsv.ExportAsync(file.Path.LocalPath, table, field, cancellation.Token) :
                    NanoFdtdCsv.ExportAsync(file.Path.LocalPath, table, data, cancellation.Token));
            if (Current()) Report(Text("已保存") + "  " + file.Name);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { if (Current()) Report(e.Message); }
        finally
        {
            _exportCancellation = null;
            if (!_closed) UpdateFdtdExport();
        }
    }
}
