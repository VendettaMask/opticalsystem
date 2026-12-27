using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App.Panels;

public sealed class OptimizationVariableSliderWindow : Window
{
    private readonly IPrescriptionService _prescription;
    private readonly IReadOnlyList<VariableChoice> _choices;
    private readonly ComboBox _variablePicker = new()
    {
        MinWidth = 310,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Slider _slider = new()
    {
        Minimum = -1,
        Maximum = 1,
        TickFrequency = 0.1,
        IsSnapToTickEnabled = false,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly TextBlock _valueText = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        FontSize = DisplayTypography.WindowTitle
    };
    private readonly TextBlock _statusText = new()
    {
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };
    private bool _loading;
    private double _displayedValue;

    public OptimizationVariableSliderWindow(IPrescriptionService prescription)
    {
        _prescription = prescription;
        _choices = BuildChoices(prescription.GetSurfaces());
        Title = "优化变量滑块";
        Width = 560;
        Height = 300;
        MinWidth = 460;
        MinHeight = 270;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _variablePicker.ItemsSource = _choices;
        _variablePicker.SelectionChanged += (_, _) => LoadSelectedVariable();
        _slider.PropertyChanged += (_, args) =>
        {
            if (!_loading && args.Property == Slider.ValueProperty)
            {
                UpdateValueText();
            }
        };

        var applyButton = new Button
        {
            ContentTemplate = LocalIconLabel.Template("action-accept"),
            Content = "应用",
            MinWidth = 88
        };
        applyButton.Classes.Add("accent");
        applyButton.Click += (_, _) => ApplyValue(_slider.Value);
        var resetButton = new Button
        {
            ContentTemplate = LocalIconLabel.Template("action-undo"),
            Content = "恢复初值",
            MinWidth = 88
        };
        resetButton.Click += (_, _) =>
        {
            if (_variablePicker.SelectedItem is VariableChoice choice)
            {
                ApplyValue(choice.InitialValue);
            }
        };
        var closeButton = new Button
        {
            ContentTemplate = LocalIconLabel.Template("x"),
            Content = "关闭",
            MinWidth = 88
        };
        closeButton.Click += (_, _) => Close();

        Content = new Grid
        {
            Margin = new Thickness(20),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Children =
            {
                Row(0, "变量", _variablePicker),
                At(1, _valueText),
                At(2, _slider),
                At(3, _statusText),
                At(4, new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { resetButton, applyButton, closeButton }
                })
            }
        };
        ThemeChrome.ApplyDialogDecoration(this);

        if (_choices.Count == 0)
        {
            const string reason = "当前系统没有可手动调整的内部表面；添加具有有限半径或厚度的内部表面后可用。";
            ControlAvailability.Set(_variablePicker, false, reason);
            ControlAvailability.Set(_slider, false, reason);
            ControlAvailability.Set(applyButton, false, reason);
            ControlAvailability.Set(resetButton, false, reason);
            _statusText.Text = reason;
        }
        else
        {
            _variablePicker.SelectedIndex = 0;
        }
    }

    private void LoadSelectedVariable()
    {
        if (_variablePicker.SelectedItem is not VariableChoice choice)
        {
            return;
        }

        _loading = true;
        try
        {
            var current = CurrentValue(choice);
            var minimum = Math.Min(choice.Minimum, current);
            var maximum = Math.Max(choice.Maximum, current);
            // Avalonia coerces Value whenever a bound changes. Install both bounds before
            // restoring the exact prescription value, even when switching across zero.
            if (minimum > _slider.Maximum) _slider.Maximum = maximum;
            _slider.Minimum = minimum;
            _slider.Maximum = maximum;
            _slider.TickFrequency = (maximum - minimum) / 200;
            _slider.Value = current;
            _displayedValue = current;
            _statusText.Text =
                $"范围：{NumericDisplayFormatter.Format(minimum)} ～ " +
                $"{NumericDisplayFormatter.Format(maximum)}";
            UpdateValueText();
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyValue(double value)
    {
        if (_variablePicker.SelectedItem is not VariableChoice choice)
        {
            return;
        }

        var surface = _prescription.GetSurfaces().FirstOrDefault(item => item.Number == choice.SurfaceNumber);
        if (surface is null || !double.IsFinite(value)) return;
        var radius = choice.Kind == OptimizationVariableKind.Radius;
        var current = radius ? surface.Radius : surface.Thickness;
        if (current != _displayedValue)
        {
            LoadSelectedVariable();
            return;
        }
        // Opening the dialog or pressing Apply/Reset without a change must not create
        // undo history, break configuration links or refit the prescription.
        if (value != current)
        {
            try
            {
                _prescription.UpdateSurface(radius ? surface with { Radius = value } : surface with { Thickness = value });
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                LoadSelectedVariable();
                _statusText.Text = UiLocalization.Text(error.Message);
                return;
            }
        }
        LoadSelectedVariable();
        if (current == value || _displayedValue != value) return;
        _statusText.Text =
            $"{choice.DisplayName} 已更新为 {NumericDisplayFormatter.Format(value)} mm。";
        UpdateValueText();
    }

    private double CurrentValue(VariableChoice choice)
    {
        var surface = _prescription.GetSurfaces()
            .First(item => item.Number == choice.SurfaceNumber);
        return choice.Kind == OptimizationVariableKind.Radius
            ? surface.Radius
            : surface.Thickness;
    }

    private void UpdateValueText()
    {
        _valueText.Text = $"{NumericDisplayFormatter.Format(_slider.Value)} mm";
    }

    internal static IReadOnlyList<VariableChoice> BuildChoices(
        IReadOnlyList<SurfaceRowDto> surfaces)
    {
        if (surfaces.Count < 3)
        {
            return Array.Empty<VariableChoice>();
        }

        var lastSurfaceNumber = surfaces.Max(surface => surface.Number);
        var choices = new List<VariableChoice>();
        foreach (var surface in surfaces.Where(surface =>
                     surface.Number > 0 && surface.Number < lastSurfaceNumber))
        {
            if (double.IsFinite(surface.Radius) && surface.RadiusSolve?.Kind != RadiusSolveKind.Pickup)
            {
                var span = Math.Max(5, Math.Abs(surface.Radius) * 0.5);
                var limit = Math.Abs(surface.Radius) > 1_000_000 ? double.MaxValue : 1_000_000;
                choices.Add(new VariableChoice(
                    surface.Number,
                    OptimizationVariableKind.Radius,
                    $"面 {surface.Number} 半径",
                    surface.Radius,
                    Math.Max(-limit, surface.Radius - span),
                    Math.Min(limit, surface.Radius + span)));
            }

            if (double.IsFinite(surface.Thickness) && surface.ThicknessSolve?.Kind != ThicknessSolveKind.Pickup)
            {
                var thickness = surface.Thickness;
                var extent = Math.Clamp(Math.Abs(thickness) * 2, 2,
                    Math.Abs(thickness) > 1_000_000 ? double.MaxValue : 1_000_000);
                choices.Add(new VariableChoice(
                    surface.Number,
                    OptimizationVariableKind.Thickness,
                    $"面 {surface.Number} 厚度",
                    surface.Thickness,
                    thickness > 0 ? Math.Min(0.001, thickness) : -extent,
                    thickness < 0 ? Math.Max(-0.001, thickness) : extent));
            }
        }

        return choices;
    }

    private static Control Row(int row, string label, Control content)
    {
        var panel = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("80,*"),
            Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center
                },
                content
            }
        };
        Grid.SetColumn(content, 1);
        return At(row, panel);
    }

    private static T At<T>(int row, T control)
        where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }

    internal sealed record VariableChoice(
        int SurfaceNumber,
        OptimizationVariableKind Kind,
        string DisplayName,
        double InitialValue,
        double Minimum,
        double Maximum)
    {
        public override string ToString() => DisplayName;
    }
}
