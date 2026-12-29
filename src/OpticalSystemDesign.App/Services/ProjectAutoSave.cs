using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Services;

// Durable copies are independent of the temporary checkpoints removed on a clean exit.
internal sealed class ProjectAutoSave(IOpticalDocumentService documents)
{
    private (long Generation, long Revision, string Directory)? _published;

    internal static string DefaultDirectory
    {
        get
        {
            var parent = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(parent))
                parent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(parent, "OpticalSystemDesign", "AutoSave");
        }
    }

    internal static string NormalizeDirectory(string directory)
    {
        directory = directory.Trim();
        if (!Path.IsPathFullyQualified(directory))
            throw new ArgumentException(UiLocalization.Text("请选择自动保存文件夹或输入完整路径。"));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    internal static void CheckWritable(string directory)
    {
        Directory.CreateDirectory(directory);
        using var probe = new FileStream(Path.Combine(directory, Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    internal async Task<string?> SaveIfChangedAsync(string directory, CancellationToken cancellationToken = default)
    {
        var current = documents.GetRecoveryState();
        if (!current.IsDirty || _published == (current.DocumentGeneration, current.Revision, directory)) return null;
        cancellationToken.ThrowIfCancellationRequested();
        var folder = NormalizeDirectory(directory);
        Directory.CreateDirectory(folder);
        var pending = Path.Combine(folder, $".{Guid.NewGuid():N}.staropt");
        try
        {
            var saved = await documents.WriteRecoveryCopyAsync(pending, cancellationToken).ConfigureAwait(false);
            if (saved is null) return null;
            cancellationToken.ThrowIfCancellationRequested();
            var label = string.IsNullOrWhiteSpace(saved.OriginalPath)
                ? saved.Name : Path.GetFileNameWithoutExtension(saved.OriginalPath);
            var invalid = Path.GetInvalidFileNameChars();
            var stem = new string(label.Take(64).Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
            if (stem.Length == 0) stem = "Untitled";
            var target = Path.Combine(folder, $"{stem} - {DateTime.Now:yyyyMMdd-HHmmss-fff} - {Path.GetRandomFileName()[..6]}.staropt");
            File.Move(pending, target, overwrite: false);
            _published = (saved.DocumentGeneration, saved.Revision, directory);
            return target;
        }
        finally
        {
            if (File.Exists(pending)) File.Delete(pending);
        }
    }
}
