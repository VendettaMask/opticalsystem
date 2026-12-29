using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App;

internal enum OptionsPage { Language, Theme, Font, Folders, Compute, Number, Diagram, Export, AutoSaveInterval }

public sealed partial class DisplaySettingsWindow
{
    private readonly ListBox _navigation = new() { Name = "OptionsNavigation" };
    private readonly ComboBox _compactNavigation = new()
    {
        Name = "OptionsCategory", IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch,
        Margin = new Thickness(12, 10, 12, 0)
    };
    private readonly Grid _pages = new() { Name = "OptionsPages" };
    private readonly FolderLocationsPanel _folders;
    private readonly Button _resetPage = new() { Name = "OptionsResetPage", Content = "重置此页" };
    private readonly ComboBox _language = new() { Name = "OptionsLanguage", MinWidth = 230 };
    private readonly TextBlock _languagePreview = UiLocalization.Preserve(new TextBlock
    {
        TextWrapping = TextWrapping.Wrap, FontSize = DisplayTypography.SectionTitle
    });
    private readonly TextBlock _languageHint = new()
    {
        Text = "Isekai uses English. Change the theme to choose another language.",
        TextWrapping = TextWrapping.Wrap
    };
    private string _preferredLanguage;
    private bool _selecting;
    internal OptionsPage CurrentPage => (OptionsPage)_navigation.SelectedIndex;

    internal void SelectPage(OptionsPage page)
    {
        if (_selecting || !Enum.IsDefined(page)) return;
        _selecting = true;
        _compactNavigation.SelectedIndex = _navigation.SelectedIndex = (int)page;
        for (var i = 0; i < _pages.Children.Count; i++) _pages.Children[i].IsVisible = i == (int)page;
        _selecting = false;
        if (page == OptionsPage.Folders && IsVisible) _ = _folders.RefreshAsync();
        if (page == OptionsPage.Compute && _computePage.Child is null)
            _computePage.Child = BuildComputePage();
    }

    private void UpdateLanguagePolicy()
    {
        var fixedLanguage = (_theme.SelectedItem as ThemeDefinition)?.FixedLanguage;
        _language.IsEnabled = fixedLanguage is null;
        _language.Classes.Set(ThemeRegistry.LockedSettingClass, fixedLanguage is not null);
        _languageHint.IsVisible = fixedLanguage is not null;
        ControlAvailability.Explain(_language, fixedLanguage is null ? null : _languageHint.Text);
        _language.SelectedIndex = UiLocalization.SupportedLanguages.Select(l => l.Code)
            .ToList().IndexOf(fixedLanguage ?? _preferredLanguage);
        UpdateLanguagePreview();
    }

    private void UpdateLanguagePreview()
    {
        if (_language.SelectedIndex < 0) return;
        var code = UiLocalization.SupportedLanguages[_language.SelectedIndex].Code;
        _languagePreview.Text = string.Join("     ", new[] { "文件", "设置", "视图", "分析", "优化", "公差" }
            .Select(label => UiLocalization.Text(label, code)));
    }

    private Control BuildOptions()
    {
        var rows = new (string Title, string Icon, Control Body)[]
        {
            ("语言", "settings-language", Section("语言",
                SettingRow("界面语言", _language, "点击“确定”后切换界面语言。"), _languageHint, Preview(_languagePreview))),
            ("主题", "settings-general", BuildThemePage()),
            ("字体", "format-font", Section("界面字体",
                SettingRow("字体", _fontFamily),
                SettingRow("字形", _fontShape),
                SettingRow("大小", _fontSize, "单位：DIP"),
                SettingRow("分析图坐标轴字号", _axisFontSize, "单位为 DIP，适用于轴标题、刻度和色标。"),
                _axisPreview, _fontLockHint, Preview(_preview))),
            ("文件位置", "file-open", _folders),
            ("计算设置", "gauge", _computePage),
            ("数字格式", "report-system-data", Section("数字格式",
                SettingRow("小数位数", _decimalPlaces, "普通与科学计数法尾数最多保留的位数"),
                SettingRow("以上指数", _upperExponent, "数量级达到此指数时使用科学计数法"),
                SettingRow("以下指数", _lowerExponent, "非零数量级低于或等于此指数时使用科学计数法"),
                Preview(_numericPreview))),
            ("绘图显示", "seidel-diagram", Section("绘图显示",
                SettingRow("图纸显示比例", _diagramScale),
                SettingRow("绘图版式", _diagramAspect, "自动按绘图区可用空间选择；仅调整版式，不重新计算数据。"),
                SettingRow("数值色图", _analysisColorMap, "用于二维伪彩色与三维曲面；保留灰度显示。"),
                _colorMapPreview)),
            ("图像导出", "file-export-image", Section("图像导出",
                SettingRow("分辨率预设", _imageExportPreset),
                SettingRow("像素宽度", _imageExportWidth),
                SettingRow("像素高度", _imageExportHeight),
                SettingRow("原图比例", _imageExportAspect, "锁定时完整图框等比居中，不足处留白。"),
                SettingRow("DPI 预设", _imageExportDpiPreset),
                SettingRow("导出 DPI", _imageExportDpi, "DPI 用于打印尺寸，不改变所选像素数。"),
                _imageExportPixels)),
            ("自动保存间隔", "file-save", BuildAutoSaveIntervalPage())
        };

        _theme.Name = "OptionsTheme";
        _fontFamily.Name = "OptionsFontFamily";
        _fontSize.Name = "OptionsFontSize";
        _theme.HorizontalAlignment = _language.HorizontalAlignment = _fontFamily.HorizontalAlignment = HorizontalAlignment.Stretch;
        _language.ItemTemplate = new FuncDataTemplate<string>((name, _) =>
            UiLocalization.Preserve(new TextBlock { Text = name }));
        AutomationProperties.SetName(_language, "界面语言");
        AutomationProperties.SetName(_navigation, "软件选项");
        AutomationProperties.SetName(_compactNavigation, "软件选项");
        foreach (var (title, icon, body) in rows)
        {
            var item = NavigationItem(title, icon);
            AutomationProperties.SetName(item, title);
            _navigation.Items.Add(item);
            _pages.Children.Add(body == _folders ? body : new ScrollViewer
            {
                Name = $"OptionsScroll{(OptionsPage)_pages.Children.Count}",
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Border { Padding = new Thickness(20, 18), Child = body }
            });
        }
        _compactNavigation.ItemsSource = rows.Select(r => r.Title).ToArray();
        UiLocalization.BindChoices(_compactNavigation);
        _navigation.SelectionChanged += (_, _) => SelectPage((OptionsPage)_navigation.SelectedIndex);
        _compactNavigation.SelectionChanged += (_, _) => SelectPage((OptionsPage)_compactNavigation.SelectedIndex);
        var sidebar = new Border { Child = _navigation, Padding = new Thickness(10, 16), BorderThickness = new Thickness(0, 0, 1, 0) };
        _navigation.BorderThickness = new Thickness(0);
        _navigation.Background = Brushes.Transparent;
        sidebar.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Workspace);
        sidebar.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        var right = new Grid
        {
            RowDefinitions = new("Auto,*,Auto,Auto"),
            Children = { _compactNavigation, At(_pages, 1), At(_validation, 2), At(BuildFooter(), 3) }
        };
        _validation.Margin = new Thickness(16, 0);
        _validation.MinHeight = 0;
        _validation.TextWrapping = TextWrapping.Wrap;
        var root = new Grid { ColumnDefinitions = new("190,*"), Children = { sidebar, InColumn(right, 1) } };
        root.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.Surface);
        root.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 710;
            sidebar.IsVisible = !compact;
            _compactNavigation.IsVisible = compact;
            root.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 190);
        };
        return root;
    }

    private Control BuildAutoSaveIntervalPage()
    {
        var interval = new WrapPanel
        {
            ItemSpacing = 18, LineSpacing = 6,
            Children = { Unit(_autoSaveHours, "AutoSaveHours", "小时"), Unit(_autoSaveMinutes, "AutoSaveMinutes", "分钟") }
        };
        var note = new TextBlock
        {
            Text = "仅在工程有未保存的改动时生成独立的 .staropt 副本。正常退出后保留副本，不覆盖原文件。",
            TextWrapping = TextWrapping.Wrap
        };
        note.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        return Section("自动保存间隔", interval, note);

        static Control Unit(NumericUpDown field, string name, string unit)
        {
            field.Name = name;
            field.Width = 100;
            AutomationProperties.SetName(field, UiLocalization.Text(unit));
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            {
                field, new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center }
            }};
        }
    }

    private static ListBoxItem NavigationItem(string title, string icon)
    {
        var label = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        UiLocalization.LocalizeChoiceLabel(label);
        label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        var glyph = new LocalIcon { IconName = icon, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
        var content = new Grid
        {
            ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Margin = new Thickness(15, 11),
            Children = { glyph, InColumn(label, 1) }
        };
        var marker = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9) };
        marker.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TextAccent);
        var hover = new Border();
        hover.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Hover);
        var active = new Border();
        active.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        var row = new Border
        {
            Margin = new Thickness(0, 2), ClipToBounds = true, Background = Brushes.Transparent,
            Child = new Grid { Children = { active, hover, marker, content } }
        };
        row.BindThemeResource(Border.CornerRadiusProperty, ThemeChromeResources.CornerRadius(ThemeChromeRole.ControlFrame));
        var item = new ListBoxItem
        {
            Content = title, Background = Brushes.Transparent,
            Template = new FuncControlTemplate<ListBoxItem>((_, _) => row)
        };
        void Refresh()
        {
            active.IsVisible = marker.IsVisible = item.IsSelected;
            hover.IsVisible = item.IsPointerOver && !item.IsSelected;
            label.FontWeight = item.IsSelected ? FontWeight.SemiBold : FontWeight.Normal;
        }
        item.PropertyChanged += (_, e) =>
        {
            if (e.Property == ListBoxItem.IsSelectedProperty || e.Property == IsPointerOverProperty) Refresh();
        };
        Refresh();
        return item;
    }

    private Control BuildFooter()
    {
        var resetAll = new Button { Name = "OptionsResetAll", Content = "全部重置" };
        var cancel = new Button { Name = "OptionsCancel", Content = "取消", MinWidth = 88, IsCancel = true };
        _resetPage.Click += (_, _) => ResetPage(CurrentPage);
        resetAll.Click += (_, _) => ResetControls();
        cancel.Click += (_, _) => Close(false);
        var reset = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = { _resetPage, resetAll } };
        var accept = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { _save, cancel } };
        var footer = new Border
        {
            Padding = new Thickness(14, 10), BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new ResponsiveTwoPaneGrid(reset, accept, "*,8,Auto", "Auto,8,Auto", 425)
        };
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Workspace);
        return footer;
    }

    private static Border Preview(Control sample) => PreviewBox(new Border
    {
        Padding = new Thickness(16), Margin = new Thickness(0, 8, 0, 0),
        Child = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = "预览", FontWeight = FontWeight.SemiBold },
            sample
        } }
    });
}
