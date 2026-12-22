using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

/// <summary>One set of controls moves between a centered card and a reserved row above the work.</summary>
internal sealed class TaskProgressHost : Grid
{
    private static readonly IBrush StripTrack = new ImmutableSolidColorBrush(Color.FromArgb(56, 255, 255, 255));
    private readonly string _title;
    private readonly Border _card = new() { Name = "AnalysisProgressCard" };
    private readonly Border _veil = new() { Opacity = .10 };
    private readonly TemplatedControl _indicator;
    private readonly LocalIcon _signal = new() { IconName = "action-run", UseStrokePalette = true, Width = 18, Height = 18 };
    private readonly TextBlock _heading = new()
    {
        Name = "TaskTitle",
        FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly Button _toggle = ActionButton("ToggleTaskProgress");
    private readonly Grid _layout = new() { RowDefinitions = new("Auto,Auto"), ColumnDefinitions = new("*,Auto") };
    private readonly StackPanel _info = new();
    private readonly TextBlock _notCancellable = new()
    {
        Text = "当前操作不可取消",
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = DisplayTypography.CompactBody,
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false
    };
    private readonly Grid _actions = new() { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private bool? _compact;

    internal Border Overlay { get; } = new() { Name = "AnalysisProgressOverlay", IsVisible = false };
    internal Button Cancel { get; } = ActionButton("CancelAnalysis");
    internal TextBlock Message { get; } = new()
    {
        Name = "AnalysisProgressMessage",
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    internal TextBlock Elapsed { get; } = UiLocalization.Preserve(new TextBlock
    {
        Name = "AnalysisElapsed",
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeight.SemiBold
    });

    internal TaskProgressHost(Control body, string title, TemplatedControl indicator)
    {
        _title = title;
        _indicator = indicator;
        AutomationProperties.SetName(Elapsed, UiLocalization.Text("执行时间"));
        RowDefinitions = new("Auto,*");
        ClipToBounds = true;
        SetRow(body, 1);
        Children.Add(body);
        SetColumn(_heading, 1);
        SetColumn(Elapsed, 2);
        _info.Children.Add(new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"),
            ColumnSpacing = 8,
            Children = { _signal, _heading, Elapsed }
        });
        _info.Children.Add(Message);
        _info.Children.Add(indicator);
        _toggle.Click += (_, _) => SetCompact(_compact != true);
        Cancel.Content = "取消";
        SetColumn(Cancel, 1);
        SetColumn(_notCancellable, 1);
        _actions.Children.Add(_toggle);
        _actions.Children.Add(Cancel);
        _actions.Children.Add(_notCancellable);
        _actions.VerticalAlignment = VerticalAlignment.Center;
        _layout.Children.Add(_info);
        _layout.Children.Add(_actions);
        _card.Child = _layout;
        _veil.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TextPrimary);
        Overlay.Child = new Grid
        {
            Children =
            {
                _veil,
                new ScrollViewer
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = _card
                }
            }
        };
        Children.Add(Overlay);
        Reset(null);
    }

    internal void Reset(string? title, bool canCancel = true)
    {
        Cancel.IsVisible = canCancel;
        _notCancellable.IsVisible = !canCancel;
        _heading.Text = UiLocalization.Text(title ?? _title);
        SetCompact(false);
    }

    private void SetCompact(bool compact)
    {
        if (_compact != compact)
        {
            ApplyPresentation(compact);
            _compact = compact;
        }
        SetRow(Overlay, compact ? 0 : 1);
        _veil.IsVisible = !compact;
        Overlay.Padding = compact ? new Thickness(4, 0, 4, 4) : new Thickness(8);
        _card.MaxWidth = compact ? double.PositiveInfinity : 364;
        _card.Padding = compact ? new Thickness(12, 7) : new Thickness(16);
        _heading.FontSize = compact ? DisplayTypography.Body : DisplayTypography.SectionTitle;
        _heading.MaxLines = Message.MaxLines = compact ? 1 : 0;
        Message.FontSize = compact ? DisplayTypography.CompactBody : DisplayTypography.Body;
        _info.Spacing = compact ? 3 : 10;
        _toggle.Content = UiLocalization.Text(compact ? "展开" : "收起");
        _actions.Margin = compact ? new Thickness(12, 0, 0, 0) : new Thickness(0, 14, 0, 0);
        SetRow(_actions, compact ? 0 : 1);
        SetColumn(_actions, compact ? 1 : 0);
    }

    private void ApplyPresentation(bool compact)
    {
        var signal = compact ? ThemeResourceBindings.TaskSignal : ThemeResourceBindings.TextAccent;
        if (compact) _signal.Stroke = Brushes.White;
        else _signal.BindThemeResource(LocalIcon.StrokeProperty, ThemeResourceBindings.TextPrimary);
        _signal.BindThemeResource(LocalIcon.AccentStrokeProperty, signal);
        _indicator.BindThemeResource(TemplatedControl.ForegroundProperty, signal);
        Message.Opacity = compact ? .88 : 1;
        _notCancellable.Opacity = compact ? .85 : 1;
        if (compact)
        {
            _card.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TaskSurface);
            _card.BorderThickness = default;
            _card.BoxShadow = default;
            _card.CornerRadius = new CornerRadius(9);
            _heading.Foreground = Message.Foreground = Elapsed.Foreground = _notCancellable.Foreground = Brushes.White;
            _indicator.Background = StripTrack;
        }
        else
        {
            SettingsPanelChrome.ApplySurfaceCardStyle(_card);
            _heading.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
            Message.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            Elapsed.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
            _notCancellable.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            _indicator.BindThemeResource(TemplatedControl.BackgroundProperty, ThemeResourceBindings.Border);
        }

        foreach (var button in new[] { _toggle, Cancel })
        {
            button.MinWidth = compact ? 0 : 76;
            if (compact)
            {
                button.Foreground = Brushes.White;
                button.Background = Brushes.Transparent;
                button.BorderBrush = StripTrack;
            }
            else
            {
                button.ClearValue(TemplatedControl.ForegroundProperty);
                button.ClearValue(TemplatedControl.BackgroundProperty);
                button.ClearValue(TemplatedControl.BorderBrushProperty);
            }
        }
    }

    private static Button ActionButton(string name) => new()
    {
        Name = name,
        MinHeight = 30,
        Padding = new Thickness(10, 4),
        HorizontalContentAlignment = HorizontalAlignment.Center
    };
}
