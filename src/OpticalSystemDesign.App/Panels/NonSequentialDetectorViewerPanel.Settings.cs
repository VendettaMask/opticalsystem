using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialDetectorViewerPanel
{
    private readonly CheckBox _automatic = new() { Content = "自动应用", Name = "DetectorAutoApply", IsChecked = true };
    private readonly ComboBox _database = new()
    {
        Name = "DetectorDatabase",
        MinWidth = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
    private sealed record DatabaseChoice(string? Path, string Label)
    {
        public override string ToString() => Label;
    }
    private string? SelectedDatabase => (_database.SelectedItem as DatabaseChoice)?.Path;
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private NonSequentialTraceSessionDto? _session;
    private Border _settingsHost = null!;
    private ViewerSettings _defaults = null!;
    private ViewerSettings _applied = null!;
    private bool EditingManually => _settingsHost is { IsVisible: true } && _automatic.IsChecked != true;

    private static string DataName(NonSequentialDetectorDataType data) => UiLocalization.Text(data switch
    {
        NonSequentialDetectorDataType.PixelPower => "像素功率",
        NonSequentialDetectorDataType.IncoherentIrradiance => "非相干辐照度",
        NonSequentialDetectorDataType.RadiantIntensity => "辐射强度",
        NonSequentialDetectorDataType.HitCount => "命中次数",
        _ => NonSequentialDetectorDisplay.DataLabel(data)
    });

    private void UpdateDatabase()
    {
        var session = _session = _service.GetCurrentSession();
        var label = session is { HasRayDatabase: true, IsTemporaryDatabase: false } ? Path.GetFileName(session.RayDatabasePath)
            : UiLocalization.Text(session is null ? "暂无追迹结果" : "当前追迹结果");
        var selected = _database.SelectedItem as DatabaseChoice;
        _reloadingChoices = true;
        try
        {
            if (_database.ItemCount > 0) _database.Items.RemoveAt(0);
            _database.Items.Insert(0, new DatabaseChoice(null, label));
            if (selected?.Path is not null) _database.SelectedItem = selected;
            else _database.SelectedIndex = 0;
        }
        finally { _reloadingChoices = false; }
        UpdateDatabaseTip();
    }

    private void UpdateDatabaseTip() => ToolTip.SetTip(_database, SelectedDatabase ??
        (_session is { HasRayDatabase: true } ? _session.RayDatabasePath : _database.SelectedItem?.ToString()));

    internal void SelectDatabaseFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var entry = _database.Items.OfType<DatabaseChoice>().FirstOrDefault(c => c.Path == fullPath);
        if (entry is null)
        {
            entry = new DatabaseChoice(fullPath, Path.GetFileName(fullPath));
            _database.Items.Add(entry);
        }
        _database.SelectedItem = entry;
    }

    private Control DatabasePicker()
    {
        _database.ItemTemplate = Choice<DatabaseChoice>(c => c.Label);
        Avalonia.Automation.AutomationProperties.SetName(_database, UiLocalization.Text("光线数据库"));
        _database.SelectionChanged += (_, _) =>
        {
            if (_reloadingChoices) return;
            UpdateDatabaseTip();
            InvalidateSelection();
        };
        var open = AnalysisPanel.CreateSettingsFooterButton("打开", "file-open");
        open.Margin = new Thickness(6, 0, 0, 0);
        open.Click += async (_, _) =>
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null) return;
            var path = await new RayDatabaseFiles().OpenAsync(storage);
            if (path is not null && !_disposed) SelectDatabaseFile(path);
        };
        DockPanel.SetDock(open, Avalonia.Controls.Dock.Right);
        return new DockPanel { Children = { open, _database } };
    }

    private Border BuildSettings()
    {
        _detector.ItemTemplate = Choice<DetectorChoice>(c => c.Label);
        _wavelength.ItemTemplate = Choice<WavelengthChoice>(c => c.Label);
        _coherenceGroup.ItemTemplate = Choice<CoherenceChoice>(c => c.Label);
        _dataType.ItemTemplate = Choice<NonSequentialDetectorDataType>(DataName);
        _space.ItemTemplate = Choice<NonSequentialDetectorSpace>(v =>
            UiLocalization.Text(v == NonSequentialDetectorSpace.Angle ? "角度" : "位置"));
        _normalization.ItemTemplate = Choice<DetectorDisplayNormalization>(v => UiLocalization.Text(v switch
        {
            DetectorDisplayNormalization.Peak => "峰值归一化",
            DetectorDisplayNormalization.Sum => "总和归一化",
            _ => "绝对值"
        }));
        _colorMap.ItemTemplate = Choice<object>(v => UiLocalization.Text(v switch
        {
            AnalysisColorMap.Gray => "灰度",
            AnalysisColorMap.InverseGray => "反向灰度",
            _ => v.ToString() ?? ""
        }));
        var body = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 6, 0) };
        var pairs = new List<Grid>();
        void Pair(Control first, Control second)
        {
            var pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 12 };
            pair.Children.Add(first);
            pair.Children.Add(second);
            Grid.SetColumn(second, 1);
            pairs.Add(pair);
            body.Children.Add(pair);
        }
        body.Children.Add(Field("光线数据库", DatabasePicker()));
        body.Children.Add(Field("探测器", _detector));
        Pair(Field("空间", _space), Field("数据", _dataType));
        Pair(Field("波长", _wavelength), Field("相干组", _coherenceGroup));
        Pair(Field("偏振模态", _coherentMode), Field("复场分量", _fieldComponent));
        var volume = Field("", _slice, _sliceLabel);
        volume.Bind(IsVisibleProperty, _slice.GetObservable(IsVisibleProperty));
        body.Children.Add(volume);
        body.Children.Add(Field("路径筛选", _filter));
        body.Children.Add(Rule());
        Pair(Field("色表", _colorMap), Field("归一化", _normalization));
        var switches = new WrapPanel { Orientation = Orientation.Horizontal, Children = { _logarithmic, _autoRange, _trueColor } };
        foreach (var item in switches.Children) item.Margin = new Thickness(0, 0, 12, 0);
        Pair(Field("平滑半径", _smoothing), switches);
        Pair(Field("最小", _rangeMinimum), Field("最大", _rangeMaximum));
        body.Children.Add(Rule());
        Pair(Field("剖面方向", _profileAxis), Field("行/列", _profileIndex));
        Pair(Field("像素 X", _cursorX), Field("像素 Y", _cursorY));
        body.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 470;
            foreach (var grid in pairs)
            {
                var second = grid.Children[1];
                Grid.SetColumnSpan(grid.Children[0], narrow ? 2 : 1);
                Grid.SetColumnSpan(second, narrow ? 2 : 1);
                Grid.SetColumn(second, narrow ? 0 : 1);
                Grid.SetRow(second, narrow ? 1 : 0);
                second.Margin = narrow ? new Thickness(0, 6, 0, 0) : default;
            }
        };
        var scroll = new ScrollViewer
        {
            Content = body,
            AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var footer = new WrapPanel { Orientation = Orientation.Horizontal, Children = { _automatic } };
        _automatic.Margin = new Thickness(0, 4, 12, 4);
        Button ActionButton(string text, string icon, string name, Func<Task> action)
        {
            var button = AnalysisPanel.CreateSettingsFooterButton(text, icon);
            button.Name = "Detector" + name;
            button.Click += async (_, _) => await action();
            footer.Children.Add(button);
            return button;
        }
        var apply = ActionButton("应用", "action-accept", "Apply", RefreshViewAsync);
        apply.IsEnabled = false;
        ActionButton("确定", "action-accept", "Ok", async () =>
        {
            if (ReadSettings() != _applied || _applyTimer.IsEnabled) await RefreshViewAsync();
            if (!_disposed) _settingsHost.IsVisible = false;
        });
        ActionButton("取消", "x", "Cancel", CloseSettingsAsync);
        ActionButton("保存", "file-save", "Save", () => PresetAsync(save: true));
        ActionButton("载入", "file-open", "Load", () => PresetAsync(save: false));
        ActionButton("重置", "action-reset-view", "Reset", () => SetDraftAsync(_defaults with { Detector = (_detector.SelectedItem as DetectorChoice)?.Id }));
        _automatic.IsCheckedChanged += async (_, _) =>
        {
            apply.IsEnabled = _automatic.IsChecked != true;
            if (apply.IsEnabled) _applyTimer.Stop();
            else if (ReadSettings() != _applied) await RefreshViewAsync();
        };
        var actions = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Children = { Rule(), footer } };
        DockPanel.SetDock(actions, Avalonia.Controls.Dock.Bottom);
        var card = SettingsPanelChrome.CreateCard(
            new DockPanel { Children = { actions, scroll } }, new Thickness(12, 0, 12, 8), HorizontalAlignment.Left);
        card.Name = "DetectorSettings";
        card.IsVisible = false;
        card.Padding = new Thickness(14, 12, 10, 6);
        SizeChanged += (_, e) => card.Width = Math.Clamp(e.NewSize.Width - 24, 0, 552);
        return card;
    }

    private static FuncDataTemplate<T> Choice<T>(Func<T, string> label) => new((value, _) =>
    {
        var text = UiLocalization.Preserve(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis });
        if (value is not null) UiLocalization.BindLanguage(text, () =>
        {
            text.Text = label(value);
            // The database picker already exposes the complete file path.
            if (value is not DatabaseChoice) ToolTip.SetTip(text, text.Text);
        });
        return text;
    });

    private static Border Rule()
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, 3) };
        line.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        return line;
    }

    private static Grid Field(string text, Control input, TextBlock? label = null)
    {
        label ??= Label(text);
        label.TextWrapping = TextWrapping.Wrap;
        label.Margin = new Thickness(0, 0, 8, 0);
        label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        input.Width = double.NaN;
        input.MinWidth = 0;
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (input is ComboBox combo) combo.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { label, input } };
        UiLocalization.BindLanguage(row, () => row.ColumnDefinitions[0].Width =
            new GridLength(UiLocalization.CurrentLanguage == UiLocalization.Chinese ? 78 : 104));
        Grid.SetColumn(input, 1);
        return row;
    }

    private sealed record ViewerSettings(Guid? Detector, NonSequentialDetectorSpace Space, NonSequentialDetectorDataType Data,
        int Wavelength, decimal Slice, string? Group, int Mode, NonSequentialFieldComponent Component, string? Filter,
        AnalysisColorMap? Color, DetectorDisplayNormalization Normalization, decimal Smoothing, bool Log, bool AutoRange,
        decimal Minimum, decimal Maximum, bool TrueColor, DetectorProfileAxis Axis, decimal Index, decimal X, decimal Y,
        [property: System.Text.Json.Serialization.JsonIgnore] string? Database = null);

    private ViewerSettings ReadSettings() => new(
        (_detector.SelectedItem as DetectorChoice)?.Id, (NonSequentialDetectorSpace)(_space.SelectedItem ?? NonSequentialDetectorSpace.Position),
        (NonSequentialDetectorDataType)(_dataType.SelectedItem ?? NonSequentialDetectorDataType.IncoherentIrradiance),
        (_wavelength.SelectedItem as WavelengthChoice)?.Number ?? 0, _slice.Value ?? 0,
        (_coherenceGroup.SelectedItem as CoherenceChoice)?.Id, _coherentMode.SelectedIndex,
        (NonSequentialFieldComponent)(_fieldComponent.SelectedItem ?? NonSequentialFieldComponent.X), _filter.Text,
        _colorMap.SelectedItem as AnalysisColorMap?, (DetectorDisplayNormalization)(_normalization.SelectedItem ?? DetectorDisplayNormalization.Absolute),
        _smoothing.Value ?? 0, _logarithmic.IsChecked == true, _autoRange.IsChecked == true, _rangeMinimum.Value ?? 0,
        _rangeMaximum.Value ?? 1, _trueColor.IsChecked == true, (DetectorProfileAxis)(_profileAxis.SelectedItem ?? DetectorProfileAxis.X),
        _profileIndex.Value ?? 0, _cursorX.Value ?? 0, _cursorY.Value ?? 0, SelectedDatabase);

    private async Task CloseSettingsAsync()
    {
        if (EditingManually && ReadSettings() != _applied)
        {
            Restore(_applied);
            if (_lastView is null) await RefreshViewAsync();
            else
            {
                _settingsHost.IsVisible = false;
                RenderLastView();
            }
        }
        _settingsHost.IsVisible = false;
    }

    private async Task SetDraftAsync(ViewerSettings value)
    {
        Restore(value);
        if (!EditingManually) await RefreshViewAsync();
    }

    private void Restore(ViewerSettings value)
    {
        _reloadingChoices = true;
        try
        {
            _database.SelectedItem = _database.Items.OfType<DatabaseChoice>().FirstOrDefault(c => c.Path == value.Database) ?? _database.Items[0];
            UpdateDatabaseTip();
            _detector.SelectedItem = _detector.Items.OfType<DetectorChoice>().FirstOrDefault(c => c.Id == value.Detector) ?? _detector.SelectedItem;
            UpdateDetectorSpace();
            if (_space.Items.Contains(value.Space)) _space.SelectedItem = value.Space;
            UpdateDataTypeChoices();
            if (_dataType.Items.Contains(value.Data)) _dataType.SelectedItem = value.Data;
            _wavelength.SelectedItem = _wavelength.Items.OfType<WavelengthChoice>().FirstOrDefault(c => c.Number == value.Wavelength) ?? _wavelength.Items[0];
            _coherenceGroup.SelectedItem = _coherenceGroup.Items.OfType<CoherenceChoice>().FirstOrDefault(c => c.Id == value.Group) ?? _coherenceGroup.Items[0];
            _coherentMode.SelectedIndex = Math.Clamp(value.Mode, 0, 1);
            _slice.Value = Math.Clamp(value.Slice, 0, _slice.Maximum);
            _filter.Text = value.Filter;
            UpdateFieldControls();
            if (_fieldComponent.Items.Contains(value.Component)) _fieldComponent.SelectedItem = value.Component;
            if (_normalization.Items.Contains(value.Normalization)) _normalization.SelectedItem = value.Normalization;
            _colorMap.SelectedItem = value.Color is { } color && Enum.IsDefined(color) ? color : _colorMap.Items[0];
            _smoothing.Value = _smoothing.IsEnabled ? Math.Clamp(value.Smoothing, 0, _smoothing.Maximum) : 0;
            _logarithmic.IsChecked = _logarithmic.IsEnabled && value.Log;
            _autoRange.IsChecked = value.AutoRange;
            _rangeMinimum.Value = value.Minimum;
            _rangeMaximum.Value = value.Maximum;
            _trueColor.IsChecked = value.TrueColor;
            _profileAxis.SelectedItem = Enum.IsDefined(value.Axis) ? value.Axis : DetectorProfileAxis.X;
            _profileIndex.Value = Math.Clamp(value.Index, 0, _profileIndex.Maximum);
            _cursorX.Value = Math.Clamp(value.X, 0, _cursorX.Maximum);
            _cursorY.Value = Math.Clamp(value.Y, 0, _cursorY.Maximum);
        }
        finally { _reloadingChoices = false; }
    }

    private async Task PresetAsync(bool save)
    {
        var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (provider is null) return;
        var types = new[] { new FilePickerFileType(UiLocalization.Text("分析设置")) { Patterns = new[] { "*.json" } } };
        try
        {
            if (save)
            {
                var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = UiLocalization.Text("保存"),
                    DefaultExtension = "json",
                    SuggestedFileName = "detector-settings.json",
                    FileTypeChoices = types
                });
                if (file is null || _disposed) return;
                await BoundedApplicationFile.WriteAllTextAtomicAsync(file.Path.LocalPath, JsonSerializer.Serialize(ReadSettings()),
                    BoundedApplicationFile.MaximumSettingsBytes, "Detector settings");
            }
            else
            {
                var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = UiLocalization.Text("载入"),
                    FileTypeFilter = types,
                    AllowMultiple = false
                });
                if (files.Count != 1 || _disposed) return;
                var json = await BoundedApplicationFile.ReadAllTextAsync(files[0].Path.LocalPath,
                    BoundedApplicationFile.MaximumSettingsBytes, "Detector settings");
                var options = new JsonSerializerOptions { RespectRequiredConstructorParameters = true };
                var value = JsonSerializer.Deserialize<ViewerSettings>(json, options) ?? throw new JsonException();
                if (!_disposed) await SetDraftAsync(value with { Database = SelectedDatabase });
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            ShowNotice(e.Message);
        }
    }
}
