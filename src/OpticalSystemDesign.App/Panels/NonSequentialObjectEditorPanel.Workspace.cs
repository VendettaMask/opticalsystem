using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;
using BoxParameters = OpticalSystemDesign.Application.Contracts.BoxParameters;
using CylinderParameters = OpticalSystemDesign.Application.Contracts.CylinderParameters;
using MeshObjectParameters = OpticalSystemDesign.Application.Contracts.MeshObjectParameters;
using NonSequentialObjectKind = OpticalSystemDesign.Application.Contracts.NonSequentialObjectKind;
using PlaneRectangleParameters = OpticalSystemDesign.Application.Contracts.PlaneRectangleParameters;
using SourceParameters = OpticalSystemDesign.Application.Contracts.SourceParameters;
using SphereParameters = OpticalSystemDesign.Application.Contracts.SphereParameters;
using StandardLensParameters = OpticalSystemDesign.Application.Contracts.StandardLensParameters;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private readonly IVisualizationService? _visualization;
    private readonly INonSequentialAnalysisService? _analysis;
    private readonly IOpticalDocumentService? _documents;
    private readonly TreeView _tree = new() { Name = "nsc-tree", SelectionMode = SelectionMode.Multiple, AutoScrollToSelectedItem = true };
    private readonly TextBox _search = new() { Name = "nsc-search", PlaceholderText = "搜索名称、材料或编号…" };
    private readonly TextBlock _treeStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _scope = new() { Name="nsc-display-scope",TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _taskStatus = new() { Name = "nsc-task-status", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _propertyTitle = new() { Text = "对象属性", FontSize = DisplayTypography.CardTitle, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly OpticSceneControl _model = new()
    {
        Name = "nsc-model",
        ViewMode = OpticSceneViewMode.ThreeDimensional,
        RenderMode = OpticSceneRenderMode.Transparent,
        FitObjectBounds = true,
        AllowAlternatePan = true,
        IncludeRayPathsInObjectFit=true,
        RayColorMode=OpticSceneRayColorMode.Wavelength,
        ShowRays = true
    };
    private readonly HashSet<Guid> _selectedIds = [];
    private readonly HashSet<string> _expandedNodes = ["structure", "optical", "simulation", "sets"];
    private readonly Dictionary<string, TreeViewItem> _treeItems = [];
    private readonly Dictionary<string, ToggleButton> _navigationButtons = [];
    private readonly Dictionary<string, Control> _batchFields = [];
    private readonly HashSet<string> _batchDirty = [];
    private StackPanel _singleCommon = null!;
    private readonly Dictionary<string, bool> _propertySectionExpansion = [];
    private ToggleButton _modelTab = null!, _tableTab = null!;
    private NonSequentialDocumentDto? _document;
    private NavigationNode? _navigationRoot;
    private SceneDto? _fullScene;
    private HashSet<Guid>? _isolatedIds;
    private CancellationTokenSource? _sceneCancellation;
    private int _preparingLayoutSessions;
    private int _displayBranchLimit = 800;
    private string _navigation = "structure";
    private bool _synchronizingSelection;
    private bool _tableSelectionPending;
    internal Task SceneRefresh { get; private set; } = Task.CompletedTask;
    internal IReadOnlySet<Guid> SelectedObjectIds => _selectedIds;
    internal int MaterializedNodeCount => _treeItems.Count;

    private Control BuildWorkspace()
    {
        var workspace = new Grid { Name = "nsc-workspace", ColumnDefinitions = new ColumnDefinitions("300,5,*") };
        workspace.ColumnDefinitions[0].MinWidth = 180;
        workspace.ColumnDefinitions[2].MinWidth = 220;
        workspace.Children.Add(BuildNavigator());
        var split = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(split, 1); workspace.Children.Add(split);
        var center = BuildModelArea(); Grid.SetColumn(center, 2); workspace.Children.Add(center);
        ConfigurePropertyCommands();
        _model.ObjectPicked += (_, e) =>
        {
            if (_document?.Objects.FirstOrDefault(o => o.ObjectNumber == e.Number) is not { } row) return;
            var ids = e.Toggle ? _selectedIds.ToHashSet() : new HashSet<Guid>();
            if (!ids.Add(row.Id)) ids.Remove(row.Id);
            SelectObjects(ids);
        };
        return workspace;
    }

    private Control BuildNavigator()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Margin = new Thickness(6, 0) };
        foreach (var (key, label) in new[] { ("structure", "场景结构"), ("optical", "光学"), ("simulation", "仿真") })
        {
            var button = UiLocalization.Preserve(new ToggleButton
            {
                Name = "nsc-nav-" + key,
                IsChecked = key == _navigation,
                FontSize = DisplayTypography.Body
            });
            UiLocalization.BindLanguage(button, () => button.Content = UiLocalization.Text(label));
            button.Click += (_, _) => SetNavigation(key); _navigationButtons[key] = button;
            var tab = WorkspaceTab(button);
            button.Padding = new Thickness(3, 4);
            button.ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) =>
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            Grid.SetColumn(tab, tabs.Children.Count); tabs.Children.Add(tab);
        }
        root.Children.Add(PaneHeader("nsc-navigation-header", tabs));
        var magnifier = Glyph("action-search", 16);
        magnifier.Margin = new Thickness(9, 0, 0, 0);
        _search.InnerLeftContent = magnifier;
        _search.Classes.Add("clearButton");
        _search.Margin = new Thickness(10, 10, 10, 2); Grid.SetRow(_search, 1); root.Children.Add(_search);
        _search.TextChanged += (_, _) => RebuildNavigation();
        _treeStatus.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _treeStatus.FontSize = DisplayTypography.BodySmall; _treeStatus.VerticalAlignment = VerticalAlignment.Center;
        _tree.Margin = new Thickness(4, 0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_tree, ScrollBarVisibility.Disabled);
        Grid.SetRow(_tree, 3); root.Children.Add(_tree);
        _tree.SelectionChanged += (_, _) =>
        {
            if (_synchronizingSelection) return;
            var nodes = _tree.SelectedItems?.OfType<TreeViewItem>().Select(i => i.Tag).OfType<NavigationNode>().ToArray() ?? [];
            var ids = nodes.SelectMany(n => n.SelectionTargets()).Distinct().ToArray();
            if (ids.Length > 0) SelectObjects(ids, false);
            else SelectObjects([], false);
        };
        var organize = new Button { Content = MenuLabel("layers", "整理"), HorizontalAlignment = HorizontalAlignment.Right };
        QuietCommand(organize);
        var group = WorkspaceCommand("layers", "新建分组", async () => await CreateFolderAsync());
        var save = WorkspaceCommand("copy", "保存选择集", async () => await SaveSelectionAsync());
        organize.Flyout = new Flyout { Content = new StackPanel { Spacing = 6, Children = { group, save } } };
        var overview = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0, 5, 2) };
        Grid.SetColumn(organize, 1); overview.Children.Add(_treeStatus); overview.Children.Add(organize);
        Grid.SetRow(overview, 2); root.Children.Add(overview);
        return WorkspaceSurface(root);
    }

    private Grid BuildModelArea()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        _modelTab = new ToggleButton { Name = "nsc-model-tab", Content = "三维模型", IsChecked = _visualization is not null };
        _tableTab = new ToggleButton { Name = "nsc-table-tab", Content = "对象表", IsChecked = _visualization is null };
        _modelTab.IsEnabled = _visualization is not null;
        _modelTab.ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) => new LocalIconLabel("layout-3d", text ?? "", 18));
        _tableTab.ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) => new LocalIconLabel("nonsequential-objects", text ?? "", 18));
        _modelTab.Click += (_, _) => ShowObjectTable(false); _tableTab.Click += (_, _) => ShowObjectTable(true);
        var rays = new CheckBox { Name = "nsc-show-layout-rays", Content = "显示光线", IsChecked = _model.ShowRays };
        rays.IsCheckedChanged += (_, _) =>
        {
            _model.ShowRays = rays.IsChecked == true; _model.InvalidateVisual();
            if (_model.ShowRays && _analysis is not null && _analysis.GetCurrentLayoutSession() is not
                { IsStale: false, State: NonSequentialTraceSessionState.Completed or NonSequentialTraceSessionState.Warning })
                SceneRefresh = RefreshModelAsync();
        };
        var modes = new[] { new WorkspaceChoice<OpticSceneRenderMode>(OpticSceneRenderMode.Solid, "实体"),
            new(OpticSceneRenderMode.Transparent, "透明"), new(OpticSceneRenderMode.Wireframe, "线框") };
        var mode = new ComboBox { ItemsSource = modes, SelectedItem = modes[1], MinWidth = 95 };
        mode.SelectionChanged += (_, _) => { if (mode.SelectedItem is WorkspaceChoice<OpticSceneRenderMode> selected) _model.RenderMode = selected.Value; };
        var presets = new[] { new WorkspaceChoice<OpticSceneViewPreset>(OpticSceneViewPreset.Isometric, "等轴测视图"),
            new(OpticSceneViewPreset.Front, "前视图"), new(OpticSceneViewPreset.Back, "后视图"), new(OpticSceneViewPreset.Left, "左视图"),
            new(OpticSceneViewPreset.Right, "右视图"), new(OpticSceneViewPreset.Top, "俯视图"), new(OpticSceneViewPreset.Bottom, "仰视图") };
        var view = new ComboBox { Name = "nsc-view-preset", ItemsSource = presets, SelectedItem = presets[0], MinWidth = 100 };
        view.SelectionChanged += (_, _) =>
        {
            if (view.SelectedItem is WorkspaceChoice<OpticSceneViewPreset> selected && selected.Value != _model.ActiveViewPreset)
                _model.SetViewPreset(selected.Value);
        };
        _model.ViewOrientationChanged += (_, _) =>
        {
            var preset = _model.ActiveViewPreset;
            view.SelectedItem = presets.FirstOrDefault(item => item.Value == preset);
        };
        var settings = WorkspaceCommand("system-settings", "视图设置", () => { }); settings.Name = "nsc-view-settings";
        QuietCommand(settings);
        var viewSettings = new Flyout();
        var content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10,
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"), RowSpacing = 10
        };
        AddViewSetting(content, 0, "显示方式", mode);
        AddViewSetting(content, 1, "视角", view);
        Grid.SetRow(rays, 2); Grid.SetColumnSpan(rays, 2); content.Children.Add(rays);
        AddViewSetting(content, 3, "光路显示上限", DisplayLimitEditor(viewSettings));
        var prepare = WorkspaceCommand("layout-3d", "准备布局光线", async () => await PrepareLayoutAsync());
        Grid.SetRow(prepare, 4); Grid.SetColumnSpan(prepare, 2); content.Children.Add(prepare);
        viewSettings.Content = content;
        settings.Flyout = viewSettings;
        var pan = new ToggleButton
        {
            Name = "nsc-pan-view", Content = new LocalIconLabel("move", "平移"),
            BorderThickness = new Thickness(0), Padding = new Thickness(8, 5), Margin = new Thickness(2, 0)
        };
        pan.IsCheckedChanged += (_, _) => _model.PanWithLeftButton = pan.IsChecked == true;
        var reset = WorkspaceCommand("action-reset-view", "重置视图", _model.ResetView);
        reset.Name = "nsc-reset-view";
        QuietCommand(reset);
        pan.Bind(IsEnabledProperty, _model.GetObservable(IsVisibleProperty));
        reset.Bind(IsEnabledProperty, _model.GetObservable(IsVisibleProperty));
        UiLocalization.BindLanguage(pan, () =>
        {
            AutomationProperties.SetName(pan, UiLocalization.Text("平移"));
            var help = UiLocalization.Text("开启后左键拖动平移，关闭后左键拖动旋转。也可按住中键、右键或 Shift 加左键拖动平移。");
            AutomationProperties.SetHelpText(pan, help);
            ToolTip.SetTip(pan, help);
        });
        UiLocalization.BindLanguage(reset, () => ToolTip.SetTip(reset, UiLocalization.Text("恢复等轴测视图并居中适应窗口（Home）")));
        var tools = new DockPanel { Margin = new Thickness(6, 0) };
        var tabs = new WrapPanel { Orientation = Orientation.Horizontal, Children = { WorkspaceTab(_modelTab), WorkspaceTab(_tableTab) } };
        tools.Children.Add(tabs);
        tools.SizeChanged += (_, e) => DockPanel.SetDock(tabs, e.NewSize.Width < 610 ? Avalonia.Controls.Dock.Top : Avalonia.Controls.Dock.Left);
        var viewCommands = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                WorkspaceIcon("action-search", "定位", FocusSelection), WorkspaceIcon("layers", "隔离所选", IsolateSelection),
                WorkspaceIcon("action-fit-view", "显示整机", ShowAllObjects), ToolbarDivider(), pan, reset, settings
            }
        };
        viewCommands.Bind(IsVisibleProperty, _model.GetObservable(IsVisibleProperty));
        tools.Children.Add(viewCommands);
        root.Children.Add(PaneHeader("nsc-view-header", tools));
        var views = new Grid { Children = { _model, _grid, BuildEmptyScene() } };
        _grid.IsVisible = _visualization is null; _model.IsVisible = _visualization is not null;
        Grid.SetRow(views, 1); root.Children.Add(views);
        return root;
    }
    private static void PaginateNavigation(NavigationNode root)
    {
        var pending = new Stack<NavigationNode>(); pending.Push(root);
        while (pending.TryPop(out var node))
        {
            foreach (var child in node.Children) pending.Push(child);
            if (node.Children.Count <= 128) continue;
            var children = node.Children.ToArray(); node.Children.Clear();
            for (var i = 0; i < children.Length; i += 128)
                node.Children.Add(new NavigationNode(node.Key + "-page-" + i,
                    UiLocalization.Format("条目 {0}–{1}", i + 1, Math.Min(children.Length, i + 128)), "layers")
                { Children = children.Skip(i).Take(128).ToList(), IsPage = true });
        }
    }

    private static Border WorkspaceSurface(Control content)
    {
        var border = new Border { Child = content, BorderThickness = new Thickness(0, 0, 1, 0) };
        border.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return border;
    }
    private Button WorkspaceCommand(string icon, string text, Action action)
    {
        var button = new Button { Content = new LocalIconLabel(icon, text, 18), MinHeight = UiDensity.StandardControlHeight, Padding = new Thickness(9, 4) };
        UiLocalization.BindLanguage(button, () => AutomationProperties.SetName(button, UiLocalization.Text(text)));
        button.Click += (_, _) => { try { action(); } catch (Exception e) { _summary.Text = e.Message; } };
        return button;
    }
    private Button WorkspaceCommand(string icon, string text, Func<Task> action)
    {
        var button = WorkspaceCommand(icon, text, () => { });
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception e) { if (!_disposed) _summary.Text = e.Message; }
            finally { if (!_disposed) button.IsEnabled = true; }
        };
        return button;
    }
    private static void QuietCommand(Button button)
    {
        button.Background = Brushes.Transparent; button.BorderThickness = new Thickness(0);
        button.Padding = new Thickness(8, 4); button.Margin = new Thickness(0);
        button.MinHeight = UiDensity.StandardControlHeight;
    }
    private static Button QuietIcon(Button button, string icon, string text)
    {
        QuietCommand(button); button.Content = Glyph(icon);
        button.Padding = new Thickness(6, 4);
        button.MinWidth = 32;
        UiLocalization.BindLanguage(button, () =>
        { ToolTip.SetTip(button, UiLocalization.Text(text)); AutomationProperties.SetName(button, UiLocalization.Text(text)); });
        return button;
    }
    private Button WorkspaceIcon(string icon, string text, Action action) => QuietIcon(WorkspaceCommand(icon, text, action), icon, text);
    private static Border ToolbarDivider()
    {
        var divider = new Border { Width = 1, Height = 20, Margin = new Thickness(6, 3) };
        divider.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border); return divider;
    }
    private TextBox DisplayLimitEditor(Flyout flyout)
    {
        const int maximum = NonSequentialBranchDisplaySample.MaximumCapacity;
        var editor = new TextBox
        {
            Name = "nsc-display-branches", MinWidth = 110, Classes = { ProductFonts.NumericClass },
            Text = _displayBranchLimit.ToString(CultureInfo.InvariantCulture)
        };
        UiLocalization.BindLanguage(editor, () =>
        {
            AutomationProperties.SetName(editor, UiLocalization.Text("光路显示上限"));
            var help = $"1–{maximum} · " + UiLocalization.Text("只调整画面中的代表光路数量，完整追迹与探测器结果保持不变。");
            AutomationProperties.SetHelpText(editor, help);
            ToolTip.SetTip(editor, help);
        });

        void Commit(bool closing = false)
        {
            if (!int.TryParse(editor.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
                || count is < 1 or > maximum)
            {
                if (!closing)
                {
                    DataValidationErrors.SetErrors(editor, new[] { UiLocalization.Text("请输入有效整数。") + $" (1–{maximum})" });
                    return;
                }
                count = _displayBranchLimit;
            }
            DataValidationErrors.SetErrors(editor, null);
            editor.Text = count.ToString(CultureInfo.InvariantCulture);
            if (count == _displayBranchLimit || _disposed) return;
            _displayBranchLimit = count;
            SceneRefresh = RefreshModelAsync(prepareLayout: false);
        }
        editor.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Commit();
        };
        editor.LostFocus += (_, _) => Commit();
        flyout.Closed += (_, _) => Commit(closing: true);
        return editor;
    }

    private static void AddViewSetting(Grid grid, int row, string label, Control editor)
    {
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        caption.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        Grid.SetRow(caption, row); grid.Children.Add(caption);
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(editor, row); Grid.SetColumn(editor, 1); grid.Children.Add(editor);
    }
    private static Grid InspectorLine(string label, Control editor, bool compactLabel = false)
    {
        editor.MinWidth = 0;
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.42, GridUnitType.Star)) { MaxWidth = compactLabel ? 82 : 112 });
        row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.58, GridUnitType.Star)));
        UiLocalization.BindLanguage(editor, () => AutomationProperties.SetName(editor, UiLocalization.Text(label)));
        if (editor is CheckBox check)
        {
            var caption = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(caption, () => caption.Text = UiLocalization.Text(label));
            check.Content = caption;
            Grid.SetColumnSpan(check, 2); row.Children.Add(check);
        }
        else
        {
            var caption = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            caption.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            UiLocalization.BindLanguage(caption, () => caption.Text = UiLocalization.Text(label));
            row.Children.Add(caption); Grid.SetColumn(editor, 1); row.Children.Add(editor);
        }
        return row;
    }
    private Expander PropertySection(string key, string title, Control content, bool expanded = true, Func<string>? header = null)
    {
        var section = new Expander
        {
            Name = "nsc-section-" + key,
            HeaderTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }),
            Padding = new Thickness(10, 8),
            IsExpanded = _propertySectionExpansion.GetValueOrDefault(key, expanded),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = content
        };
        UiLocalization.BindLanguage(section, () => section.Header = header?.Invoke() ?? UiLocalization.Text(title));
        section.PropertyChanged += (_, args) =>
        { if (args.Property == Expander.IsExpandedProperty) _propertySectionExpansion[key] = section.IsExpanded; };
        return section;
    }
    private void GroupPlacementFields()
    {
        var enabled = _fields["objectEnabled"];
        if (enabled.Parent is Grid enabledRow)
        { _parameters.Children.Remove(enabledRow); enabledRow.Children.Remove(enabled); }
        ((CheckBox)enabled).Content = UiLocalization.Text("参与追迹");
        _visible.Content = UiLocalization.Text("显示");
        if (_visible.Parent is Panel oldParent) oldParent.Children.Remove(_visible);
        _commonFields.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 14, Children = { _visible, enabled } });
        var pose = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), ColumnSpacing = 8, RowSpacing = 4 };
        foreach (var (column, label) in new[] { (1, "位置 (mm)"), (2, "倾斜 (°)") })
        {
            var heading = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            heading.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            UiLocalization.BindLanguage(heading, () => heading.Text = UiLocalization.Text(label));
            Grid.SetColumn(heading, column); pose.Children.Add(heading);
        }
        for (var i = 0; i < 3; i++)
        {
            var axis = new[] { "X", "Y", "Z" }[i];
            var position = _fields["object" + axis]; var tilt = _fields["objectTilt" + axis];
            foreach (var control in new[] { position, tilt })
            {
                var old = (Grid)control.Parent!; _parameters.Children.Remove(old); old.Children.Remove(control); control.MinWidth = 0;
            }
            var axisText = new TextBlock { Text = axis, VerticalAlignment = VerticalAlignment.Center };
            axisText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            Grid.SetRow(axisText, i + 1); pose.Children.Add(axisText);
            Grid.SetColumn(position, 1); Grid.SetRow(position, i + 1); pose.Children.Add(position);
            Grid.SetColumn(tilt, 2); Grid.SetRow(tilt, i + 1); pose.Children.Add(tilt);
        }
        _parameters.Children.Add(PropertySection("placement", "位置与倾斜", pose));
    }
    private void GroupSourceFields(int start)
    {
        var children = _parameters.Children.Skip(start).ToArray();
        foreach (var child in children) _parameters.Children.Remove(child);
        var basic = new StackPanel { Spacing = 6 };
        var geometry = new StackPanel { Spacing = 6 };
        var angular = new StackPanel { Spacing = 6 };
        var physics = new StackPanel { Spacing = 6 };
        foreach (var child in children)
        {
            var group = (child.Tag as string) switch
            {
                "power" or "wavelength" or "layout" or "analysis" => basic,
                "unpolarized" or "jx" or "jy" or "px" or "py" or "polAxis" or "coherenceGroup" or "sourcePhase" or "coherenceLength" => physics,
                "angularDistribution" or "sourceDistance" or "cosineExponent" or "gaussianX" or "gaussianY" or "sourceX" or "sourceY" or "minimumXHalfWidth" or "minimumYHalfWidth" => angular,
                _ => geometry
            };
            group.Children.Add(child);
        }
        _parameters.Children.Add(PropertySection("source", "光源参数", basic));
        if (geometry.Children.Count > 0) _parameters.Children.Add(PropertySection("source-geometry", "光源几何", geometry));
        if (angular.Children.Count > 0) _parameters.Children.Add(PropertySection("source-angular", "角度分布", angular, expanded: false));
        _parameters.Children.Add(PropertySection("source-physics", "偏振与相干", physics, expanded: false));
    }
    private void TableSelectionChanged()
    {
        if (_loading || _synchronizingSelection || !_grid.IsVisible || _tableSelectionPending) return;
        SelectObjects(_grid.SelectedItems.OfType<ObjectRow>().Select(o => o.Id).ToArray());
    }
    private ObjectRow? CurrentSelectionRow() => (_grid.ItemsSource as IEnumerable<ObjectRow> ?? [])
        .FirstOrDefault(row => _selectedIds.Contains(row.Id));
    internal void SelectObjects(IEnumerable<Guid> ids, bool updateTree = true)
    {
        if (_document is null || _synchronizingSelection) return;
        var valid = _document.Objects.Select(o => o.Id).ToHashSet();
        var requested = ids.Where(valid.Contains).ToArray();
        var selectionChanged = !_selectedIds.SetEquals(requested);
        _synchronizingSelection = true;
        try
        {
            _selectedIds.Clear(); _selectedIds.UnionWith(requested);
            SyncTableSelection();
            if (updateTree)
            {
                _tree.SelectedItems?.Clear();
                if (_navigationRoot is not null)
                    foreach (var id in _selectedIds)
                        if (FindObjectItem(_navigationRoot, id) is { } item) _tree.SelectedItems?.Add(item);
            }
            var numbers = _document.Objects.Where(o => _selectedIds.Contains(o.Id)).Select(o => o.ObjectNumber).ToHashSet();
            _model.HighlightedObjectNumbers = numbers;
            _model.HighlightedSurfaceNumber = numbers.Count == 1 ? numbers.First() : null;
            _model.InvalidateVisual();
        }
        finally { _synchronizingSelection = false; }
        // Filtering or rebuilding the tree must not discard edits to the same selection.
        // Refresh() reloads the inspector separately when the document changes.
        if (selectionChanged || requested.Length == 0) LoadSelection();
    }
    internal void ShowObjectTable(bool visible)
    {
        RestoreTableSelectionAfterLayout();
        _grid.IsVisible = visible; _model.IsVisible = !visible; _modelTab.IsChecked = !visible; _tableTab.IsChecked = visible;
        _emptyScene.IsVisible = !visible && _document?.Objects.Count == 0;
        if (!visible && _model.ShowRays && _analysis is not null && _analysis.GetCurrentLayoutSession() is not
            { IsStale: false, State: NonSequentialTraceSessionState.Completed or NonSequentialTraceSessionState.Warning })
            SceneRefresh = RefreshModelAsync();
    }
    private void SyncTableSelection()
    {
        _grid.SelectedItems.Clear();
        foreach (var row in (_grid.ItemsSource as IEnumerable<ObjectRow> ?? []).Where(o => _selectedIds.Contains(o.Id))) _grid.SelectedItems.Add(row);
        if (_grid.SelectedItems.Count > 0) _grid.ScrollIntoView(_grid.SelectedItems[0], null);
    }
    private void RestoreTableSelectionAfterLayout()
    {
        if (_tableSelectionPending) return;
        _tableSelectionPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            // The grid can select its first row during layout. Restore the latest selection
            // without rebuilding the inspector or overwriting a newer pick and its draft.
            try { SyncTableSelection(); }
            finally { _tableSelectionPending = false; }
        }, DispatcherPriority.Background);
    }
    internal void SetNavigation(string key)
    {
        _navigation = key;
        foreach (var (id, button) in _navigationButtons) button.IsChecked = id == key;
        RebuildNavigation();
    }

    private NavigationNode ObjectNode(NonSequentialObjectRowDto row) => ObjectNode(row, "");
    private NavigationNode ObjectNode(NonSequentialObjectRowDto row, string prefix)
    {
        var state = !row.Enabled ? " · " + UiLocalization.Text("不参与追迹") : !row.Visible ? " · " + UiLocalization.Text("隐藏") : "";
        var node = new NavigationNode(prefix + "object-" + row.Id, $"{row.ObjectNumber}  {row.Name}{state}", ObjectStyle(row.Kind, row.Parameters).Icon, row.Id) { Row = row };
        if (row.Parameters is StandardLensParameters)
        {
            node.Children.Add(new(node.Key + "-front", UiLocalization.Text("前表面"), "report-surface-data", row.Id));
            node.Children.Add(new(node.Key + "-back", UiLocalization.Text("后表面"), "report-surface-data", row.Id));
        }
        return node;
    }
    private NavigationNode BuildNavigation()
    {
        var doc = _document!; var organization = doc.Organization ?? NonSequentialOrganization.Empty;
        var root = new NavigationNode(_navigation, doc.Name, "nonsequential-mode");
        if (_navigation == "structure")
        {
            var folders = organization.Folders.ToDictionary(f => f.Id, f => new NavigationNode("folder-" + f.Id, f.Name, "folder") { FolderId = f.Id });
            foreach (var f in organization.Folders) (f.ParentId is { } parent ? folders[parent] : root).Children.Add(folders[f.Id]);
            var objects = doc.Objects.ToDictionary(o => o.Id, ObjectNode);
            var assigned = organization.Folders.SelectMany(f => f.ObjectIds.Select(id => (id, f.Id))).ToDictionary(p => p.id, p => p.Id);
            foreach (var row in doc.Objects)
            {
                var parent = assigned.TryGetValue(row.Id, out var folder) ? folders[folder]
                    : row.ReferenceObjectId is { } reference && objects.TryGetValue(reference, out var referenceNode) ? referenceNode : root;
                parent.Children.Add(objects[row.Id]);
            }
        }
        else if (_navigation == "optical")
        {
            void Group(string key, string label, string icon, IEnumerable<NonSequentialObjectRowDto> rows)
            {
                var group = new NavigationNode(key, UiLocalization.Text(label), icon);
                group.Children.AddRange(rows.Select(ObjectNode)); if (group.Children.Count > 0) root.Children.Add(group);
            }
            Group("sources", "光源", "sun", doc.Objects.Where(o => o.Parameters is SourceParameters));
            var materials = new NavigationNode("materials", UiLocalization.Text("材料"), "materials-library");
            foreach (var g in doc.Objects.Where(o => o.Parameters is not SourceParameters && o.Kind is not (NonSequentialObjectKind.Null or NonSequentialObjectKind.DetectorRectangle or NonSequentialObjectKind.DetectorVolume))
                .GroupBy(o => o.Material).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var material = new NavigationNode("material-" + g.Key, g.Key, "materials-library"); material.Children.AddRange(g.Select(ObjectNode)); materials.Children.Add(material);
            }
            root.Children.Add(materials);
            Group("detectors", "探测器", "detector-view", doc.Objects.Where(o => o.Kind is NonSequentialObjectKind.DetectorRectangle or NonSequentialObjectKind.DetectorVolume));
            Group("references", "坐标参考", "move", doc.Objects.Where(o => o.Kind == NonSequentialObjectKind.Null));
        }
        else
        {
            foreach (var (key, text, icon) in new[] { ("settings", "追迹设置", "system-settings"), ("layout", "布局光线", "layout-3d"),
                ("trace", "光线追迹", "action-run"), ("detectors", "探测器", "detector-view"), ("paths", "光线路径", "ray-path-analysis"), ("design", "优化与公差", "system-settings") })
                root.Children.Add(new NavigationNode("task-" + key, UiLocalization.Text(text), icon) { Command = key });
        }
        var sets = new NavigationNode("sets", UiLocalization.Text("选择集"), "copy");
        foreach (var set in organization.SelectionSets)
        {
            var item = new NavigationNode("set-" + set.Id, set.Name, "layers") { SelectionSetId = set.Id };
            item.Children.AddRange(doc.Objects.Where(o => set.ObjectIds.Contains(o.Id)).Select(o => ObjectNode(o, "set-" + set.Id + "-"))); sets.Children.Add(item);
        }
        if (sets.Children.Count > 0) root.Children.Add(sets);
        PaginateNavigation(root);
        return root;
    }
    private NavigationNode? FilterNode(NavigationNode node, HashSet<Guid> matches)
    {
        if (string.IsNullOrWhiteSpace(_search.Text)) return node;
        var children = node.Children.Select(c => FilterNode(c, matches)).OfType<NavigationNode>().ToList();
        if (!(node.ObjectId is { } id && matches.Contains(id)) && children.Count == 0) return null;
        var filtered = node with { Children = children }; return filtered;
    }
    private void RebuildNavigation()
    {
        if (_document is null) return;
        var query = _search.Text?.Trim() ?? "";
        var matches = _document.Objects.Where(o => query.Length == 0 || o.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || o.Material.Contains(query, StringComparison.OrdinalIgnoreCase) || o.ObjectNumber.ToString(CultureInfo.InvariantCulture) == query).Select(o => o.Id).ToHashSet();
        _synchronizingSelection = true;
        try
        {
            _tree.Items.Clear(); _treeItems.Clear(); _navigationRoot = FilterNode(BuildNavigation(), matches);
            if (_navigationRoot is not null) _tree.Items.Add(CreateTreeItem(_navigationRoot));
            _treeStatus.Text = query.Length == 0 ? UiLocalization.Format("{0} 个对象", _document.Objects.Count)
                : UiLocalization.Format("{0} 个匹配", matches.Count);
        }
        finally { _synchronizingSelection = false; }
        SelectObjects(_selectedIds.ToArray());
    }
    private TreeViewItem CreateTreeItem(NavigationNode node)
    {
        var item = new TreeViewItem
        {
            Tag = node,
            Header = TreeHeader(node),
            IsExpanded = _expandedNodes.Contains(node.Key) || !node.IsPage && !string.IsNullOrWhiteSpace(_search.Text),
            Padding = new Thickness(0, 3, 6, 3)
        };
        AutomationProperties.SetAutomationId(item, "nsc-node-" + node.Key);
        AutomationProperties.SetName(item, node.Label);
        _treeItems[node.Key] = item;
        void Populate()
        {
            if (item.Items.Count == 1 && item.Items[0] is string)
            { item.Items.Clear(); foreach (var child in node.Children) item.Items.Add(CreateTreeItem(child)); }
        }
        if (node.Children.Count > 0)
        {
            item.Items.Add("…"); if (item.IsExpanded) Populate();
            item.PropertyChanged += (_, e) =>
            {
                if (e.Property != TreeViewItem.IsExpandedProperty) return;
                if (item.IsExpanded) { _expandedNodes.Add(node.Key); Populate(); } else _expandedNodes.Remove(node.Key);
            };
        }
        item.ContextMenu = BuildNodeMenu(node);
        if (node.Command is not null) item.DoubleTapped += (_, e) => { RunTask(node.Command); e.Handled = true; };
        return item;
    }
    private TreeViewItem? FindObjectItem(NavigationNode node, Guid id)
    {
        // Selection sets are aliases; locate the primary structure/optical path first.
        if (node.Key == "sets" || !node.ObjectIds().Contains(id)) return null;
        if (!_treeItems.TryGetValue(node.Key, out var item)) return null;
        if (node.ObjectId == id) return item;
        item.IsExpanded = true;
        foreach (var child in node.Children) if (FindObjectItem(child, id) is { } found) return found;
        return null;
    }

    private ContextMenu BuildNodeMenu(NavigationNode node)
    {
        var menu = new ContextMenu();
        void Command(string text, Action action, bool available=true)
        {
            var item = new MenuItem { Header = text }; item.Click += (_, _) => { try { action(); } catch (Exception e) { _summary.Text = e.Message; } }; menu.Items.Add(item);
            if (!available) ControlAvailability.Set(item,false,Core.NonSequential.NonSequentialStepDisplay.DisplayOnly);
        }
        if (node.Command is { } task) { Command("打开", () => RunTask(task)); return menu; }
        Guid[] Targets() => node.ObjectId is { } id && _selectedIds.Contains(id) ? _selectedIds.ToArray() : node.SelectionTargets().Distinct().ToArray();
        if (node.ObjectId is not null || node.FolderId is not null || node.SelectionSetId is not null)
        {
            menu.Items.Add(PropertiesMenuItem(Targets));
            menu.Items.Add(new Separator());
        }
        Command("定位", () => { SelectObjects(Targets()); FocusSelection(); });
        Command("隔离所选", () => { SelectObjects(Targets()); IsolateSelection(); });
        Command("显示", () => SetFlags(Targets(), visible: true)); Command("隐藏", () => SetFlags(Targets(), visible: false));
        var selected=Targets().ToHashSet();
        Command("参与追迹", () => SetFlags(Targets(), enabled: true),
            _document?.Objects.Any(o=>selected.Contains(o.Id) && o.Parameters is MeshObjectParameters { StepDisplay.CanTrace: false })!=true);
        Command("不参与追迹", () => SetFlags(Targets(), enabled: false));
        var move = new MenuItem { Header = "移到分组" };
        foreach (var folder in (_document?.Organization ?? NonSequentialOrganization.Empty).Folders.Prepend(new(Guid.Empty, UiLocalization.Text("工程根目录"), null, [])))
        {
            var item = new MenuItem { Header = folder.Name };
            item.Click += (_, _) => MoveToFolder(Targets(), folder.Id == Guid.Empty ? null : folder.Id); move.Items.Add(item);
        }
        menu.Items.Add(move);
        if (node.FolderId is { } folderId)
        {
            Command("新建子分组", async () => await CreateFolderAsync(folderId));
            Command("重命名", async () => await RenameOrganizationAsync(folderId, false));
            Command("删除分组", () => DeleteFolder(folderId));
        }
        if (node.SelectionSetId is { } setId)
        {
            Command("重命名", async () => await RenameOrganizationAsync(setId, true));
            Command("删除选择集", () => UpdateOrganization(o => o with { SelectionSets = o.SelectionSets.Where(s => s.Id != setId).ToArray() }));
        }
        return menu;
    }
    private void UpdateOrganization(Func<NonSequentialOrganization, NonSequentialOrganization> change)
    {
        _service.UpdateOrganization(change(_service.GetDocument().Organization ?? NonSequentialOrganization.Empty)); Refresh();
    }
    internal void MoveToFolder(IEnumerable<Guid> ids, Guid? destination)
    {
        var selected = ids.ToHashSet();
        UpdateOrganization(o => o with
        {
            Folders = o.Folders.Select(f => f with
            { ObjectIds = f.ObjectIds.Where(id => !selected.Contains(id)).Concat(f.Id == destination ? selected : []).ToArray() }).ToArray()
        });
    }
    internal Guid AddFolder(string name, Guid? parent = null)
    {
        var id = Guid.NewGuid(); UpdateOrganization(o => o with { Folders = o.Folders.Append(new(id, name, parent, [])).ToArray() }); return id;
    }
    private async Task CreateFolderAsync(Guid? parent = null)
    {
        if (await PromptNameAsync("新建分组", "") is { } name) AddFolder(name, parent);
    }
    internal void SaveSelection(string name)
    {
        if (_selectedIds.Count == 0) return;
        var ids = _selectedIds.ToArray(); UpdateOrganization(o => o with { SelectionSets = o.SelectionSets.Append(new(Guid.NewGuid(), name, ids)).ToArray() });
    }
    private async Task SaveSelectionAsync()
    { if (_selectedIds.Count > 0 && await PromptNameAsync("保存选择集", "") is { } name) SaveSelection(name); }
    private void DeleteFolder(Guid id) => UpdateOrganization(o =>
    {
        var folder = o.Folders.Single(f => f.Id == id);
        return o with { Folders = o.Folders.Where(f => f.Id != id).Select(f => f.ParentId == id ? f with { ParentId = folder.ParentId } : f).ToArray() };
    });
    private async Task RenameOrganizationAsync(Guid id, bool selectionSet)
    {
        var o = _service.GetDocument().Organization!;
        var old = selectionSet ? o.SelectionSets.Single(s => s.Id == id).Name : o.Folders.Single(f => f.Id == id).Name;
        if (await PromptNameAsync("重命名", old) is not { } name) return;
        UpdateOrganization(o => selectionSet ? o with { SelectionSets = o.SelectionSets.Select(s => s.Id == id ? s with { Name = name } : s).ToArray() }
            : o with { Folders = o.Folders.Select(f => f.Id == id ? f with { Name = name } : f).ToArray() });
    }
    private async Task<string?> PromptNameAsync(string title, string value)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return null;
        var box = UiLocalization.Preserve(new TextBox { Text = value, MaxLength = 256, Name = "nsc-group-name" });
        var dialog = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var ok = new Button { Content = "确定", IsDefault = true, IsEnabled = !string.IsNullOrWhiteSpace(value) };
        var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += (_, _) => dialog.Close();
        box.TextChanged += (_, _) => ok.IsEnabled = !string.IsNullOrWhiteSpace(box.Text);
        ok.Click += (_, _) => dialog.Close(box.Text?.Trim());
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children = { box, new StackPanel
        { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { ok, cancel } } }
        };
        ThemeChrome.ApplyDialogDecoration(dialog); return await dialog.ShowDialog<string?>(owner);
    }

    private void RefreshWorkspace(NonSequentialDocumentDto document, bool preserve, Guid? select)
    {
        var ids = select is { } id ? new[] { id } : preserve && _selectedIds.Count > 0 ? _selectedIds.ToArray()
            : document.Objects.Take(1).Select(o => o.Id).ToArray();
        _document = document;
        _emptyScene.IsVisible = _model.IsVisible && document.Objects.Count == 0;
        if (TopLevel.GetTopLevel(this) is not null) RestoreTableSelectionAfterLayout();
        if (!preserve) { _isolatedIds = null; _model.ResetView(); _search.Text = ""; }
        if (_isolatedIds is not null) { _isolatedIds.IntersectWith(document.Objects.Select(o => o.Id)); if (_isolatedIds.Count == 0) _isolatedIds = null; }
        _selectedIds.Clear(); _selectedIds.UnionWith(ids); RebuildNavigation();
        UpdateTaskState(); SceneRefresh = RefreshModelAsync();
    }
    private async Task RefreshModelAsync(bool prepareLayout = true)
    {
        _sceneCancellation?.Cancel(); _sceneCancellation?.Dispose();
        var cancel = _sceneCancellation = new CancellationTokenSource();
        _fullScene = null; _model.Scene = null; _model.ClearObjectPicking(); _model.InvalidateVisual();
        if (_visualization is null || _document?.ZemaxSource is not null) return;
        try
        {
            string? layoutWarning = null;
            if (prepareLayout && _model.IsVisible && _model.ShowRays && _analysis is not null
                && _document?.Objects.Any(o => o.Enabled && o.Parameters is SourceParameters) == true)
            {
                // Layout tracing uses the sources' layout counts and its own result session.
                // Keep every replacement request: an older cancelled request must not suppress it.
                Interlocked.Increment(ref _preparingLayoutSessions);
                try
                {
                    _taskStatus.Text = UiLocalization.Text("正在准备布局光线…");
                    await _analysis.PrepareLayoutSessionAsync(cancel.Token);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) { layoutWarning = e.Message; }
                finally { Interlocked.Decrement(ref _preparingLayoutSessions); }
            }
            cancel.Token.ThrowIfCancellationRequested();
            var scene = await _visualization.BuildSceneAsync(new VisualizationRequestDto(SceneDimension.ThreeDimensional,
                NonSequentialDisplayBranchLimit:_displayBranchLimit), cancel.Token);
            if (_disposed || cancel.IsCancellationRequested || scene.SourceRevision != _events.Revision) return;
            _fullScene = scene; ApplyViewFilter();
            UpdateTaskState();
            if (layoutWarning is not null) _summary.Text = layoutWarning;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!_disposed && !cancel.IsCancellationRequested) _summary.Text = e.Message; }
    }
    internal void IsolateSelection()
    {
        if (_selectedIds.Count == 0) return;
        _isolatedIds = _selectedIds.ToHashSet(); ApplyViewFilter(); _model.FitView();
    }
    internal void ShowAllObjects() { _isolatedIds = null; ApplyViewFilter(); _model.FitView(); }
    private void FocusSelection()
    {
        if (!_model.FocusObjects(_document?.Objects.Where(o => _selectedIds.Contains(o.Id)).Select(o => o.ObjectNumber).ToHashSet() ?? []))
            _summary.Text = UiLocalization.Text("所选对象当前不可见。");
    }
    private void ApplyViewFilter()
    {
        if (_fullScene?.ThreeDimensional is not { } scene || _document is null) return;
        var numbers = _isolatedIds is null ? null : _document.Objects.Where(o => _isolatedIds.Contains(o.Id)).Select(o => o.ObjectNumber).ToHashSet();
        var surfaces = numbers is null ? scene.Surfaces : scene.Surfaces.Where(s => numbers.Contains(s.SurfaceNumber)).ToArray();
        var rays = scene.Rays.Where(r => numbers is null || r.Segments.Any(s => s.TargetSurfaceNumber is int n && numbers.Contains(n))).ToArray();
        _model.Scene = _fullScene with { ThreeDimensional = scene with { Surfaces = surfaces, Rays = rays } };
        _model.ClearObjectPicking(); _model.InvalidateVisual();
        UpdateScopeText();
    }
    private void UpdateScopeText()
    {
        if(_document is null)return;
        _scope.Text=_isolatedIds is null?UiLocalization.Format("整机 · {0} 个对象",_document.Objects.Count)
            :UiLocalization.Format("已隔离 {0} 个对象",_isolatedIds.Count);
        if(_isolatedIds is null&&_fullScene?.NonSequentialLayoutResult is {HasResult:true} layout)
            _scope.Text+=" · "+UiLocalization.Format("显示 {0}/{1} 条光路",layout.DisplayedBranchCount,layout.MatchedBranchCount);
    }
    private void SetFlags(IEnumerable<Guid> ids, bool? visible = null, bool? enabled = null)
    {
        var selected = ids.ToHashSet(); var updates = (_grid.ItemsSource as IEnumerable<ObjectRow> ?? []).Where(o => selected.Contains(o.Id))
            .Select(o => o.ToUpdate() with { Visible = visible ?? o.Visible, Enabled = enabled ?? o.Enabled }).ToArray();
        if (updates.Length > 0) _service.UpdateObjects(updates);
    }
    private void AnalysisChanged(object? sender, NonSequentialTraceSessionDto? session)
    {
        // Our own session notifications must not cancel the trace that is preparing this view.
        if (Volatile.Read(ref _preparingLayoutSessions) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || Volatile.Read(ref _preparingLayoutSessions) != 0) return;
            UpdateTaskState(); RebuildNavigation(); SceneRefresh = RefreshModelAsync(prepareLayout: false);
        });
    }
    private void UpdateTaskState()
    {
        if (Volatile.Read(ref _preparingLayoutSessions) != 0)
        {
            _taskStatus.Text = UiLocalization.Text("正在准备布局光线…");
            return;
        }
        var session = _analysis?.GetCurrentSession();
        if (session is null && _analysis?.GetCurrentLayoutSession() is { IsStale: false } layout
            && layout.State is NonSequentialTraceSessionState.Completed or NonSequentialTraceSessionState.Warning)
        {
            _taskStatus.Text = UiLocalization.Format("布局光线：{0} 条分支 · {1} 段；分析尚未运行", layout.BranchCount, layout.SegmentCount);
            return;
        }
        _taskStatus.Text = session is null ? UiLocalization.Text("分析尚未运行")
            : !session.HasTraceSummary ? UiLocalization.Format("{0} 条分支 · 未保存追迹统计 · {1}",
                session.BranchCount, UiLocalization.Text(session.IsStale ? "结果需更新" : "结果可用"))
            : UiLocalization.Format("{0} 条分支 · {1} 段 · {2}", session.BranchCount, session.SegmentCount,
                UiLocalization.Text(session.IsStale ? "结果需更新" : "结果可用"));
    }
    private void RunTask(string key)
    {
        switch (key)
        {
            case "settings": case "trace": OpenTrace(); break;
            case "layout": _ = PrepareLayoutAsync(); break;
            case "detectors": OpenDetectors(); break;
            case "paths": OpenPaths(); break;
            case "design": if (TopLevel.GetTopLevel(this) is Window owner) _ = new NonSequentialDesignWindow(_service).ShowDialog(owner); break;
        }
    }
    private void OpenTrace()
    { if (_analysis is not null && TopLevel.GetTopLevel(this) is Window owner) _ = new NonSequentialTraceControlWindow(_service, _analysis).ShowDialog(owner); }
    private void OpenSceneSettings()
    {
        _openSceneSettings?.Invoke();
    }
    private async Task PrepareLayoutAsync()
    {
        if (_analysis is null) return;
        try { await _analysis.RefreshLayoutSessionAsync(); }
        catch (Exception e) { if (!_disposed) _summary.Text = e.Message; }
    }
    private void OpenDetectors()
    {
        if (_openDetectorViewer is not null) { _openDetectorViewer(); return; }
        if (_analysis is null || TopLevel.GetTopLevel(this) is not Window owner) return;
        var panel = new NonSequentialDetectorViewerPanel(_service, _analysis, _documents);
        var window = new Window { Title = UiLocalization.Text("探测器查看器"), Width = 1100, Height = 760, Content = panel };
        window.Closed += (_, _) => panel.Dispose(); ThemeChrome.ApplyDialogDecoration(window); window.Show(owner);
    }
    private void OpenPaths()
    {
        if (_analysis is null || TopLevel.GetTopLevel(this) is not Window owner) return;
        var session = _analysis.GetCurrentSession();
        if (session is { HasRayDatabase: false })
        {
            _summary.Text = UiLocalization.Text("仅探测器可直接查看和导出结果。追加追迹、路径分析和相机分析需要完整数据库，保存路径可留空。");
            return;
        }
        var path = session?.RayDatabasePath;
        if (string.IsNullOrWhiteSpace(path)) { _summary.Text = UiLocalization.Text("分析尚未运行"); return; }
        new NonSequentialRayDatabaseWindow(_analysis, path, true).Show(owner);
    }

    private void BuildBatchProperties()
    {
        _batchFields.Clear(); _batchDirty.Clear(); _singleCommon.IsVisible = false;
        _propertyTitle.Text = UiLocalization.Format("公共属性 · {0} 个对象", _selectedIds.Count);
        var rows = (_grid.ItemsSource as IEnumerable<ObjectRow> ?? []).Where(o => _selectedIds.Contains(o.Id)).ToArray();
        var flags = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 14 };
        _parameters.Children.Add(flags);
        void Boolean(string key, string label, Func<ObjectRow, bool> read)
        {
            var values = rows.Select(read).Distinct().ToArray();
            var caption = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(caption, () => caption.Text = UiLocalization.Text(label));
            var check = new CheckBox { Content = caption, IsThreeState = true, IsChecked = values.Length == 1 ? values[0] : null, Name = "nsc-batch-" + key };
            var initial = check.IsChecked;
            check.IsCheckedChanged += (_, _) => { if (!_loading) { if (check.IsChecked != initial) _batchDirty.Add(key); else _batchDirty.Remove(key); } }; _batchFields[key] = check; flags.Children.Add(check);
        }
        Boolean("visible", "显示", o => o.Visible); Boolean("enabled", "参与追迹", o => o.Enabled);
        if (rows.Any(o=>o.Parameters is MeshObjectParameters { StepDisplay.CanTrace: false }))
            ControlAvailability.Set(_batchFields["enabled"],false,Core.NonSequential.NonSequentialStepDisplay.DisplayOnly);
        void Text(string key, string label, IEnumerable<string> values)
        {
            var distinct = values.Distinct().ToArray(); var box = UiLocalization.Preserve(new TextBox
            { Name = "nsc-batch-" + key, Text = distinct.Length == 1 ? distinct[0] : "", PlaceholderText = distinct.Length == 1 ? "" : UiLocalization.Text("多个值") });
            if (key != "material") box.Classes.Add("numeric-text");
            UiLocalization.BindLanguage(box, () => box.PlaceholderText = distinct.Length == 1 ? "" : UiLocalization.Text("多个值"));
            var initial = box.Text;
            box.TextChanged += (_, _) => { if (!_loading) { if (box.Text != initial) _batchDirty.Add(key); else _batchDirty.Remove(key); } }; _batchFields[key] = box;
            _parameters.Children.Add(InspectorLine(label, box));
        }
        var placementStart = _parameters.Children.Count;
        foreach (var (key, label, read) in new (string, string, Func<ObjectRow, double>)[]
        { ("x", "X (mm)", o => o.X), ("y", "Y (mm)", o => o.Y), ("z", "Z (mm)", o => o.Z),
            ("tx", "倾斜 X", o => o.TiltX), ("ty", "倾斜 Y", o => o.TiltY), ("tz", "倾斜 Z", o => o.TiltZ) })
            Text(key, label, rows.Select(o => read(o).ToString("G17", CultureInfo.InvariantCulture)));
        AddPropertyGroup("batch-placement", "位置与倾斜", TakePropertyFields(placementStart));
        if (rows.All(o => SupportsMaterial(o.Parameters)))
        {
            var materialStart = _parameters.Children.Count;
            Text("material", "材料", rows.Select(o => o.Material));
            AddPropertyGroup("batch-material", "材料与交互", TakePropertyFields(materialStart));
        }
        _parameters.Children.Add(new TextBlock { Text = UiLocalization.Text("仅应用已修改的字段。位置使用各对象的局部坐标。"), TextWrapping = TextWrapping.Wrap });
    }
    private static bool SupportsMaterial(Application.Contracts.NonSequentialObjectParameters p) => p is StandardLensParameters or SphereParameters or CylinderParameters or BoxParameters or MeshObjectParameters { StepDisplay: null or { CanTrace: true } };
    private static Application.Contracts.NonSequentialObjectParameters WithMaterial(Application.Contracts.NonSequentialObjectParameters p, string material) => p switch
    { StandardLensParameters x => x with { Material = material }, SphereParameters x => x with { Material = material }, CylinderParameters x => x with { Material = material }, BoxParameters x => x with { Material = material }, MeshObjectParameters x => x with { Material = material }, _ => p };
    private void ApplyBatchProperties()
    {
        if (_batchDirty.Count == 0) return;
        try
        {
            double Number(string key, double old) => !_batchDirty.Contains(key) ? old
                : double.TryParse(((TextBox)_batchFields[key]).Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : throw new FormatException(UiLocalization.Text("请输入有效数值。"));
            bool Flag(string key, bool old) => !_batchDirty.Contains(key) ? old : ((CheckBox)_batchFields[key]).IsChecked ?? old;
            var updates = (_grid.ItemsSource as IEnumerable<ObjectRow> ?? []).Where(o => _selectedIds.Contains(o.Id)).Select(o => o.ToUpdate() with
            {
                Visible = Flag("visible", o.Visible),
                Enabled = Flag("enabled", o.Enabled),
                X = Number("x", o.X),
                Y = Number("y", o.Y),
                Z = Number("z", o.Z),
                TiltXDegrees = Number("tx", o.TiltX),
                TiltYDegrees = Number("ty", o.TiltY),
                TiltZDegrees = Number("tz", o.TiltZ),
                Parameters = _batchDirty.Contains("material") ? WithMaterial(o.Parameters, ((TextBox)_batchFields["material"]).Text?.Trim() ?? "") : o.Parameters
            }).ToArray();
            _service.UpdateObjects(updates); Refresh();
        }
        catch (Exception e) { _summary.Text = e.Message; }
    }
    private sealed record NavigationNode(string Key, string Label, string Icon, Guid? ObjectId = null)
    {
        public NonSequentialObjectRowDto? Row { get; init; }
        public List<NavigationNode> Children { get; init; } = [];
        public Guid? FolderId { get; init; }
        public Guid? SelectionSetId { get; init; }
        public string? Command { get; init; }
        public bool IsPage { get; init; }
        // A reference object can own children in the tree. Only folders and sets select a whole branch.
        public IEnumerable<Guid> SelectionTargets() => ObjectId is { } id ? [id] : ObjectIds();
        public IEnumerable<Guid> ObjectIds()
        {
            var pending = new Stack<NavigationNode>(); pending.Push(this);
            while (pending.TryPop(out var node))
            {
                if (node.ObjectId is { } id) yield return id;
                foreach (var child in node.Children) pending.Push(child);
            }
        }
    }
    private sealed record WorkspaceChoice<T>(T Value, string Label)
    { public override string ToString() => UiLocalization.Text(Label); }
    private static string KindLabel(NonSequentialObjectKind kind) => kind switch
    {
        NonSequentialObjectKind.SourceRay => "单光线光源",
        NonSequentialObjectKind.SourcePoint => "点光源",
        NonSequentialObjectKind.SourceRectangle => "矩形面光源",
        NonSequentialObjectKind.SourceGaussian => "高斯光源",
        NonSequentialObjectKind.SourceEllipse => "椭圆面光源",
        NonSequentialObjectKind.SourceDiode => "二极管阵列光源",
        NonSequentialObjectKind.SourceFile => "文件光源",
        NonSequentialObjectKind.SourceFilament => "螺旋灯丝光源",
        NonSequentialObjectKind.SourceTwoAngle => "双角度光源",
        NonSequentialObjectKind.SourceRadial => "径向光源",
        NonSequentialObjectKind.SourceVolumeRectangle => "矩形体光源",
        NonSequentialObjectKind.SourceVolumeEllipse => "椭球体光源",
        NonSequentialObjectKind.SourceVolumeCylinder => "圆柱体光源",
        NonSequentialObjectKind.PlaneRectangle => "矩形平面",
        NonSequentialObjectKind.Sphere => "球体",
        NonSequentialObjectKind.Cylinder => "圆柱体",
        NonSequentialObjectKind.Box => "盒体",
        NonSequentialObjectKind.StandardLens => "标准透镜",
        NonSequentialObjectKind.Mesh => "网格",
        NonSequentialObjectKind.DetectorRectangle => "矩形探测器",
        NonSequentialObjectKind.DetectorVolume => "体素探测器",
        NonSequentialObjectKind.Null => "坐标参考",
        NonSequentialObjectKind.OpticalAssembly => "光学组件",
        NonSequentialObjectKind.TorusSurface => "圆环面",
        NonSequentialObjectKind.SweptObject => "扫掠体",
        NonSequentialObjectKind.ConeShell => "锥形薄壳",
        NonSequentialObjectKind.MemsMirror => "MEMS 微镜阵列",
        NonSequentialObjectKind.LensArray => "透镜阵列",
        NonSequentialObjectKind.BooleanSolid => "组合实体",
        NonSequentialObjectKind.ConicSurface => "圆锥曲面",
        NonSequentialObjectKind.CylindricalSurface => "柱面薄壳",
        NonSequentialObjectKind.FreeformZ => "旋转自由曲面",
        NonSequentialObjectKind.RectangularLensletArray => "矩形微透镜阵列",
        _ => kind.ToString()
    };
}
