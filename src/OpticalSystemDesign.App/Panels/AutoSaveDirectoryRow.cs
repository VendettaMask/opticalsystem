using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Panels;

internal sealed class AutoSaveDirectoryRow : StackPanel
{
    private readonly TextBox _directory = UiLocalization.Preserve(new TextBox
    {
        Name = "AutoSaveDirectory", MinWidth = 0, TextWrapping = TextWrapping.Wrap
    });
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };

    internal AutoSaveDirectoryRow(Window owner, string directory)
    {
        Name = "AutoSaveDirectoryRow";
        _directory.Text = directory;
        Margin = new Thickness(16, 10, 24, 10);

        var browse = new Button { Name = "AutoSaveBrowse", Content = "浏览…" };
        browse.Click += async (_, _) =>
        {
            try
            {
                var folders = await owner.StorageProvider.OpenFolderPickerAsync(new()
                {
                    Title = UiLocalization.Text("选择自动保存目录"),
                    AllowMultiple = false
                });
                if (folders.Count == 0) return;
                using var folder = folders[0];
                _directory.Text = folder.TryGetLocalPath() ?? throw new IOException(UiLocalization.Text("请选择本地文件位置"));
                _error.IsVisible = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                _error.Text = ex.Message;
                _error.IsVisible = true;
            }
        };
        var path = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { _directory, browse } };
        Grid.SetColumn(browse, 1);
        var label = new TextBlock { Text = "自动保存目录", FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Children.Add(new ResponsiveTwoPaneGrid(label, path, "156,10,*", "Auto,4,Auto", 570));
        _error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        Children.Add(_error);
        AutomationProperties.SetName(_directory, UiLocalization.Text("自动保存目录"));
    }

    internal bool Matches(string query) =>
        UiLocalization.Text("自动保存目录").Contains(query, StringComparison.OrdinalIgnoreCase)
        || (_directory.Text?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    internal void Reset()
    {
        _directory.Text = ProjectAutoSave.DefaultDirectory;
        _error.IsVisible = false;
    }

    internal string ReadDirectory() => ProjectAutoSave.NormalizeDirectory(_directory.Text ?? "");
}
