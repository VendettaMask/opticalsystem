using System.Collections.Concurrent;

namespace OpticalSystemDesign.Application.Services;

/// <summary>Owns only a completed STARRDB created by this process. A failed cleanup
/// can be retried on managed process exit without sweeping the user's temp directory.</summary>
internal sealed class NonSequentialTemporaryDatabase
{
    private static readonly ConcurrentDictionary<NonSequentialTemporaryDatabase, byte> Active = new();
    private readonly string _path;
    private readonly long _length;
    private readonly DateTime _modifiedUtc;
    private readonly byte[] _prefix;

    static NonSequentialTemporaryDatabase()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            foreach (var lease in Active.Keys) lease.Release();
        };
    }

    internal NonSequentialTemporaryDatabase(string path, FileStream file)
    {
        _path = path;
        _length = file.Length;
        _modifiedUtc = File.GetLastWriteTimeUtc(file.SafeFileHandle);
        // Includes the format marker and SHA256 of the validated header. Avoid
        // parsing a potentially unrelated replacement on shutdown.
        _prefix = new byte[Math.Min(128, _length)];
        file.Position = 0;
        file.ReadExactly(_prefix);
    }

    public void Register() => Active.TryAdd(this, 0);
    public void Relinquish() => Active.TryRemove(this, out _);

    public void Release()
    {
        if (!Active.ContainsKey(this)) return;
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            // A file may have been replaced after a workspace switch or an external lock.
            if (file.Length == _length && File.GetLastWriteTimeUtc(file.SafeFileHandle) == _modifiedUtc)
            {
                Span<byte> prefix = stackalloc byte[_prefix.Length];
                file.ReadExactly(prefix);
                if (prefix.SequenceEqual(_prefix)) File.Delete(_path);
            }
            Relinquish();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or EndOfStreamException)
        {
            Relinquish();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another process may have the file open without delete sharing.
        }
    }
}
