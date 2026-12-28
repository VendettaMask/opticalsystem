using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.App.Panels;

public sealed class ToleranceWizardWindow : Window
{
    private readonly IPrescriptionService _prescription;
    private readonly ComboBox _vendor = Picker(0, "Generic");
    private readonly ComboBox _preset = Picker(1, "商用", "精确", "高精密");
    private readonly NumericUpDown _startSurface = Number(1, 0, 100_000, 1);
    private readonly NumericUpDown _endSurface = Number(1, 0, 100_000, 1);
    private readonly CheckBox _radiusEnabled = Check("曲率半径", true);
    private readonly ComboBox _radiusMode = Picker(0, "固定值 (mm)", "半径百分比 (%)", "曲率条纹");
    private readonly NumericUpDown _radius = Number(0.05m, 0, 1_000_000, 0.01m);
    private readonly NumericUpDown _powerFringes = Number(1, 0, 1_000_000, 0.1m);
    private readonly CheckBox _irregularityEnabled = Check("S + A 不规则度", false);
    private readonly NumericUpDown _irregularity = Number(0.2m, 0, 1_000_000, 0.1m);
    private readonly CheckBox _zernikeEnabled = Check("Zernike 不规则度", false);
    private readonly ComboBox _zernikeKind = Picker(0, "TEXI (双程条纹)", "TEZI (RMS mm)");
    private readonly NumericUpDown _texiMagnitude = Number(.2m, 0, 1_000_000, .1m);
    private readonly NumericUpDown _teziMagnitude = Number(.001m, 0, 1_000_000, .001m);
    private readonly NumericUpDown _zernikeMinimumTerm = Number(2, 2, ZernikeFitEngine.MaximumStandardTerm, 1);
    private readonly NumericUpDown _zernikeMaximumTerm = Number(11, 3, ZernikeFitEngine.MaximumStandardTerm, 1);
    private readonly StackPanel _zernikeInputs = new() { Spacing = 4 };
    private readonly NumericUpDown _testWavelength = Number(
        (decimal)SurfaceFringePerturbation.DefaultTestWavelengthMicrometers, 0.001m, 1000m, 0.0001m);
    private readonly CheckBox _conicEnabled = Check("圆锥系数", false);
    private readonly NumericUpDown _conic = Number(0.02m, 0, 100, 0.001m);
    private readonly CheckBox _asphereEnabled = Check("非球面参数", false);
    private readonly NumericUpDown _asphere = Number(0.000001m, 0, 1_000_000, 0.000001m);
    private readonly CheckBox _thicknessEnabled = Check("厚度和空气间隔", true);
    private readonly NumericUpDown _thickness = Number(0.05m, 0, 1_000_000, 0.01m);
    private readonly CheckBox _decenterEnabled = Check("元件偏心 X/Y", true);
    private readonly NumericUpDown _decenter = Number(0.02m, 0, 1_000_000, 0.005m);
    private readonly CheckBox _tiltEnabled = Check("元件倾斜 X/Y", true);
    private readonly NumericUpDown _tilt = Number(0.02m, 0, 180, 0.005m);
    private readonly CheckBox _indexEnabled = Check("折射率", true);
    private readonly NumericUpDown _index = Number(0.0002m, 0, 1, 0.0001m);
    private readonly CheckBox _abbeEnabled = Check("阿贝数", true);
    private readonly NumericUpDown _abbe = Number(0.2m, 0, 500, 0.1m);
    private readonly CheckBox _compensatorEnabled = Check("加入像面焦距补偿器", true);
    private readonly NumericUpDown _compensatorMinimum = Number(-2, -1_000_000, 1_000_000, 0.1m);
    private readonly NumericUpDown _compensatorMaximum = Number(2, -1_000_000, 1_000_000, 0.1m);
    private readonly ComboBox _distribution = Picker(0, "修正正态（±2σ）", "均匀", "抛物线");
    private readonly CheckBox _replaceExisting = Check("替换当前公差数据", true);
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap };

    public ToleranceWizardWindow(IPrescriptionService prescription)
    {
        _prescription = prescription;
        Title = "公差分析向导";
        Width = 960;
        Height = 720;
        MinWidth = 560;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Workspace);
        _preview.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);

        var surfaces = _prescription.GetSurfaces();
        _endSurface.Maximum = Math.Max(0, surfaces.Count - 1);
        _startSurface.Maximum = Math.Max(0, surfaces.Count - 1);
        _startSurface.Value = Math.Min(1, Math.Max(0, surfaces.Count - 1));
        _endSurface.Value = Math.Max(0, surfaces.Count - 2);

        var generate = EditorButton("生成公差", "tolerance-wizard");
        generate.Name = "GenerateTolerances";
        generate.Classes.Add("accent");
        generate.Click += (_, _) => Generate();
        var cancel = EditorButton("取消", "x");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close(null);
        var reset = EditorButton("重置", "action-reset-view");
        reset.Click += (_, _) =>
        {
            _preset.SelectedIndex = 1;
            ApplyPreset(1);
        };

        var vendorLabel = Label("供应商");
        var precisionLabel = Label("精度等级");
        var choosePreset = EditorButton("选择预设", "optical-examples");
        choosePreset.Click += (_, _) => _preset.IsDropDownOpen = true;
        var presetGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,*,Auto,Auto"),
            ColumnSpacing = 6,
            Children = { vendorLabel, _vendor, precisionLabel, _preset, choosePreset }
        };
        Grid.SetColumn(_vendor, 1);
        Grid.SetColumn(precisionLabel, 3);
        Grid.SetColumn(_preset, 4);
        Grid.SetColumn(choosePreset, 6);
        var presetGroup = Group("公差预设", presetGrid);

        var radiusInput = new Panel { Children = { _radius, _powerFringes } };
        var radiusRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 7,
            RowSpacing = 4,
            Children = { _radiusEnabled, radiusInput, _radiusMode }
        };
        Grid.SetColumn(radiusInput, 1);
        Grid.SetRow(_radiusMode, 1);
        Grid.SetColumnSpan(_radiusMode, 2);

        _zernikeInputs.Children.Add(_zernikeKind);
        _zernikeInputs.Children.Add(new Panel { Children = { _texiMagnitude, _teziMagnitude } });
        _zernikeInputs.Children.Add(Label("Zernike 起始项"));
        _zernikeInputs.Children.Add(_zernikeMinimumTerm);
        _zernikeInputs.Children.Add(Label("Zernike 终止项"));
        _zernikeInputs.Children.Add(_zernikeMaximumTerm);
        Avalonia.Automation.AutomationProperties.SetName(_zernikeMinimumTerm, "Zernike 起始项");
        Avalonia.Automation.AutomationProperties.SetName(_zernikeMaximumTerm, "Zernike 终止项");
        var geometry = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                radiusRow,
                ToleranceRow(_thicknessEnabled, UnitLabel("毫米"), _thickness),
                ToleranceRow(_conicEnabled, UnitLabel("系数"), _conic),
                ToleranceRow(_asphereEnabled, UnitLabel("系数"), _asphere)
            }
        };
        var irregularity = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                ToleranceRow(_irregularityEnabled, UnitLabel("条纹数"), _irregularity),
                _zernikeEnabled, _zernikeInputs,
                new TextBlock { Text = "条纹检测波长 (µm)", TextWrapping = TextWrapping.Wrap },
                _testWavelength
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(_testWavelength, "条纹检测波长 (µm)");
        var surfaceToleranceGroup = Group("表面公差",
            new ResponsiveSettingsGrid([geometry, irregularity], 600) { RowSpacing = 7 });

        var elements = Group("元件公差", new StackPanel
        {
            Spacing = 7,
            Children =
            {
                ToleranceRow(_decenterEnabled, UnitLabel("毫米"), _decenter),
                ToleranceRow(_tiltEnabled, UnitLabel("度"), _tilt)
            }
        });
        var materials = Group("折射率公差", new StackPanel
        {
            Spacing = 7,
            Children =
            {
                ToleranceRow(_indexEnabled, UnitLabel(""), _index),
                ToleranceRow(_abbeEnabled, UnitLabel("%"), _abbe)
            }
        });
        var options = Group("选项", new StackPanel
        {
            Spacing = 7,
            Children =
            {
                FormRow("起始面", _startSurface),
                FormRow("终止面", _endSurface),
                FormRow("统计分布", _distribution),
                FormRow("补偿最小", _compensatorMinimum),
                FormRow("补偿最大", _compensatorMaximum),
                _compensatorEnabled,
                _replaceExisting
            }
        });
        var lower = new ResponsiveSettingsGrid(
            [new StackPanel { Spacing = 10, Children = { elements, materials } }, options], 620)
        { RowSpacing = 10 };
        var form = new ScrollViewer
        {
            Name = "ToleranceWizardParameters",
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(14, 8, 18, 8),
                Spacing = 8,
                Children = { presetGroup, surfaceToleranceGroup, lower }
            }
        };
        var footer = new Border
        {
            Padding = new Thickness(14, 10),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new WrapPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                ItemSpacing = 6,
                LineSpacing = 6,
                Children = { reset, cancel, generate }
            }
        };
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        Grid.SetRow(footer, 1);
        Content = new Grid { RowDefinitions = new("*,Auto"), Children = { form, footer } };
        ThemeChrome.ApplyDialogDecoration(this);

        _preset.SelectionChanged += (_, _) => ApplyPreset(_preset.SelectedIndex);
        _startSurface.ValueChanged += (_, _) => UpdatePreview();
        _endSurface.ValueChanged += (_, _) => UpdatePreview();
        _radiusEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _radiusMode.SelectionChanged += (_, _) => UpdatePreview();
        _irregularityEnabled.IsCheckedChanged += (_, _) =>
        {
            if (_irregularityEnabled.IsChecked == true) _zernikeEnabled.IsChecked = false;
            UpdatePreview();
        };
        _zernikeEnabled.IsCheckedChanged += (_, _) =>
        {
            if (_zernikeEnabled.IsChecked == true) _irregularityEnabled.IsChecked = false;
            UpdatePreview();
        };
        _zernikeKind.SelectionChanged += (_, _) => UpdatePreview();
        _zernikeMaximumTerm.ValueChanged += (_, _) => UpdatePreview();
        _conicEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _asphereEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _thicknessEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _decenterEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _tiltEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _indexEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _abbeEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        _compensatorEnabled.IsCheckedChanged += (_, _) => UpdatePreview();
        ApplyPreset(1);
    }

    private void Generate()
    {
        var start = IntegerValue(_startSurface, 1);
        var end = Math.Max(start, IntegerValue(_endSurface, start));
        Close(new ToleranceWizardSettingsDto(
            start,
            end,
            _radiusEnabled.IsChecked == true,
            (RadiusToleranceMode)_radiusMode.SelectedIndex,
            _radiusMode.SelectedIndex == (int)RadiusToleranceMode.Fringes
                ? DoubleValue(_powerFringes, 1) : DoubleValue(_radius, 0.05),
            _thicknessEnabled.IsChecked == true,
            DoubleValue(_thickness, 0.05),
            _decenterEnabled.IsChecked == true,
            DoubleValue(_decenter, 0.02),
            _tiltEnabled.IsChecked == true,
            DoubleValue(_tilt, 0.02),
            _indexEnabled.IsChecked == true,
            DoubleValue(_index, 0.0002),
            _abbeEnabled.IsChecked == true,
            DoubleValue(_abbe, 0.2),
            _compensatorEnabled.IsChecked == true,
            DoubleValue(_compensatorMinimum, -2),
            DoubleValue(_compensatorMaximum, 2),
            (ToleranceDistribution)Math.Max(0, _distribution.SelectedIndex),
            _replaceExisting.IsChecked == true,
            IncludeConic: _conicEnabled.IsChecked == true,
            ConicTolerance: DoubleValue(_conic, 0.02),
            UseElementGroups: true,
            IncludeAsphereCoefficients: _asphereEnabled.IsChecked == true,
            AsphereCoefficientTolerance: DoubleValue(_asphere, 0.000001),
            IncludeFringeIrregularity: _irregularityEnabled.IsChecked == true,
            FringeIrregularity: DoubleValue(_irregularity, 0.2),
            TestWavelengthMicrometers: DoubleValue(_testWavelength, SurfaceFringePerturbation.DefaultTestWavelengthMicrometers),
            ZernikeIrregularityKind: _zernikeEnabled.IsChecked == true
                ? (_zernikeKind.SelectedIndex == 1 ? ToleranceOperandKind.StandardZernikeIrregularity : ToleranceOperandKind.FringeZernikeIrregularity)
                : null,
            ZernikeIrregularity: _zernikeKind.SelectedIndex == 1 ? DoubleValue(_teziMagnitude, .001) : DoubleValue(_texiMagnitude, .2),
            MinimumZernikeTerm: IntegerValue(_zernikeMinimumTerm, 2),
            MaximumZernikeTerm: IntegerValue(_zernikeMaximumTerm, 11)));
    }

    private void ApplyPreset(int preset)
    {
        switch (preset)
        {
            case 0:
                SetValues(0.1m, 0.05m, 0.1m, 0.05m, 0.05m, 0.0005m, 0.5m);
                break;
            case 2:
                SetValues(0.01m, 0.005m, 0.02m, 0.005m, 0.005m, 0.0001m, 0.1m);
                break;
            default:
                SetValues(0.05m, 0.02m, 0.05m, 0.02m, 0.02m, 0.0002m, 0.2m);
                break;
        }

        UpdatePreview();
    }

    private void SetValues(
        decimal radius,
        decimal conic,
        decimal thickness,
        decimal decenter,
        decimal tilt,
        decimal index,
        decimal abbe)
    {
        _radius.Value = radius;
        _conic.Value = conic;
        _thickness.Value = thickness;
        _decenter.Value = decenter;
        _tilt.Value = tilt;
        _index.Value = index;
        _abbe.Value = abbe;
    }

    private void UpdatePreview()
    {
        var fringePower = _radiusMode.SelectedIndex == (int)RadiusToleranceMode.Fringes;
        _radius.IsVisible = !fringePower;
        _powerFringes.IsVisible = fringePower;
        _irregularity.IsEnabled = _irregularityEnabled.IsChecked == true;
        var standardZernike = _zernikeKind.SelectedIndex == 1;
        _zernikeInputs.IsVisible = _zernikeEnabled.IsChecked == true;
        _texiMagnitude.IsVisible = !standardZernike;
        _teziMagnitude.IsVisible = standardZernike;
        _zernikeMaximumTerm.Maximum = standardZernike ? ZernikeFitEngine.MaximumStandardTerm : ZernikeFitEngine.MaximumFringeTerm;
        _zernikeMinimumTerm.Maximum = _zernikeMaximumTerm.Value ?? 11;
        _testWavelength.IsEnabled = (_radiusEnabled.IsChecked == true && fringePower)
            || _irregularityEnabled.IsChecked == true || (_zernikeEnabled.IsChecked == true && !standardZernike);
        var start = IntegerValue(_startSurface, 1);
        var end = Math.Max(start, IntegerValue(_endSurface, start));
        var count = Math.Max(0, end - start + 1);
        var perSurface = (_radiusEnabled.IsChecked == true ? 1 : 0)
            + (_conicEnabled.IsChecked == true ? 1 : 0)
            + (_thicknessEnabled.IsChecked == true ? 1 : 0)
            + (_asphereEnabled.IsChecked == true ? 1 : 0)
            + (_irregularityEnabled.IsChecked == true || _zernikeEnabled.IsChecked == true ? 1 : 0);
        var material = (_indexEnabled.IsChecked == true ? 1 : 0)
            + (_abbeEnabled.IsChecked == true ? 1 : 0);
        var elementRows = (_decenterEnabled.IsChecked == true ? 2 : 0)
            + (_tiltEnabled.IsChecked == true ? 2 : 0);
        var maximum = (count * (perSurface + material + elementRows))
            + (_compensatorEnabled.IsChecked == true ? 1 : 0);
        _preview.Text = $"表面范围：{start}–{end}。{Environment.NewLine}"
            + $"预计最多生成 {maximum} 行；元件项按连续玻璃组生成，平面会跳过 TRAD/TCON，空气面会跳过 TIND/TABB，TPAR 只作用于已有非球面参数。{Environment.NewLine}"
            + $"统计分布　{ToleranceOperandEditorRow.DistributionName((ToleranceDistribution)_distribution.SelectedIndex, 2)}。";
    }

    private static Border Group(string title, Control content)
    {
        var group = new Border
        {
            Padding = new Thickness(10, 9),
            ClipToBounds = true,
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = DisplayTypography.CardTitle,
                        FontWeight = FontWeight.SemiBold
                    },
                    content
                }
            }
        };
        ThemeChrome.Apply(group, ThemeChromeRole.ControlFrame, shadow: false);
        group.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        return group;
    }

    private static Grid FormRow(string label, Control input)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("100,*"),
            ColumnSpacing = 6,
            Children = { Label(label), input }
        };
        Grid.SetColumn(input, 1);
        return row;
    }

    private static Grid ToleranceRow(CheckBox enabled, Control unit, Control value)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1.45*,Auto,*"),
            ColumnSpacing = 7,
            Children = { enabled, unit, value }
        };
        enabled.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(unit, 1);
        Grid.SetColumn(value, 2);
        return row;
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = DisplayTypography.Body,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        return label;
    }

    private static TextBlock UnitLabel(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = DisplayTypography.Body,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        return label;
    }

    private static Button EditorButton(string text, string icon) => new()
    {
        Content = text,
        ContentTemplate = LocalIconLabel.Template(icon),
        MinWidth = 88,
        MinHeight = 28,
        Padding = new Thickness(10, 3)
    };

    private static CheckBox Check(string text, bool value)
    {
        var content = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        return new CheckBox
        {
            Content = content,
            IsChecked = value,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
    }

    private static ComboBox Picker(int selectedIndex, params string[] values) => new()
    {
        ItemsSource = values,
        ItemTemplate = new FuncDataTemplate<string>((value, _) =>
        {
            var label = new TextBlock { Text = value };
            UiLocalization.LocalizeChoiceLabel(label);
            return label;
        }),
        SelectedIndex = selectedIndex,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static NumericUpDown Number(decimal value, decimal minimum, decimal maximum, decimal increment) => new()
    {
        Value = value,
        Minimum = minimum,
        Maximum = maximum,
        Increment = increment,
        ShowButtonSpinner = false,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static int IntegerValue(NumericUpDown input, int fallback) =>
        input.Value.HasValue ? decimal.ToInt32(input.Value.Value) : fallback;

    private static double DoubleValue(NumericUpDown input, double fallback) =>
        input.Value.HasValue ? decimal.ToDouble(input.Value.Value) : fallback;
}
