using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel : UserControl, IDisposable, IDisplaySettingsAware
{
    private readonly INonSequentialDocumentService _service;
    private readonly IWorkspaceEventStream _events;
    private readonly AppSettings? _appSettings;
    private readonly Action? _openSceneSettings;
    private readonly Action? _openDetectorViewer;
    private readonly DataGrid _grid;
    private readonly TextBlock _summary = new() { Name = "nsc-selection-summary" };
    private readonly Button _exportOriginal;
    private readonly Button _evaluateOriginal;
    private NonSequentialMeritWindow? _meritWindow;
    private readonly ComboBox _addKind = new() { MinWidth = 145 };
    private readonly ComboBox _configuration = new() { Name = "nsc-text-configuration", IsVisible = false, MinWidth = 100 };
    private ComboBox _kind = null!;
    private readonly ComboBox _reference = new() { Name = "nsc-object-reference" };
    private readonly ComboBox _container = new() { Name = "nsc-object-container" };
    private readonly CheckBox _visible = new() { Name = "nsc-object-visible", Content = "可见" };
    private readonly StackPanel _parameters = new() { Spacing = 6 };
    private readonly Dictionary<string, Control> _fields = new(StringComparer.Ordinal);
    private NonSequentialObjectUpdateDto? _clipboard;
    private BsdfImportSides _bsdfImportSide = BsdfImportSides.Front;
    private BsdfImportOptions _bsdfImportOptions = new();
    private readonly Dictionary<string, string> _bsdfImportText = new()
    {
        ["bsdf-zemax-wave"] = "550",
        ["bsdf-astm-incidence"] = "",
        ["bsdf-zemax-ni"] = "1",
        ["bsdf-zemax-nt"] = "1",
        ["bsdf-zemax-xyz"] = "",
        ["bsdf-speos-angle"] = "10",
        ["bsdf-speos-height"] = "0",
        ["bsdf-speos-base"] = "550",
        ["bsdf-astm-log-scale"] = "0.000001"
    };
    private readonly DockPanel _nativeWorkspace;
    private NonSequentialSourcePanel? _sourcePanel;
    private bool _loading;
    private bool _disposed;
    private long _poseEditRevision = -1;

    public NonSequentialObjectEditorPanel(
        INonSequentialDocumentService service,
        IWorkspaceEventStream events,
        IVisualizationService? visualization = null,
        INonSequentialAnalysisService? analysis = null,
        IOpticalDocumentService? documents = null,
        AppSettings? appSettings = null,
        Action? openSceneSettings = null,
        Action? openDetectorViewer = null)
    {
        _service = service;
        _events = events;
        _appSettings = appSettings;
        _openSceneSettings = openSceneSettings;
        _openDetectorViewer = openDetectorViewer;
        _visualization = visualization;
        _analysis = analysis;
        _documents = documents;
        _addKind.ItemsSource = service.GetObjectKinds().OrderByDescending(kind => kind.IsSource()).ToArray();
        _addKind.SelectedIndex = 0;
        _addKind.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<NonSequentialObjectKind>((item, _) =>
        {
            var label = UiLocalization.Preserve(new TextBlock { TextWrapping = TextWrapping.Wrap });
            UiLocalization.BindLanguage(label, () => label.Text = UiLocalization.Text(KindLabel(item)));
            return label;
        });
        _grid = CreateGrid();

        var body = BuildWorkspace();

        _exportOriginal = WorkspaceCommand("file-export", "仅普通追迹 · 导出原件", ExportOriginalDesignAsync);
        _exportOriginal.Name = "nsc-export-original-design";
        UiLocalization.BindLanguage(_exportOriginal, () => ToolTip.SetTip(_exportOriginal,
            UiLocalization.Text("原生优化和 LightningTrace 不执行。导出原始 ZMX，保留原有约束，不包含后续编辑。")));
        _evaluateOriginal = CreateMeritCommand();

        var root = new DockPanel();
        root.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.Workspace);
        var commands = BuildCommands();
        DockPanel.SetDock(commands, Avalonia.Controls.Dock.Top);
        root.Children.Add(commands);
        var status = BuildWorkspaceStatus();
        DockPanel.SetDock(status, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(body);
        _nativeWorkspace = root;
        Content = root;

        _grid.SelectionChanged += (_, _) => TableSelectionChanged();
        _events.Changed += OnWorkspaceChanged;
        if (_analysis is not null)
        {
            _analysis.SessionChanged += AnalysisChanged;
            _analysis.LayoutSessionChanged += AnalysisChanged;
        }
        Refresh(false);
        UiLocalization.BindLanguage(this, () => { if (!_disposed) { RefreshSelectionSummary(); UpdateTaskState(); UpdateScopeText(); } });
        foreach (var picker in new[] { _reference, _container })
            picker.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ObjectChoice>((item, _) =>
            {
                var label = UiLocalization.Preserve(new TextBlock { TextWrapping = TextWrapping.Wrap });
                UiLocalization.BindLanguage(label, () => label.Text = item is null ? string.Empty
                    : item.Id is null ? UiLocalization.Text("全局") : item.Label);
                return label;
            });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _events.Changed -= OnWorkspaceChanged;
        _model.SetHandles(null);
        _model.Scene = null;
        CloseObjectProperties();
        _sceneCancellation?.Cancel();
        _meritWindow?.Close();
        if (_analysis is not null)
        {
            _analysis.SessionChanged -= AnalysisChanged;
            _analysis.LayoutSessionChanged -= AnalysisChanged;
        }
    }

    public void RefreshDisplaySettings() => Refresh();

    private Control BuildCommands()
    {
        _configuration.SelectionChanged += (_, _) =>
        {
            var index = _configuration.SelectedIndex;
            if (_loading || index < 0 || _document is null || index == _document.ActiveTextConfigurationIndex) return;
            try { _service.SelectTextConfiguration(index); }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                Refresh();
                _summary.Text = error.Message;
            }
        };
        var import = CommandButton("导入 STL");
        var zemax = CommandButton("导入 Zemax NSC");
        zemax.ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) =>
            new LocalIconLabel("file-import", text ?? "", 18));
        zemax.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
            {
                zemax.IsEnabled = false;
                try { await NonSequentialFileImport.PickAndImportAsync(owner, _service); }
                finally { zemax.IsEnabled = true; }
            }
        };
        var design = CommandButton("优化与公差");
        design.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                await new NonSequentialDesignWindow(_service).ShowDialog(owner);
        };
        import.Click += async (_, _) => await ImportStlAsync();
        var add = CommandButton("添加");
        add.Name = "nsc-add-object";
        add.Click += (_, _) =>
        {
            if (_addKind.SelectedItem is NonSequentialObjectKind kind)
            {
                var selected = CurrentSelectionRow();
                SelectAfter(() => _service.AddObject(kind, selected?.Number));
            }
        };
        var remove = _deleteCommand;
        remove.Click += (_, _) =>
        {
            try { if (_selectedIds.Count > 0) _service.DeleteObjects(_selectedIds.ToArray()); }
            catch (Exception error) { _summary.Text = error.Message; }
        };
        var copy = _copyCommand;
        copy.Click += (_, _) => CopySelection();
        var paste = _pasteCommand;
        paste.Click += (_, _) =>
        {
            if (_clipboard is null) return;
            var index = CurrentSelectionRow()?.Number ?? _service.GetDocument().Objects.Count;
            SelectAfter(() => _service.PasteObject(_clipboard, index));
        };
        var up = CommandButton("上移");
        up.Click += (_, _) => WithSelection(row => _service.MoveObject(row.Id, row.Number - 2));
        var down = CommandButton("下移");
        down.Click += (_, _) => WithSelection(row => _service.MoveObject(row.Id, row.Number));
        var convert = CommandButton("从顺序配置转换");
        convert.Name = "nsc-convert-from-sequential";
        convert.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            try
            {
                var result = await SequentialLensConversion.RunAsync(owner, _service, _events, _documents);
                if (result is not null && !_disposed)
                    _summary.Text = UiLocalization.Format("已转换 {0} 个对象。{1}", result.ObjectCount,
                        string.Join(" ", result.Warnings.Select(warning => UiLocalization.Text(warning))));
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException or NotSupportedException)
            { _summary.Text = UiLocalization.Text(error.Message); }
        };
        DropDownIcons.Decorate(add, "action-add");
        DropDownIcons.Decorate(import, "file-import");
        DropDownIcons.Decorate(design, "optimization-adjust");
        DropDownIcons.Decorate(up, "action-move-up");
        DropDownIcons.Decorate(down, "action-move-down");
        DropDownIcons.Decorate(convert, "nonsequential-mode");
        var addMenu = new Button { Content = MenuLabel("action-add", "添加对象"), Name = "nsc-add-menu" };
        var addOptions = new StackPanel { Spacing = 8, Children = { _addKind, add } };
        // The empty-scene accent button and the ordinary toolbar share this flyout.
        // Stop the trigger's foreground from leaking onto the popup's light background.
        addOptions.Styles.Add(new Style(s => s.OfType<TextBlock>().Not(x => x.Class(":disabled")))
        {
            Setters = { new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(ThemeResourceBindings.TextPrimary)) }
        });
        addOptions.Styles.Add(new Style(s => s.OfType<LocalIcon>().Not(x => x.Class(":disabled")))
        {
            Setters = { new Setter(LocalIcon.StrokeProperty, new DynamicResourceExtension(ThemeResourceBindings.TextSecondary)) }
        });
        _addObjectFlyout.Content = addOptions;
        addMenu.Flyout = _addObjectFlyout;
        add.Click += (_, _) => _addObjectFlyout.Hide();
        var more = new Button { Content = MenuLabel("action-more", "更多"), Name = "nsc-more-menu" };
        var moreFlyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 6,
                Children = { import, design, up, down, convert, _evaluateOriginal, _exportOriginal }
            }
        };
        more.Flyout = moreFlyout;
        _evaluateOriginal.Click += (_, _) => moreFlyout.Hide();
        _exportOriginal.Click += (_, _) => moreFlyout.Hide();
        var sceneSettings = WorkspaceCommand("settings-general", "场景设置", OpenSceneSettings);
        sceneSettings.Name = "nsc-open-scene-settings"; QuietCommand(sceneSettings);
        sceneSettings.IsEnabled = _openSceneSettings is not null;
        var editCommands = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 2,
            LineSpacing = 4,
            Children =
            {
                _configuration, addMenu, zemax, ToolbarDivider(), sceneSettings, ToolbarDivider(),
                QuietIcon(copy, "copy", "复制"), QuietIcon(paste, "clipboard-paste", "粘贴"),
                QuietIcon(remove, "action-delete", "删除"), WorkspaceIcon("action-undo", "撤销", () => _documents?.Undo()),
                ToolbarDivider(), more
            }
        };
        QuietCommand(zemax); QuietCommand(more);
        addMenu.MinHeight = UiDensity.StandardControlHeight;
        addMenu.Padding = new Avalonia.Thickness(10, 4);
        var trace = WorkspaceCommand("action-run", "光线追迹", OpenTrace); trace.Name = "nsc-primary-trace";
        trace.Padding = new Avalonia.Thickness(14, 4);
        trace.Classes.Add("accent");
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 6,
            Children = { WorkspaceCommand("detector-view", "探测器", OpenDetectors), trace }
        };
        var content = new DockPanel { Margin = new Avalonia.Thickness(12, 7), LastChildFill = true };
        DockPanel.SetDock(actions, Avalonia.Controls.Dock.Right); content.Children.Add(actions); content.Children.Add(editCommands);
        var border = new Border { Name = "nsc-command-bar", BorderThickness = new Avalonia.Thickness(0, 0, 0, 1), Child = content };
        border.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return border;
    }

    internal async Task ShowPrismDesignerAsync(Window owner)
    {
        var dialog = new NonSequentialPrismWindow(_service, CurrentSelectionRow()?.Number);
        if (await dialog.ShowDialog<Guid?>(owner) is { } id && !_disposed) Refresh(select: id);
    }

    private DataGrid CreateGrid()
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = false,
            CanUserReorderColumns = false,
            CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            FrozenColumnCount = 3,
            SelectionMode = DataGridSelectionMode.Extended,
            RowHeight = UiDensity.CompactTableRowHeight,
            ColumnHeaderHeight = UiDensity.TableHeaderHeight + 20
        };
        grid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        grid.BindThemeResource(DataGrid.BorderBrushProperty, ThemeResourceBindings.Border);
        grid.Columns.Add(TextColumn("#", nameof(ObjectRow.Number), 44, true));
        grid.Columns.Add(new DataGridCheckBoxColumn
        {
            Header = "启用",
            Binding = TwoWay(nameof(ObjectRow.Enabled)),
            Width = new DataGridLength(56)
        });
        grid.Columns.Add(TextColumn("类型", nameof(ObjectRow.KindName), 128, true));
        grid.Columns.Add(TextColumn("名称", nameof(ObjectRow.Name), 196));
        grid.Columns.Add(MeasurementColumn("X (mm)", nameof(ObjectRow.X)));
        grid.Columns.Add(MeasurementColumn("Y (mm)", nameof(ObjectRow.Y)));
        grid.Columns.Add(MeasurementColumn("Z (mm)", nameof(ObjectRow.Z)));
        grid.Columns.Add(MeasurementColumn("倾斜 X", nameof(ObjectRow.TiltX)));
        grid.Columns.Add(MeasurementColumn("倾斜 Y", nameof(ObjectRow.TiltY)));
        grid.Columns.Add(MeasurementColumn("倾斜 Z", nameof(ObjectRow.TiltZ)));
        grid.Columns.Add(TextColumn("材料", nameof(ObjectRow.Material), 110, true));
        grid.Columns.Add(TextColumn("角色", nameof(ObjectRow.Role), 92, true));
        grid.Columns.Add(TextColumn("类型参数", nameof(ObjectRow.Summary), 250, true));
        grid.BeginningEdit += (_, args) =>
        {
            if (args.Column is DataGridCheckBoxColumn && args.Row.DataContext is ObjectRow { Parameters: MeshObjectParameters { StepDisplay.CanTrace: false } })
                args.Cancel = true;
        };
        grid.CellEditEnded += (_, args) =>
        {
            if (!_loading && args.EditAction == DataGridEditAction.Commit && args.Row.DataContext is ObjectRow row)
            {
                _service.UpdateObject(row.ToUpdate());
                if (args.Column is MeasurementTextColumn) _poseEditRevision = _events.Revision;
            }
        };
        return grid;
    }

    private Control BuildProperties()
    {
        _singleCommon = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                InspectorLine("参考", _reference, compactLabel: true), InspectorLine("包含于", _container, compactLabel: true)
            }
        };
        UiLocalization.BindLanguage(_visible, () => _visible.Content = UiLocalization.Text("在三维模型中显示"));
        var apply = _apply;
        UiLocalization.BindLanguage(apply, () =>
        {
            ToolTip.SetTip(apply, UiLocalization.Text("应用对象属性"));
            Avalonia.Automation.AutomationProperties.SetName(apply, UiLocalization.Text("应用对象属性"));
        });
        apply.Name = "nsc-apply";
        apply.Classes.Add("accent");
        apply.Content = new LocalIconLabel("action-accept", "应用");
        apply.MinWidth = 92;
        apply.MinHeight = UiDensity.StandardControlHeight;
        apply.HorizontalContentAlignment = HorizontalAlignment.Center;
        apply.Click += (_, _) => ApplyProperties();
        _revert.Name = "nsc-revert";
        _revert.ContentTemplate = LocalIconLabel.Template("action-undo");
        _revert.MinHeight = UiDensity.StandardControlHeight;
        _revert.MinWidth = 72;
        _revert.HorizontalContentAlignment = HorizontalAlignment.Center;
        _revert.Click += (_, _) => LoadSelection();
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { BuildInspectorHeader() }
        };
        _inspectorFields.Children.Add(_commonFields);
        _inspectorFields.Children.Add(_parameters);
        var tabs = BuildPropertyTabs();
        Grid.SetRow(tabs, 1); panel.Children.Add(tabs);
        var scroll = new ScrollViewer
        {
            Name = "nsc-inspector-scroll",
            ClipToBounds = true,
            // Keep the scrollbar beside the editors rather than painted over their right edge.
            AllowAutoHide = false,
            Content = _inspectorFields,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        StyleInspector(scroll);
        _propertyScroll = scroll;
        Grid.SetRow(scroll, 2); panel.Children.Add(scroll);
        var footer = new Border
        {
            Name = "nsc-inspector-footer",
            Padding = new Avalonia.Thickness(8, 7),
            BorderThickness = new Avalonia.Thickness(0, 1, 0, 0),
            Child = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                ItemSpacing = 4,
                Children = { _revert, apply }
            }
        };
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        Grid.SetRow(footer, 3); panel.Children.Add(footer);
        var border = new Border { Name = "nsc-object-inspector", Child = panel };
        border.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return border;
    }

    private ObjectRow? RefreshSelectionSummary()
    {
        var row = _selectedIds.Count == 1 ? CurrentSelectionRow() : null;
        UpdateSelectionCommands(row);
        if (_selectedIds.Count > 1)
            _summary.Text = UiLocalization.Format("公共属性 · {0} 个对象", _selectedIds.Count);
        else if (row is not null)
            _summary.Text = UiLocalization.Format("对象 {0} · {1} · {2}", row.Number,
                UiLocalization.Text(row.KindName), UiLocalization.Text(row.Summary));
        else _summary.Text = _document?.Name ?? "";
        return row;
    }

    private void LoadSelection()
    {
        if (_synchronizingSelection) return;
        var row = RefreshSelectionSummary();
        if (_selectedIds.Count == 0) CloseObjectProperties();
        if (_propertiesWindow is null) return;
        _loading = true;
        try
        {
            _fields.Clear();
            _parameters.Children.Clear();
            _commonFields.Children.Clear();
            _propertyTitle.Text = row is null ? UiLocalization.Text("对象属性") : UiLocalization.Text(row.KindName);
            _commonFields.IsVisible = _singleCommon.IsVisible = row is not null;
            _propertyName.Text = row?.Name ?? "";
            if (_selectedIds.Count > 1) { BuildBatchProperties(); ShowPropertyTabs(null); return; }
            if (row is null)
            {
                var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Avalonia.Thickness(0, 12) };
                hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
                UiLocalization.BindLanguage(hint, () => hint.Text = UiLocalization.Text("选择对象以编辑属性。"));
                _parameters.Children.Add(hint);
                return;
            }
            Field("objectName", "名称", row.Name);
            var isSource = row.Parameters is SourceParameters;
            _kind = new ComboBox
            {
                Name = "nsc-object-kind",
                ItemTemplate = _addKind.ItemTemplate,
                ItemsSource = _service.GetObjectKinds().Where(kind => !isSource || kind.IsSource()).Append(row.Kind).Distinct().ToArray(),
                SelectedItem = row.Kind
            };
            if (row.Parameters is MeshObjectParameters { Prism: not null })
                _kind.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<NonSequentialObjectKind>((_, _) =>
                    new TextBlock { Text = UiLocalization.Text("棱镜") });
            _commonFields.Children.Add(InspectorLine(isSource ? "光源类型" : "类型", _kind, compactLabel: true));
            _commonFields.Children.Add(_singleCommon);
            Field("objectEnabled", "参与追迹", row.Enabled);
            bool stepDisplay = row.Parameters is MeshObjectParameters { StepDisplay: not null };
            ControlAvailability.Set(_fields["objectEnabled"], row.Parameters is not MeshObjectParameters { StepDisplay.CanTrace: false },
                Core.NonSequential.NonSequentialStepDisplay.DisplayOnly);
            ControlAvailability.Set(_container, !stepDisplay, Core.NonSequential.NonSequentialStepDisplay.DisplayOnly);
            var rows = (_grid.ItemsSource as IEnumerable<ObjectRow> ?? Array.Empty<ObjectRow>()).ToArray();
            var choices = new[] { new ObjectChoice(null, "全局") }
                .Concat(rows.Where(item => item.Id != row.Id).Select(item => new ObjectChoice(item.Id, $"{item.Number}: {item.Name}")))
                .ToArray();
            _reference.ItemsSource = choices;
            _container.ItemsSource = choices;
            _reference.SelectedItem = choices.FirstOrDefault(item => item.Id == row.ReferenceId) ?? choices[0];
            _container.SelectedItem = choices.FirstOrDefault(item => item.Id == row.ContainerId) ?? choices[0];
            ControlAvailability.Set(_kind, row.Kind is not (NonSequentialObjectKind.Mesh or NonSequentialObjectKind.OpticalAssembly
                or NonSequentialObjectKind.LensArray or NonSequentialObjectKind.BooleanSolid or NonSequentialObjectKind.SweptObject),
                row.Parameters is MeshObjectParameters { Prism: not null } ? "在几何参数中修改棱镜截面。" : "导入或转换对象保留其几何类型；可修改位置与显示设置。");
            _visible.IsChecked = row.Visible;
            Field("drawLocalAxes", "显示局部坐标轴", row.ToUpdate().DrawLocalAxes);
            GroupDisplayFields();
            var geometryStart = _parameters.Children.Count;
            if (row.Parameters.MirrorSubstrate is { } mirror)
            {
                Field("mirrorEnabled", "使用镜面基底", true);
                Field("mirrorN", "镜面基底 n", mirror.RefractiveIndex);
                Field("mirrorK", "镜面基底 k", mirror.ExtinctionCoefficient);
            }
            if (row.Parameters.Slide is { } slide) Field("slideFile", "位图文件", slide.SourceFileName);
            AddParameterFields(row.Parameters);
            SharedOpticalFields(row.Parameters);
            if (row.Parameters is SourceParameters) GroupSourceFields(geometryStart);
            else GroupObjectFields(geometryStart, row.Parameters);
            if (!stepDisplay && row.Kind is (NonSequentialObjectKind.PlaneRectangle or NonSequentialObjectKind.Sphere
                or NonSequentialObjectKind.Cylinder or NonSequentialObjectKind.Box or NonSequentialObjectKind.Mesh))
            {
                var scatteringStart = _parameters.Children.Count;
                Field("lambertian", "Lambertian 方向散射", row.SurfaceBsdf?.Kind == NonSequentialBsdfKind.LambertianReflection);
                Field("diffuseReflectance", "漫反射率 ρ (0–1)", row.SurfaceBsdf?.Kind == NonSequentialBsdfKind.LambertianReflection ? row.SurfaceBsdf.Reflectance : .5);
                var lambertian = (CheckBox)_fields["lambertian"]; var reflectance = _fields["diffuseReflectance"];
                void RefreshReflectanceAvailability() => ControlAvailability.Set(reflectance, lambertian.IsChecked == true,
                    "实测模型直接使用文件中的 BRDF/BTDF；此反射率只用于 Lambertian。");
                lambertian.PropertyChanged += (_, args) => { if (args.Property == CheckBox.IsCheckedProperty) RefreshReflectanceAvailability(); };
                RefreshReflectanceAvailability();
                _parameters.Children.Add(new TextBlock { Tag = "bsdf-basic-note", Text = "不透明表面：ρ 反射，其余吸收；替代整个表面反射，不与 Fresnel 叠加。", TextWrapping = TextWrapping.Wrap });
                var sideChoices = new[] { new BsdfSideChoice("仅正面", BsdfImportSides.Front), new BsdfSideChoice("仅背面", BsdfImportSides.Back), new BsdfSideChoice("正反相同（显式声明）", BsdfImportSides.BothDeclaredIdentical) };
                var sideChoice = new ComboBox { Name = "nsc-bsdf-import-side", ItemsSource = sideChoices, SelectedItem = sideChoices.Single(c => c.Side == _bsdfImportSide) };
                InspectorChoices(sideChoice, item => ((BsdfSideChoice)item).Label);
                sideChoice.SelectionChanged += (_, _) => { if (sideChoice.SelectedItem is BsdfSideChoice choice) _bsdfImportSide = choice.Side; };
                _fields["bsdfImportSide"] = sideChoice;
                var sideRow = InspectorLine("商业文件入射侧（CSV 使用文件自身定义）", sideChoice);
                sideRow.Tag = "bsdf-file-side"; _parameters.Children.Add(sideRow);
                Field("bsdf-zemax-wave", "单色波长 / Cornell 波段 (nm)", _bsdfImportText["bsdf-zemax-wave"]);
                Field("bsdf-astm-incidence", "Cornell 入射角 (°，空白为全部)", _bsdfImportText["bsdf-astm-incidence"]);
                Field("bsdf-astm-log", "Cornell 对数角插值（新模型）", _bsdfImportOptions.AstmLogInterpolationScalePerSteradian is not null);
                Field("bsdf-astm-log-scale", "对数插值尺度 (sr⁻¹)", _bsdfImportText["bsdf-astm-log-scale"]);
                Field("bsdf-zemax-radiometric", "Zemax 原数据为辐射度（不是光度 Y）", _bsdfImportOptions.ZemaxRadiometric);
                Field("bsdf-zemax-ni", "正面入射折射率（Zemax / 镜面增强）", _bsdfImportText["bsdf-zemax-ni"]);
                Field("bsdf-zemax-nt", "正面出射折射率（Zemax / 镜面增强）", _bsdfImportText["bsdf-zemax-nt"]);
                Field("bsdf-zemax-xyz", "XYZ 辐射度校准 JSON 路径", _bsdfImportText["bsdf-zemax-xyz"]);
                var calibration = InspectorButton("选择 XYZ 校准文件"); calibration.Tag = "bsdf-calibration";
                calibration.Click += async (_, _) =>
                {
                    if (_propertiesWindow?.StorageProvider is not { } storage) return;
                    var selected = await storage.OpenFilePickerAsync(new() { Title = "XYZ 辐射度校准", AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
                    if (selected.Count > 0 && _fields.GetValueOrDefault("bsdf-zemax-xyz") is TextBox text) text.Text = _bsdfImportText["bsdf-zemax-xyz"] = selected[0].Path.LocalPath;
                };
                _parameters.Children.Add(calibration);
                Field("bsdf-speos-enhance", "Speos 显式镜面锥（覆盖文件设置）", _bsdfImportOptions.SpeosPeak is not null);
                Field("bsdf-speos-angle", "镜面锥半角 (°)", _bsdfImportText["bsdf-speos-angle"]);
                Field("bsdf-speos-height", "锥内背景高度 / 本切片峰值", _bsdfImportText["bsdf-speos-height"]);
                Field("bsdf-speos-white", "White Specular（需镜面锥）", _bsdfImportOptions.SpeosPeak?.WhiteReferenceNanometers is not null);
                Field("bsdf-speos-base", "White Specular 基准波长 (nm)", _bsdfImportText["bsdf-speos-base"]);
                _parameters.Children.Add(new TextBlock { Tag = "bsdf-spectrum-note", Text = "XYZ 须用实测辐射度校准；镜面峰采用守恒的斜率配准，背景固定。Cornell 光谱文件可选择原实测波段；未测极角范围按零支持保存，不代表物理散射为零。校准与散射数据随工程和相机实验冻结。", TextWrapping = TextWrapping.Wrap });
                if (row.SurfaceBsdf is { MirrorScatterRays: > 0 } table)
                    Field("tableScatterRays", "镜面 BRDF 散射线数", table.MirrorScatterRays);
                if (row.SurfaceBsdf?.MeasuredData?.Coordinates == 1)
                {
                    var axis = row.SurfaceBsdf.MaterialAxis ?? new();
                    Field("bsdf-axis-x", "局部材料轴 X", axis.X); Field("bsdf-axis-y", "局部材料轴 Y", axis.Y); Field("bsdf-axis-z", "局部材料轴 Z", axis.Z);
                }
                var import = InspectorButton("导入 BSDF 文件"); import.Name = "nsc-bsdf-import";
                import.Click += async (_, _) => await PickMeasuredBsdfAsync();
                var clear = InspectorButton("清除 BSDF"); clear.Name = "nsc-bsdf-clear";
                clear.Click += (_, _) => { _service.UpdateObject(row.ToUpdate() with { SurfaceBsdf = null }); Refresh(select: row.Id); };
                var fileActions = new Grid { Tag = "bsdf-file-actions", ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6 };
                Grid.SetColumn(clear, 1); fileActions.Children.Add(import); fileActions.Children.Add(clear); _parameters.Children.Add(fileActions);
                _parameters.Children.Add(new TextBlock { Text = "BTDF 使用正反两侧数据与折射交互；测量分布包含全部反射/透射，不再叠加 Fresnel。", TextWrapping = TextWrapping.Wrap });
                if (row.SurfaceBsdf?.MeasuredData is { } data)
                {
                    _parameters.Children.Add(new TextBlock { Name = "nsc-bsdf-info", Text = $"{data.Name} · {data.Points.Count:N0}\n{data.SourceFileName} · {data.SourceFormat ?? "CSV v1"}\nSHA-256 {data.SourceSha256}", TextWrapping = TextWrapping.Wrap });
                    if (data.ImportNotes is { } notes) _parameters.Children.Add(PropertySection("bsdf-notes", "文件导入说明", UiLocalization.Preserve(new TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap }), expanded: false));
                }
                GroupScatteringFields(scatteringStart, row.SurfaceBsdf?.MeasuredData is not null);
            }
            ShowPropertyTabs(row);
        }
        finally
        {
            _loading = false;
        }
    }

    private void GradientFields(OpticalSystemDesign.Core.NonSequential.NonSequentialRadialGradient? profile)
    {
        if (profile is { } gradient)
        {
            Field("grinStep", "梯度积分步长 (mm)", gradient.MaximumStep);
            Field("grinN0", "轴上折射率 N0", gradient.BaseIndex);
            Field("grinA", "径向二次项 A (mm⁻²)", gradient.Quadratic);
            Field("grinB", "径向一次项 B (mm⁻¹)", gradient.Linear);
            Field("grinX", "折射率 X 周期 (mm)", gradient.PeriodX);
            Field("grinY", "折射率 Y 周期 (mm)", gradient.PeriodY);
        }
    }

    private void AddParameterFields(NonSequentialObjectParameters value)
    {
        switch (value)
        {
            case SourceRayParameters p:
                Source(p); Vector("origin", "局部起点", p.Origin); Vector("direction", "局部方向", p.Direction); break;
            case SourcePointParameters p:
                Source(p);
                if (p.Photometry is null) Field("cone", "圆锥半角 (°)", p.ConeHalfAngleDegrees);
                else
                {
                    Field("photometry", "IES 配光数据", p.Photometry.Text);
                    var text = (TextBox)_fields["photometry"];
                    text.AcceptsReturn = true; text.TextWrapping = TextWrapping.NoWrap; text.Height = 180;
                }
                break;
            case SourceRectangleParameters p:
                Source(p); Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("cone", "兼容圆锥半角 (°)", p.AngularHalfAngleDegrees); SurfaceSourceDistribution(p); break;
            case SourceGaussianParameters p:
                Source(p); Field("waistX", "X 束腰 (mm)", p.WaistXMillimeters); Field("waistY", "Y 束腰 (mm)", p.WaistYMillimeters);
                Field("cone", "发散半角 (°)", p.DivergenceHalfAngleDegrees); break;
            case SourceEllipseParameters p:
                Source(p); Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("cone", "兼容圆锥半角 (°)", p.AngularHalfAngleDegrees); SurfaceSourceDistribution(p);
                HexagonalArrayFields(p.HexagonalArray); break;
            case SourceDiodeParameters p:
                Source(p);
                Field("astigmatism", "像散距离 (mm)", p.Astigmatism);
                foreach (var (axis, a) in new[] { ("X", p.X), ("Y", p.Y) })
                {
                    Field(axis + "count", axis + " 方向个数", a.Count);
                    Field(axis + "spacing", axis + " 间距 (mm)", a.Spacing);
                    Field(axis + "angle", axis + " 发散角 (°)", a.DivergenceDegrees);
                    Field(axis + "angularExp", axis + " 角度超高斯因子", a.AngularExponent);
                    Field(axis + "width", axis + " 半宽 (mm)", a.HalfWidth);
                    Field(axis + "sigma", axis + " 空间高斯宽度 (mm)", a.SpatialWidth);
                    Field(axis + "spatialExp", axis + " 空间超高斯因子", a.SpatialExponent);
                }
                break;
            case SourceFileParameters p:
                Source(p);
                Field("rayFile", "光线文件", p.Data.FileName);
                Field("rayCount", "文件光线数", p.Data.Count);
                var nameBox = (TextBox)_fields["rayFile"];
                var countBox = (TextBox)_fields["rayCount"];
                nameBox.IsReadOnly = countBox.IsReadOnly = true;
                nameBox.TextWrapping = TextWrapping.Wrap;
                UiLocalization.Preserve(nameBox);
                nameBox.Tag = p.Data;
                void SetRayFile(Core.NonSequential.RayFileData data)
                {
                    if (_fields.GetValueOrDefault("rayFile") != nameBox) return;
                    nameBox.Tag = data;
                    nameBox.Text = data.FileName;
                    countBox.Text = data.Count.ToString(CultureInfo.InvariantCulture);
                }
                var chooseRays = InspectorButton("从光源库选择");
                chooseRays.Name = "nsc-source-library-pick";
                chooseRays.Click += async (_, _) =>
                {
                    if (_propertiesWindow is not { } owner) return;
                    var browser = new NonSequentialRayLibraryWindow(Application.Services.NonSequentialSourceLibrary.Default(), picking: true);
                    if (await browser.ShowDialog<Core.NonSequential.RayFileData?>(owner) is { } data) SetRayFile(data);
                };
                var loadRays = InspectorButton("导入光线文件");
                loadRays.Click += async (_, _) =>
                {
                    if (_propertiesWindow?.StorageProvider is not { } storage) return;
                    try
                    {
                        var picked = await storage.OpenFilePickerAsync(new()
                        {
                            Title = "导入光线文件",
                            AllowMultiple = false,
                            FileTypeFilter = [new FilePickerFileType("DAT") { Patterns = ["*.dat"] }]
                        });
                        if (picked.Count == 0 || _fields.GetValueOrDefault("rayFile") != nameBox) return;
                        await using var input = await picked[0].OpenReadAsync();
                        if (input.Length is < 1 or > Core.NonSequential.RayFileData.MaximumBytes)
                            throw new InvalidDataException("光线文件超过读取限额。");
                        var bytes = new byte[(int)input.Length];
                        await input.ReadExactlyAsync(bytes);
                        SetRayFile(new Core.NonSequential.RayFileData(picked[0].Name, Convert.ToBase64String(bytes)));
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                    {
                        _summary.Text = e.Message;
                    }
                };
                var rayActions = new Grid { Tag = "ray-actions", ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
                Grid.SetColumn(chooseRays, 1);
                rayActions.Children.Add(loadRays); rayActions.Children.Add(chooseRays);
                _parameters.Children.Add(rayActions);
                Field("fileRandomize", "随机顺序", p.Randomize);
                Field("prePropagation", "预传播 (mm)", p.PrePropagation);
                Field("fileXCount", "阵列 X 数量", p.Columns);
                Field("fileYCount", "阵列 Y 数量", p.Rows);
                Field("filePitchX", "X 间距 (mm)", p.PitchX);
                Field("filePitchY", "Y 间距 (mm)", p.PitchY);
                break;
            case SourceFilamentParameters p:
                Source(p);
                Field("length", "轴向长度 (mm)", p.LengthMillimeters);
                Field("radius", "半径 (mm)", p.RadiusMillimeters);
                Field("turns", "圈数", p.Turns);
                break;
            case SourceTwoAngleParameters p:
                Source(p); Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("shape", "发光面形状", p.Shape); Field("angleX", "X 发散半角 (°)", p.AngularHalfAngleXDegrees);
                Field("angleY", "Y 发散半角 (°)", p.AngularHalfAngleYDegrees); break;
            case SourceRadialParameters p:
                Source(p); Field("rx", "X 半宽 (mm)", p.XHalfWidth); Field("ry", "Y 半宽 (mm)", p.YHalfWidth);
                Field("samples", "角度:相对强度", string.Join("; ", p.Samples.Select(sample =>
                    $"{sample.AngleDegrees.ToString("G17", CultureInfo.InvariantCulture)}:{sample.RelativeIntensity.ToString("G17", CultureInfo.InvariantCulture)}"))); break;
            case SourceVolumeRectangleParameters p:
                Source(p); Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("depth", "深度 (mm)", p.DepthMillimeters); Field("cone", "兼容圆锥半角 (°)", p.AngularHalfAngleDegrees);
                VolumeSourceDistribution(p.AngularDistribution); break;
            case SourceVolumeEllipseParameters p:
                Source(p); Field("semiX", "X 半轴 (mm)", p.SemiAxisXMillimeters); Field("semiY", "Y 半轴 (mm)", p.SemiAxisYMillimeters);
                Field("semiZ", "Z 半轴 (mm)", p.SemiAxisZMillimeters); Field("cone", "兼容圆锥半角 (°)", p.AngularHalfAngleDegrees);
                VolumeSourceDistribution(p.AngularDistribution); break;
            case SourceVolumeCylinderParameters p:
                Source(p); Field("radiusX", "X 半径 (mm)", p.RadiusXMillimeters); Field("radiusY", "Y 半径 (mm)", p.RadiusYMillimeters);
                Field("length", "轴向长度 (mm)", p.LengthMillimeters); Field("cone", "兼容圆锥半角 (°)", p.AngularHalfAngleDegrees);
                VolumeSourceDistribution(p.AngularDistribution);
                Field("surfaceOnly", "仅柱侧面发射", p.SurfaceOnly); Field("frontOrigin", "前端为参考点", p.FrontOrigin); break;
            case TorusSurfaceParameters p:
                Field("major", "旋转半径 (mm)", p.Surface.MajorRadius); Field("minor", "截面半径 (mm)", p.Surface.MinorRadius);
                Field("start", "起始角 (°)", p.Surface.StartDegrees); Field("stop", "结束角 (°)", p.Surface.StopDegrees);
                Field("behavior", "交互", p.Surface.Behavior); Field("solid", "封闭实体", p.Surface.Solid); Field("material", "材料", p.Surface.Material); break;
            case SweptObjectParameters p:
                Field("sweepParent", "标准透镜父对象编号", _service.GetDocument().Objects.ToList().FindIndex(o => o.Id == p.Sweep.ParentId) + 1);
                Vector("sweepCenter", "扫掠中心 (mm)", new(p.Sweep.Center.X, p.Sweep.Center.Y, p.Sweep.Center.Z));
                Vector("sweepAxis", "旋转轴（局部 Z 向）", new(p.Sweep.Axis.X, p.Sweep.Axis.Y, p.Sweep.Axis.Z));
                Vector("sweepPlane", "截面方向（局部 XY）", new(p.Sweep.Plane.X, p.Sweep.Plane.Y, p.Sweep.Plane.Z));
                Field("sweepAngle", "扫角 (°)", p.Sweep.AngleDegrees);
                Field("sweepChord", "扫角弦高公差 (mm)", p.Sweep.ChordTolerance);
                Field("behavior", "交互", p.Sweep.Behavior);
                Field("material", "材料", p.Sweep.Material);
                break;
            case BooleanSolidParameters p:
                Field("booleanExpression", "布尔表达式（从左到右）", p.Solid.Expression);
                Field("booleanParents", "父对象编号（A 至 J，分号分隔）", string.Join("; ", p.Solid.ParentIds.Select(id => _service.GetDocument().Objects.ToList().FindIndex(o => o.Id == id) + 1)));
                Field("material", "材料", p.Solid.Material); Field("behavior", "交互", p.Solid.Behavior); break;
            case LensArrayParameters p:
                Field("arrayTemplate", "模板对象编号", _service.GetDocument().Objects.ToList().FindIndex(o => o.Id == p.Array.TemplateId) + 1);
                if (p.Array.Ring is { } ring)
                {
                    Field("ringMode", "排列模式（0 平面，1 球面）", ring.Mode);
                    Field("arrayCountX", "环形阵列元素数", p.Array.CountX);
                    Field("ringRadius", "环／参考球半径 (mm)", ring.Radius);
                    Field("ringAlpha", "元素初始转角 α (°)", ring.Alpha);
                    Field("ringBeta", "β（平面 mm/°，球面 °）", ring.Beta);
                    Field("ringGamma", "起始方位角 γ (°)", ring.Gamma);
                    Field("ringDelta", "总扫角 δ (°)", ring.Delta);
                    Field("ringEpsilon", "每周半径阶跃 ε (mm)", ring.Epsilon);
                    break;
                }
                Field("arrayCountX", "X 方向个数", p.Array.CountX); Field("arrayCountY", "Y 方向个数", p.Array.CountY); Field("arrayCountZ", "Z 方向个数", p.Array.CountZ);
                foreach (var (key, label, v) in new[]{("arraySpacing","阵列间距 (mm)",p.Array.Spacing),("arrayAxisX","阵列 X 轴",p.Array.AxisX),
                    ("arrayAxisY","阵列 Y 轴",p.Array.AxisY),("arrayAxisZ","阵列 Z 轴",p.Array.AxisZ),("arrayTilt","元素倾斜 (°)",p.Array.Tilt),
                    ("arrayQuadratic","二次间距系数 (mm)",p.Array.Quadratic),("arrayCubic","三次间距系数 (mm)",p.Array.Cubic),("arrayQuartic","四次间距系数 (mm)",p.Array.Quartic)})
                    Vector(key, label, new(v.X, v.Y, v.Z)); break;
            case MemsMirrorParameters p:
                Field("memsColumns", "X 像素数", p.Mirrors.Columns); Field("memsRows", "Y 像素数", p.Mirrors.Rows);
                Field("width", "宽度 (mm)", p.Mirrors.Width); Field("height", "高度 (mm)", p.Mirrors.Height);
                Field("memsAngle0", "状态 0 倾角 (°)", p.Mirrors.ConvertEditorAngle(p.Mirrors.Angle0));
                Field("memsAngle1", "状态 1 倾角 (°)", p.Mirrors.ConvertEditorAngle(p.Mirrors.Angle1));
                Field("memsAngle2", "状态 2 倾角 (°)", p.Mirrors.ConvertEditorAngle(p.Mirrors.Angle2));
                Field("memsAxis", "转轴方位角 (°)", p.Mirrors.ConvertEditorAngle(p.Mirrors.AxisRotation), p.Mirrors.DisplayZemaxAngles
                    ? "MEMS 倾角和转轴方位角沿用 Zemax 约定，正方向与本地右手旋转相反。"
                    : "MEMS 倾角遵循右手定则，转轴方位角从 +X 向 +Y 量取。");
                Field("memsMode", "寻址（0 行／1 列／2 像素）", p.Mirrors.AddressMode);
                Field("memsStates", "状态字（每组十五位三进制）", string.Join("; ", p.Mirrors.PackedStates)); break;
            case ConeShellParameters p:
                Field("z1", "前端 Z (mm)", p.Shell.Z1); Field("r1", "前端半径 (mm)", p.Shell.R1);
                Field("z2", "后端 Z (mm)", p.Shell.Z2); Field("r2", "后端半径 (mm)", p.Shell.R2);
                Field("behavior", "交互", p.Shell.Behavior); break;
            case DetectorVolumeParameters p:
                Field("ax", "X 半宽 (mm)", p.Volume.HalfWidthX); Field("ay", "Y 半宽 (mm)", p.Volume.HalfWidthY);
                Field("az", "Z 半宽 (mm)", p.Volume.HalfWidthZ);
                Field("pixelsX", "X 像素", p.Volume.PixelsX); Field("pixelsY", "Y 像素", p.Volume.PixelsY);
                Field("pixelsZ", "Z 像素数", p.Volume.PixelsZ); break;
            case FreeformZParameters p:
                FreeformZFields(p.Profile); break;
            case CylindricalSurfaceParameters p:
                Field("curvedX", "沿 X 方向弯曲", p.Surface.CurvedAlongX);
                Field("radius", "曲率半径 (mm)", p.Surface.Radius); Field("conic", "圆锥系数", p.Surface.Conic);
                Field("ax", "X 外半宽 (mm)", p.Surface.HalfWidthX); Field("ay", "Y 外半宽 (mm)", p.Surface.HalfWidthY);
                Field("behavior", "交互", p.Surface.Behavior); break;
            case RectangularLensletArrayParameters p:
                Field("ax", "X 半宽 (mm)", p.Array.HalfWidthX); Field("ay", "Y 半宽 (mm)", p.Array.HalfWidthY);
                Field("thickness", "中心厚度 (mm)", p.Array.Thickness); Field("material", "材料", p.Array.Material);
                Field("frontRadius", "前半径 (mm)", p.Array.FrontRadius); Field("frontConic", "前圆锥系数", p.Array.FrontConic);
                Field("backRadius", "后半径 (mm)", p.Array.BackRadius); Field("backConic", "后圆锥系数", p.Array.BackConic);
                Field("countX", "X 方向个数", p.Array.CountX); Field("countY", "Y 方向个数", p.Array.CountY); break;
            case ConicSurfaceParameters p:
                Field("radius", "曲率半径 (mm)", p.Surface.Radius); Field("conic", "圆锥系数", p.Surface.Conic);
                Field("ax", "X 外半宽 (mm)", p.Surface.OuterX); Field("ay", "Y 外半宽 (mm)", p.Surface.OuterY);
                Field("ix", "X 内半宽 (mm)", p.Surface.InnerX); Field("iy", "Y 内半宽 (mm)", p.Surface.InnerY);
                Field("behavior", "交互", p.Surface.Behavior); break;
            case PlaneRectangleParameters p:
                Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("behavior", "交互", p.Behavior); Field("before", "前侧材料", p.MaterialBefore); Field("after", "后侧材料", p.MaterialAfter); break;
            case SphereParameters p:
                Field("radius", "半径 (mm)", p.RadiusMillimeters); Field("material", "材料", p.Material); Field("behavior", "交互", p.Behavior); break;
            case CylinderParameters p:
                Field("radius", "半径 (mm)", p.RadiusMillimeters); Field("length", "长度 (mm)", p.LengthMillimeters);
                Field("material", "材料", p.Material); Field("behavior", "交互", p.Behavior);
                Field("endPlanes", "倾斜端面（前端为参考点）", p.EndPlanes is not null);
                var caps = p.EndPlanes ?? new Core.NonSequential.CylinderEndPlanes();
                Field("frontTiltX", "前端 X 方向倾斜 (°)", caps.FrontTiltXDegrees); Field("frontTiltY", "前端 Y 方向倾斜 (°)", caps.FrontTiltYDegrees);
                Field("backTiltX", "后端 X 方向倾斜 (°)", caps.BackTiltXDegrees); Field("backTiltY", "后端 Y 方向倾斜 (°)", caps.BackTiltYDegrees); break;
            case BoxParameters p:
                GradientFields(p.Gradient);
                if (p.SpectralCoating is { } table)
                {
                    Field("tableFace", UiLocalization.Format("分光膜 {0} 面号", table.Name), table.FaceNumber);
                    for (var j = 0; j < table.Samples.Count; j++)
                        Field("tableT" + j, UiLocalization.Format("{0} nm 透射率", table.Samples[j].Nanometers), table.Samples[j].Transmittance);
                }
                Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters); Field("length", "长度 (mm)", p.LengthMillimeters);
                Field("material", "材料", p.Material); Field("behavior", "交互", p.Behavior); break;
            case OpticalAssemblyParameters p:
                AddAssemblyProperties(p);
                break;
            case StandardLensParameters p:
                GradientFields(p.Gradient);
                if (p.Gradium is { } axial)
                {
                    Field("grinStep", "梯度积分步长 (mm)", axial.MaximumStep);
                    Field("gradiumStock", "GRADIUM 坯料", axial.Stock);
                    Field("gradiumOffset", "GRADIUM 轴向偏移 (mm)", axial.OffsetMillimeters);
                }
                Field("materialSource", "材料引用对象（0 为独立）", p.MaterialSourceId is { } materialId ? _service.GetDocument().Objects.ToList().FindIndex(o => o.Id == materialId) + 1 : 0);
                if (p.Toroid is null && p.Fresnel is null) Field("innerRadius", "内半径 (mm)", p.InnerRadiusMillimeters);
                Field("behavior", "交互", p.Behavior);
                Field("frontRadius", "前半径 (mm)", p.FrontRadiusMillimeters); Field("backRadius", "后半径 (mm)", p.BackRadiusMillimeters);
                Field("frontConic", "前圆锥系数", p.FrontConic); Field("backConic", "后圆锥系数", p.BackConic);
                Field("thickness", "中心厚度 (mm)", p.CenterThicknessMillimeters);
                Field("semiDiameter", p.Toroid is null && p.Fresnel is null ? "前机械半径 (mm)" : "半口径 (mm)", p.SemiDiameterMillimeters);
                if (p.Toroid is null && p.Fresnel is null)
                {
                    Field("backMechanical", "后机械半径 (mm)", p.BackMechanicalRadius ?? p.SemiDiameterMillimeters);
                    Field("frontClear", "前净半径 (mm)", p.FrontClearRadius ?? p.SemiDiameterMillimeters);
                    Field("backClear", "后净半径 (mm)", p.BackClearRadius ?? p.BackMechanicalRadius ?? p.SemiDiameterMillimeters);
                }
                Field("material", "材料", p.Material);
                ControlAvailability.Set(_fields["material"], p.MaterialSourceId is null, "材料由引用对象驱动；设为 0 后可独立编辑。");
                ControlAvailability.Set(_fields["behavior"], p.MaterialSourceId is null, "材料引用的透镜保持折射交互。"); break;
            case MeshObjectParameters { StepDisplay: { } step } part:
                Field("stepScale", "STEP 缩放", step.Scale);
                Field("stepSource", "STEP 源文件", part.OriginalFileName);
                Field("stepSurfaces", "STEP 曲面数", step.Surfaces);
                ((TextBox)_fields["stepSource"]).IsReadOnly = true;
                ((TextBox)_fields["stepSurfaces"]).IsReadOnly = true;
                if (step.CanTrace)
                {
                    Field("behavior", "交互", part.Behavior);
                    Field("material", "材料", part.Material);
                }
                else
                {
                    var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
                    UiLocalization.BindLanguage(note, () => note.Text =
                        UiLocalization.Text(Core.NonSequential.NonSequentialStepDisplay.DisplayOnly) +
                        (step.BoundaryDeviation ? "\n" + UiLocalization.Text(Core.NonSequential.NonSequentialStepDisplay.BoundaryWarning) : ""));
                    _parameters.Children.Add(note);
                }
                _parameters.Children.Add(new TextBlock
                {
                    Tag = "mesh-info",
                    Name = "nsc-mesh-info",
                    Text = $"SHA-256 {step.Sha256}",
                    TextWrapping = TextWrapping.Wrap
                });
                break;
            case MeshObjectParameters p:
                if (p.Prism is { } prism)
                {
                    var editor = new NonSequentialPrismEditor(prism, p.IdealCoatings);
                    _fields["prism"] = editor;
                    _parameters.Children.Add(editor);
                }
                GradientFields(p.Gradient);
                Field("behavior", "交互", p.Behavior); Field("material", "材料", p.Material); Field("twoSided", "双面相交", p.TwoSided);
                if (p.Prism is not null)
                    _parameters.Children.Add(((NonSequentialPrismEditor)_fields["prism"]).CreateMaterialFields());
                _parameters.Children.Add(new TextBlock
                {
                    Tag = "mesh-info",
                    Name = "nsc-mesh-info",
                    Text = $"{p.OriginalFileName}\n{p.VertexCount} 顶点 · {p.TriangleCount} 三角形 · {(p.IsClosed ? "闭合" : "开放")}\nSHA-256 {p.Sha256}",
                    TextWrapping = TextWrapping.Wrap
                });
                break;
            case DetectorRectangleParameters p:
                if (p.Polar is { } polar)
                {
                    Field("polarRadius", "半径 (mm)", polar.RadiusMillimeters);
                    Field("polarMaximum", "最大极角 (°)", polar.MaximumAngleDegrees);
                    Field("pixelsX", "径向像素", p.PixelsX); Field("pixelsY", "方位像素", p.PixelsY);
                    Field("absorb", "吸收终止", p.Absorb); Field("polarReflective", "反射", polar.Reflective);
                    Field("pixelInterpolation", "使用像素插值", p.UsePixelInterpolation);
                    Field("mirroring", "镜像对称", p.Mirroring);
                    break;
                }
                Field("width", "宽度 (mm)", p.WidthMillimeters); Field("height", "高度 (mm)", p.HeightMillimeters);
                Field("pixelsX", "X 像素", p.PixelsX); Field("pixelsY", "Y 像素", p.PixelsY);
                Field("frontOnly", "仅接收正面", p.FrontOnly); Field("absorb", "吸收终止", p.Absorb);
                Field("normalizeCoherent", "相干功率按总功率归一", p.NormalizeCoherentPower);
                Field("pixelInterpolation", "使用像素插值", p.UsePixelInterpolation);
                ControlAvailability.Set(_fields["pixelInterpolation"], p.PsfWavelengthNumber == 0,
                    "PSF 模式不使用位置像素插值。");
                ControlAvailability.Set(_fields["normalizeCoherent"], p.PsfWavelengthNumber == 0,
                    "PSF 模式始终按入射总功率归一；此选项仅作用于普通逐像素相干模式。");
                Field("psfWave", "PSF 波长编号（0 为关闭）", p.PsfWavelengthNumber);
                if (p.SpectralRecording is { } recording)
                {
                    Field("spectralBins", "光谱分箱数", recording.Bins);
                    Field("spectralMin", "记录最短波长 (nm)", recording.MinimumNanometers);
                    Field("spectralMax", "记录最长波长 (nm)", recording.MaximumNanometers);
                }
                Field("mirroring", "镜像对称", p.Mirroring, "总功率不变模式分摊入射功率；复制功率模式保留每份功率。");
                Field("angleXMin", "X 最小角度 (°)", p.AngularXMinDegrees); Field("angleXMax", "X 最大角度 (°)", p.AngularXMaxDegrees);
                Field("angleYMin", "Y 最小角度 (°)", p.AngularYMinDegrees); Field("angleYMax", "Y 最大角度 (°)", p.AngularYMaxDegrees);
                Field("polarizationComponent", "偏振分量 (0–9)", p.PolarizationComponent); break;
            case NullObjectParameters:
                _parameters.Children.Add(new TextBlock { Text = "坐标参考仅定义位置与方向，不参与表面求交。", TextWrapping = TextWrapping.Wrap }); break;
        }
    }

    private void SharedOpticalFields(NonSequentialObjectParameters value)
    {
        if (value.GaussianScattering is { } gaussian)
            foreach (var face in gaussian.Faces)
            {
                Field("scatterFraction" + face.FaceNumber, UiLocalization.Format("面 {0} 散射比例", face.FaceNumber), face.Fraction);
                Field("scatterSigmaP" + face.FaceNumber, UiLocalization.Format("面 {0} 高斯宽度 P", face.FaceNumber), face.SigmaP);
                if (face.Model != Core.NonSequential.NonSequentialGaussianModel.Isotropic)
                    Field("scatterSigmaQ" + face.FaceNumber, UiLocalization.Format("面 {0} 高斯宽度 Q", face.FaceNumber), face.SigmaQ);
                Field("scatterRays" + face.FaceNumber, UiLocalization.Format("面 {0} 散射射线数", face.FaceNumber), face.ScatterRayCount);
            }
        if (value.Waveplate is { } crystal)
        {
            Field("crystalMaterial", "非寻常光材料", crystal.ExtraordinaryMaterial);
            Field("crystalAxisX", "局部晶轴 X", crystal.LocalAxis.X);
            Field("crystalAxisY", "局部晶轴 Y", crystal.LocalAxis.Y);
            Field("crystalAxisZ", "局部晶轴 Z", crystal.LocalAxis.Z);
            Field("crystalSplit", "分开追迹寻常光和非寻常光", crystal.SplitEigenmodes);
            Field("crystalReflect", "追迹晶体反射光", crystal.TraceReflections);
        }
        if (value.ImportanceSampling is { } sampling)
        {
            Field("importanceEnabled", "目标球重要性采样", sampling.Enabled);
            for (var i = 0; i < sampling.Targets.Count; i++)
            {
                Field("importanceRadius" + i, UiLocalization.Format("目标 {0} 半径 (mm)", i + 1), sampling.Targets[i].Radius);
                Field("importanceLimit" + i, UiLocalization.Format("目标 {0} 立体角上限 (sr)", i + 1), sampling.Targets[i].LimitSteradians);
            }
        }
        if (value.AbgScattering is { } abg)
        {
            Field("abgWave", UiLocalization.Format("ABg {0} 参考波长 (μm)", abg.ProfileName), abg.ReferenceMicrometers);
            Field("abgCount", "ABg 散射射线数", abg.ScatterRayCount);
            for (var i = 0; i < abg.Rows.Count; i++)
            {
                var entry = abg.Rows[i];
                Field("abgAngle" + i, UiLocalization.Format("ABg {0} 入射角 (°)", i + 1), entry.AngleDegrees);
                Field("abgA" + i, $"ABg {i + 1} A", entry.A);
                Field("abgB" + i, $"ABg {i + 1} B", entry.B);
                Field("abgG" + i, $"ABg {i + 1} g", entry.G);
            }
        }
        if (value.Grating is { } grating)
        {
            if (value.LambertianSettings is { PhysicalFaceNumbers: true } settings)
                foreach (var face in settings.Faces.Where(f => f.ForceReflection))
                    Field("gratingOrderScatter" + face.FaceNumber, UiLocalization.Format("面 {0} 各反射级次的朗伯散射概率", face.FaceNumber),
                        face.Fraction, "范围为 0 到 1。每个反射级次单独决定是否散射，保留该级次的功率。");
            Field("gratingFrequency", "光栅频率 (线/μm)", grating.LinesPerMicrometer);
            Field("gratingPrimaryOrder", "主衍射级次", grating.PrimaryOrder);
            Field("gratingSplit", "按级次表分裂", grating.SplitByTable);
            Field("gratingInterfaceLoss", "级次效率包含界面损耗", grating.EfficienciesIncludeInterfaceLoss);
            foreach (var order in grating.Orders)
            {
                Field("gratingR" + order.Order, UiLocalization.Format("{0} 级反射份额", order.Order), order.Reflection);
                Field("gratingT" + order.Order, UiLocalization.Format("{0} 级透射份额", order.Order), order.Transmission);
            }
        }
        if (value.BulkScatter is { } bulk)
        {
            if (bulk.Photoluminescence is { } pl)
            {
                Field("plExtinction", "消光系数 (L/mol/cm)", pl.ExtinctionCoefficient);
                Field("plWave", "消光波长 (nm)", pl.ExtinctionNanometers);
                Field("plDensity", "粒子密度 (cm⁻³)", pl.DensityPerCubicCentimeter);
            }
            else
            {
                Field("bulkMeanPath", "平均自由程 (mm)", bulk.MeanFreePathMillimeters);
                Field("bulkAngle", "散射锥半角 (°)", bulk.ConeHalfAngleDegrees);
            }
            if (bulk.WavelengthShift is { } shift)
            {
                Field("shiftFrom", "转换前波长编号", shift.From);
                Field("shiftTo", "转换后波长编号", shift.To);
                Field("shiftWeight", "转换权重", shift.Weight);
            }
        }
        if (value.IdealCoatings is { } coatings && value is not MeshObjectParameters { Prism: not null })
            foreach (var coating in coatings.Faces)
                Field("idealT" + coating.FaceNumber, UiLocalization.Format("面 {0} 理想透射率", coating.FaceNumber), coating.Transmittance);
    }

    private void Source(SourceParameters p)
    {
        Field("power", "功率 (W)", p.PowerWatts);
        Field("wavelength", "波长编号", p.WavelengthNumber, "0：按光谱权重抽样");
        Field("layout", "布局射线数", p.LayoutRayCount);
        Field("analysis", "分析射线数", p.AnalysisRayCount);
        var physics = p.Physics ?? new();
        Field("bulkMode", "体散射次数", physics.BulkScatterMode);
        var polarization = physics.Polarization ?? new();
        Field("unpolarized", "非偏振光", polarization.Unpolarized);
        Field("jx", "Jones X 幅值", polarization.Jx); Field("jy", "Jones Y 幅值", polarization.Jy);
        Field("px", "X 相位 (°)", polarization.XPhaseDegrees); Field("py", "Y 相位 (°)", polarization.YPhaseDegrees);
        Field("polAxis", "偏振参考轴（局部）", polarization.ReferenceAxis);
        Field("coherenceGroup", "相干组（留空为独立光源）", physics.CoherenceGroup ?? "");
        Field("sourcePhase", "初始相位 (°)", physics.PhaseDegrees);
        Field("coherenceLength", "相干长度 (mm)", physics.CoherenceLengthMillimeters);
    }

    private void SurfaceSourceDistribution(SourceRectangleParameters p) => SurfaceSourceDistribution(
        p.AngularDistribution, p.SourceDistanceMillimeters, p.CosineExponent, p.GaussianX, p.GaussianY,
        p.SourceX, p.SourceY, p.MinimumXHalfWidthMillimeters, p.MinimumYHalfWidthMillimeters);

    private void SurfaceSourceDistribution(SourceEllipseParameters p) => SurfaceSourceDistribution(
        p.AngularDistribution, p.SourceDistanceMillimeters, p.CosineExponent, p.GaussianX, p.GaussianY,
        p.SourceX, p.SourceY, p.MinimumXHalfWidthMillimeters, p.MinimumYHalfWidthMillimeters);

    private void SurfaceSourceDistribution(
        NonSequentialSurfaceSourceAngularDistribution distribution,
        double sourceDistance,
        double cosineExponent,
        double gaussianX,
        double gaussianY,
        double sourceX,
        double sourceY,
        double minimumXHalfWidth,
        double minimumYHalfWidth)
    {
        Field("angularDistribution", "光源方向分布", distribution);
        Field("sourceDistance", "虚拟点距离 (mm)", sourceDistance);
        Field("cosineExponent", "Cosine 指数", cosineExponent);
        Field("gaussianX", "Gaussian X 系数", gaussianX);
        Field("gaussianY", "Gaussian Y 系数", gaussianY);
        Field("sourceX", "Source X", sourceX);
        Field("sourceY", "Source Y", sourceY);
        Field("minimumXHalfWidth", "最小 X 半宽 (mm)", minimumXHalfWidth);
        Field("minimumYHalfWidth", "最小 Y 半宽 (mm)", minimumYHalfWidth);
    }

    private void VolumeSourceDistribution(NonSequentialVolumeSourceAngularDistribution distribution)
    {
        Field("angularDistribution", "光源方向分布", distribution);
    }

    private void ApplyProperties()
    {
        if (_selectedIds.Count > 1) { ApplyBatchProperties(); return; }
        if (CurrentSelectionRow() is not ObjectRow row) return;
        try
        {
            var kind = _kind.SelectedItem is NonSequentialObjectKind selected ? selected : row.Kind;
            var parameters = kind == row.Kind ? ReadParameters(row.Parameters) : _service.GetDefaultParameters(kind);
            if (kind == row.Kind)
            {
                if (row.Parameters.Waveplate is { } crystal)
                    parameters = parameters with
                    {
                        Waveplate = crystal with
                        {
                            LocalAxis = CoreVector("crystalAxis"),
                            ExtraordinaryMaterial = S("crystalMaterial"),
                            SplitEigenmodes = B("crystalSplit"),
                            TraceReflections = B("crystalReflect")
                        }
                    };
                if (row.Parameters.GaussianScattering is { } gaussian)
                    parameters = parameters with
                    {
                        GaussianScattering = new(gaussian.Faces.Select(f => f with
                        {
                            Fraction = D("scatterFraction" + f.FaceNumber),
                            SigmaP = D("scatterSigmaP" + f.FaceNumber),
                            SigmaQ = D((f.Model == Core.NonSequential.NonSequentialGaussianModel.Isotropic ? "scatterSigmaP" : "scatterSigmaQ") + f.FaceNumber),
                            ScatterRayCount = I("scatterRays" + f.FaceNumber)
                        }).ToArray())
                    };
                if (row.Parameters.ImportanceSampling is { } importance)
                    parameters = parameters with
                    {
                        ImportanceSampling = new(B("importanceEnabled"),
                        importance.Targets.Select((target, i) => target with
                        {
                            Radius = D("importanceRadius" + i),
                            LimitSteradians = D("importanceLimit" + i)
                        }).ToArray())
                    };
                if (row.Parameters.AbgScattering is { } abg)
                    parameters = parameters with
                    {
                        AbgScattering = new(abg.CatalogName, abg.OriginalCatalogSha256,
                        abg.ProfileName, D("abgWave"), I("abgCount"), abg.Rows.Select((_, i) =>
                            new Core.NonSequential.NonSequentialAbgRow(D("abgAngle" + i), D("abgA" + i), D("abgB" + i), D("abgG" + i))).ToArray())
                    };
                if (row.Parameters.Slide is { } slide)
                    parameters = parameters with
                    {
                        Slide = S("slideFile") == slide.SourceFileName ? slide
                        : Core.NonSequential.NonSequentialSlideTransmission.Load(S("slideFile"))
                    };
                if (row.Parameters.MirrorSubstrate is not null)
                    parameters = parameters with
                    {
                        MirrorSubstrate = B("mirrorEnabled") &&
                        parameters is not MeshObjectParameters { StepDisplay: not null, Behavior: not NonSequentialSurfaceBehavior.Reflective }
                        ? new(D("mirrorN"), D("mirrorK")) : null
                    };
                if (row.Parameters.Grating is not null && row.Parameters.LambertianSettings is { PhysicalFaceNumbers: true } lambertian
                    && lambertian.Faces.Any(f => f.ForceReflection))
                    parameters = parameters with
                    {
                        LambertianSettings = new(lambertian.Faces.Select(f => f.ForceReflection
                        ? f with { Fraction = D("gratingOrderScatter" + f.FaceNumber) } : f).ToArray(), true)
                    };
                if (row.Parameters.Grating is { } grating)
                    parameters = parameters with
                    {
                        Grating = new(D("gratingFrequency"), I("gratingPrimaryOrder"), B("gratingSplit"),
                        grating.Orders.Select(o => new Core.NonSequential.NonSequentialDiffractionOrder(o.Order, D("gratingR" + o.Order), D("gratingT" + o.Order))).ToArray(),
                        B("gratingInterfaceLoss"))
                    };
                if (row.Parameters.BulkScatter is { } bulk)
                    parameters = parameters with
                    {
                        BulkScatter = bulk.Photoluminescence is { } pl
                        ? pl.WithMedium(D("plExtinction"), D("plWave"), D("plDensity")).AsBulk()
                        : new(D("bulkMeanPath"), D("bulkAngle"))
                        {
                            WavelengthShift = bulk.WavelengthShift is null ? null : new(I("shiftFrom"), I("shiftTo"), D("shiftWeight"))
                        }
                    };
                if (row.Parameters.IdealCoatings is { } coatings && row.Parameters is not MeshObjectParameters { Prism: not null })
                    parameters = parameters with
                    {
                        IdealCoatings = new(coatings.Faces.Select(c =>
                        new Core.NonSequential.NonSequentialIdealFaceCoating(c.FaceNumber, D("idealT" + c.FaceNumber))).ToArray(), coatings.RequiresPolarizedTracing)
                    };
            }
            if (parameters is SourceParameters source && kind == row.Kind)
            {
                var group = S("coherenceGroup").Trim();
                var initial = source.Physics ?? new();
                var polarization = new Core.Rays.SystemPolarization(B("unpolarized"), D("jx"), D("jy"), D("px"), D("py"),
                    E<Core.Rays.PolarizationReferenceAxis>("polAxis"));
                // Empty source settings are displayed using defaults. Applying an unrelated
                // edit must not turn those defaults into a new optical prescription.
                var physics = initial with
                {
                    BulkScatterMode = E<Core.NonSequential.NonSequentialBulkScatterMode>("bulkMode"),
                    Polarization = polarization == (initial.Polarization ?? new()) ? initial.Polarization : polarization,
                    CoherenceGroup = group == (initial.CoherenceGroup ?? "").Trim() ? initial.CoherenceGroup
                        : group.Length == 0 ? null : group,
                    PhaseDegrees = D("sourcePhase"),
                    CoherenceLengthMillimeters = D("coherenceLength")
                };
                parameters = source with { Physics = physics == initial ? source.Physics : physics };
            }
            var update = row.ToUpdate() with
            {
                Kind = kind,
                Name = S("objectName"),
                Enabled = B("objectEnabled"),
                Visible = _visible.IsChecked == true,
                DrawLocalAxes = B("drawLocalAxes"),
                ReferenceObjectId = (_reference.SelectedItem as ObjectChoice)?.Id,
                ContainingObjectId = (_container.SelectedItem as ObjectChoice)?.Id,
                Parameters = parameters,
                SurfaceBsdf = _fields.ContainsKey("lambertian") && B("lambertian")
                    ? new(NonSequentialBsdfKind.LambertianReflection, D("diffuseReflectance"))
                    : row.SurfaceBsdf?.Kind == NonSequentialBsdfKind.Measured ? row.SurfaceBsdf with
                    {
                        MaterialAxis = row.SurfaceBsdf.MeasuredData?.Coordinates == 1 ? new(D("bsdf-axis-x"), D("bsdf-axis-y"), D("bsdf-axis-z")) : null,
                        MirrorScatterRays = row.SurfaceBsdf.MirrorScatterRays > 0 ? I("tableScatterRays") : 0
                    } : null
            };
            _service.UpdateObject(update);
            _summary.Text = $"对象 {row.Number} 的属性已更新。";
        }
        catch (Exception exception) when (
            exception is FormatException
            or InvalidDataException
            or ArgumentException
            or NotSupportedException
            or InvalidOperationException
            or KeyNotFoundException)
        {
            _summary.Text = $"对象属性无效：{exception.Message}";
        }
    }

    private NonSequentialObjectParameters ReadParameters(NonSequentialObjectParameters value) => value switch
    {
        SourceRayParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), Origin = V("origin"), Direction = V("direction"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis") },
        SourcePointParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), ConeHalfAngleDegrees = p.Photometry is null ? D("cone") : p.ConeHalfAngleDegrees, Photometry = p.Photometry is null ? null : new Core.NonSequential.PhotometricSourceDistribution(S("photometry")) },
        SourceRectangleParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), WidthMillimeters = D("width"), HeightMillimeters = D("height"), AngularHalfAngleDegrees = D("cone"), AngularDistribution = E<NonSequentialSurfaceSourceAngularDistribution>("angularDistribution"), SourceDistanceMillimeters = D("sourceDistance"), CosineExponent = D("cosineExponent"), GaussianX = D("gaussianX"), GaussianY = D("gaussianY"), SourceX = D("sourceX"), SourceY = D("sourceY"), MinimumXHalfWidthMillimeters = D("minimumXHalfWidth"), MinimumYHalfWidthMillimeters = D("minimumYHalfWidth") },
        SourceGaussianParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), WaistXMillimeters = D("waistX"), WaistYMillimeters = D("waistY"), DivergenceHalfAngleDegrees = D("cone") },
        SourceEllipseParameters p => p with
        {
            PowerWatts = D("power"),
            WavelengthNumber = I("wavelength"),
            LayoutRayCount = I("layout"),
            AnalysisRayCount = I("analysis"),
            WidthMillimeters = D("width"),
            HeightMillimeters = D("height"),
            AngularHalfAngleDegrees = D("cone"),
            AngularDistribution = E<NonSequentialSurfaceSourceAngularDistribution>("angularDistribution"),
            SourceDistanceMillimeters = D("sourceDistance"),
            CosineExponent = D("cosineExponent"),
            GaussianX = D("gaussianX"),
            GaussianY = D("gaussianY"),
            SourceX = D("sourceX"),
            SourceY = D("sourceY"),
            MinimumXHalfWidthMillimeters = D("minimumXHalfWidth"),
            MinimumYHalfWidthMillimeters = D("minimumYHalfWidth"),
            HexagonalArray = B("hexArray") ? new(I("hexRings"), D("hexPitch")) : null
        },
        SourceDiodeParameters p => p with
        {
            PowerWatts = D("power"),
            WavelengthNumber = I("wavelength"),
            LayoutRayCount = I("layout"),
            AnalysisRayCount = I("analysis"),
            Astigmatism = D("astigmatism"),
            X = ReadDiodeAxis("X"),
            Y = ReadDiodeAxis("Y")
        },
        SourceFileParameters p => p with
        {
            PowerWatts = D("power"),
            WavelengthNumber = I("wavelength"),
            LayoutRayCount = I("layout"),
            AnalysisRayCount = I("analysis"),
            Randomize = B("fileRandomize"),
            Data = _fields["rayFile"].Tag as Core.NonSequential.RayFileData ?? p.Data,
            PrePropagation = D("prePropagation"),
            Columns = I("fileXCount"),
            Rows = I("fileYCount"),
            PitchX = D("filePitchX"),
            PitchY = D("filePitchY")
        },
        SourceFilamentParameters p => p with
        {
            PowerWatts = D("power"),
            WavelengthNumber = I("wavelength"),
            LayoutRayCount = I("layout"),
            AnalysisRayCount = I("analysis"),
            LengthMillimeters = D("length"),
            RadiusMillimeters = D("radius"),
            Turns = D("turns")
        },
        SourceTwoAngleParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), WidthMillimeters = D("width"), HeightMillimeters = D("height"), Shape = E<NonSequentialSourceApertureShape>("shape"), AngularHalfAngleXDegrees = D("angleX"), AngularHalfAngleYDegrees = D("angleY") },
        SourceRadialParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), Samples = RadialSamples("samples"), XHalfWidth = D("rx"), YHalfWidth = D("ry") },
        SourceVolumeRectangleParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), WidthMillimeters = D("width"), HeightMillimeters = D("height"), DepthMillimeters = D("depth"), AngularHalfAngleDegrees = D("cone"), AngularDistribution = E<NonSequentialVolumeSourceAngularDistribution>("angularDistribution") },
        SourceVolumeEllipseParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), SemiAxisXMillimeters = D("semiX"), SemiAxisYMillimeters = D("semiY"), SemiAxisZMillimeters = D("semiZ"), AngularHalfAngleDegrees = D("cone"), AngularDistribution = E<NonSequentialVolumeSourceAngularDistribution>("angularDistribution") },
        SourceVolumeCylinderParameters p => p with { PowerWatts = D("power"), WavelengthNumber = I("wavelength"), LayoutRayCount = I("layout"), AnalysisRayCount = I("analysis"), RadiusXMillimeters = D("radiusX"), RadiusYMillimeters = D("radiusY"), LengthMillimeters = D("length"), AngularHalfAngleDegrees = D("cone"), AngularDistribution = E<NonSequentialVolumeSourceAngularDistribution>("angularDistribution"), SurfaceOnly = B("surfaceOnly"), FrontOrigin = B("frontOrigin") },
        TorusSurfaceParameters p => p with
        {
            Surface = p.Surface with
            {
                MajorRadius = D("major"),
                MinorRadius = D("minor"),
                StartDegrees = D("start"),
                StopDegrees = D("stop"),
                Behavior = (Core.NonSequential.NonSequentialSurfaceBehavior)E<NonSequentialSurfaceBehavior>("behavior"),
                Solid = B("solid"),
                Material = S("material")
            }
        },
        SweptObjectParameters p => p with
        {
            Sweep = p.Sweep with
            {
                ParentId = TemplateObject("sweepParent"),
                Center = CoreVector("sweepCenter"),
                Axis = CoreVector("sweepAxis"),
                Plane = CoreVector("sweepPlane"),
                AngleDegrees = D("sweepAngle"),
                ChordTolerance = D("sweepChord"),
                Material = S("material"),
                Behavior = (Core.NonSequential.NonSequentialSurfaceBehavior)E<NonSequentialSurfaceBehavior>("behavior")
            }
        },
        BooleanSolidParameters p => p with
        {
            Solid = new Core.NonSequential.BooleanSolidParameters(S("booleanExpression"),
            S("booleanParents").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(s =>
            {
                var number = int.Parse(s, CultureInfo.InvariantCulture); var objects = _service.GetDocument().Objects;
                if (number < 1 || number > objects.Count) throw new InvalidDataException("组合实体父对象编号无效。");
                return objects[number - 1].Id;
            }).ToArray(), S("material"), E<Core.NonSequential.NonSequentialSurfaceBehavior>("behavior"), p.Solid.AnalyticCadReconstruction)
        },
        LensArrayParameters p when p.Array.Ring is not null => p with
        {
            Array = new Core.NonSequential.LensArrayParameters(ArrayTemplate(), I("arrayCountX"), 1, 1,
            default, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default, ring: new Core.NonSequential.RingArrayLayout(I("ringMode"), D("ringRadius"), D("ringAlpha"), D("ringBeta"), D("ringGamma"), D("ringDelta"), D("ringEpsilon"))
            { SharedLensMedium = p.Array.Ring.SharedLensMedium })
        },
        LensArrayParameters p => p with
        {
            Array = new Core.NonSequential.LensArrayParameters(ArrayTemplate(), I("arrayCountX"), I("arrayCountY"), I("arrayCountZ"),
            CoreVector("arraySpacing"), CoreVector("arrayAxisX"), CoreVector("arrayAxisY"), CoreVector("arrayAxisZ"), CoreVector("arrayTilt"),
            CoreVector("arrayQuadratic"), CoreVector("arrayCubic"), CoreVector("arrayQuartic"))
        },
        MemsMirrorParameters p => p with
        {
            Mirrors = new Core.NonSequential.MemsMirrorParameters(I("memsColumns"), I("memsRows"), D("width"), D("height"),
            p.Mirrors.ConvertEditorAngle(D("memsAngle0")), p.Mirrors.ConvertEditorAngle(D("memsAngle1")),
            p.Mirrors.ConvertEditorAngle(D("memsAngle2")), p.Mirrors.ConvertEditorAngle(D("memsAxis")), I("memsMode"),
            S("memsStates").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray())
            { DisplayZemaxAngles = p.Mirrors.DisplayZemaxAngles }
        },
        ConeShellParameters p => p with
        {
            Shell = p.Shell with
            {
                Z1 = D("z1"),
                R1 = D("r1"),
                Z2 = D("z2"),
                R2 = D("r2"),
                Behavior = E<OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceBehavior>("behavior")
            }
        },
        DetectorVolumeParameters p => p with
        {
            Volume = p.Volume with
            {
                HalfWidthX = D("ax"),
                HalfWidthY = D("ay"),
                HalfWidthZ = D("az"),
                PixelsX = I("pixelsX"),
                PixelsY = I("pixelsY"),
                PixelsZ = I("pixelsZ")
            }
        },
        FreeformZParameters p => p with { Profile = ReadFreeformZ(p.Profile.Points.Count) },
        CylindricalSurfaceParameters p => p with
        {
            Surface = p.Surface with
            {
                Radius = D("radius"),
                Conic = D("conic"),
                CurvedAlongX = B("curvedX"),
                HalfWidthX = D("ax"),
                HalfWidthY = D("ay"),
                Behavior = (Core.NonSequential.NonSequentialSurfaceBehavior)E<NonSequentialSurfaceBehavior>("behavior")
            }
        },
        RectangularLensletArrayParameters p => p with
        {
            Array = p.Array with
            {
                HalfWidthX = D("ax"),
                HalfWidthY = D("ay"),
                Thickness = D("thickness"),
                Material = S("material"),
                FrontRadius = D("frontRadius"),
                FrontConic = D("frontConic"),
                BackRadius = D("backRadius"),
                BackConic = D("backConic"),
                CountX = I("countX"),
                CountY = I("countY")
            }
        },
        ConicSurfaceParameters p => p with
        {
            Surface = p.Surface with
            {
                Radius = D("radius"),
                Conic = D("conic"),
                OuterX = D("ax"),
                OuterY = D("ay"),
                InnerX = D("ix"),
                InnerY = D("iy"),
                Behavior = E<OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceBehavior>("behavior")
            }
        },
        PlaneRectangleParameters p => p with { WidthMillimeters = D("width"), HeightMillimeters = D("height"), Behavior = E<NonSequentialSurfaceBehavior>("behavior"), MaterialBefore = S("before"), MaterialAfter = S("after") },
        SphereParameters p => p with { RadiusMillimeters = D("radius"), Material = S("material"), Behavior = E<NonSequentialSurfaceBehavior>("behavior") },
        CylinderParameters p => p with
        {
            RadiusMillimeters = D("radius"),
            LengthMillimeters = D("length"),
            Material = S("material"),
            Behavior = E<NonSequentialSurfaceBehavior>("behavior"),
            EndPlanes = B("endPlanes") ? new(D("frontTiltX"), D("frontTiltY"), D("backTiltX"), D("backTiltY")) : null
        },
        BoxParameters p => p with
        {
            SpectralCoating = p.SpectralCoating is { } table ? new(table.Name, I("tableFace"), table.Samples.Select((s, j) =>
                s with { Transmittance = D("tableT" + j) }).ToArray()) : null,
            Gradient = p.Gradient is null ? null : new(D("grinStep"), D("grinN0"), D("grinA"), D("grinB"), D("grinX"), D("grinY")),
            WidthMillimeters = D("width"),
            HeightMillimeters = D("height"),
            LengthMillimeters = D("length"),
            Material = S("material"),
            Behavior = E<NonSequentialSurfaceBehavior>("behavior")
        },
        StandardLensParameters p => p with
        {
            FrontRadiusMillimeters = D("frontRadius"),
            BackRadiusMillimeters = D("backRadius"),
            FrontConic = D("frontConic"),
            BackConic = D("backConic"),
            CenterThicknessMillimeters = D("thickness"),
            SemiDiameterMillimeters = D("semiDiameter"),
            Material = S("material"),
            Gradient = p.Gradient is null ? null : new(D("grinStep"), D("grinN0"), D("grinA"), D("grinB"), D("grinX"), D("grinY")),
            Gradium = p.Gradium is null ? null : new(S("gradiumStock"), D("gradiumOffset"), D("grinStep")),
            FrontClearRadius = p.Toroid is not null || p.Fresnel is not null ? p.FrontClearRadius : D("frontClear") == D("semiDiameter") ? null : D("frontClear"),
            BackClearRadius = p.Toroid is not null || p.Fresnel is not null ? p.BackClearRadius : D("backClear") == D("backMechanical") ? null : D("backClear"),
            BackMechanicalRadius = p.Toroid is not null || p.Fresnel is not null ? p.BackMechanicalRadius : D("backMechanical") == D("semiDiameter") ? null : D("backMechanical"),
            InnerRadiusMillimeters = p.Toroid is not null || p.Fresnel is not null ? p.InnerRadiusMillimeters : D("innerRadius"),
            Behavior = E<NonSequentialSurfaceBehavior>("behavior"),
            MaterialSourceId = LensMaterialSource()
        },
        MeshObjectParameters { StepDisplay: { } step } p => p with
        {
            StepDisplay = step with { Scale = D("stepScale") },
            Behavior = step.CanTrace ? E<NonSequentialSurfaceBehavior>("behavior") : p.Behavior,
            Material = step.CanTrace ? S("material") : p.Material
        },
        MeshObjectParameters p => p with
        {
            Behavior = E<NonSequentialSurfaceBehavior>("behavior"),
            Material = S("material"),
            TwoSided = B("twoSided"),
            Prism = p.Prism is null ? null : ((NonSequentialPrismEditor)_fields["prism"]).Read(),
            IdealCoatings = p.Prism is null ? p.IdealCoatings : ((NonSequentialPrismEditor)_fields["prism"]).ReadCoatings(),
            Gradient = p.Gradient is null ? null : new(D("grinStep"), D("grinN0"), D("grinA"), D("grinB"), D("grinX"), D("grinY"))
        },
        DetectorRectangleParameters { Polar: not null } p => p with
        {
            WidthMillimeters = 2 * D("polarRadius"),
            HeightMillimeters = 2 * D("polarRadius"),
            PixelsX = I("pixelsX"),
            PixelsY = I("pixelsY"),
            Absorb = B("absorb"),
            UsePixelInterpolation = B("pixelInterpolation"),
            Mirroring = E<Core.NonSequential.NonSequentialDetectorMirroring>("mirroring"),
            Polar = new(D("polarMaximum"), D("polarRadius"), B("polarReflective"))
        },
        DetectorRectangleParameters p => p with
        {
            WidthMillimeters = D("width"),
            HeightMillimeters = D("height"),
            PixelsX = I("pixelsX"),
            PixelsY = I("pixelsY"),
            FrontOnly = B("frontOnly"),
            Absorb = B("absorb"),
            NormalizeCoherentPower = B("normalizeCoherent"),
            UsePixelInterpolation = B("pixelInterpolation"),
            PsfWavelengthNumber = I("psfWave"),
            AngularXMinDegrees = D("angleXMin"),
            AngularXMaxDegrees = D("angleXMax"),
            AngularYMinDegrees = D("angleYMin"),
            AngularYMaxDegrees = D("angleYMax"),
            SpectralRecording = p.SpectralRecording is null ? null : new(I("spectralBins"), D("spectralMin"), D("spectralMax")),
            PolarizationComponent = I("polarizationComponent"),
            Mirroring = E<Core.NonSequential.NonSequentialDetectorMirroring>("mirroring")
        },
        OpticalAssemblyParameters p => p,
        NullObjectParameters p => p,
        _ => throw new InvalidOperationException("未知非序列对象参数。")
    };

    private void Refresh(bool preserveSelection = true, Guid? select = null, bool keepDraft = false)
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var selected = select ?? (preserveSelection ? (_grid.SelectedItem as ObjectRow)?.Id : null);
            var document = _service.GetDocument();
            if (document.ZemaxSource is { } source)
            {
                CloseObjectProperties();
                _document = document;
                _sceneCancellation?.Cancel();
                if (!ReferenceEquals(_sourcePanel?.Source, source))
                    _sourcePanel = new NonSequentialSourcePanel(document, _service, _documents, _visualization);
                Content = _sourcePanel;
                return;
            }
            _sourcePanel = null;
            _exportOriginal.IsVisible = document.OriginalDesign is not null;
            _evaluateOriginal.IsVisible = document.OriginalDesign?.MeritFunction.Count > 0;
            Content = _nativeWorkspace;
            _configuration.IsVisible = document.TextConfigurationCount > 1;
            if (_configuration.IsVisible)
            {
                _configuration.ItemsSource = Enumerable.Range(1, document.TextConfigurationCount)
                    .Select(i => $"{UiLocalization.Text("配置")} {i}/{document.TextConfigurationCount}").ToArray();
                _configuration.SelectedIndex = document.ActiveTextConfigurationIndex;
            }
            var rows = document.Objects.Select(item => new ObjectRow(item)).ToArray();
            _grid.ItemsSource = rows;
            _grid.SelectedItem = rows.FirstOrDefault(item => item.Id == selected) ?? rows.FirstOrDefault();
            RefreshWorkspace(document, preserveSelection, select);
            _summary.Text = $"{document.Name} · {rows.Length} 个对象 · {document.Wavelengths.Count} 个波长";
        }
        finally { _loading = false; }
        if (keepDraft && _propertiesWindow is not null && _selectedIds.Count > 0) RefreshSelectionSummary();
        else LoadSelection();
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        _sceneCancellation?.Cancel();
        Dispatcher.UIThread.Post(() =>
        {
            if (args.FileSwitched) CloseObjectProperties();
            _meritWindow?.InvalidateSnapshot();
            Refresh(!args.FileSwitched, keepDraft: !args.FileSwitched && args.Revision == _poseEditRevision && args.Revision == _events.Revision);
        });
    }

    private async Task ExportOriginalDesignAsync()
    {
        if (_document?.OriginalDesign is not { } original || TopLevel.GetTopLevel(this) is not Window owner) return;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = UiLocalization.Text("导出原始 ZMX"),
            SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(original.FileName) + "-original.zmx",
            DefaultExtension = "zmx",
            FileTypeChoices = [new FilePickerFileType("ZMX") { Patterns = ["*.zmx"] }]
        });
        if (file?.TryGetLocalPath() is { } path) await original.ExportOriginalAsync(path);
    }

    private async Task ImportStlAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入非序列 STL 网格",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("STL 网格") { Patterns = new[] { "*.stl" } } }
        });
        if (files.Count == 0) return;
        var options = await new NonSequentialStlImportWindow(_service.GetMaterialNames())
            .ShowDialog<NonSequentialMeshImportOptionsDto?>(owner);
        if (options is null) return;
        try
        {
            _summary.Text = "正在解析并验证 STL 网格…";
            var result = await _service.ImportStlAsync(files[0].Path.LocalPath, options);
            Refresh(select: result.ObjectId);
            _summary.Text = $"已导入 {result.Name}：{result.VertexCount} 顶点，{result.TriangleCount} 三角形。{string.Join(" ", result.Warnings)}";
        }
        catch (Exception exception)
        {
            _summary.Text = $"STL 导入失败：{exception.Message}";
        }
    }

    private void CopySelection() => WithSelection(row => { _clipboard = row.ToUpdate(); _pasteCommand.IsEnabled = true; });
    private void SelectAfter(Func<Guid> operation) { var id = operation(); Refresh(select: id); }
    private void WithSelection(Action<ObjectRow> action)
    {
        if (_selectedIds.Count > 1) { _summary.Text = UiLocalization.Text("请选择一个对象执行此操作。"); return; }
        try { if (CurrentSelectionRow() is ObjectRow row) action(row); }
        catch (Exception error) { _summary.Text = error.Message; }
    }
    private Guid? LensMaterialSource()
    {
        var number = I("materialSource"); if (number == 0) return null; var objects = _service.GetDocument().Objects;
        if (number < 1 || number > objects.Count) throw new InvalidDataException("透镜材料引用无效。");
        return objects[number - 1].Id;
    }

    private Guid ArrayTemplate() => TemplateObject("arrayTemplate");

    private Guid TemplateObject(string key)
    {
        var rows = _service.GetDocument().Objects; var number = I(key);
        if (number < 1 || number > rows.Count) throw new InvalidDataException("模板对象编号无效。");
        return rows[number - 1].Id;
    }
    private Core.Backend.Vector3D CoreVector(string key) => new(D(key + "X"), D(key + "Y"), D(key + "Z"));
    private void Vector(string key, string label, NonSequentialVector3 value) { Field(key + "X", label + " X", value.X); Field(key + "Y", label + " Y", value.Y); Field(key + "Z", label + " Z", value.Z); }

    private OpticalSystemDesign.Core.NonSequential.DiodeAxis ReadDiodeAxis(string axis) =>
        new(D(axis + "angle"), D(axis + "angularExp"), I(axis + "count"), D(axis + "spacing"),
            D(axis + "width"), D(axis + "sigma"), D(axis + "spatialExp"));

    private void Field(string key, string label, object value, string? hint = null)
    {
        Control editor;
        if (value is bool boolean)
        {
            editor = new CheckBox { IsChecked = boolean };
        }
        else if (value.GetType().IsEnum)
        {
            var values = Enum.GetValues(value.GetType()).Cast<object>().ToArray();
            var choice = new ComboBox { ItemsSource = values, SelectedItem = value };
            InspectorChoices(choice, InspectorChoiceLabel); editor = choice;
        }
        else if (key is "material" or "before" or "after" or "crystalMaterial")
        {
            var selected = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            var materials = _service.GetMaterialNames()
                .Append(selected)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            editor = UiLocalization.Preserve(new ComboBox
            {
                ItemsSource = materials,
                SelectedItem = materials.FirstOrDefault(item => item.Equals(selected, StringComparison.OrdinalIgnoreCase)),
                MinWidth = 160
            });
            ((ComboBox)editor).ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((item, _) =>
                UiLocalization.Preserve(new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap }));
        }
        else
        {
            editor = new TextBox { Text = Convert.ToString(value, CultureInfo.InvariantCulture), MinWidth = 120 };
            if (key == "samples")
            {
                ((TextBox)editor).TextWrapping = TextWrapping.Wrap;
                editor.MinHeight = 72; editor.MaxHeight = 144;
            }
        }
        editor.Name = "nsc-field-" + key;
        if (key == "objectName" && editor is TextBox name)
        {
            UiLocalization.Preserve(name);
            name.TextWrapping = TextWrapping.Wrap;
            name.MaxHeight = 80;
        }
        if (editor is TextBox && value is double or int) editor.Classes.Add("numeric-text");
        if (key == "lambertian") editor.Name = "nsc-lambertian";
        if (key == "diffuseReflectance") editor.Name = "nsc-diffuse-reflectance";
        if (key.StartsWith("bsdf-", StringComparison.Ordinal)) editor.Name = "nsc-" + key;
        _fields[key] = editor;
        editor.MinWidth = 0;
        if (key == "rayFile")
        {
            UiLocalization.BindLanguage(editor, () => Avalonia.Automation.AutomationProperties.SetName(editor, UiLocalization.Text(label)));
            _parameters.Children.Add(new Border { Tag = key, Child = editor });
            return;
        }
        var row = InspectorLine(label, editor, compactLabel: key == "objectName");
        row.Tag = key;
        if (hint is not null)
        {
            row.RowDefinitions = new RowDefinitions("Auto,Auto");
            var help = new TextBlock { FontSize = DisplayTypography.BodySmall, TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 2, 0, 2) };
            help.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            UiLocalization.BindLanguage(help, () => help.Text = UiLocalization.Text(hint));
            Grid.SetRow(help, 1); Grid.SetColumnSpan(help, 2); row.Children.Add(help);
        }
        (key == "objectName" ? _commonFields : _parameters).Children.Add(row);
    }

    private async Task PickMeasuredBsdfAsync()
    {
        if (_propertiesWindow is not { } owner) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入 BSDF 文件",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("BSDF") { Patterns = ["*.csv", "*.brdf", "*.anisotropicbsdf", "*.bsdf", "*.BSDF", "*.txt", "*.astm"] }]
        });
        if (files.Count > 0) await ImportMeasuredBsdfFromPathAsync(files[0].Path.LocalPath);
    }

    internal async Task<bool> ImportMeasuredBsdfFromPathAsync(string path)
    {
        if (CurrentSelectionRow() is not ObjectRow row) return false;
        try
        {
            var side = (_fields.GetValueOrDefault("bsdfImportSide") as ComboBox)?.SelectedItem as BsdfSideChoice;
            foreach (var key in _bsdfImportText.Keys.ToArray()) _bsdfImportText[key] = S(key);
            double Option(string key) => double.TryParse(_bsdfImportText[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
            if (B("bsdf-speos-white") && !B("bsdf-speos-enhance")) throw new InvalidDataException("显式 White Specular 需要启用镜面锥；文件自带设置会自动读取。");
            _bsdfImportOptions = new(side?.Side ?? BsdfImportSides.Front, Option("bsdf-zemax-wave"), B("bsdf-zemax-radiometric"), Option("bsdf-zemax-ni"), Option("bsdf-zemax-nt"),
                string.IsNullOrWhiteSpace(_bsdfImportText["bsdf-zemax-xyz"]) ? null : _bsdfImportText["bsdf-zemax-xyz"],
                B("bsdf-speos-enhance") ? new(Option("bsdf-speos-angle"), Option("bsdf-speos-height"), B("bsdf-speos-white") ? Option("bsdf-speos-base") : null) : null,
                AstmWavelengthNanometers: string.IsNullOrWhiteSpace(_bsdfImportText["bsdf-zemax-wave"]) ? null : Option("bsdf-zemax-wave"),
                AstmIncidentThetaDegrees: string.IsNullOrWhiteSpace(_bsdfImportText["bsdf-astm-incidence"]) ? null : Option("bsdf-astm-incidence"),
                AstmLogInterpolationScalePerSteradian: B("bsdf-astm-log") ? Option("bsdf-astm-log-scale") : null);
            var data = await _service.ImportMeasuredBsdfAsync(row.Id, path, options: _bsdfImportOptions);
            if (_disposed) return false;
            Refresh(select: row.Id); _summary.Text = $"BSDF：{data.MeasuredData!.Name} · {data.MeasuredData.Points.Count:N0}"; return true;
        }
        catch (Exception exception) { if (!_disposed) _summary.Text = $"BSDF：{exception.Message}"; return false; }
    }

    private sealed record BsdfSideChoice(string Label, BsdfImportSides Side) { public override string ToString() => UiLocalization.Text(Label); }

    private string S(string key)
    {
        if (!_fields.TryGetValue(key, out var value)) throw new KeyNotFoundException(key);
        return value switch
        {
            TextBox text => text.Text?.Trim() ?? string.Empty,
            CheckBox check => (check.IsChecked == true).ToString(CultureInfo.InvariantCulture),
            ComboBox choice => Convert.ToString(choice.SelectedItem, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty,
            _ => throw new InvalidOperationException($"参数“{key}”没有可读取的编辑器。")
        };
    }
    private double D(string key) => double.TryParse(S(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException($"参数“{key}”不是有效数值。");
    private int I(string key) => int.TryParse(S(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException($"参数“{key}”不是有效整数。");
    private bool B(string key) => bool.TryParse(S(key), out var value) ? value : throw new FormatException($"参数“{key}”不是有效布尔值。");
    private T E<T>(string key) where T : struct, Enum => Enum.TryParse<T>(S(key), true, out var value) ? value : throw new FormatException($"参数“{key}”不是有效类型。");
    private NonSequentialVector3 V(string key) => new(D(key + "X"), D(key + "Y"), D(key + "Z"));
    private IReadOnlyList<SourceRadialSample> RadialSamples(string key) => S(key)
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(entry =>
        {
            var parts = entry.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var angle)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var intensity))
            {
                throw new FormatException("径向分布必须使用“角度:相对强度; …”格式。");
            }
            return new SourceRadialSample(angle, intensity);
        }).ToArray();

    private static Button CommandButton(string text) => new() { Content = text, Margin = new Avalonia.Thickness(3, 0), MinHeight = 30 };
    private static TextBlock Label(string text) => new() { Text = text, Margin = new Avalonia.Thickness(5), VerticalAlignment = VerticalAlignment.Center };
    private static Binding TwoWay(string property) => new(property) { Mode = BindingMode.TwoWay };
    private static DataGridTextColumn TextColumn(string header, string property, double width, bool readOnly = false) => new()
    {
        Header = header,
        Binding = property is nameof(ObjectRow.KindName) or nameof(ObjectRow.Role) or nameof(ObjectRow.Summary)
            ? UiLocalization.TranslateBinding(new Binding(property))
            : new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay },
        IsReadOnly = readOnly,
        Width = new DataGridLength(width)
    };

    private sealed record ObjectChoice(Guid? Id, string Label) { public override string ToString() => Label; }

    private sealed class ObjectRow
    {
        private readonly NonSequentialObjectRowDto _dto;
        public ObjectRow(NonSequentialObjectRowDto dto)
        {
            _dto = dto; Id = dto.Id; Number = dto.ObjectNumber; Enabled = dto.Enabled; Visible = dto.Visible; Kind = dto.Kind;
            Name = dto.Name; Role = dto.Role; ReferenceId = dto.ReferenceObjectId; ContainerId = dto.ContainingObjectId;
            X = dto.X; Y = dto.Y; Z = dto.Z; TiltX = dto.TiltXDegrees; TiltY = dto.TiltYDegrees; TiltZ = dto.TiltZDegrees;
            Material = dto.Material; Parameters = dto.Parameters; Summary = dto.ParameterSummary;
        }
        public Guid Id { get; }
        public int Number { get; }
        public bool Enabled { get; set; }
        public bool Visible { get; set; }
        public NonSequentialObjectKind Kind { get; set; }
        public string KindName => Parameters is MeshObjectParameters { Prism: not null } ? "棱镜" : KindLabel(Kind);
        public string Name { get; set; }
        public string Role { get; }
        public Guid? ReferenceId { get; set; }
        public Guid? ContainerId { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double TiltX { get; set; }
        public double TiltY { get; set; }
        public double TiltZ { get; set; }
        public string Material { get; }
        public NonSequentialObjectParameters Parameters { get; set; }
        public NonSequentialSurfaceBsdf? SurfaceBsdf => _dto.SurfaceBsdf;
        public string Summary { get; }
        public NonSequentialObjectUpdateDto ToUpdate() => new(Id, Enabled, Visible, Kind, Name, ReferenceId, ContainerId, X, Y, Z, TiltX, TiltY, TiltZ, Parameters, SurfaceBsdf, _dto.DisplayOpacity, _dto.IntrinsicXyz, _dto.DrawLocalAxes);
    }
}
