using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using LayoutRayPattern = OpticalSystemDesign.Application.Contracts.LayoutRayPatternDto;

namespace OpticalSystemDesign.App.Panels;

public enum ViewerPresentationMode
{
    OpticalLayout,
    SolidModel
}

public sealed partial class ViewerPanel : UserControl, IDisposable
{
    private readonly IVisualizationService _visualization;
    private readonly IWorkspaceEventStream _events;
    private readonly IWorkbenchModeService? _modes;
    private readonly INonSequentialAnalysisService? _nonSequentialAnalysis;
    private readonly SurfaceSelectionService _surfaceSelection;
    private readonly SceneDimension _dimension;
    private readonly ViewerPresentationMode _presentationMode;
    private readonly OpticSceneControl _scene;
    private readonly UniformDiagramPage? _diagramPage;
    private Control? _diagramChrome;
    private WrapPanel? _threeDimensionalCommands;
    private readonly List<(OpticSceneViewPreset Preset, MenuItem Item)> _viewPresetItems = new();
    private readonly WrapPanel _glassLegendItems = new() { Orientation = Orientation.Horizontal };
    private readonly Border _glassLegend = new() { Name = "Viewer3DGlassLegend", IsVisible = false };
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _summaryBar;
    private readonly ComboBox _startSurfacePicker = SettingPicker();
    private readonly ComboBox _endSurfacePicker = SettingPicker();
    private readonly ComboBox _wavelengthPicker = SettingPicker();
    private readonly ComboBox _fieldPicker = SettingPicker();
    private readonly ComboBox _colorModePicker = SettingPicker();
    private readonly ComboBox _configurationArrangementPicker = SettingPicker();
    private readonly ComboBox _rayPatternPicker = SettingPicker();
    private readonly ComboBox _scalePicker = SettingPicker();
    private readonly ComboBox _lineWidthPicker = SettingPicker();
    private readonly ComboBox _configurationPicker = new()
    {
        Name = "Viewer2DConfigurationPicker",
        MinWidth = 92,
        Height = UiDensity.StandardControlHeight,
        IsVisible = false,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly NumericUpDown _rayCount = SettingNumber(1, 101, 1, 7);
    private readonly NumericUpDown _yStretch = SettingNumber(0.1m, 10, 0.1m, 1);
    private readonly NumericUpDown _upperPupil = SettingNumber(-1, 1, 0.1m, 1);
    private readonly NumericUpDown _lowerPupil = SettingNumber(-1, 1, 0.1m, -1);
    private readonly CheckBox _suppressFrame = new() { Content = "隐藏底部框架" };
    private readonly CheckBox _rayArrows = new() { Content = "光线箭头" };
    private readonly CheckBox _deleteVignetted = new() { Content = "删除渐晕光线" };
    private readonly CheckBox _marginalAndChiefOnly = new() { Content = "仅边缘和主光线" };
    private readonly CheckBox _autoApply = new() { Content = "自动应用", IsChecked = true };
    private readonly Button _prepareLayoutRays = new()
    {
        ContentTemplate = LocalIconLabel.Template("layout-3d"),
        Content = "准备布局光线",
        MinWidth = 112,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly CheckBox _showStaleLayoutRays = new()
    {
        Content = "查看过期光线",
        IsVisible = false,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _staleLayoutMessage = new()
    {
        FontWeight = FontWeight.SemiBold
    };
    private readonly Border _staleLayoutBanner;
    private CancellationTokenSource? _refreshCancellation;
    private bool _locked;
    private bool _disposed;
    private bool _updatingSettings;
    private int _preparingLayoutSession;
    private int? _configurationIndex;
    private int _refreshGeneration;

    private int DefaultRayCount => _presentationMode == ViewerPresentationMode.SolidModel ? 21 : 7;
    private int DefaultLineWidthIndex => _presentationMode == ViewerPresentationMode.SolidModel ? 0 : 1;
    private bool UsesLayoutCaption => _presentationMode == ViewerPresentationMode.OpticalLayout;
    private bool SupportsConfigurationRows => _dimension == SceneDimension.ThreeDimensional
        && _presentationMode == ViewerPresentationMode.OpticalLayout;

    public ViewerPanel(
        IVisualizationService visualization,
        IWorkspaceEventStream events,
        SurfaceSelectionService surfaceSelection,
        SceneDimension dimension,
        ViewerPresentationMode presentationMode = ViewerPresentationMode.OpticalLayout,
        IWorkbenchModeService? modes = null,
        INonSequentialAnalysisService? nonSequentialAnalysis = null,
        IReadOnlyDictionary<string, string>? layoutSettings = null)
    {
        _visualization = visualization;
        _events = events;
        _modes = modes;
        _nonSequentialAnalysis = nonSequentialAnalysis;
        _surfaceSelection = surfaceSelection;
        _dimension = dimension;
        _presentationMode = presentationMode;
        _configurationPicker.Name = dimension == SceneDimension.TwoDimensional
            ? "Viewer2DConfigurationPicker" : "Viewer3DConfigurationPicker";
        _scene = new OpticSceneControl
        {
            MinHeight = UsesLayoutCaption ? 0
                : presentationMode == ViewerPresentationMode.SolidModel ? 160 : 240,
            ViewMode = dimension == SceneDimension.TwoDimensional
                ? OpticSceneViewMode.TwoDimensional
                : OpticSceneViewMode.ThreeDimensional,
            VisualStyle = presentationMode == ViewerPresentationMode.SolidModel
                ? OpticSceneVisualStyle.SolidModel
                : OpticSceneVisualStyle.OpticalLayout,
            RenderMode = presentationMode == ViewerPresentationMode.SolidModel
                ? OpticSceneRenderMode.Solid : OpticSceneRenderMode.Wireframe,
            HighlightedSurfaceNumber = surfaceSelection.SelectedSurfaceNumber
        };
        _scene.ViewOrientationChanged += OnViewOrientationChanged;
        InitializeImageExport();

        RefreshSelectorOptions(preserveSelection: false);
        _colorModePicker.ItemsSource = new[] { "视场 #", "波长", "结构 #", "波长 #" };
        _colorModePicker.SelectedIndex = 0;
        _configurationArrangementPicker.Name = "ViewerConfigurationArrangement";
        _configurationArrangementPicker.ItemsSource = new[] { "按结构偏移", "分行左对齐" };
        _configurationArrangementPicker.SelectedIndex = 0;
        ToolTip.SetTip(_configurationArrangementPicker, "零偏移按共同坐标叠加；偏移和分行只改变显示，不修改模型。");
        _configurationArrangementPicker.SelectionChanged += (_, _) => ConfigurationDisplayChanged();
        _scalePicker.ItemsSource = new[] { "启用", "关闭" };
        _scalePicker.SelectedIndex = 0;
        _lineWidthPicker.ItemsSource = new[] { "细", "标准", "粗" };
        _lineWidthPicker.SelectedIndex = DefaultLineWidthIndex;
        _rayPatternPicker.ItemsSource = new[] { "环形", "XY 扇形", "X 扇形", "Y 扇形" };
        _rayPatternPicker.SelectedIndex = 0;
        _rayCount.Value = DefaultRayCount;
        _deleteVignetted.IsChecked = true;
        _staleLayoutBanner = new Border
        {
            IsVisible = false,
            Padding = new Thickness(12, 7),
            Margin = new Thickness(12, 54, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _staleLayoutMessage
        };
        ThemeChrome.Apply(
            _staleLayoutBanner,
            ThemeChromeRole.ControlFrame,
            shadow: false,
            borderBrush: false);
        _staleLayoutBanner.BindThemeResource(
            Border.BackgroundProperty,
            ThemeResourceBindings.ErrorSurface);
        _staleLayoutBanner.BindThemeResource(
            Border.BorderBrushProperty,
            ThemeResourceBindings.TextError);
        _staleLayoutMessage.BindThemeResource(
            TextBlock.ForegroundProperty,
            ThemeResourceBindings.TextError);
        _prepareLayoutRays.IsVisible = IsNonSequential3D();
        _prepareLayoutRays.Click += async (_, _) => await PrepareLayoutRaysAsync();
        _showStaleLayoutRays.IsCheckedChanged += (_, _) => QueueRefresh(TimeSpan.Zero);

        var root = new DockPanel();
        _summaryBar = new Border
        {
            BorderThickness = UsesLayoutCaption ? default : new Thickness(0, 1, 0, 0),
            Padding = UsesLayoutCaption ? default : new Thickness(10, 5),
            Child = _summary
        };
        _summaryBar.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        _summaryBar.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        ThemeDrawingSurface.ApplyResources(_summaryBar);
        ThemeDrawingSurface.ApplyResources(_glassLegend);
        DockPanel.SetDock(_summaryBar, Avalonia.Controls.Dock.Bottom);
        var workspace = dimension == SceneDimension.TwoDimensional
            ? Build2DWorkspace()
            : Build3DWorkspace();
        if (UsesLayoutCaption)
        {
            _diagramPage = new UniformDiagramPage(workspace, _summaryBar,
                fitDrawingToViewport: dimension == SceneDimension.TwoDimensional);
        }
        else
        {
            root.Children.Add(_summaryBar);
            root.Children.Add(workspace);
            // The model viewport uses the whole page width. Auto follows the
            // available aspect; the camera still projects geometry uniformly.
            _diagramPage = new UniformDiagramPage(root, new Border(), captionHeight: 0, fillViewportAspect: true,
                background: OpticSceneControl.SolidModelBackgroundBrush);
        }
        Content = BuildDiagramWorkspace();
        if (layoutSettings is { Count: > 0 }) RestoreLayoutSettings(layoutSettings);

        ApplyDisplaySettings();
        _events.Changed += OnWorkspaceChanged;
        if (_nonSequentialAnalysis is not null)
        {
            _nonSequentialAnalysis.LayoutSessionChanged += OnNonSequentialSessionChanged;
        }
        _surfaceSelection.Changed += OnSurfaceSelectionChanged;
        QueueRefresh(TimeSpan.Zero);
    }

    private void RestoreLayoutSettings(IReadOnlyDictionary<string, string> settings)
    {
        _updatingSettings = true;
        try
        {
            RestoreConfigurationDisplaySettings(settings);
            void RestoreSelector(ComboBox picker, string key, bool oneBased = false)
            {
                if (!int.TryParse(settings.GetValueOrDefault(key), out var index)) return;
                SelectValue(picker, oneBased ? index == 0 ? null : index - 1 : index);
            }
            RestoreSelector(_startSurfacePicker, "FirstSurface");
            RestoreSelector(_endSurfacePicker, "LastSurface");
            RestoreSelector(_fieldPicker, "FieldNumber", true);
            RestoreSelector(_wavelengthPicker, "WavelengthNumber", true);
            if (int.TryParse(settings.GetValueOrDefault("RayCount"), out var count)) _rayCount.Value = count;
            if (bool.TryParse(settings.GetValueOrDefault("DeleteVignetted"), out var delete)) _deleteVignetted.IsChecked = delete;
            if (Enum.TryParse<LayoutRayPattern>(settings.GetValueOrDefault("RayPattern"), out var pattern))
                _rayPatternPicker.SelectedIndex = (int)pattern;
            _colorModePicker.SelectedIndex = settings.GetValueOrDefault("ColorMode") switch
            {
                "WaveNumber" => 3,
                "Wavelength" => 1,
                "Configuration" => 2,
                _ => 0
            };
            if (Enum.TryParse<OpticSceneViewPreset>(settings.GetValueOrDefault("ViewPreset"), out var view))
                _scene.SetViewPreset(view);
            void RestoreNumber(NumericUpDown input, string key)
            {
                if (decimal.TryParse(settings.GetValueOrDefault(key), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value)) input.Value = value;
            }
            RestoreNumber(_yStretch, "YStretch"); RestoreNumber(_upperPupil, "UpperPupil"); RestoreNumber(_lowerPupil, "LowerPupil");
            if (int.TryParse(settings.GetValueOrDefault("LineWidth"), out var width) && width is >= 0 and <= 2) _lineWidthPicker.SelectedIndex = width;
            if (bool.TryParse(settings.GetValueOrDefault("ScaleBar"), out var scale)) _scalePicker.SelectedIndex = scale ? 0 : 1;
            if (bool.TryParse(settings.GetValueOrDefault("SuppressFrame"), out var frame)) _suppressFrame.IsChecked = frame;
            if (bool.TryParse(settings.GetValueOrDefault("RayArrows"), out var arrows)) _rayArrows.IsChecked = arrows;
            if (bool.TryParse(settings.GetValueOrDefault("MarginalAndChiefOnly"), out var marginal)) _marginalAndChiefOnly.IsChecked = marginal;
        }
        finally { _updatingSettings = false; }
    }

    private Control BuildDiagramWorkspace()
    {
        var host = new ResponsiveAnalysisPlotHost { Name = "ViewerDiagramScroll", Child = _diagramPage };
        if (_presentationMode == ViewerPresentationMode.SolidModel)
            host.Background = OpticSceneControl.SolidModelBackgroundBrush;
        var viewport = new Grid { ClipToBounds = true, Children = { host } };
        if (_diagramChrome is { } chrome)
            viewport.Children.Add(new DiagramOverlayPresenter(_scene, constrainToViewport: _dimension == SceneDimension.TwoDimensional)
            { Child = chrome, ClipToBounds = true });
        if (_threeDimensionalCommands is not { } commands) return viewport;

        var details = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var views = BuildViewMenu(_presentationMode == ViewerPresentationMode.SolidModel
            ? "SolidModelViewMenu" : "Viewer3DViewMenu");
        var header = new ViewerToolbarLayout
        {
            Name = UsesLayoutCaption ? "Viewer3DHeader" : "SolidModelHeader",
            Margin = new Thickness(6, 2),
            Children = { BuildSettingsOverlay(details, views), commands }
        };
        viewport.Children.Add(new ScrollViewer
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = details
        });
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        var root = new DockPanel { Children = { header, viewport } };
        return root;
    }

    public bool IsLocked
    {
        get => _locked;
        set
        {
            if (_locked == value)
            {
                return;
            }

            _locked = value;
            if (!value)
            {
                QueueRefresh(TimeSpan.Zero);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UpdateImageExportButton();
        _scene.ViewOrientationChanged -= OnViewOrientationChanged;
        _events.Changed -= OnWorkspaceChanged;
        if (_nonSequentialAnalysis is not null)
        {
            _nonSequentialAnalysis.LayoutSessionChanged -= OnNonSequentialSessionChanged;
        }
        _surfaceSelection.Changed -= OnSurfaceSelectionChanged;
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
    }

    private Control Build2DWorkspace()
    {
        var showRays = new CheckBox
        {
            Name = "Viewer2DShowRays",
            Content = "显示光线",
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        showRays.IsCheckedChanged += (_, _) => _scene.ShowRays = showRays.IsChecked == true;

        var reset = CompactButton("action-reset-view", "恢复二维视图的缩放与平移");
        reset.Click += (_, _) => _scene.ResetView();
        var tools = new ViewerToolbarLayout
        {
            VerticalAlignment = VerticalAlignment.Top,
            Children = { BuildSettingsOverlay(), Toolbar(new Control[] { showRays, reset }, HorizontalAlignment.Right) }
        };
        if (UsesLayoutCaption) _diagramChrome = tools;
        return ThemeChrome.WrapWithDecoration(UsesLayoutCaption ? SceneWithOverlay(_scene)
            : SceneWithOverlay(_scene, tools), ThemeChromeRole.Viewport);
    }

    private sealed class ViewerToolbarLayout : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children) child.Measure(availableSize);
            var left = Children[0].DesiredSize;
            var right = Children[1].DesiredSize;
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : left.Width + right.Width;
            return new Size(width, left.Width + right.Width > width
                ? left.Height + right.Height : Math.Max(left.Height, right.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var left = Children[0].DesiredSize;
            var right = Children[1].DesiredSize;
            var stacked = left.Width + right.Width > finalSize.Width;
            Children[0].Arrange(new Rect(0, 0, Math.Min(left.Width, finalSize.Width), left.Height));
            var rightWidth = Math.Min(right.Width, finalSize.Width);
            Children[1].Arrange(new Rect(finalSize.Width - rightWidth, stacked ? left.Height : 0,
                rightWidth, right.Height));
            return finalSize;
        }
    }

    private Control Build3DWorkspace()
    {
        var showRays = new CheckBox
        {
            Name = "Viewer3DShowRays",
            Content = "光线",
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        showRays.IsCheckedChanged += (_, _) => _scene.ShowRays = showRays.IsChecked == true;

        var cutaway = new CheckBox
        {
            Name = "Viewer3DCutaway",
            Content = "切面",
            IsVisible = _presentationMode == ViewerPresentationMode.SolidModel,
            IsChecked = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(cutaway, "显示镜片内部剖面");
        cutaway.IsCheckedChanged += (_, _) => _scene.CutawayEnabled = cutaway.IsChecked == true;

        var renderMode = new ComboBox
        {
            Name = "Viewer3DRenderMode",
            ItemsSource = new[] { "实体", "透明", "线框" },
            IsVisible = _presentationMode == ViewerPresentationMode.SolidModel,
            SelectedIndex = 0,
            MinWidth = 88,
            VerticalAlignment = VerticalAlignment.Center
        };
        renderMode.SelectionChanged += (_, _) =>
        {
            _scene.RenderMode = renderMode.SelectedIndex switch
            {
                1 => OpticSceneRenderMode.Transparent,
                2 => OpticSceneRenderMode.Wireframe,
                _ => OpticSceneRenderMode.Solid
            };
        };

        var sceneContent = SceneWithOverlay(_scene, _staleLayoutBanner);
        _threeDimensionalCommands = new WrapPanel
        {
            ItemSpacing = 6,
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _prepareLayoutRays, _showStaleLayoutRays, cutaway, showRays, renderMode }
        };
        if (UsesLayoutCaption)
            return ThemeChrome.WrapWithDecoration(sceneContent, ThemeChromeRole.Viewport);
        var workspace = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        workspace.Children.Add(sceneContent);
        _glassLegend.Padding = new Thickness(10, 4);
        _glassLegend.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SceneBackground);
        _glassLegend.Child = new ScrollViewer
        {
            MaxHeight = 96,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _glassLegendItems
        };
        AutomationProperties.SetName(_glassLegend, UiLocalization.Text("玻璃材质图例"));
        ToolTip.SetTip(_glassLegend, UiLocalization.Text("颜色用于区分玻璃型号"));
        Grid.SetRow(_glassLegend, 1);
        workspace.Children.Add(_glassLegend);
        return ThemeChrome.WrapWithDecoration(workspace, ThemeChromeRole.Viewport);
    }

    private void UpdateGlassLegend()
    {
        _glassLegendItems.Children.Clear();
        if (_scene.Scene is { Configuration.IncludesAll: true } allScene
            && _scene.RayColorMode == OpticSceneRayColorMode.Configuration)
            _glassLegendItems.Children.Add(PlotCaption.ConfigurationLegend(allScene));
        var entries = _dimension == SceneDimension.ThreeDimensional ? _scene.GlassMaterials : [];
        foreach (var entry in entries)
        {
            var swatch = new Border
            {
                Width = 16,
                Height = 12,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(entry.Color, 0.35),
                BorderBrush = new SolidColorBrush(entry.Color),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = entry.Material,
                MaxWidth = 200,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.PlotText);
            var item = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Margin = new Thickness(0, 3, 18, 3),
                Children = { swatch, label }
            };
            AutomationProperties.SetName(item, entry.Material);
            ToolTip.SetTip(item, entry.Material);
            _glassLegendItems.Children.Add(item);
        }
        _glassLegend.IsVisible = _glassLegendItems.Children.Count > 0;
    }

    private Control BuildSettingsOverlay(Panel? detailsHost = null, DropDownButton? views = null)
    {
        var settingsContent = BuildSettingsContent();
        settingsContent.IsVisible = false;

        var toggle = SettingsPanelChrome.CreateToggleButton();
        toggle.Name = "ViewerSettingsToggle";
        toggle.Click += (_, _) => settingsContent.IsVisible = !settingsContent.IsVisible;

        var synchronize = CompactButton("action-recalculate", "同步并重新生成视图");
        synchronize.Name = "ViewerSynchronizeButton";
        synchronize.BindThemeResource(Button.BackgroundProperty, ThemeResourceBindings.SettingsSurface);
        synchronize.Click += (_, _) =>
        {
            ApplyDisplaySettings();
            QueueRefresh(TimeSpan.Zero);
        };

        Panel header = detailsHost is null
            ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 }
            : new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 3 };
        header.Children.Add(toggle);
        if (views is not null) header.Children.Add(views);
        header.Children.Add(synchronize);
        header.Children.Add(_exportImageButton);
        AutomationProperties.SetName(_configurationPicker, "结构");
        ToolTip.SetTip(_configurationPicker, _dimension == SceneDimension.TwoDimensional
            ? "选择二维图显示的结构" : "选择三维图显示的结构");
        AutomationProperties.SetHelpText(_configurationPicker, _dimension == SceneDimension.TwoDimensional
            ? "仅切换此二维图显示的结构，不改变活动结构。"
            : "仅切换此三维图显示的结构，不改变活动结构。");
        _configurationPicker.SelectionChanged += (_, _) =>
        {
            if (_updatingSettings || _disposed) return;
            _configurationIndex = SelectedValue(_configurationPicker);
            if (_configurationIndex == -1 && (!SupportsConfigurationRows || _configurationArrangementPicker.SelectedIndex == 0))
                _colorModePicker.SelectedIndex = 2;
            ApplyDisplaySettings();
            RefreshSelectorOptions(preserveSelection: true);
            ClearScene();
            QueueRefresh(TimeSpan.Zero);
            ParameterSettingsChanged?.Invoke(this, EventArgs.Empty);
        };
        header.Children.Add(_configurationPicker);
        if (detailsHost is not null)
        {
            var form = SettingsPanelChrome.CreateCard(settingsContent, new Thickness(6), HorizontalAlignment.Left);
            form.Bind(IsVisibleProperty, settingsContent.GetObservable(IsVisibleProperty));
            detailsHost.Children.Add(form);
            detailsHost.Children.Add(_imageExportFeedback);
            header.VerticalAlignment = VerticalAlignment.Center;
            return header;
        }
        var container = new StackPanel { Children = { header, settingsContent, _imageExportFeedback } };
        var card = SettingsPanelChrome.CreateCard(
            container,
            new Thickness(10),
            HorizontalAlignment.Left);
        card.MaxWidth = 520;
        return card;
    }

    private Control BuildSettingsContent()
    {
        var settings = new ViewerSettingsForm(
        [
            Setting("起始面", _startSurfacePicker),
            Setting("波长", _wavelengthPicker),
            Setting("终止面", _endSurfacePicker),
            Setting("视场", _fieldPicker),
            Setting("光线数", _rayCount),
            Setting("颜色显示", _colorModePicker),
            .. ConfigurationSettingsFields(),
            Setting("比例尺", _scalePicker),
            Setting("上光瞳", _upperPupil),
            Setting("Y 拉伸", _yStretch),
            Setting("下光瞳", _lowerPupil),
            Setting("线宽", _lineWidthPicker),
            .. (_dimension == SceneDimension.ThreeDimensional ? new[] { Setting("光线分布", _rayPatternPicker) } : [])
        ])
        {
            Margin = new Thickness(12, 8, 12, 4)
        };

        var checks = new ResponsiveSettingsGrid(
            new Control[] { _suppressFrame, _deleteVignetted, _rayArrows, _marginalAndChiefOnly })
        {
            Margin = new Thickness(12, 2, 12, 8)
        };
        foreach (var check in new[] { _suppressFrame, _deleteVignetted, _rayArrows, _marginalAndChiefOnly })
        {
            check.Margin = new Thickness(0, 4);
        }

        var apply = new Button { ContentTemplate = LocalIconLabel.Template("action-accept"), Content = "应用", MinWidth = 72 };
        apply.Click += (_, _) =>
        {
            ApplyDisplaySettings();
            QueueRefresh(TimeSpan.Zero);
        };
        var reset = new Button { ContentTemplate = LocalIconLabel.Template("action-reset-view"), Content = "重置", MinWidth = 72 };
        reset.Click += (_, _) => ResetSettings();
        var footer = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(12, 8, 12, 10),
            Children = { _autoApply, apply, reset }
        };
        _autoApply.Margin = new Thickness(0, 4, 8, 4);
        apply.Margin = new Thickness(0, 4, 8, 4);
        reset.Margin = new Thickness(0, 4, 8, 4);

        WatchSettingsChanges();
        return new StackPanel
        {
            Children =
            {
                settings,
                ThemeSeparator(),
                checks,
                footer
            }
        };
    }

    private static Border ThemeSeparator()
    {
        var separator = new Border
        {
            Height = 1,
            Margin = new Thickness(12, 4)
        };
        separator.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        return separator;
    }

    private void WatchSettingsChanges()
    {
        foreach (var picker in new[]
                 {
                     _startSurfacePicker,
                     _endSurfacePicker,
                     _wavelengthPicker,
                     _fieldPicker,
                     _colorModePicker,
                     _rayPatternPicker,
                     _scalePicker,
                     _lineWidthPicker
                 })
        {
            picker.SelectionChanged += (_, _) => OnSettingChanged();
        }

        foreach (var number in new[] { _rayCount, _yStretch, _upperPupil, _lowerPupil })
        {
            number.ValueChanged += (_, _) => OnSettingChanged();
        }

        foreach (var checkBox in new[]
                 {
                     _suppressFrame,
                     _rayArrows,
                     _deleteVignetted,
                     _marginalAndChiefOnly
                 })
        {
            checkBox.IsCheckedChanged += (_, _) => OnSettingChanged();
        }
    }

    private void OnSettingChanged()
    {
        if (_updatingSettings)
        {
            return;
        }

        ApplyDisplaySettings();
        ParameterSettingsChanged?.Invoke(this, EventArgs.Empty);
        if (_autoApply.IsChecked == true)
        {
            QueueRefresh(TimeSpan.FromMilliseconds(120));
        }
    }

    private void ApplyDisplaySettings()
    {
        ApplyConfigurationDisplaySettings();
        _scene.RayColorMode = _colorModePicker.SelectedIndex switch
        {
            1 => OpticSceneRayColorMode.Wavelength,
            2 => OpticSceneRayColorMode.Configuration,
            3 => OpticSceneRayColorMode.WaveNumber,
            _ => OpticSceneRayColorMode.Field
        };
        _scene.VerticalStretch = (double)(_yStretch.Value ?? 1);
        _scene.ShowRayArrows = _rayArrows.IsChecked == true;
        var lineWidth = _lineWidthPicker.SelectedIndex switch
        {
            0 => 0.85,
            2 => 1.8,
            _ => 1.25
        };
        _scene.RayLineWidth = _presentationMode == ViewerPresentationMode.SolidModel
            ? _lineWidthPicker.SelectedIndex switch { 0 => 0.7, 2 => 1.5, _ => 1.0 }
            : lineWidth;
        _summaryBar.IsVisible = _suppressFrame.IsChecked != true;
        _scene.ShowScaleBar = _scalePicker.SelectedIndex != 1 && _suppressFrame.IsChecked != true;
        UpdateGlassLegend();
        foreach (var legend in _summaryBar.GetVisualDescendants().OfType<WrapPanel>()
                     .Where(control => control.Name == "ViewerConfigurationLegend"))
            legend.IsVisible = _scene.RayColorMode == OpticSceneRayColorMode.Configuration;
    }

    private VisualizationRequestDto CreateRequest()
    {
        var firstSurface = SelectedValue(_startSurfacePicker);
        var lastSurface = SelectedValue(_endSurfacePicker);
        if (firstSurface.HasValue && lastSurface.HasValue && firstSurface > lastSurface)
        {
            (firstSurface, lastSurface) = (lastSurface, firstSurface);
        }

        var wavelengthIndex = SelectedValue(_wavelengthPicker);
        return new VisualizationRequestDto(
            _dimension,
            firstSurface,
            lastSurface,
            SelectedValue(_fieldPicker),
            wavelengthIndex,
            IncludeAllWavelengths: !wavelengthIndex.HasValue,
            RayCount: (int)(_rayCount.Value ?? DefaultRayCount),
            LowerPupil: (double)(_lowerPupil.Value ?? -1),
            UpperPupil: (double)(_upperPupil.Value ?? 1),
            DeleteVignetted: _deleteVignetted.IsChecked == true,
            MarginalAndChiefOnly: _marginalAndChiefOnly.IsChecked == true,
            IncludeStaleNonSequentialRays: _showStaleLayoutRays.IsChecked == true,
            ConfigurationIndex: _modes?.CurrentMode == OpticalWorkbenchMode.NonSequential || _configurationIndex == -1 ? null : _configurationIndex,
            IncludeAllConfigurations: _modes?.CurrentMode != OpticalWorkbenchMode.NonSequential && _configurationIndex == -1,
            RayPattern: (LayoutRayPattern)_rayPatternPicker.SelectedIndex);
    }

    private void RefreshSelectorOptions(bool preserveSelection)
    {
        var previousStart = preserveSelection ? SelectedValue(_startSurfacePicker) : null;
        var previousEnd = preserveSelection ? SelectedValue(_endSurfacePicker) : null;
        var previousField = preserveSelection ? SelectedValue(_fieldPicker) : null;
        var previousWavelength = preserveSelection ? SelectedValue(_wavelengthPicker) : null;
        var options = _visualization.GetVisualizationOptions();
        if (!preserveSelection || options.ConfigurationCount <= 1
            || _configurationIndex >= options.ConfigurationCount)
            _configurationIndex = null;
        if (_configurationIndex.HasValue)
            options = _visualization.GetVisualizationOptions(_configurationIndex == -1 ? null : _configurationIndex,
                includeAllConfigurations: _configurationIndex == -1);

        var wasUpdatingSettings = _updatingSettings;
        _updatingSettings = true;
        try
        {
            UpdateConfigurationOffsetUnit(options.LensLengthUnit);
            var configurations = Enumerable.Range(0, options.ConfigurationCount)
                .Select(index => new SelectorItem(index, $"{index + 1} / {options.ConfigurationCount}"))
                .Append(new SelectorItem(-1, "所有结构"));
            if (SupportsConfigurationRows) configurations = configurations.Append(new SelectorItem(null, "当前"));
            _configurationPicker.ItemsSource = configurations.ToArray();
            SelectValue(_configurationPicker, SupportsConfigurationRows ? _configurationIndex : _configurationIndex ?? options.ActiveConfigurationIndex);
            _configurationPicker.IsVisible = _modes?.CurrentMode != OpticalWorkbenchMode.NonSequential
                && options.ConfigurationCount > 1;
            var surfaces = options.SurfaceNumbers
                .Select(number => new SelectorItem(number, number.ToString()))
                .ToArray();
            _startSurfacePicker.ItemsSource = surfaces;
            _endSurfacePicker.ItemsSource = surfaces;
            SelectValue(
                _startSurfacePicker,
                previousStart ?? surfaces.FirstOrDefault(item => item.Index > 0)?.Index ?? surfaces.FirstOrDefault()?.Index);
            SelectValue(_endSurfacePicker, previousEnd ?? surfaces.LastOrDefault()?.Index);

            var fields = new[] { new SelectorItem(null, "所有") }
                .Concat(options.Fields.Select(item => new SelectorItem(item.Index, item.Label)))
                .ToArray();
            _fieldPicker.ItemsSource = fields;
            SelectValue(_fieldPicker, preserveSelection && options.Fields.Any(item => item.Index == previousField)
                ? previousField : null);

            var wavelengths = new[] { new SelectorItem(null, "所有") }
                .Concat(options.Wavelengths.Select(item => new SelectorItem(item.Index, item.Label)))
                .ToArray();
            _wavelengthPicker.ItemsSource = wavelengths;
            SelectValue(_wavelengthPicker, preserveSelection && options.Wavelengths.Any(item => item.Index == previousWavelength)
                ? previousWavelength : null);
        }
        finally
        {
            _updatingSettings = wasUpdatingSettings;
        }
    }

    private void ResetSettings()
    {
        _updatingSettings = true;
        try
        {
            RefreshSelectorOptions(preserveSelection: false);
            _rayCount.Value = DefaultRayCount;
            _rayPatternPicker.SelectedIndex = 0;
            _yStretch.Value = 1;
            _upperPupil.Value = 1;
            _lowerPupil.Value = -1;
            _colorModePicker.SelectedIndex = 0;
            _configurationArrangementPicker.SelectedIndex = 0;
            _configurationOffsetX.Value = _configurationOffsetY.Value = _configurationOffsetZ.Value = 0;
            _scalePicker.SelectedIndex = 0;
            _lineWidthPicker.SelectedIndex = DefaultLineWidthIndex;
            _suppressFrame.IsChecked = false;
            _rayArrows.IsChecked = false;
            _deleteVignetted.IsChecked = true;
            _marginalAndChiefOnly.IsChecked = false;
        }
        finally
        {
            _updatingSettings = false;
        }

        ApplyDisplaySettings();
        ParameterSettingsChanged?.Invoke(this, EventArgs.Empty);
        QueueRefresh(TimeSpan.Zero);
    }

    private static readonly (ViewCubeFace Face, string Title, OpticSceneViewPreset Preset)[] ViewPresets =
    [
        (ViewCubeFace.Front, "前视图", OpticSceneViewPreset.Front),
        (ViewCubeFace.Back, "后视图", OpticSceneViewPreset.Back),
        (ViewCubeFace.Left, "左视图", OpticSceneViewPreset.Left),
        (ViewCubeFace.Right, "右视图", OpticSceneViewPreset.Right),
        (ViewCubeFace.Top, "俯视图", OpticSceneViewPreset.Top),
        (ViewCubeFace.Bottom, "仰视图", OpticSceneViewPreset.Bottom),
        (ViewCubeFace.Isometric, "等轴测视图", OpticSceneViewPreset.Isometric)
    ];

    private DropDownButton BuildViewMenu(string name)
    {
        var menu = new MenuFlyout();
        var fit = new MenuItem
        {
            Name = name + "FitView",
            Header = "重新取景",
            Icon = new LocalIcon { IconName = "action-fit-view", Width = 20, Height = 20 }
        };
        fit.Click += (_, _) => _scene.FitView();
        menu.Items.Add(fit);
        foreach (var (face, title, preset) in ViewPresets)
        {
            var item = UiLocalization.Preserve(new MenuItem
            {
                Name = name + preset,
                ToggleType = MenuItemToggleType.Radio,
                Icon = new ViewCubeIcon(face) { Width = 22, Height = 22, EmphasizeFace = true }
            });
            item.Click += (_, _) => _scene.SetViewPreset(preset);
            menu.Opening += (_, _) =>
            {
                item.Header = UiLocalization.Text(title);
                item.IsChecked = _scene.ActiveViewPreset == preset;
            };
            _viewPresetItems.Add((preset, item));
            menu.Items.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            fit.Header = UiLocalization.Text("重新取景");
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                DisplayTypography.Apply(item);
                AutomationProperties.SetName(item, item.Header?.ToString());
            }
            UpdateViewPresetSelection();
        };
        UpdateViewPresetSelection();
        var button = new DropDownButton
        {
            Name = name,
            MinWidth = 0,
            Height = UiDensity.StandardControlHeight,
            Padding = new Thickness(8, 3),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { new ViewCubeIcon(ViewCubeFace.Isometric) { Width = 16, Height = 16,
                    VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "视图", VerticalAlignment = VerticalAlignment.Center } }
            },
            Flyout = menu,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, UiLocalization.Text("视图"));
        ToolTip.SetTip(button, "视图");
        return button;
    }

    private void OnViewOrientationChanged(object? sender, EventArgs args)
    {
        UpdateViewPresetSelection();
        if (!_updatingSettings && !_disposed) ParameterSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateViewPresetSelection()
    {
        foreach (var (preset, item) in _viewPresetItems)
            item.IsChecked = _scene.ActiveViewPreset == preset;
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            if (args.FileSwitched)
            {
                _configurationIndex = null;
                var wasUpdating = _updatingSettings;
                _updatingSettings = true;
                _configurationArrangementPicker.SelectedIndex = 0;
                _configurationOffsetX.Value = _configurationOffsetY.Value = _configurationOffsetZ.Value = 0;
                _refreshCancellation?.Cancel();
                _refreshGeneration++;
                _scene.ResetView();
                _updatingSettings = wasUpdating;
                ClearScene();
            }
            if (args.Category == WorkspaceChangeCategory.NonSequential)
                _showStaleLayoutRays.IsChecked = false;
            RefreshSelectorOptions(preserveSelection: !args.FileSwitched);
            ApplyConfigurationDisplaySettings();
            UpdateImageExportButton();
            if (_locked) return;
            ClearScene();
            QueueRefresh(TimeSpan.FromMilliseconds(120));
        });
    }

    private void ClearScene()
    {
        _scene.Scene = null;
        _isRefreshing = false;
        UpdateImageExportButton();
        UpdateGlassLegend();
        _scene.InvalidateVisual();
        _summary.Text = string.Empty;
        _summaryBar.Child = _summary;
        _layoutCaptionFactory = null;
    }

    private void OnSurfaceSelectionChanged(object? sender, SurfaceSelectionChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => _scene.HighlightedSurfaceNumber = args.SurfaceNumber);
    }

    private void OnNonSequentialSessionChanged(
        object? sender,
        NonSequentialTraceSessionDto? session)
    {
        if (!IsNonSequential3D() || Volatile.Read(ref _preparingLayoutSession) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => QueueRefresh(TimeSpan.Zero));
    }

    private void QueueRefresh(TimeSpan delay)
    {
        if (_disposed || _locked)
        {
            return;
        }

        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = new CancellationTokenSource();
        _isRefreshing = true;
        UpdateImageExportButton();
        _ = RefreshAsync(delay, _refreshCancellation.Token, ++_refreshGeneration);
    }

    private async Task RefreshAsync(TimeSpan delay, CancellationToken cancellationToken, int generation)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            if (IsNonSequential3D() && _nonSequentialAnalysis is not null)
            {
                await EnsureLayoutRaysAsync(cancellationToken);
            }

            var scene = await _visualization.BuildSceneAsync(CreateRequest(), cancellationToken);
            if (cancellationToken.IsCancellationRequested || scene.SourceRevision != _events.Revision)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed || cancellationToken.IsCancellationRequested || generation != _refreshGeneration
                    || scene.SourceRevision != _events.Revision) return;
                _scene.Scene = scene;
                UpdateGlassLegend();
                _scene.InvalidateVisual();
                var nonSequential = scene.ThreeDimensional is { } threeDimensional
                    && threeDimensional.Surfaces.Any(surface =>
                        surface.RenderRole != SceneSurfaceRenderRole.OpticalSurface);
                _prepareLayoutRays.IsVisible = IsNonSequential3D();
                if (nonSequential)
                {
                    UpdateNonSequentialLayoutState(scene.NonSequentialLayoutResult);
                }
                else
                {
                    _staleLayoutBanner.IsVisible = false;
                    _showStaleLayoutRays.IsVisible = false;
                }

                _summary.Text = nonSequential
                    ? $"非序列对象 {scene.ThreeDimensional!.Surfaces.Count}    "
                        + $"显示光线 {scene.ThreeDimensional.Rays.Count}    "
                        + $"Z 范围 {NumericDisplayFormatter.Format(scene.ThreeDimensional.ZMin)} 至 "
                        + $"{NumericDisplayFormatter.Format(scene.ThreeDimensional.ZMax)} mm"
                        + PlotCaption.LayoutStateSummary(scene.NonSequentialLayoutResult)
                    : scene.Configuration is { IncludesAll: true } all
                        ? $"{UiLocalization.Text("所有结构")} ({all.Count})    "
                            + PlotCaption.ConfigurationMetricsSummary(scene)
                        : (scene.Configuration is { Count: > 1 } configuration
                        ? $"{UiLocalization.Text("结构")} {configuration.Number} / {configuration.Count}    " : string.Empty)
                        + $"有效焦距 {NumericDisplayFormatter.Format(scene.Summary.EffectiveFocalLength)} mm    "
                        + $"F 数 {NumericDisplayFormatter.Format(scene.Summary.FNumber)}    "
                        + $"系统总长 {NumericDisplayFormatter.Format(scene.Summary.TotalTrack)} mm";
                if (UsesLayoutCaption)
                {
                    var generatedAt = DateTimeOffset.Now;
                    _layoutCaptionFactory = () => PlotCaption.ForLayoutScene(scene, generatedAt,
                        _scene.RayColorMode == OpticSceneRayColorMode.Configuration);
                    _summaryBar.Child = _layoutCaptionFactory();
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Viewer refresh failed: {exception}");
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed && generation == _refreshGeneration && !cancellationToken.IsCancellationRequested)
                {
                    ClearScene();
                    _summary.Text = $"视图更新失败：{exception.Message}";
                }
            });
        }
        finally
        {
            if (!_disposed)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_disposed || generation != _refreshGeneration) return;
                    _isRefreshing = false;
                    UpdateImageExportButton();
                });
        }
    }

    private async Task PrepareLayoutRaysAsync()
    {
        if (!IsNonSequential3D())
        {
            return;
        }

        _prepareLayoutRays.IsEnabled = false;
        _prepareLayoutRays.Content = "正在准备…";
        try
        {
            await EnsureLayoutRaysAsync(CancellationToken.None, forceRefresh: true);
            _showStaleLayoutRays.IsChecked = false;
            QueueRefresh(TimeSpan.Zero);
        }
        catch (Exception exception)
        {
            _summary.Text = $"布局光线准备失败：{exception.Message}";
        }
        finally
        {
            _prepareLayoutRays.IsEnabled = true;
        }
    }

    private async Task EnsureLayoutRaysAsync(
        CancellationToken cancellationToken,
        bool forceRefresh = false)
    {
        if (!IsNonSequential3D()
            || _nonSequentialAnalysis is null
            || Interlocked.CompareExchange(ref _preparingLayoutSession, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (forceRefresh)
            {
                await _nonSequentialAnalysis.RefreshLayoutSessionAsync(cancellationToken);
            }
            else
            {
                await _nonSequentialAnalysis.PrepareLayoutSessionAsync(cancellationToken);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _preparingLayoutSession, 0);
        }
    }

    private void UpdateNonSequentialLayoutState(NonSequentialLayoutResultDto? result)
    {
        var stale = result is { HasResult: true, IsStale: true };
        _staleLayoutBanner.IsVisible = stale;
        _showStaleLayoutRays.IsVisible = stale;
        _prepareLayoutRays.Content = result switch
        {
            { HasResult: false } => "准备布局光线",
            { IsStale: true } => "重新准备布局光线",
            _ => "更新布局光线"
        };
        if (stale)
        {
            _staleLayoutMessage.Text = result!.RaysLoaded
                ? "警告：正在把过期光线显示在新场景中，仅供对比。"
                : "布局结果已过期，旧光线已隐藏。请重新准备布局光线。";
        }
    }

    private bool IsNonSequential3D() =>
        _dimension == SceneDimension.ThreeDimensional
        && _modes?.CurrentMode == OpticalWorkbenchMode.NonSequential
        && _nonSequentialAnalysis is not null;

    private static Grid SceneWithOverlay(Control scene, params Control[] overlays)
    {
        var grid = new Grid();
        grid.Children.Add(scene);
        foreach (var overlay in overlays)
        {
            grid.Children.Add(overlay);
        }

        return grid;
    }

    private static (Control Label, Control Editor) Setting(string label, Control control)
    {
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        control.VerticalAlignment = VerticalAlignment.Center;
        control.MinWidth = 96;
        AutomationProperties.SetName(control, label);
        control.Margin = new Thickness(0, 2);
        return (new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control);
    }

    private sealed class ViewerSettingsForm : Grid
    {
        private readonly (Control Label, Control Editor)[] _fields;
        private bool _isNarrow;

        public ViewerSettingsForm(IEnumerable<(Control Label, Control Editor)> fields)
        {
            _fields = fields.ToArray();
            foreach (var (label, editor) in _fields)
            {
                Children.Add(label);
                Children.Add(editor);
            }
            ApplyLayout(false);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var narrow = double.IsFinite(availableSize.Width) && availableSize.Width < 400;
            if (narrow != _isNarrow)
            {
                ApplyLayout(narrow);
            }
            return base.MeasureOverride(availableSize);
        }

        private void ApplyLayout(bool narrow)
        {
            _isNarrow = narrow;
            var pairsPerRow = narrow ? 1 : 2;
            ColumnDefinitions = new ColumnDefinitions(narrow ? "Auto,8,*" : "Auto,8,*,16,Auto,8,*");
            RowDefinitions = new RowDefinitions(string.Join(',',
                Enumerable.Repeat("Auto", (_fields.Length + pairsPerRow - 1) / pairsPerRow)));
            for (var index = 0; index < _fields.Length; index++)
            {
                var (label, editor) = _fields[index];
                var column = (index % pairsPerRow) * 4;
                SetColumn(label, column);
                SetColumn(editor, column + 2);
                SetRow(label, index / pairsPerRow);
                SetRow(editor, index / pairsPerRow);
            }
        }
    }

    private static ComboBox SettingPicker()
    {
        var picker = new ComboBox
        {
            MinWidth = 0,
            Height = UiDensity.StandardControlHeight,
            VerticalAlignment = VerticalAlignment.Center
        };
        return picker;
    }

    private static NumericUpDown SettingNumber(
        decimal minimum,
        decimal maximum,
        decimal increment,
        decimal value)
    {
        var input = new NumericUpDown
        {
            MinWidth = 0,
            Height = UiDensity.StandardControlHeight,
            Minimum = minimum,
            Maximum = maximum,
            Increment = increment,
            Value = value,
            ShowButtonSpinner = false
        };
        input.BindThemeResource(NumericUpDown.BackgroundProperty, ThemeResourceBindings.SettingsSurface);
        // Fluent's inner spinner minimum is taller than our compact input. Keep
        // its frame and editor inside the outer control instead of clipping the border.
        input.Styles.Add(new Style(selector => selector.OfType<NumericUpDown>()
            .Template().OfType<ButtonSpinner>().Name("PART_Spinner"))
        {
            Setters = { new Setter(ButtonSpinner.MinHeightProperty, 0d) }
        });
        input.Styles.Add(new Style(selector => selector.OfType<NumericUpDown>()
            .Template().OfType<TextBox>().Name("PART_TextBox"))
        {
            Setters = { new Setter(TextBox.MinHeightProperty, 0d) }
        });
        return input;
    }

    private static int? SelectedValue(ComboBox picker) =>
        (picker.SelectedItem as SelectorItem)?.Index;

    private static void SelectValue(ComboBox picker, int? value)
    {
        picker.SelectedItem = (picker.ItemsSource as IEnumerable<SelectorItem>)?
            .FirstOrDefault(item => item.Index == value);
    }

    private static Border Toolbar(
        IEnumerable<Control> controls,
        HorizontalAlignment horizontalAlignment,
        VerticalAlignment verticalAlignment = VerticalAlignment.Top)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var control in controls)
        {
            panel.Children.Add(control);
        }

        var toolbar = new Border
        {
            HorizontalAlignment = horizontalAlignment,
            VerticalAlignment = verticalAlignment,
            Margin = new Thickness(10),
            Padding = new Thickness(7, 5),
            Child = panel
        };
        SettingsPanelChrome.ApplySurfaceCardStyle(toolbar);
        return toolbar;
    }

    private static Button CompactButton(string iconName, string tooltip)
    {
        var icon = new LocalIcon
        {
            IconName = iconName,
            Width = 18,
            Height = 18
        };
        icon.BindThemeResource(LocalIcon.StrokeProperty, ThemeResourceBindings.MutedText);
        var button = new Button
        {
            Content = icon,
            Width = 36,
            MinWidth = 0,
            Height = UiDensity.StandardControlHeight,
            Padding = new Thickness(0)
        };
        ToolTip.SetTip(button, tooltip);
        return button;
    }

    private sealed record SelectorItem(int? Index, string Label)
    {
        public override string ToString() => Label;
    }
}
