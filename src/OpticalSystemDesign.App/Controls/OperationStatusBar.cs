using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

internal enum OperationStatusKind
{
    Idle,
    Running,
    Synced,
    Stale,
    Failed
}

internal sealed class OperationStatusBar : DockPanel, IDisposable
{
    private static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(500);

    private readonly TextBlock _message = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.NoWrap,
        FontSize = DisplayTypography.CompactBody
    };
    private readonly ProgressBar _progress = new()
    {
        IsIndeterminate = true,
        IsVisible = false,
        Width = 96,
        Height = 4,
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button _cancel = new()
    {
        Content = "取消",
        IsVisible = false,
        MinWidth = 58,
        Height = 28,
        Margin = new Thickness(8, 0, 0, 0),
        Padding = new Thickness(8, 2),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _longRunningHint = new()
    {
        Text = "当前操作不可取消",
        IsVisible = false,
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = DisplayTypography.Caption
    };
    private readonly DispatcherTimer _progressTimer = new()
    {
        Interval = ProgressDelay
    };
    private readonly DispatcherTimer _longRunningTimer = new()
    {
        Interval = TimeSpan.FromSeconds(2)
    };
    private Action? _cancelAction;
    private bool _disposed;
    private bool _cancelRequested;
    private Border? _overlay;
    private TaskProgressHost? _taskHost;
    private ProgressBar? _overlayProgress;
    private TextBlock? _overlayMessage;
    private TextBlock? _elapsed;
    private Button? _overlayCancel;
    private long _startedAt;
    private readonly DispatcherTimer _elapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public OperationStatusBar() : this(null) { }

    public OperationStatusBar(string? progressName, bool indicatorOnly = false)
    {
        _progress.Name = progressName;
        LastChildFill = false;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_message);
        Children.Add(_progress);
        Children.Add(_cancel);
        Children.Add(_longRunningHint);
        if (indicatorOnly)
        {
            // The owning window already presents its phase text and cancellation.
            // Keep the same delayed, measured progress implementation in compact status rows.
            Children.Clear();
            Children.Add(_progress);
            LastChildFill = true;
            _progress.Width = double.NaN;
            _progress.Margin = default;
        }
        _message.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _longRunningHint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _cancel.Click += (_, _) => RequestCancellation();
        _elapsedTimer.Tick += (_, _) => UpdateElapsed();
        _progressTimer.Tick += (_, _) =>
        {
            _progressTimer.Stop();
            if (Kind == OperationStatusKind.Running)
            {
                _progress.IsVisible = _overlay is null;
                if (_overlay is not null) _overlay.IsVisible = true;
            }
        };
        _longRunningTimer.Tick += (_, _) =>
        {
            _longRunningTimer.Stop();
            if (Kind == OperationStatusKind.Running && _cancelAction is null)
            {
                _longRunningHint.IsVisible = true;
            }
        };
    }

    public OperationStatusKind Kind { get; private set; } = OperationStatusKind.Idle;

    public Control CreateLoadingOverlay()
    {
        if (_overlay is not null) throw new InvalidOperationException("A progress overlay already exists.");
        _overlayMessage = new TextBlock { Name = "LoadingMessage", TextWrapping = TextWrapping.Wrap };
        _overlayProgress = new ProgressBar { Name = "LoadingProgress", IsIndeterminate = true, Height = 8 };
        var card = new Border
        {
            Name = "LoadingCard",
            MaxWidth = 600,
            Margin = new Thickness(16),
            Padding = new Thickness(24, 18),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Spacing = 12, Children = { _overlayMessage, _overlayProgress } }
        };
        SettingsPanelChrome.ApplySurfaceCardStyle(card);
        var backdrop = new Border { Opacity = .8 };
        backdrop.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        _overlay = new Border
        {
            Name = "LoadingOverlay",
            IsVisible = false,
            Child = new Grid { Children = { backdrop, card } }
        };
        return _overlay;
    }

    /// <summary>Attach once to the work area, outside the scientific drawing/export tree.</summary>
    public Control WithProgress(Control body, string title)
    {
        if (_overlay is not null) throw new InvalidOperationException("A progress overlay already exists.");
        _message.MaxWidth = 240;
        _message.TextTrimming = TextTrimming.CharacterEllipsis;
        _overlayProgress = new ProgressBar
        {
            Name = "AnalysisProgress",
            IsIndeterminate = true,
            Height = 6,
            Minimum = 0
        };
        _taskHost = new TaskProgressHost(body, title, _overlayProgress);
        _overlay = _taskHost.Overlay;
        _overlayMessage = _taskHost.Message;
        _elapsed = _taskHost.Elapsed;
        _overlayCancel = _taskHost.Cancel;
        _overlayCancel.Click += (_, _) => RequestCancellation();
        return _taskHost;
    }

    internal void RequestCancellation()
    {
        if (Kind != OperationStatusKind.Running || _cancelAction is null || _cancelRequested) return;
        _cancelRequested = true;
        _cancel.IsEnabled = false;
        if (_overlayCancel is not null) _overlayCancel.IsEnabled = false;
        _message.Text = UiLocalization.Text("正在取消…");
        if (_overlayMessage is not null) _overlayMessage.Text = _message.Text;
        _cancelAction.Invoke();
    }

    private void UpdateElapsed()
    {
        if (_elapsed is null || Kind != OperationStatusKind.Running) return;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_startedAt);
        // A dispatcher tick can land just before a whole second. Re-align to the
        // stopwatch instead of leaving the previous second on screen for another tick.
        _elapsedTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, 1000 - elapsed.Milliseconds));
        _elapsed.Text = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}"
            : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
    }

    public void Start(string message, Action? cancelAction, string? title = null)
    {
        if (_disposed) return;
        Kind = OperationStatusKind.Running;
        _cancelRequested = false;
        _startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _cancelAction = cancelAction;
        _message.Text = UiLocalization.Text(message);
        _message.IsVisible = _taskHost is null;
        _message.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        _progress.IsVisible = false;
        _progress.IsIndeterminate = true;
        if (_overlay is not null) _overlay.IsVisible = false;
        _taskHost?.Reset(title, cancelAction is not null);
        if (_overlayProgress is not null)
        {
            _overlayProgress.Value = 0;
            _overlayProgress.IsIndeterminate = true;
        }
        if (_overlayMessage is not null) _overlayMessage.Text = _message.Text;
        if (_overlayCancel is not null) _overlayCancel.IsEnabled = true;
        UpdateElapsed();
        if (_elapsed is not null) _elapsedTimer.Start();
        _longRunningHint.IsVisible = false;
        _cancel.IsEnabled = true;
        _cancel.IsVisible = cancelAction is not null && _overlay is null;
        _progressTimer.Stop();
        _progressTimer.Start();
        _longRunningTimer.Stop();
        if (_taskHost is null) _longRunningTimer.Start();
    }

    public void MarkSynced(string message)
    {
        SetFinalState(OperationStatusKind.Synced, message, ThemeResourceBindings.TextSuccess);
    }

    public void ReportProgress(long completed, long total, string message)
    {
        if (_disposed || Kind != OperationStatusKind.Running || _cancelRequested) return;
        _progress.IsIndeterminate = total <= 0;
        _progress.Minimum = 0;
        _progress.Maximum = Math.Max(1, total);
        _progress.Value = Math.Clamp(completed, 0, Math.Max(1, total));
        _progress.IsVisible = _overlay is null;
        _message.Text = message;
        if (_overlayProgress is not null)
        {
            _overlayProgress.IsIndeterminate = _progress.IsIndeterminate;
            _overlayProgress.Maximum = _progress.Maximum;
            _overlayProgress.Value = _progress.Value;
        }
        if (_overlayMessage is not null) _overlayMessage.Text = message;
    }

    public void MarkStale(string message)
    {
        SetFinalState(OperationStatusKind.Stale, message, ThemeResourceBindings.TextWarning);
    }

    public void MarkFailed(string message)
    {
        SetFinalState(OperationStatusKind.Failed, message, ThemeResourceBindings.TextError);
    }

    public void MarkIdle(string message)
    {
        SetFinalState(OperationStatusKind.Idle, message, ThemeResourceBindings.TextMuted);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _progressTimer.Stop();
        _longRunningTimer.Stop();
        _elapsedTimer.Stop();
        if (_overlay is not null) _overlay.IsVisible = false;
        _cancelAction = null;
    }

    private void SetFinalState(OperationStatusKind kind, string message, string foregroundResource)
    {
        Kind = kind;
        _cancelAction = null;
        _message.IsVisible = true;
        _message.Text = message;
        _message.BindThemeResource(TextBlock.ForegroundProperty, foregroundResource);
        _progressTimer.Stop();
        _longRunningTimer.Stop();
        _elapsedTimer.Stop();
        if (_overlay is not null) _overlay.IsVisible = false;
        _progress.IsVisible = false;
        _longRunningHint.IsVisible = false;
        _cancel.IsVisible = false;
        _cancel.IsEnabled = true;
    }
}
