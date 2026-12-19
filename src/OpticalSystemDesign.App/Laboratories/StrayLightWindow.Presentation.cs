using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.StrayLight;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightWindow
{
    private readonly TextBlock _document = Info("stray-document");
    private readonly TextBlock _dimensions = Info("stray-dimensions");
    private string _dimensionDetails = "", _direction = "";
    private readonly TextBlock _verification = Info("stray-verification");
    private readonly DataGrid _openings = Table("stray-openings");
    private readonly Button _locate = new() { Name = "stray-locate", Content = "放大光阑", IsEnabled = false };
    private readonly Button _fit = new() { Name = "stray-fit", Content = "适应窗口", IsEnabled = false };
    private readonly TextBlock _empty = Info("stray-empty");
    private readonly LocalIcon _condition = Glyph("information-note");
    private IDisposable? _conditionColor;
    private (string Message, string? Detail, string Suffix) _statusParts = ("", null, "");

    private void SetStatus(string message, string? detail = null, string suffix = "")
    {
        _statusParts = (message, detail, suffix);
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var (message, detail, suffix) = _statusParts;
        _status.Text = Text(message) + (string.IsNullOrEmpty(detail) ? "" : " " + Text(detail)) + suffix;
    }

    private sealed record PartRow(string Name, SectionPartColors.Swatch Colors, string Support,
        double Z0, double Z1, double MinId, double MaxOd, int Blocked);

    private void AddPartColumn()
    {
        var column = new DataGridTemplateColumn
        {
            Width = DataGridLength.Auto,
            IsReadOnly = true,
            ClipboardContentBinding = new Binding(nameof(PartRow.Name)),
            CellTemplate = new FuncDataTemplate<PartRow>((_, _) =>
            {
                var chip = new Border
                {
                    Name = "stray-swatch",
                    Width = 12,
                    Height = 12,
                    BorderThickness = new(1),
                    CornerRadius = new(2),
                    VerticalAlignment = VerticalAlignment.Center
                };
                void Repaint()
                {
                    if (chip.DataContext is not PartRow row) return;
                    var paint = row.Colors.For(ThemeRegistry.IsDarkVisual(chip.ActualThemeVariant));
                    chip.Background = paint.Fill;
                    chip.BorderBrush = paint.Ink;
                }
                chip.DataContextChanged += (_, _) => Repaint();
                chip.ActualThemeVariantChanged += (_, _) => Repaint();
                var name = Preserve(new TextBlock { VerticalAlignment = VerticalAlignment.Center });
                name.Bind(TextBlock.TextProperty, new Binding(nameof(PartRow.Name)));
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(8, 0), Children = { chip, name } };
            })
        };
        BindLanguage(column, () => column.Header = Text("零件"));
        _parts.Columns.Add(column);
    }

    private void BuildSettings()
    {
        void Group(string name, string title, string glyph, bool expanded, params Control[] fields)
        {
            var body = new StackPanel { Spacing = 8 };
            foreach (var field in fields) body.Children.Add(field);
            _inputs.Children.Add(new Expander
            {
                Name = "stray-group-" + name,
                Header = LaboratoryPresentation.Heading(title, glyph),
                Content = body,
                Padding = new(12),
                IsExpanded = expanded,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            });
        }

        Group("assembly", "镜头与装配", "optical-system", true, _source, _loading,
            Field("margin", "通光余量 (mm)", "0.1"), _fitRays, _bareGlass);
        Group("stop", "机械光阑与挡光环", "system-aperture", true, _stopStyle,
            Field("iris", "开口直径占全开 (%)", "75"), Field("diaphragm", "光阑片厚度 (mm)", "0.2"), _gapBaffles);
        Group("fit", "镜筒尺寸与配合", "settings-general", false,
            Field("wall", "基准壁厚 (mm)", "2"), Field("gap", "单边配合间隙 (mm)", "0.025"),
            Field("land", "副本安装边 (mm)", "0.35"), Field("edge", "最小单片边厚 (mm)", "0.2"),
            Field("web", "最小隔圈实体厚度 (mm)", "0.2"), Field("ring", "压圈最小厚度 (mm)", "1.5"));
        Group("finish", "遮光罩与表面", "layout-2d", false,
            Field("hood", "遮光罩长 (mm)", "0"), Field("baffles", "罩内挡光环数", "2"), _finish,
            Field("rho", "漫反射率 (0–1)", "0.04"));
        Group("scan", "外部平行光扫描", "ray-path-analysis", false,
            Field("fov", "有效半视场 (°)", ""), Field("start", "起始 θ (°)", "0"),
            Field("end", "终止 θ (°)", "30"), Field("step", "步长 θ (°)", "5"),
            Field("phi", "起始 φ (°)", "0"), Field("az", "等分方位数", "1"),
            Field("e", "法向辐照度 (W/m²)", "1"), Field("rays", "每方向光线数", "512"),
            Field("pixels", "每边像素数", "96"), Field("cut", "相对截断阈值", "1e-5"),
            Field("seed", "随机种子", "1"), _refine,
            LaboratoryPresentation.Hint("θ 相对光轴，φ 从 +X 向 +Y。起止角相同可计算单个位置。"));
        _values["iris"].IsEnabled = false;
        _values["fov"].PlaceholderText = "自动";
        foreach (var check in new[] { _bareGlass, _fitRays, _gapBaffles, _refine })
            check.Content = new TextBlock { Text = check.Content?.ToString(), TextWrapping = TextWrapping.Wrap };
    }

    private static LocalIcon Glyph(string icon) => new()
    {
        IconName = icon,
        Width = 16,
        Height = 16,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Command(Button button, string icon)
    {
        string label = button.Content!.ToString()!;
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        BindLanguage(button, () =>
        {
            AutomationProperties.SetName(button, Text(label));
            ToolTip.SetTip(button, Text(label));
        });
        button.MinHeight = UiDensity.StandardControlHeight;
        button.Padding = new(8, 4);
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph(icon), text } };
        return text;
    }

    private static void SingleLine(TextBlock block, TextBlock? tooltip = null)
    {
        block.TextWrapping = TextWrapping.NoWrap;
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        block.VerticalAlignment = VerticalAlignment.Center;
        block.Bind(ToolTip.TipProperty, new Binding(nameof(TextBlock.Text)) { Source = tooltip ?? block });
    }

    private static Border Band(Control child, string surface, Thickness edge)
    {
        var band = new Border { Child = child, BorderThickness = edge, ClipToBounds = true };
        band.BindThemeResource(Border.BackgroundProperty, surface);
        band.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return band;
    }

    private static Control CompactTabs(TabControl tabs, bool main)
    {
        var selector = new ComboBox
        {
            Name = tabs.Name + "-selector",
            IsVisible = false,
            Margin = new(4),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        Panel? headers = null;
        tabs.ItemsPanel = new FuncTemplate<Panel?>(() => headers = new WrapPanel { IsVisible = !selector.IsVisible });
        var view = new Grid { RowDefinitions = new("Auto,*"), Children = { selector, tabs } };
        Grid.SetRow(tabs, 1);
        var items = tabs.Items.Cast<TabItem>().ToArray();
        void Reflow()
        {
            if (view.Bounds.Width <= 0) return;
            var required = items.Sum(item => new FormattedText(item.Header?.ToString() ?? "",
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(item.FontFamily, item.FontStyle, FontWeight.SemiBold), item.FontSize, Brushes.Transparent).Width
                + item.Padding.Left + item.Padding.Right + 4);
            selector.IsVisible = view.Bounds.Width < required;
            if (headers != null) headers.IsVisible = !selector.IsVisible;
        }
        foreach (var item in items)
        {
            item.Classes.Add("lab-tab");
            item.FontSize = main ? DisplayTypography.Body : DisplayTypography.BodySmall;
            item.Padding = main ? new(16, 8) : new(12, 6);
            item.MinHeight = UiDensity.StandardControlHeight;
            var option = new ComboBoxItem();
            option.Bind(ContentControl.ContentProperty, new Binding(nameof(TabItem.Header)) { Source = item });
            selector.Items.Add(option);
            item.PropertyChanged += (_, e) =>
            {
                if (e.Property == TabItem.HeaderProperty || e.Property == FontSizeProperty || e.Property == FontFamilyProperty) Reflow();
            };
        }
        selector.Bind(ComboBox.SelectedIndexProperty, new Binding(nameof(TabControl.SelectedIndex))
        { Source = tabs, Mode = BindingMode.TwoWay });
        view.SizeChanged += (_, _) => Reflow();
        return view;
    }

    private Control BuildWorkspace()
    {
        var caption = new Style(s => s.OfType<Button>().Class("accent").Not(x => x.Class(":disabled"))
            .Descendant().OfType<TextBlock>());
        caption.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(ThemeResourceBindings.TextOnAccent)));
        Styles.Add(caption);
        var symbol = new Style(s => s.OfType<Button>().Class("accent").Not(x => x.Class(":disabled"))
            .Descendant().OfType<LocalIcon>());
        symbol.Setters.Add(new Setter(LocalIcon.StrokeProperty, new DynamicResourceExtension(ThemeResourceBindings.TextOnAccent)));
        Styles.Add(symbol);
        Command(_generate, "alignment-compute");
        Command(_run, "action-run");
        Command(_stop, "action-stop");
        Command(_save, "file-export");
        _stop.Bind(IsVisibleProperty, new Binding(nameof(IsEnabled)) { Source = _stop });
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _generate, _run, _stop } };
        _format.MinWidth = 156;
        _format.MaxWidth = 224;
        var export = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _format, _save } };
        SingleLine(_document);
        _document.FontWeight = FontWeight.SemiBold;
        _document.Margin = new(12, 0);
        var tools = new Grid
        {
            Name = "stray-commands",
            ColumnDefinitions = new("Auto,*,Auto"),
            Margin = new(12, 8),
            ColumnSpacing = 8,
            Children = { commands, _document, export }
        };
        Grid.SetColumn(_document, 1); Grid.SetColumn(export, 2);
        var header = Band(tools, ThemeResourceBindings.RibbonPageBackground, new(0, 0, 0, 1));
        var scroll = LaboratoryPresentation.Scroll(_inputs);
        scroll.Name = "stray-settings";
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        var settings = Band(scroll, ThemeResourceBindings.Surface, new(1));
        var divider = new GridSplitter
        {
            Name = "stray-sidebar-splitter",
            ResizeDirection = GridResizeDirection.Columns,
            Width = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent
        };
        var views = Band(CompactTabs(_tabs, true), ThemeResourceBindings.Surface, new(1));
        var main = new Grid
        {
            Name = "stray-workspace",
            ColumnDefinitions = new("292,8,*"),
            Margin = new(8),
            Children = { settings, divider, views }
        };
        main.ColumnDefinitions[0].MinWidth = 248;
        main.ColumnDefinitions[0].MaxWidth = 440;
        main.ColumnDefinitions[2].MinWidth = 360;
        Grid.SetColumn(divider, 1); Grid.SetColumn(views, 2);
        main.SizeChanged += (_, _) => main.ColumnDefinitions[0].MaxWidth = Math.Clamp(main.Bounds.Width - 388, 248, 440);

        SingleLine(_status);
        _status.FontSize = DisplayTypography.BodySmall;
        _progress.Width = 120;
        var status = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new(12, 4),
            MinHeight = 20,
            Children = { Glyph("information-note"), _status, _progress }
        };
        Grid.SetColumn(_status, 1); Grid.SetColumn(_progress, 2);
        var footer = Band(status, ThemeResourceBindings.StatusBarBackground, new(0, 1, 0, 0));
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { header, main, footer } };
        Grid.SetRow(main, 1); Grid.SetRow(footer, 2);
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && _cancel != null) { _cancel.Cancel(); args.Handled = true; }
        };
        return root;
    }

    private Control BuildSection(TabControl tables)
    {
        Column(_openings, "开口直径占全开 (%)", nameof(IrisCheck.DiameterPercent));
        Column(_openings, "有效光线数", nameof(IrisCheck.Rays));
        Column(_openings, "遮挡样本数", nameof(IrisCheck.Blocked));
        Column(_openings, "无有效光束的视场波长组合", nameof(IrisCheck.MissingBundles));
        Column(_openings, "核对说明", nameof(IrisCheck.Issue));
        _openings.IsVisible = false;
        _verification.Margin = new(12, 8);
        _verification.FontSize = DisplayTypography.BodySmall;
        var notes = LaboratoryPresentation.Scroll(_verification);
        var checks = new Grid { RowDefinitions = new("Auto,*"), Children = { notes, _openings } };
        void LimitNotes() => notes.MaxHeight = _openings.IsVisible ? Math.Max(42, checks.Bounds.Height * .42) : checks.Bounds.Height;
        checks.SizeChanged += (_, _) => LimitNotes();
        _openings.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) LimitNotes();
        };
        Grid.SetRow(_openings, 1);
        tables.Items.Add(new TabItem { Header = "通光核对", Content = checks });
        var tableView = CompactTabs(tables, false);

        var locateText = Command(_locate, "system-aperture");
        var fitText = Command(_fit, "layout-2d");
        _locate.Click += (_, _) =>
        {
            if (Model is not { } model) return;
            var aperture = PrimaryStop(model);
            if (aperture == null) return;
            _section.Inspect(aperture);
            tables.SelectedIndex = 3;
            _apertures.SelectedIndex = model.Diaphragms.ToList().IndexOf(aperture);
            _apertures.ScrollIntoView(_apertures.SelectedItem, null);
        };
        _fit.Click += (_, _) => _section.Fit();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _full, _locate, _fit }
        };
        _full.Margin = new(0, 0, 8, 0);
        SingleLine(_dimensions, _verification);
        _dimensions.SizeChanged += (_, _) => FitDimensions();
        _dimensions.FontSize = DisplayTypography.BodySmall;
        LaboratoryPresentation.Muted(_dimensions);
        var nav = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new(12, 4), ColumnSpacing = 8, Children = { _dimensions, actions } };
        Grid.SetColumn(actions, 1);
        nav.SizeChanged += (_, _) => locateText.IsVisible = fitText.IsVisible = nav.Bounds.Width >= Math.Max(680, FontSize * 52);
        var bar = Band(nav, ThemeResourceBindings.SubtleSurface, new(0, 1, 0, 1));

        var hint = "尺寸单位 mm · 双击支承或光阑行放大 · 滚轮缩放 · 拖动平移 · 双击图复位";
        BindLanguage(_fit, () => ToolTip.SetTip(_fit, Text("适应窗口") + Environment.NewLine + Text(hint)));
        _empty.TextAlignment = TextAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.MaxWidth = 440;
        _empty.Margin = new(16);
        _empty.Bind(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = _status });
        LaboratoryPresentation.Muted(_empty);
        _section.Margin = new(8, 4);
        _section.Focusable = true;
        BindLanguage(_section, () => AutomationProperties.SetName(_section, Text("光机剖面")));
        var canvas = new Grid { Children = { _section, _empty } };

        SingleLine(_summary, _verification);
        _summary.FontSize = DisplayTypography.BodySmall;
        _condition.IsVisible = false;
        var readout = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 8,
            Margin = new(12, 4),
            MinHeight = 20,
            Children = { _condition, _summary }
        };
        Grid.SetColumn(_summary, 1);
        var strip = Band(readout, ThemeResourceBindings.SubtleSurface, new(0, 1, 0, 0));
        strip.Bind(ToolTip.TipProperty, new Binding(nameof(TextBlock.Text)) { Source = _verification });
        var divider = new GridSplitter
        {
            Name = "stray-table-splitter",
            Height = 6,
            ResizeDirection = GridResizeDirection.Rows,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        divider.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Border);
        var viewport = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { bar, canvas, strip } };
        Grid.SetRow(canvas, 1); Grid.SetRow(strip, 2);
        var page = new Grid { Name = "stray-inspection", RowDefinitions = new("2.5*,6,*"), Children = { viewport, divider, tableView } };
        page.RowDefinitions[0].MinHeight = 230;
        page.RowDefinitions[2].MinHeight = 124;
        Grid.SetRow(divider, 1); Grid.SetRow(tableView, 2);
        return page;
    }

    private static Diaphragm? PrimaryStop(Housing model) =>
        model.Diaphragms.FirstOrDefault(d => d.Role == ApertureRole.SystemStop && d.Radius != null)
        ?? model.Diaphragms.FirstOrDefault(d => d.Radius != null);

    private void ClearSection()
    {
        _document.Text = _dimensionDetails = _direction = _dimensions.Text = _verification.Text = _summary.Text = "";
        _openings.ItemsSource = null;
        _openings.IsVisible = _condition.IsVisible = _fit.IsEnabled = _locate.IsEnabled = false;
        _empty.IsVisible = true;
    }

    private void FitDimensions()
    {
        var size = new FormattedText(_dimensionDetails, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(_dimensions.FontFamily), _dimensions.FontSize, Brushes.Transparent);
        _dimensions.Text = size.Width <= _dimensions.Bounds.Width ? _dimensionDetails : _direction;
    }

    private void UpdateSection(Housing m, string direction, string field, string entry)
    {
        _document.Text = m.Lens.Name;
        _direction = Text(direction);
        _dimensionDetails = $"{_direction}    ·    {Text("有效半视场 (°)")}  {field}    ·    {entry}  {2 * m.EntryRadius:G5} mm";
        FitDimensions();
        _empty.IsVisible = false;
        _fit.IsEnabled = true;
        _locate.IsEnabled = PrimaryStop(m) != null;
        _openings.ItemsSource = m.IrisChecks;
        _openings.IsVisible = m.IrisChecks.Count > 0;
        var metrics = new List<string> { $"{Text("顺序光线遮挡")}  {m.BlockedRays} / {m.BundleRays}" };
        if (m.IrisChecks.Count > 0)
            metrics.Add($"{Text("开度抽检（通过 / 总数）")}  {m.IrisChecks.Count(c => c.Complete && c.Blocked == 0)} / {m.IrisChecks.Count}");
        if (m.FlareIssue != null) metrics.Add(Text("扩口校核未完成。"));
        else if (m.FlareReferenceRays > 0) metrics.Add($"{Text("最大径向退让增量")}  {m.FlareRelief:G5} mm");
        bool fallback = m.Settings.StopStyle == StopStyle.FixedFlare && m.Diaphragms.All(d => d.Style != StopStyle.FixedFlare);
        if (fallback) metrics.Add(Text("当前光阑不适合双喇叭口，已保留原有结构。"));
        if (!m.BundleComplete) metrics.Add(Text("成像光束不完整，无法确认全视场通光。"));
        if (_clearance.Length > 0)
            metrics.Add(Text("抽样直达光损失（每角 512 条）") + "  " +
                string.Join("    ", _clearance.Select(c => $"{c.Angle:G4}°  " + (c.Loss is double v ? v.ToString("P2") : Text("无参考光")))));
        if (m.Refit) metrics.Add(Text("副本口径已重估"));
        _summary.Text = string.Join("     ·     ", metrics);
        bool warn = m.BlockedRays > 0 || !m.BundleComplete || fallback || m.FlareIssue != null || m.IrisFitIssue != null ||
            m.IrisChecks.Any(c => !c.Complete || c.Blocked > 0) || _clearance.Any(c => c.Loss is null or > 1e-8);
        _condition.IsVisible = true;
        _conditionColor?.Dispose();
        _conditionColor = _condition.BindThemeResource(LocalIcon.StrokeProperty,
            warn ? ThemeResourceBindings.TextWarning : ThemeResourceBindings.TextAccent);
    }
}
