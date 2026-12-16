using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class NonSequentialAnalysisService
{
    private readonly object _executionGate = new();
    private NonSequentialTraceControl? _activeTraceControl;
    private NonSequentialTraceProgressDto? _traceProgress;
    private (DatabaseCacheKey Key, NonSequentialBranchIndex Index)? _branchIndex;

    private NonSequentialBranchIndex GetBranchIndex(string path, long length,
        NonSequentialRayDatabaseReader reader, CancellationToken cancellationToken)
    {
        var key = DatabaseCacheKey.Create(path, "", reader.Header.SceneHash, length,
            reader.Header, reader.BranchCount);
        NonSequentialBranchIndex? index;
        lock (_cacheGate) index = _branchIndex is { } cached && cached.Key == key ? cached.Index : null;
        if (index is null || !reader.IsBranchIndexCompatible(index))
        {
            index = reader.BuildBranchIndex(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_cacheGate) _branchIndex = (key, index);
        }
        return index;
    }

    public NonSequentialBranchPowerDto GetRayDatabaseBranchPower(
        string path, long branchId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        NonSequentialDocument document;
        Core.Materials.MaterialRegistry materials;
        long revision;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
            revision = Workspace.Revision;
        }
        using var stream = new FileStream(Path.GetFullPath(path), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        var index = GetBranchIndex(stream.Name, stream.Length, reader, cancellationToken);
        var report = NonSequentialPowerComparison.ReadBranch(document, materials, reader, index, branchId, cancellationToken);
        lock (Gate)
        {
            if (Workspace.Revision != revision)
                throw new InvalidOperationException("光线数据库与当前场景不一致，请重新追迹后再对照。");
        }
        return new(report, document.Objects.Select((item, i) => (item.Id, Number: i + 1))
            .ToDictionary(x => x.Id, x => x.Number));
    }

    public NonSequentialRayBranchDetailsDto GetRayDatabaseBranch(
        string path, long branchId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        var index = GetBranchIndex(path, stream.Length, reader, cancellationToken);
        var branch = reader.ReadBranchById(branchId, index, cancellationToken)
            ?? throw new KeyNotFoundException($"光线数据库没有分支 {branchId}。");
        var parent = branch.ParentId is { } id ? reader.ReadBranchById(id, index, cancellationToken) : null;
        var children = reader.ReadChildBranches(branchId, index, count: 1000, cancellationToken: cancellationToken);
        Dictionary<Guid, NonSequentialRayDatabaseObject> objects;
        lock (Gate)
        {
            var current = Runtime.CurrentNonSequentialDocument;
            var renamed = reader.Header.Objects.Any(o => current.TryFindObject(o.Id, out var item) && item.Name != o.Name);
            objects = DatabaseObjects(reader.Header,
                renamed && !reader.IsStale(current, Runtime.CurrentOptic.Materials) ? current : null);
        }
        return new(MapBranch(branch, objects), parent is null ? null : MapBranch(parent, objects),
            children.Branches.Select(child => MapBranch(child, objects)).ToArray(), children.Total);
    }

    public NonSequentialTraceProgressDto? GetTraceProgress()
    {
        lock (_executionGate)
            return _activeTraceControl is null ? null : _traceProgress is { } progress
                ? progress with { IsPaused = _activeTraceControl.IsPaused } : null;
    }

    public void PauseTrace()
    {
        lock (_executionGate) _activeTraceControl?.Pause();
    }

    public void ResumeTrace()
    {
        lock (_executionGate) _activeTraceControl?.Resume();
    }

    private sealed class TraceProgressObserver(Action<NonSequentialTraceProgress> report)
        : IProgress<NonSequentialTraceProgress>
    {
        public void Report(NonSequentialTraceProgress value) => report(value);
    }
}
