using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.App.Panels;

internal sealed class NonSequentialSourcePanel : UserControl
{
    internal ZemaxNscSource Source { get; }

    internal NonSequentialSourcePanel(NonSequentialDocumentDto document, INonSequentialDocumentService service, IOpticalDocumentService? documents, IVisualizationService? visualization)
    {
        var source = Source = document.ZemaxSource!;
        var import = new Button { ContentTemplate = LocalIconLabel.Template("file-import"), Content = "导入 Zemax NSC" };
        import.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            import.IsEnabled = false;
            try { await NonSequentialFileImport.PickAndImportAsync(owner, service); }
            finally { import.IsEnabled = true; }
        };
        var undo = new Button { ContentTemplate = LocalIconLabel.Template("action-undo"), Content = "撤销", IsEnabled = documents?.GetSnapshot().CanUndo == true };
        undo.Click += (_, _) => documents?.Undo();

        var table = new DataGrid
        {
            Name = "nsc-source-objects",
            IsReadOnly = true,
            AutoGenerateColumns = false,
            CanUserResizeColumns = true,
            CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column
        };
        void Column(string title, string property, double width) => table.Columns.Add(new DataGridTextColumn
        {
            Header = UiLocalization.Text(title),
            Binding = new Binding(property),
            Width = new DataGridLength(width)
        });
        Column("#", nameof(SourceRow.Number), 44);
        Column("表面", nameof(SourceRow.Surface), 60);
        Column("类型", nameof(SourceRow.Type), 150);
        Column("名称", nameof(SourceRow.Name), 170);
        Column("材料", nameof(SourceRow.Material), 100);
        Column("参考对象", nameof(SourceRow.Reference), 80);
        Column("包含对象", nameof(SourceRow.Inside), 80);

        var rows = source.Design.Objects.Select(o => new SourceRow(o)).ToArray();
        table.ItemsSource = rows;
        var detail = ReadOnlyText();
        var parameter = new ComboBox
        {
            Name = "nsc-source-column",
            MinWidth = 110,
            DisplayMemberBinding = new Binding(nameof(ZemaxNscNumericCell.Label))
        };
        var value = new TextBox { Name = "nsc-source-value", MinWidth = 110 };
        var apply = new Button { ContentTemplate = LocalIconLabel.Template("action-accept"), Name = "nsc-source-apply", Content = "应用" };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        parameter.SelectionChanged += (_, _) =>
        {
            var cell = parameter.SelectedItem as ZemaxNscNumericCell;
            value.Text = cell?.Value.ToString("R", CultureInfo.InvariantCulture);
            value.IsReadOnly = cell?.Driven != false;
            apply.IsEnabled = !value.IsReadOnly;
            error.Text = cell?.Driven == true ? UiLocalization.Text("该数值由求解控制，请修改驱动参数。") : "";
        };
        table.SelectionChanged += (_, _) =>
        {
            if (table.SelectedItem is not SourceRow row) return;
            detail.Text = string.Join(Environment.NewLine, row.Object.Records.Select(r => r.Original));
            parameter.ItemsSource = source.NumericCells(row.Number);
            parameter.SelectedIndex = 0;
        };
        var identity = service.GetDesignSceneIdentity();
        apply.Click += async (_, _) =>
        {
            if (table.SelectedItem is not SourceRow row || parameter.SelectedItem is not ZemaxNscNumericCell cell) return;
            if (!double.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            {
                error.Text = UiLocalization.Text("请输入有限数值。");
                return;
            }
            if (number == cell.Value) return;
            var directory = Path.GetDirectoryName(documents?.CurrentPath);
            apply.IsEnabled = false;
            try
            {
                var updated = await Task.Run(() => source.EditNumericCell(row.Number, cell.Column, number, directory));
                service.OpenZemaxNscDocument(updated, identity, sourceEdit: true);
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { apply.IsEnabled = parameter.SelectedItem is ZemaxNscNumericCell { Driven: false }; }
        };
        table.SelectedIndex = 0;
        var objects = new Grid { RowDefinitions = new("3*,Auto,Auto,Auto,2*") };
        objects.Children.Add(table);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(splitter, 1); objects.Children.Add(splitter);
        var editor = new WrapPanel { Children = { parameter, value, apply } };
        Grid.SetRow(editor, 2); objects.Children.Add(editor);
        Grid.SetRow(error, 3); objects.Children.Add(error);
        Grid.SetRow(detail, 4); objects.Children.Add(detail);
        var raw = ReadOnlyText();
        var reasons = ReadOnlyText();
        reasons.Text = string.Join(Environment.NewLine, source.Blockers.Select(d =>
            (d.Line > 0 ? $"L{d.Line}  " : "") + (d.ObjectNumber is int n ? $"#{n}  " : "") + d.Message));
        var pages = new List<TabItem>
        {
            new TabItem { Header = "对象表", Content = objects },
            new TabItem { Header = "原始文件", Content = raw },
            new TabItem { Header = "追迹限制", Content = reasons }
        };
        var mixed = source.Design.Mode == "SEQ";
        if (visualization is not null && mixed) AddScene(true);
        if (visualization is not null && document.Objects.Count > 0) AddScene(false);

        void AddScene(bool traceMixedSystem)
        {
            var model = new OpticSceneControl { ViewMode = OpticSceneViewMode.ThreeDimensional, FitObjectBounds = true, ShowRays = traceMixedSystem };
            var modelLabel = new TextBlock();
            UiLocalization.BindLanguage(modelLabel, () => modelLabel.Text =
                traceMixedSystem ? UiLocalization.Text("整机三维光线追迹") : UiLocalization.Format("组内坐标 · 显示 {0}/{1} 个对象", document.Objects.Count, rows.Length));
            var preview = new DockPanel();
            var bar = new WrapPanel { Children = { modelLabel } };
            var configurations = source.Design.Records.FirstOrDefault(r => r.Keyword == "MNUM")?.Values;
            ComboBox? picker = null;
            if (traceMixedSystem && configurations is { Count: > 0 } && int.TryParse(configurations[0], out int count) && count > 1)
            {
                int active = configurations.Count > 1 && int.TryParse(configurations[1], out int number) ? number : 1;
                picker = new ComboBox
                {
                    Name = "nsc-source-configuration",
                    ItemsSource = Enumerable.Range(1, count).Select(i => $"{i} / {count}").ToArray(),
                    SelectedIndex = Math.Clamp(active - 1, 0, count - 1)
                };
                bar.Children.Add(picker);
            }
            DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
            preview.Children.Add(bar);
            preview.Children.Add(model);
            pages.Add(new TabItem { Header = traceMixedSystem ? "整机三维光线追迹" : "几何预览", Content = preview });
            CancellationTokenSource? pending = null;
            bool attached = false;
            model.AttachedToVisualTree += async (_, _) => { attached = true; await Refresh(); };
            model.DetachedFromVisualTree += (_, _) => { attached = false; pending?.Cancel(); };
            if (picker is not null) picker.SelectionChanged += async (_, _) => { if (attached) await Refresh(); };
            async Task Refresh()
            {
                pending?.Cancel();
                using var cancel = new CancellationTokenSource();
                pending = cancel;
                try
                {
                    var scene = await visualization!.BuildSceneAsync(new VisualizationRequestDto(SceneDimension.ThreeDimensional, ConfigurationIndex: picker?.SelectedIndex, TraceMixedSystem: traceMixedSystem), cancel.Token);
                    if (cancel.IsCancellationRequested) return;
                    if (traceMixedSystem) modelLabel.Text = UiLocalization.Text("整机三维光线追迹");
                    model.Scene = scene;
                    model.FitView();
                    model.InvalidateVisual();
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                catch (Exception err) { if (!cancel.IsCancellationRequested) { model.Scene = null; modelLabel.Text = err.Message; } }
                finally { if (ReferenceEquals(pending, cancel)) pending = null; }
            }
        }
        var tabs = new TabControl { ItemsSource = pages };
        tabs.SelectionChanged += (_, _) => { if (tabs.SelectedIndex == 1 && string.IsNullOrEmpty(raw.Text)) raw.Text = source.Text; };
        var title = UiLocalization.Preserve(new TextBlock { Text = source.FileName, FontWeight = FontWeight.SemiBold });
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
        UiLocalization.BindLanguage(label, () => label.Text = mixed ? UiLocalization.Format("{0} 个对象", rows.Length) : UiLocalization.Format("{0} 个对象 · 完整追迹不可用", rows.Length));
        var header = new WrapPanel { Children = { import, undo } };
        var root = new Grid { Margin = new Thickness(8), RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 4 };
        root.Children.Add(header);
        Grid.SetRow(title, 1); root.Children.Add(title);
        Grid.SetRow(label, 2); root.Children.Add(label);
        Grid.SetRow(tabs, 3); root.Children.Add(tabs);
        Content = root;
    }

    private static TextBox ReadOnlyText()
    {
        var box = UiLocalization.Preserve(new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Stretch
        });
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    private sealed record SourceRow(ZemaxNscObject Object)
    {
        public int Number => Object.Number;
        public int Surface => Object.Surface;
        public string Type => Object.Type;
        public string Name => string.Join(" ", Object.Records[0].Values.Skip(3));
        public string? Material => Object.Records.First(r => r.Keyword == "NSOP").Values.ElementAtOrDefault(6);
        public string Reference => Object.Records[0].Values[1];
        public string Inside => Object.Records[0].Values[2];
    }
}
