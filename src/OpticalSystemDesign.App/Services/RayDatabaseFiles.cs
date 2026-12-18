using Avalonia.Platform.Storage;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Services;

internal sealed class RayDatabaseFiles(string? directory = null)
{
    internal string Folder { get; } = Path.GetFullPath(directory ?? OpticalUserDirectories.RayDatabases);

    internal string ResolveOutput(string? path, string sceneName) =>
        string.IsNullOrWhiteSpace(path) ? NewPath(sceneName) : Path.GetFullPath(path.Trim(), Folder);

    internal string NewPath(string sceneName)
    {
        var name = new string(sceneName.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(48).ToArray()).Trim();
        if (name.Length == 0) name = "Trace";
        return Path.Combine(Folder, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}.starrdb");
    }

    private static FilePickerFileType DatabaseType() =>
        new(UiLocalization.Text("STAR 光线数据库")) { Patterns = new[] { "*.starrdb" } };

    private async Task<IStorageFolder?> StartFolderAsync(IStorageProvider storage)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            return await storage.TryGetFolderFromPathAsync(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An inaccessible default folder must not prevent choosing another location.
            return null;
        }
    }

    internal async Task<string?> OpenAsync(IStorageProvider storage)
    {
        using var folder = await StartFolderAsync(storage);
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiLocalization.Text("打开非序列光线数据库"),
            SuggestedStartLocation = folder,
            AllowMultiple = false,
            FileTypeFilter = [DatabaseType()]
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    internal async Task<string?> SaveAsync(IStorageProvider storage, string sceneName)
    {
        using var folder = await StartFolderAsync(storage);
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiLocalization.Text("保存非序列光线数据库"),
            SuggestedStartLocation = folder,
            SuggestedFileName = Path.GetFileName(NewPath(sceneName)),
            DefaultExtension = "starrdb",
            FileTypeChoices = [DatabaseType()]
        });
        return file?.TryGetLocalPath();
    }
}
