using System.Diagnostics;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

internal abstract class NonSequentialResultSession : IDisposable
{
    private readonly object _gate = new();
    private readonly IWorkspaceEventStream _events;
    private Selection? _selection;
    private long _publicationGeneration;

    protected NonSequentialResultSession(IWorkspaceEventStream events)
    {
        _events = events;
        _events.Changed += OnWorkspaceChanged;
    }

    public event EventHandler? Changed;

    public long PublicationGeneration
    {
        get { lock (_gate) return _publicationGeneration; }
    }

    public bool TryPublish(
        NonSequentialTraceSessionDto session,
        bool ownsDatabase,
        long expectedPublicationGeneration,
        Action publishFile,
        bool notifyChanged = true,
        string? stagedPath = null,
        IReadOnlyList<NonSequentialDetectorFrame>? frames = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(publishFile);
        Selection? previous;
        lock (_gate)
        {
            if (_publicationGeneration != expectedPublicationGeneration)
            {
                return false;
            }

            // Validate while the file is still owned by the trace's finally block.
            // Keep the same read handle through the atomic no-replace rename.
            using var identityStream = new FileStream(stagedPath ?? session.RayDatabasePath,
                FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var identityReader = new NonSequentialRayDatabaseReader(identityStream);
            var path = Path.GetFullPath(session.RayDatabasePath);
            var lease = ownsDatabase ? new NonSequentialTemporaryDatabase(path, identityStream) : null;
            var next = new Selection(
                path,
                session.FilterExpression,
                session,
                identityStream.Length,
                File.GetLastWriteTimeUtc(identityStream.SafeFileHandle),
                identityReader.Header,
                lease, frames);
            publishFile();
            lease?.Register();
            previous = _selection;
            _selection = next;
        }
        DeleteOwned(previous, session.RayDatabasePath);
        if (notifyChanged)
        {
            NotifyChanged();
        }

        return true;
    }

    public bool TryPublishDetectors(NonSequentialTraceSessionDto session,
        IReadOnlyList<NonSequentialDetectorFrame> frames, long expectedGeneration)
    {
        Selection? previous;
        lock (_gate)
        {
            if (_publicationGeneration != expectedGeneration) return false;
            previous = _selection;
            _selection = new Selection(string.Empty, session.FilterExpression, session, 0, default, null, Frames: frames);
        }
        DeleteOwned(previous);
        return true;
    }

    // Frames belong to the published snapshot, not to a path or the most recently requested filter.
    public IReadOnlyList<NonSequentialDetectorFrame>? PublishedFrames(string path, string? filter,
        string sceneHash, FileStream? stream, NonSequentialRayDatabaseReader? reader) =>
        PublishedFrames(SelectionSnapshot(), path, filter, sceneHash, stream, reader);

    private static IReadOnlyList<NonSequentialDetectorFrame>? PublishedFrames(Selection? selection,
        string path, string? filter, string sceneHash, FileStream? stream, NonSequentialRayDatabaseReader? reader)
    {
        if (selection?.Frames is null || selection.Path != path || selection.Session.SceneHash != sceneHash
            || (filter ?? "").Trim() != (selection.FilterExpression ?? "").Trim()) return null;
        if (selection.Session.HasRayDatabase &&
            (stream is null || reader is null || stream.Length != selection.FileLength
             || File.GetLastWriteTimeUtc(stream.SafeFileHandle) != selection.ModifiedUtc
             || reader.Header.CreatedUtc != selection.DatabaseHeader?.CreatedUtc
             || reader.SummaryIdentity != selection.Session.DatabaseIdentity)) return null;
        return selection.Frames;
    }

    internal void NotifyChanged()
    {
        var handlers = Changed;
        if (handlers is null)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception exception)
            {
                Trace.TraceError($"Non-sequential session observer failed: {exception}");
            }
        }
    }

    public void Set(string path, string? filterExpression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        var splitting = reader.Header.SplittingMode is { } storedSplitting
            ? (OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode)(int)storedSplitting
            : reader.Header.TraceSettings.SplitFresnelRays
                ? OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode.FullFresnel
                : OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode.None;
        var summary = reader.Summary;
        var energy = summary?.Energy;
        var warnings = energy is null ? Array.Empty<string>() : NonSequentialAnalysisService.TraceWarnings(energy, summary?.Convergence);
        var modifiedUtc = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
        var loadedSession = new NonSequentialTraceSessionDto(
            Guid.NewGuid(), warnings.Count == 0 ? NonSequentialTraceSessionState.Completed : NonSequentialTraceSessionState.Warning,
            reader.Header.SceneHash, reader.Header.SourceRevision,
            reader.Header.CreatedUtc, DateTimeOffset.UtcNow, summary?.TracePassCount ?? 0,
            summary?.BaseRandomSeed ?? reader.Header.RandomSeed, splitting, summary?.SourceObjectIds ?? Array.Empty<Guid>(),
            reader.BranchCount, summary?.SegmentCount ?? 0, energy?.SourcePowerWatts ?? 0, energy?.DetectorPowerWatts ?? 0,
            energy?.AbsorbedPowerWatts ?? 0, energy?.EscapedPowerWatts ?? 0, energy?.TruncatedPowerWatts ?? 0, 0, 0,
            summary?.Elapsed ?? TimeSpan.Zero, fullPath, false, false, filterExpression,
            warnings, BsdfStatistics: NonSequentialAnalysisService.ToBsdfStatistics(summary?.BsdfStatistics))
        {
            DeclaredPowerGainWatts = energy?.DeclaredPowerGainWatts ?? 0,
            DatabaseSummary = summary,
            DatabaseIdentity = reader.SummaryIdentity
        };
        Selection? previous = null;
        lock (_gate)
        {
            _publicationGeneration++;
            if (_selection is { } existing
                && fullPath.Equals(existing.Path, StringComparison.Ordinal)
                && existing.FileLength == stream.Length
                && existing.Session.SceneHash.Equals(reader.Header.SceneHash, StringComparison.OrdinalIgnoreCase)
                && existing.DatabaseHeader?.CreatedUtc == reader.Header.CreatedUtc
                && existing.Session.BranchCount == reader.BranchCount
                && existing.Session.DatabaseIdentity == loadedSession.DatabaseIdentity)
            {
                _selection = existing with
                {
                    FilterExpression = filterExpression,
                    Frames = null,
                    ModifiedUtc = modifiedUtc,
                    Session = existing.Session with { FilterExpression = filterExpression }
                };
            }
            else
            {
                previous = _selection;
                // A changed identity at an old temporary path is an external file.
                _selection = new Selection(
                    fullPath,
                    filterExpression,
                    loadedSession,
                    stream.Length,
                    modifiedUtc,
                    reader.Header);
            }
        }
        DeleteOwned(previous, fullPath);
        NotifyChanged();
    }

    public NonSequentialTraceSessionDto? Snapshot(NonSequentialDocument document, long revision,
        OpticalSystemDesign.Core.Materials.MaterialRegistry? materials = null)
    {
        lock (_gate)
        {
            if (_selection is null) return null;
            if (!_selection.Session.HasRayDatabase)
                return _selection.Session with { IsStale = _selection.Session.SceneHash != NonSequentialSceneHasher.ComputeTrace(document, materials) };
            var file = new FileInfo(_selection.Path);
            if (!file.Exists) return null;
            var stale = file.Length != _selection.FileLength || file.LastWriteTimeUtc != _selection.ModifiedUtc
                || !_selection.Session.SceneHash.Equals(
                _selection.DatabaseHeader!.ComputeCurrentHash(document, materials),
                StringComparison.OrdinalIgnoreCase);
            return _selection.Session with
            {
                IsStale = stale,
                FilterExpression = _selection.FilterExpression
            };
        }
    }

    public string? SelectedPath
    {
        get { lock (_gate) return _selection?.Session.HasRayDatabase == true ? _selection.Path : null; }
    }

    public string? SelectedFilter
    {
        get { lock (_gate) return _selection?.FilterExpression; }
    }

    internal NonSequentialRayDatabaseHeader? SelectedDatabaseHeader
    {
        get { lock (_gate) return _selection?.DatabaseHeader; }
    }

    public NonSequentialLayoutBranchSet? LoadLayoutBranches(
        NonSequentialDocument document,
        bool includeStale = false,
        int maximumCount = 800,
        OpticalSystemDesign.Core.Materials.MaterialRegistry? materials = null)
    {
        var selection = SelectionSnapshot();
        if (selection is null || !File.Exists(selection.Path)) return null;
        using var stream = new FileStream(selection.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        var currentSceneHash = reader.Header.ComputeCurrentHash(document, materials);
        var stale = !reader.Header.SceneHash.Equals(
            currentSceneHash,
            StringComparison.OrdinalIgnoreCase);
        if (stale && !includeStale)
        {
            return new NonSequentialLayoutBranchSet(
                reader.Header.SceneHash,
                currentSceneHash,
                reader.Header.SourceRevision,
                true,
                selection.Path,
                Array.Empty<NonSequentialRayBranch>());
        }

        var filter = NonSequentialPathFilter.Parse(selection.FilterExpression);
        var sample = new NonSequentialBranchDisplaySample(maximumCount, reader.Header.Objects.OrderBy(o => o.ObjectNumber).Select(o => o.Id));
        foreach (var branch in reader.ReadBranches(filter)) sample.Add(branch);
        var branches = sample.Branches();
        return new NonSequentialLayoutBranchSet(
            reader.Header.SceneHash,
            currentSceneHash,
            reader.Header.SourceRevision,
            stale,
            selection.Path,
            branches)
        {
            MatchedBranchCount = sample.MatchedBranchCount,
            SourceCount = sample.SourceCount,
            DisplayedSourceCount = branches.Select(b => b.SourceObjectId).Distinct().Count()
        };
    }

    public IReadOnlyList<NonSequentialDetectorFrame>? ReconstructDetectors(
        NonSequentialDocument document,
        Guid? sourceObjectId = null,
        OpticalSystemDesign.Core.Materials.MaterialRegistry? materials = null)
    {
        var selection = SelectionSnapshot();
        if (selection is null) return null;
        var sameSources = sourceObjectId is null || (selection.Session.SourceObjectIds.Count == 1
            && selection.Session.SourceObjectIds[0] == sourceObjectId);
        if (!selection.Session.HasRayDatabase)
        {
            return sameSources && selection.Session.SceneHash == NonSequentialSceneHasher.ComputeTrace(document, materials)
                ? CurrentLabels(selection.Frames) : null;
        }
        if (!File.Exists(selection.Path)) return null;
        using var stream = new FileStream(selection.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        if (reader.IsStale(document, materials)) return null;
        if (sameSources && PublishedFrames(selection, selection.Path, selection.FilterExpression,
            reader.Header.SceneHash, stream, reader) is { } frames) return CurrentLabels(frames);
        var filter = NonSequentialPathFilter.Parse(selection.FilterExpression);
        return NonSequentialDetectorReconstruction.Reconstruct(
            document,
            reader.ReadBranches(filter),
            sourceObjectId);

        IReadOnlyList<NonSequentialDetectorFrame>? CurrentLabels(IReadOnlyList<NonSequentialDetectorFrame>? cached) =>
            cached?.Select(frame => document.TryFindObject(frame.DetectorId, out var item) && item.Name != frame.DetectorName
                ? frame with { DetectorName = item.Name } : frame).ToArray();
    }

    public void Clear()
    {
        Selection? previous;
        lock (_gate)
        {
            _publicationGeneration++;
            previous = _selection;
            _selection = null;
        }
        DeleteOwned(previous);
        NotifyChanged();
    }

    public void Dispose()
    {
        _events.Changed -= OnWorkspaceChanged;
        Clear();
    }

    private Selection? SelectionSnapshot()
    {
        lock (_gate) return _selection;
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        if (args.FileSwitched) Clear();
        else NotifyChanged();
    }

    private static void DeleteOwned(Selection? selection, string? exceptPath = null)
    {
        if (selection?.Lease is not { } lease) return;
        if (exceptPath is not null &&
            Path.GetFullPath(exceptPath).Equals(selection.Path, StringComparison.OrdinalIgnoreCase))
            lease.Relinquish();
        else
            lease.Release();
    }

    private sealed record Selection(
        string Path,
        string? FilterExpression,
        NonSequentialTraceSessionDto Session,
        long FileLength,
        DateTime ModifiedUtc,
        NonSequentialRayDatabaseHeader? DatabaseHeader,
        NonSequentialTemporaryDatabase? Lease = null,
        IReadOnlyList<NonSequentialDetectorFrame>? Frames = null);
}

internal sealed class NonSequentialAnalysisSession : NonSequentialResultSession
{
    public NonSequentialAnalysisSession(IWorkspaceEventStream events)
        : base(events)
    {
    }
}

internal sealed class NonSequentialLayoutSession : NonSequentialResultSession
{
    public NonSequentialLayoutSession(IWorkspaceEventStream events)
        : base(events)
    {
    }
}

internal sealed record NonSequentialLayoutBranchSet(
    string SceneHash,
    string CurrentSceneHash,
    long SourceRevision,
    bool IsStale,
    string DatabasePath,
    IReadOnlyList<NonSequentialRayBranch> Branches)
{
    public long MatchedBranchCount { get; init; }
    public int SourceCount { get; init; }
    public int DisplayedSourceCount { get; init; }
}
