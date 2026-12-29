using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private DocumentRecoveryStore? _recovery;
    private DispatcherTimer? _recoveryTimer;
    private bool _checkpointRunning;
    private bool _checkpointRequested;
    private bool _showingRecovery;
    private ProjectAutoSave? _autoSave;
    private DispatcherTimer? _autoSaveTimer;
    private Task _autoSaveWrite = Task.CompletedTask;

    private void ConfigureAutoSave()
    {
        var interval = TimeSpan.FromMinutes(_settings.AutoSaveIntervalMinutes);
        if (_autoSaveTimer is null)
        {
            _autoSave = new ProjectAutoSave(_application.Documents);
            _autoSaveTimer = new DispatcherTimer { Interval = interval };
            _autoSaveTimer.Tick += OnAutoSaveTick;
            _autoSaveTimer.Start();
        }
        else if (_autoSaveTimer.Interval != interval)
        {
            _autoSaveTimer.Stop();
            _autoSaveTimer.Interval = interval;
            _autoSaveTimer.Start();
        }
    }

    private void OnAutoSaveTick(object? sender, EventArgs args)
    {
        if (_closed || _closeInProgress || !_autoSaveWrite.IsCompleted || _autoSave is null) return;
        _autoSaveWrite = SaveProjectCopyAsync(_autoSave, _settings.AutoSaveDirectory);
    }

    private async Task SaveProjectCopyAsync(ProjectAutoSave autoSave, string directory)
    {
        try
        {
            var path = await Task.Run(() => autoSave.SaveIfChangedAsync(directory));
            if (path is not null && !_closed)
                _statusText.Text = UiLocalization.Format("已自动保存工程副本：{0}", path);
        }
        catch (Exception error)
        {
            if (!_closed) _statusText.Text = UiLocalization.Format("工程自动保存失败：{0}", error.Message);
        }
    }

    internal async Task StartDocumentRecoveryAsync(string? directory = null)
    {
        if (_closed) return;
        ConfigureAutoSave();
        if (_recovery is not null) return;
        try { EnsureRecoveryStore(directory); }
        catch (Exception error) { _statusText.Text = $"工程恢复保护未启动：{error.Message}"; return; }
        try { await ShowDocumentRecoveryAsync(startupOnly: true); }
        catch (Exception error) { _statusText.Text = UiLocalization.Text($"工程恢复失败：{error.Message}"); }
    }

    private DocumentRecoveryStore EnsureRecoveryStore(string? directory = null)
    {
        if (_recovery is null)
        {
            _recovery = new(_application.Documents, directory ?? DocumentRecoveryStore.DefaultDirectory);
            _recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _recoveryTimer.Tick += OnRecoveryTick;
            _recoveryTimer.Start();
        }
        return _recovery;
    }

    private async void OnRecoveryTick(object? sender, EventArgs args)
    {
        if (_closed || _closeInProgress || _recovery is null) return;
        if (_checkpointRunning) { _checkpointRequested = true; return; }
        _checkpointRunning = true;
        try { await Task.Run(() => _recovery.CheckpointAsync()); }
        catch (Exception error) { if (!_closed) _statusText.Text = $"工程恢复副本未保存：{error.Message}"; }
        finally
        {
            _checkpointRunning = false;
            if (_checkpointRequested && !_closed)
            {
                _checkpointRequested = false;
                Dispatcher.UIThread.Post(() => OnRecoveryTick(null, EventArgs.Empty));
            }
        }
    }

    private Task ShowDocumentRecoveryAsync() => ShowDocumentRecoveryAsync(startupOnly: false);

    private async Task ShowDocumentRecoveryAsync(bool startupOnly)
    {
        if (_closed || _closeInProgress || _showingRecovery) return;
        _showingRecovery = true;
        try
        {
            var store = EnsureRecoveryStore();
            var entries = await Task.Run(() => store.ListCandidates(startupOnly));
            if (_closed || _closeInProgress) return;
            if (entries.Count == 0)
            {
                if (!startupOnly) _statusText.Text = UiLocalization.Text("没有需要恢复的工程副本。");
                return;
            }

            var chosen = await ChooseRecoveryCopyAsync(entries);
            if (_closed || _closeInProgress) return;
            if (chosen is null)
            {
                await RememberAsync(entries);
                return;
            }
            if (!await ConfirmUnsavedChangesAsync("恢复未保存工程")) return;
            await OpenWorkbenchDocumentAsync("正在打开文件…", () => store.RestoreAsync(chosen));
            _statusText.Text = UiLocalization.Text("工程已恢复；请另存为 STAROPT 工程。原文件未被覆盖。");
            // Older checkpoints stay available in Help. Newer revisions and unrelated crashes still prompt.
            await RememberAsync(entries.Where(c => c.SessionDirectory == chosen.SessionDirectory
                && c.Entry.DocumentGeneration == chosen.Entry.DocumentGeneration
                && c.Entry.Revision < chosen.Entry.Revision));

            async Task RememberAsync(IEnumerable<DocumentRecoveryCandidate> copies)
            {
                if (!await Task.Run(() => store.MarkSeen(copies)) && !_closed)
                    _statusText.Text = UiLocalization.Text("未能记录部分副本的提醒状态，下次启动时可能再次提示。");
            }
        }
        finally { _showingRecovery = false; }
    }

    private Task<DocumentRecoveryCandidate?> ChooseRecoveryCopyAsync(IReadOnlyList<DocumentRecoveryCandidate> entries)
    {
        var dialog = new Window
        {
            Name = "RecoveryDialog",
            Title = "恢复未保存工程",
            Width = 680,
            Height = 440,
            MinWidth = 480,
            MinHeight = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var list = new ListBox { ItemsSource = entries, SelectedIndex = 0 };
        var restore = new Button { Name = "RestoreRecovery", Content = "恢复所选工程", MinWidth = 120 };
        restore.Classes.Add("accent");
        var later = new Button { Name = "KeepRecovery", Content = "保留并关闭", MinWidth = 110 };
        restore.Click += (_, _) => dialog.Close(list.SelectedItem as DocumentRecoveryCandidate);
        later.Click += (_, _) => dialog.Close(null);
        var content = new Grid { Margin = new Avalonia.Thickness(20), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = "恢复后请另存工程，原文件保持不变。关闭后不再提醒列表中的副本，仍可从“帮助 → 恢复未保存工程”打开。",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });
        Grid.SetRow(list, 1); content.Children.Add(list);
        var buttons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            ItemSpacing = 12,
            LineSpacing = 6,
            Children = { restore, later }
        };
        Grid.SetRow(buttons, 2); content.Children.Add(buttons); dialog.Content = content;
        return dialog.ShowDialog<DocumentRecoveryCandidate?>(this);
    }
}
