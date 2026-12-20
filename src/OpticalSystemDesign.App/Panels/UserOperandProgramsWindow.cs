using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

/// <summary>Explicit local program binding, separate from portable project data.</summary>
public sealed class UserOperandProgramsWindow : Window
{
    private readonly IOptimizationService _optimization;
    private readonly AppSettings? _settings;
    private readonly ComboBox _number = new()
    {
        Name = "UserOperandProgramNumber",
        MinWidth = 100,
        ItemsSource = Enumerable.Range(0, 100).Select(number => $"UDOC{number:00}").ToArray()
    };
    private readonly TextBox _path = new() { Name = "UserOperandProgramPath", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _closed, _binding;
    public UserOperandProgramsWindow(IOptimizationService optimization, AppSettings? settings = null, int initialNumber = 0)
    {
        _optimization = optimization; _settings = settings;
        Title = "UDOC 程序"; Width = 680; Height = 380; MinWidth = 360; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var choose = new Button { ContentTemplate = LocalIconLabel.Template("file-open"), Name = "UserOperandProgramChoose", Content = "选择程序" };
        choose.Click += async (_, _) => await ChooseAsync();
        var remove = new Button { ContentTemplate = LocalIconLabel.Template("action-remove"), Name = "UserOperandProgramRemove", Content = "移除绑定" }; remove.Click += (_, _) => Change(null);
        var close = new Button { ContentTemplate = LocalIconLabel.Template("x"), Content = "关闭" }; close.Click += (_, _) => Close();
        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "程序编号", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _number } },
                new TextBlock { Text = "选择使用本软件 API 编译的本地程序。", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Data=0 执行程序；Data=1..1000 读取本轮已写入的结果。", TextWrapping = TextWrapping.Wrap },
                _path, _status
            }
        };
        var footer = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { choose, remove, close } };
        var root = new DockPanel { Margin = new Thickness(16) }; DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(footer); root.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Content = root; _number.SelectionChanged += (_, _) => LoadSelected(); _number.SelectedIndex = Math.Clamp(initialNumber, 0, 99);
        ThemeChrome.ApplyDialogDecoration(this); DisplayTypography.Apply(this); UiLocalization.Attach(this);
        Closed += (_, _) => _closed = true;
    }
    private void LoadSelected()
    {
        _path.Text = _optimization.GetUserOperandPrograms().FirstOrDefault(binding => binding.Number == _number.SelectedIndex)?.ExecutablePath ?? "";
        _status.Text = "";
    }
    private async Task ChooseAsync()
    {
        if (_binding || _closed) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiLocalization.Text("选择程序"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(UiLocalization.Text("外部程序")) { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*"] }]
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path is null) { _status.Text = UiLocalization.Text("请选择本地可执行文件。"); return; }
        var old = _optimization.GetUserOperandPrograms().FirstOrDefault(binding => binding.Number == _number.SelectedIndex);
        try
        {
            var number = _number.SelectedIndex;
            _binding = true; _number.IsEnabled = false;
            var binding = await Task.Run(() => _optimization.BindUserOperandProgram(number, path));
            if (_closed)
            {
                _optimization.RemoveUserOperandProgram(number);
                if (old is not null) _optimization.RestoreUserOperandProgram(old);
                return;
            }
            Change(binding, old, previousKnown: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { _status.Text = exception.Message; }
        finally { _binding = false; if (!_closed) _number.IsEnabled = true; }
    }
    private void Change(UserOperandProgramDto? replacement, UserOperandProgramDto? previous = null, bool previousKnown = false)
    {
        var number = _number.SelectedIndex;
        if (!previousKnown) previous = _optimization.GetUserOperandPrograms().FirstOrDefault(binding => binding.Number == number);
        var oldSettings = _settings?.UserOperandPrograms.ToList();
        try
        {
            if (replacement is null) _optimization.RemoveUserOperandProgram(number);
            else _optimization.RestoreUserOperandProgram(replacement);
            if (_settings is not null)
            {
                _settings.UserOperandPrograms = _optimization.GetUserOperandPrograms().ToList();
                if (!_settings.TrySave(out var error)) throw new InvalidOperationException(error);
            }
            LoadSelected(); _status.Text = UiLocalization.Text(replacement is null ? "程序绑定已移除。" : "程序已绑定。");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _optimization.RemoveUserOperandProgram(number);
            if (previous is not null) _optimization.RestoreUserOperandProgram(previous);
            if (_settings is not null && oldSettings is not null) _settings.UserOperandPrograms = oldSettings;
            _status.Text = exception.Message;
        }
    }
}
