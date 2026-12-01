using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace OpticalSystemDesign.App.Controls;

/// <summary>One delayed loading surface per window; overlapping operations cannot hide each other's feedback.</summary>
internal sealed class LoadingOverlayHost : Grid, IDisposable
{
    private readonly Control _content;
    private readonly OperationStatusBar _status = new();
    private readonly SortedDictionary<long, string> _operations = new();
    private bool _previousHitTesting;
    private long _sequence;
    private bool _disposed;

    public LoadingOverlayHost(Control content)
    {
        Name = "WindowLoadingHost";
        _content = content;
        _previousHitTesting = content.IsHitTestVisible;
        Children.Add(content);
        Children.Add(_status.CreateLoadingOverlay());
        AddHandler(KeyDownEvent, (_, e) => { if (IsRunning) e.Handled = true; }, RoutingStrategies.Tunnel);
    }

    public bool IsRunning => _operations.Count > 0;
    public event EventHandler? RunningChanged;

    public async Task RunAsync(string message, Func<Task> operation)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ++_sequence;
        var wasRunning = IsRunning;
        _operations.Add(id, message);
        if (!wasRunning)
        {
            _previousHitTesting = _content.IsHitTestVisible;
            _content.IsHitTestVisible = false;
            _status.Start(message, cancelAction: null);
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
        else _status.ReportProgress(0, 0, Services.UiLocalization.Text(message));
        try
        {
            await operation();
        }
        finally
        {
            if (!_disposed)
            {
                var wasLatest = _operations.Keys.Last() == id;
                _operations.Remove(id);
                if (!IsRunning)
                {
                    _status.MarkIdle(string.Empty);
                    _content.IsHitTestVisible = _previousHitTesting;
                    RunningChanged?.Invoke(this, EventArgs.Empty);
                }
                else if (wasLatest)
                    _status.ReportProgress(0, 0, Services.UiLocalization.Text(_operations.Values.Last()));
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _operations.Clear();
        _content.IsHitTestVisible = _previousHitTesting;
        _status.Dispose();
    }
}
