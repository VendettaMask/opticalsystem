using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Services;

internal sealed record DocumentRecoveryEntry(int FormatVersion, string Id, string Name,
    string? OriginalPath, long Revision, long DocumentGeneration, DateTimeOffset CapturedAt,
    string Sha256);

internal sealed record DocumentRecoveryCandidate(string SessionDirectory, DocumentRecoveryEntry Entry)
{
    public override string ToString() => $"{Entry.Name} — {Entry.CapturedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}"
        + " · " + UiLocalization.Format("版本 {0}", Entry.Revision) + "\n"
        + (Entry.OriginalPath ?? UiLocalization.Text("未命名工程"));
}

// Only metadata published after a complete native save is offered for recovery.
// A live process holds owner.lock; other instances never retire its checkpoints.
internal sealed class DocumentRecoveryStore : IAsyncDisposable
{
    private readonly IOpticalDocumentService _documents;
    private readonly string _root;
    private readonly string _session;
    private readonly FileStream _owner;
    private readonly SemaphoreSlim _gate = new(1);
    private bool _stopped;
    private long _lastRevision = -1;
    internal const int MaximumListedEntries = 100;

    internal DocumentRecoveryStore(IOpticalDocumentService documents, string root)
    {
        _documents = documents;
        var requestedRoot = Path.GetFullPath(root);
        Directory.CreateDirectory(requestedRoot);
        if ((File.GetAttributes(requestedRoot) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("恢复目录本身不能是符号链接或目录联接。");
        // Establish one physical trust boundary. OS-owned parents may be aliases
        // (for example macOS /var); links within the recovery root remain forbidden.
        _root = CanonicalDirectory(requestedRoot);
        CheckPath(_root);
        _session = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_session);
        _owner = new FileStream(Path.Combine(_session, "owner.lock"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None);
    }

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpticalSystemDesign", "Recovery");

    internal async Task<bool> CheckpointAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await CheckpointCoreAsync(cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task<bool> CheckpointCoreAsync(CancellationToken cancellationToken)
    {
        if (_stopped) return false;
        var before = _documents.GetRecoveryState();
        RetireOtherGenerations(before);
        if (!before.IsDirty)
        {
            RetireSavedCopies(before);
            return false;
        }
        if (before.Revision == _lastRevision) return false;
        var id = Guid.NewGuid().ToString("N");
        var project = Path.Combine(_session, id + ".staropt");
        var metadataPath = Path.Combine(_session, id + ".json");
        try
        {
            var source = await _documents.WriteRecoveryCopyAsync(project, cancellationToken).ConfigureAwait(false);
            if (source is null) return false;
            var current = _documents.GetRecoveryState();
            if (source.DocumentGeneration != current.DocumentGeneration
                || !current.IsDirty && current.Revision >= source.Revision)
            {
                File.Delete(project);
                return false;
            }
            var entry = new DocumentRecoveryEntry(1, id, source.Name, source.OriginalPath,
                source.Revision, source.DocumentGeneration, DateTimeOffset.UtcNow, Hash(project));
            await BoundedApplicationFile.WriteAllTextAtomicAsync(metadataPath,
                JsonSerializer.Serialize(entry), 64 * 1024, "Document recovery metadata", cancellationToken).ConfigureAwait(false);
            _lastRevision = source.Revision;
            foreach (var old in OwnEntries().OrderByDescending(e => e.CapturedAt).Skip(2)) DeleteOwn(old);
            return true;
        }
        catch
        {
            // An unpublished file is not a recovery checkpoint. Keep the
            // previous published copies and avoid repeated orphan growth.
            if (!File.Exists(metadataPath) && File.Exists(project)) File.Delete(project);
            throw;
        }
    }

    internal IReadOnlyList<DocumentRecoveryCandidate> ListCandidates(bool startupOnly = false)
    {
        var candidates = new List<DocumentRecoveryCandidate>();
        foreach (var session in Directory.EnumerateDirectories(_root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(session), "N", out _) || session == _session) continue;
            try
            {
                using var probe = ProbeSession(session);
                foreach (var metadata in Directory.EnumerateFiles(session, "*.json"))
                {
                    try
                    {
                        var entry = ReadEntry(metadata);
                        if (startupOnly && File.Exists(SeenPath(session, entry))) continue;
                        var project = Path.Combine(session, entry.Id + ".staropt");
                        if (Hash(project) == entry.Sha256)
                        {
                            candidates.Add(new(session, entry));
                            if (candidates.Count > MaximumListedEntries)
                                candidates.Remove(candidates.MinBy(c => c.Entry.CapturedAt)!);
                        }
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException
                        or JsonException or InvalidDataException)
                    { }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return candidates.OrderByDescending(c => c.Entry.CapturedAt).Take(MaximumListedEntries).ToArray();
    }

    // Scope the receipt to the exact checkpoint, never to the project name or path.
    // Keep it separate so dismissing a prompt cannot rewrite a recovery file.
    private static string SeenPath(string session, DocumentRecoveryEntry entry) =>
        Path.Combine(session, $"{entry.Id}.{entry.Sha256}.seen");

    internal bool MarkSeen(IEnumerable<DocumentRecoveryCandidate> entries)
    {
        var complete = true;
        foreach (var candidate in entries)
        {
            try
            {
                using var probe = ProbeSession(candidate.SessionDirectory);
                ValidateEntry(candidate);
                var marker = SeenPath(candidate.SessionDirectory, candidate.Entry);
                if (File.Exists(marker)) continue;
                using var receipt = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or JsonException or InvalidDataException)
            {
                complete = false;
            }
        }
        return complete;
    }

    internal async Task RestoreAsync(DocumentRecoveryCandidate candidate, CancellationToken cancellationToken = default)
    {
        // Opening the recovered document also queues a checkpoint on the UI thread.
        // Serialize both steps so that tick cannot consume the new revision first.
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_stopped, this);
            using var probe = ProbeSession(candidate.SessionDirectory);
            var project = ValidateCandidate(candidate);
            await _documents.RestoreRecoveryCopyAsync(project, cancellationToken).ConfigureAwait(false);
            // Publish a replacement first, so a second crash during recovery loses nothing.
            if (!await CheckpointCoreAsync(cancellationToken).ConfigureAwait(false))
                throw new IOException("已恢复工程，但新的恢复副本未写入；原恢复副本保留。");
            DeleteValidatedCopy(candidate);
        }
        finally { _gate.Release(); }
    }

    internal void DeleteCandidate(DocumentRecoveryCandidate candidate)
    {
        using var probe = ProbeSession(candidate.SessionDirectory);
        DeleteValidatedCopy(candidate);
    }

    private void DeleteValidatedCopy(DocumentRecoveryCandidate candidate)
    {
        _ = ValidateCandidate(candidate);
        File.Delete(Path.Combine(candidate.SessionDirectory, candidate.Entry.Id + ".json"));
        File.Delete(Path.Combine(candidate.SessionDirectory, candidate.Entry.Id + ".staropt"));
        File.Delete(SeenPath(candidate.SessionDirectory, candidate.Entry));
    }

    private FileStream? ProbeSession(string directory)
    {
        var session = Path.GetFullPath(directory);
        if (!string.Equals(Path.GetDirectoryName(session), _root, PathComparison)
            || !Guid.TryParseExact(Path.GetFileName(session), "N", out _))
            throw new InvalidDataException("恢复副本不属于本恢复目录。");
        CheckPath(session);
        var lockPath = Path.Combine(session, "owner.lock");
        CheckPath(lockPath);
        return File.Exists(lockPath)
            ? new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None) : null;
    }

    private void ValidateEntry(DocumentRecoveryCandidate candidate)
    {
        if (!Guid.TryParseExact(candidate.Entry.Id, "N", out _))
            throw new InvalidDataException("恢复副本身份无效。");
        var entry = ReadEntry(Path.Combine(candidate.SessionDirectory, candidate.Entry.Id + ".json"));
        if (entry != candidate.Entry) throw new InvalidDataException("恢复副本已变化，请重新打开列表。");
    }

    private string ValidateCandidate(DocumentRecoveryCandidate candidate)
    {
        ValidateEntry(candidate);
        var project = Path.Combine(candidate.SessionDirectory, candidate.Entry.Id + ".staropt");
        if (Hash(project) != candidate.Entry.Sha256) throw new InvalidDataException("恢复副本校验失败；原工程保持不变。");
        return project;
    }

    private DocumentRecoveryEntry ReadEntry(string path)
    {
        CheckPath(path);
        var entry = JsonSerializer.Deserialize<DocumentRecoveryEntry>(
            BoundedApplicationFile.ReadAllText(path, 64 * 1024, "Document recovery metadata"))
            ?? throw new InvalidDataException("恢复记录为空。");
        if (entry.FormatVersion != 1 || !Guid.TryParseExact(entry.Id, "N", out _)
            || Path.GetFileNameWithoutExtension(path) != entry.Id || entry.Revision < 0
            || entry.Sha256 is not { Length: 64 } || !entry.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("恢复记录无效。");
        return entry;
    }

    private IReadOnlyList<DocumentRecoveryEntry> OwnEntries()
    {
        var entries = new List<DocumentRecoveryEntry>();
        foreach (var metadata in Directory.EnumerateFiles(_session, "*.json"))
        {
            try { entries.Add(ReadEntry(metadata)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or JsonException or InvalidDataException)
            {
                // Preserve unreadable/unknown records for diagnosis. One bad
                // checkpoint must not block new copies or normal owner release.
            }
        }
        return entries;
    }

    private void RetireOtherGenerations(DocumentRecoveryState current)
    {
        foreach (var entry in OwnEntries().Where(e => e.DocumentGeneration != current.DocumentGeneration)) DeleteOwn(entry);
    }

    private void RetireSavedCopies(DocumentRecoveryState current)
    {
        foreach (var entry in OwnEntries().Where(e => e.Revision <= current.Revision)) DeleteOwn(entry);
    }

    private void DeleteOwn(DocumentRecoveryEntry entry)
    {
        File.Delete(Path.Combine(_session, entry.Id + ".json"));
        File.Delete(Path.Combine(_session, entry.Id + ".staropt"));
    }

    private string Hash(string path)
    {
        CheckPath(path);
        using var stream = BoundedApplicationFile.OpenRead(path, 1024L * 1024 * 1024, "Recovery project");
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private void CheckPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!string.Equals(fullPath, _root, PathComparison)
            && !fullPath.StartsWith(_root + Path.DirectorySeparatorChar, PathComparison))
            throw new InvalidDataException("恢复路径超出本恢复目录。");
        for (var item = fullPath; !string.IsNullOrEmpty(item); item = Path.GetDirectoryName(item))
        {
            if (Path.Exists(item) && (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("恢复目录不能包含符号链接或目录联接。");
        }
    }

    private static string CanonicalDirectory(string path, int depth = 0)
    {
        if (depth >= 40) throw new InvalidDataException("恢复目录的父路径包含循环链接。");
        var fullPath = Path.GetFullPath(path);
        var current = Path.GetPathRoot(fullPath)!;
        foreach (var segment in fullPath[current.Length..].Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            var info = new DirectoryInfo(current);
            if ((info.Attributes & FileAttributes.ReparsePoint) == 0) continue;
            var target = info.ResolveLinkTarget(returnFinalTarget: true)
                ?? throw new InvalidDataException("无法解析恢复目录的父路径链接。");
            current = CanonicalDirectory(target.FullName, depth + 1);
        }
        return Path.TrimEndingDirectorySeparator(current);
    }

    internal async Task StopAsync(bool cleanExit)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_stopped) return;
            if (cleanExit) foreach (var entry in OwnEntries()) DeleteOwn(entry);
            _stopped = true;
            _owner.Dispose();
            if (cleanExit)
            {
                File.Delete(Path.Combine(_session, "owner.lock"));
                if (!Directory.EnumerateFileSystemEntries(_session).Any()) Directory.Delete(_session);
            }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() => await StopAsync(false).ConfigureAwait(false);
}
