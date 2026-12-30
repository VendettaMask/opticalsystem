using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;
using CoreDetectorRectangleParameters = OpticalSystemDesign.Core.NonSequential.DetectorRectangleParameters;
using CoreObjectKind = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectKind;
using CoreSourceParameters = OpticalSystemDesign.Core.NonSequential.SourceParameters;
using CoreSplittingMode = OpticalSystemDesign.Core.NonSequential.NonSequentialSplittingMode;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class NonSequentialAnalysisService : WorkbenchServiceBase, INonSequentialAnalysisService, IDisposable
{
    private const int MaximumCachedFilterIndices = 1_000_000;
    private readonly NonSequentialAnalysisSession _analysisSession;
    private readonly NonSequentialLayoutSession _layoutSession;
    private readonly SemaphoreSlim _analysisTraceGate = new(1, 1);
    private readonly SemaphoreSlim _layoutTraceGate = new(1, 1);
    private readonly object _cacheGate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private long _cacheGeneration;
    private FilterIndexCacheEntry? _filterIndexCache;
    private DetectorFrameCacheEntry? _detectorFrameCache;
    private bool _disposed;

    public NonSequentialAnalysisService(
        WorkspaceCoordinator workspace,
        NonSequentialAnalysisSession analysisSession,
        NonSequentialLayoutSession layoutSession) : base(workspace)
    {
        _analysisSession = analysisSession ?? throw new ArgumentNullException(nameof(analysisSession));
        _layoutSession = layoutSession ?? throw new ArgumentNullException(nameof(layoutSession));
        _analysisSession.Changed += OnAnalysisSessionChanged;
        _layoutSession.Changed += OnLayoutSessionChanged;
    }

    public event EventHandler<NonSequentialTraceSessionDto?>? SessionChanged;

    public event EventHandler<NonSequentialTraceSessionDto?>? LayoutSessionChanged;

    private void OnAnalysisSessionChanged(object? sender, EventArgs args)
    {
        lock (_cacheGate)
        {
            _cacheGeneration++;
            _filterIndexCache = null;
            _detectorFrameCache = null;
            _branchIndex = null;
        }
        NotifySessionObservers(SessionChanged, GetCurrentSession(), nameof(SessionChanged));
    }

    private void OnLayoutSessionChanged(object? sender, EventArgs args) =>
        NotifySessionObservers(LayoutSessionChanged, GetCurrentLayoutSession(), nameof(LayoutSessionChanged));

    public NonSequentialTraceSessionDto? GetCurrentSession()
    {
        lock (Gate) return _analysisSession.Snapshot(Runtime.CurrentNonSequentialDocument, Workspace.Revision, Runtime.CurrentOptic.Materials);
    }

    public NonSequentialTraceSessionDto? GetCurrentLayoutSession()
    {
        lock (Gate) return _layoutSession.Snapshot(Runtime.CurrentNonSequentialDocument, Workspace.Revision, Runtime.CurrentOptic.Materials);
    }

    public async Task<NonSequentialTraceSessionDto> PrepareLayoutSessionAsync(
        CancellationToken cancellationToken = default)
    {
        var current = GetCurrentLayoutSession();
        if (current is { IsStale: false }
            && current.State is NonSequentialTraceSessionState.Completed or NonSequentialTraceSessionState.Warning)
        {
            return current;
        }

        await TraceSerializedAsync(
            CreateLayoutTraceRequest(),
            _layoutSession,
            _layoutTraceGate,
            cancellationToken).ConfigureAwait(false);
        return GetCurrentLayoutSession()
            ?? throw new InvalidOperationException("非序列布局追迹完成后未建立结果会话。");
    }

    public async Task<NonSequentialTraceSessionDto> RefreshLayoutSessionAsync(
        CancellationToken cancellationToken = default)
    {
        await TraceSerializedAsync(
            CreateLayoutTraceRequest(),
            _layoutSession,
            _layoutTraceGate,
            cancellationToken).ConfigureAwait(false);
        return GetCurrentLayoutSession()
            ?? throw new InvalidOperationException("非序列布局追迹完成后未建立结果会话。");
    }

    [Obsolete("Compatibility alias. Layout tracing must be an explicit user action; use PrepareLayoutSessionAsync.")]
    public Task<NonSequentialTraceSessionDto> EnsureLayoutSessionAsync(
        CancellationToken cancellationToken = default) =>
        PrepareLayoutSessionAsync(cancellationToken);

    public async Task ClearDetectorsAsync(CancellationToken cancellationToken = default)
    {
        await _analysisTraceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _analysisSession.Clear();
        }
        finally
        {
            _analysisTraceGate.Release();
        }
    }

    public async Task<NonSequentialTraceRunResultDto> TraceAsync(
        NonSequentialTraceRunRequestDto request,
        CancellationToken cancellationToken = default)
    {
        return await TraceSerializedAsync(
            request,
            _analysisSession,
            _analysisTraceGate,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<NonSequentialTraceRunResultDto> TraceSerializedAsync(
        NonSequentialTraceRunRequestDto request,
        NonSequentialResultSession targetSession,
        SemaphoreSlim traceGate,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await traceGate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await TraceCoreAsync(request, targetSession, lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            traceGate.Release();
        }
    }

    private static NonSequentialTraceRunRequestDto CreateLayoutTraceRequest() => new(
        OutputMode: OpticalSystemDesign.Application.Contracts.NonSequentialTraceOutputMode.RayDatabase,
        AnalysisRays: false,
        Command: NonSequentialTraceCommand.ClearAndTrace);

    private async Task<NonSequentialTraceRunResultDto> TraceCoreAsync(
        NonSequentialTraceRunRequestDto request,
        NonSequentialResultSession targetSession,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var detectorOnly = request.OutputMode == Contracts.NonSequentialTraceOutputMode.DetectorOnly;
        if (!detectorOnly && request.OutputMode != Contracts.NonSequentialTraceOutputMode.RayDatabase)
            throw new NotSupportedException("工作台支持完整数据库或仅探测器输出。");
        if (request.Command == NonSequentialTraceCommand.ClearOnly)
        {
            targetSession.Clear();
            return new NonSequentialTraceRunResultDto(
                0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0,
                SessionState: NonSequentialTraceSessionState.Empty,
                TracePassCount: 0);
        }

        if (detectorOnly && (request.Command == NonSequentialTraceCommand.TraceOnly || !string.IsNullOrWhiteSpace(request.RayDatabasePath)))
            throw new InvalidOperationException("仅探测器模式不能追加或保存光路，请使用清空并追迹。");
        NonSequentialDocument document;
        OpticalSystemDesign.Core.Materials.MaterialRegistry materials;
        long revision;
        long documentGeneration;
        long publicationGeneration;
        NonSequentialTraceSessionDto? previous;
        CancellationTokenSource linkedCancellation;
        lock (Gate)
        {
            Runtime.CurrentNonSequentialDocument.RequireTraceableScene();
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
            revision = Workspace.Revision;
            documentGeneration = Workspace.DocumentGeneration;
            publicationGeneration = targetSession.PublicationGeneration;
            previous = targetSession.Snapshot(Runtime.CurrentNonSequentialDocument, Workspace.Revision, Runtime.CurrentOptic.Materials);
            linkedCancellation = Workspace.LinkDocumentToken(cancellationToken);
        }
        using var linkedCancellationScope = linkedCancellation;
        var sceneHash = NonSequentialSceneHasher.ComputeTrace(document, materials);
        var splitting = request.SplittingMode
            ?? ((request.SplitFresnelRays ?? document.TraceSettings.SplitFresnelRays)
                ? OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode.FullFresnel
                : OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode.None);
        var sourceIds = ResolveSourceIds(document, request);
        var baseRandomSeed = request.RandomSeed ?? document.TraceSettings.RandomSeed;
        NonSequentialConvergence? convergence = null;
        if (request.Command == NonSequentialTraceCommand.Converge)
        {
            if (!request.AnalysisRays || !string.IsNullOrWhiteSpace(request.PathFilterExpression))
                throw new InvalidOperationException("收敛追迹需要完整分析批次，请清空保存筛选。");
            convergence = new(document, request.Convergence ?? throw new ArgumentException("缺少收敛设置。"), sourceIds, request.RayCountOverride);
            // Reserve Sobol's unshifted seed 1. Random(+k) and Random(-k) are identical.
            if (convergence.BatchLimit >= int.MaxValue - 2) throw new ArgumentOutOfRangeException(nameof(request.Convergence));
            if (baseRandomSeed < 2 || baseRandomSeed > int.MaxValue - convergence.BatchLimit)
                baseRandomSeed = (int)(Math.Abs((long)baseRandomSeed) % (int.MaxValue - (long)convergence.BatchLimit - 2) + 2);
        }
        var traceConfigurationFingerprint = CreateTraceConfigurationFingerprint(
            request, document, sourceIds, splitting, baseRandomSeed);
        if (request.Command == NonSequentialTraceCommand.TraceOnly)
        {
            if (previous?.Convergence is not null) throw new InvalidOperationException("收敛结果是批次均值，请先运行普通追迹再追加。");
            if (previous is null || !previous.HasRayDatabase || previous.IsStale || !previous.SceneHash.Equals(sceneHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("追加追迹需要当前场景的有效光线数据库；请先执行“清空并追迹”。");
            }
            if (!string.Equals(
                    previous.TraceConfigurationFingerprint,
                    traceConfigurationFingerprint,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("光源、射线数量、随机种子、分裂模式、追迹限制或保存筛选已经改变；请执行“清空并追迹”。");
            }
        }
        else
        {
            // A fresh database must have fresh totals, timestamps and elapsed time.
            // Keep the old published session intact until this run succeeds.
            previous = null;
        }

        var requestedPath = string.IsNullOrWhiteSpace(request.RayDatabasePath)
            ? null
            : Path.GetFullPath(request.RayDatabasePath);
        var targetPath = detectorOnly ? string.Empty : requestedPath ?? CreateManagedDatabasePath();
        if (File.Exists(targetPath))
            throw new IOException("光线数据库目标已存在，请选择新的文件名；现有文件不会被覆盖。");
        var ownsDatabase = !detectorOnly && requestedPath is null;
        var passCount = request.Command == NonSequentialTraceCommand.TraceOnly
            ? (previous?.TracePassCount ?? 0) + 1
            : 1;
        var randomSeed = checked(baseRandomSeed + passCount - 1);

        return await Task.Run(() =>
        {
            var timer = Stopwatch.StartNew();
            var temporaryPath = string.Empty;
            if (!detectorOnly)
            {
                var directory = Path.GetDirectoryName(targetPath)
                    ?? throw new InvalidOperationException("光线数据库路径没有父目录。");
                Directory.CreateDirectory(directory);
                temporaryPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
            }
            var control = new NonSequentialTraceControl();
            var batch = 0;
            long completedBranches = 0, completedSegments = 0;
            var reportExecution = ReferenceEquals(targetSession, _analysisSession);
            IProgress<NonSequentialTraceProgress>? progress = null;
            if (reportExecution)
            {
                lock (_executionGate)
                {
                    _activeTraceControl = control;
                    _traceProgress = null;
                }
                progress = new TraceProgressObserver(value =>
                {
                    lock (_executionGate)
                        _traceProgress = convergence is null
                            ? new(value.LaunchedRays, value.TotalSourceRays, value.CompletedBranches, value.Segments,
                                value.Elapsed, value.IsPaused, value.IsCompleted)
                            : new(batch * (long)convergence.RaysPerBatch + value.LaunchedRays,
                                convergence.BatchLimit * (long)convergence.RaysPerBatch, completedBranches + value.CompletedBranches,
                                completedSegments + value.Segments, timer.Elapsed, value.IsPaused, false, convergence.Latest);
                });
            }
            try
            {
                NonSequentialDocumentTraceResult result;
                NonSequentialTraceSessionDto session;
                NonSequentialTraceRunResultDto response;
                long branchIdOffset = 0;
                IReadOnlyList<NonSequentialDetectorFrame>? frames = null;
                using (var stream = detectorOnly ? null : new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = stream is null ? null : new NonSequentialRayDatabaseWriter(
                    stream,
                    NonSequentialRayDatabaseHeader.Create(document, revision, request.PathFilterExpression, materials) with
                    {
                        FormatVersion = NonSequentialRayDatabaseWriter.CurrentVersion,
                        RandomSeed = randomSeed,
                        SplittingMode = (CoreSplittingMode)(int)splitting,
                        TraceSettings = document.TraceSettings with
                        {
                            RandomSeed = randomSeed,
                            MaximumSegmentsPerRay = request.MaximumSegmentsPerRay ?? document.TraceSettings.MaximumSegmentsPerRay,
                            MaximumActiveBranches = request.MaximumActiveBranches ?? document.TraceSettings.MaximumActiveBranches,
                            MinimumRelativeIntensity = request.MinimumRelativeIntensity ?? document.TraceSettings.MinimumRelativeIntensity,
                            SplitFresnelRays = splitting == OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode.FullFresnel
                        }
                    },
                    leaveOpen: true))
                {
                    using var cancellationScope = OpticalSystemDesign.Core.Services.ComputationCancellation.Push(linkedCancellation.Token);
                    var ledger = reportExecution ? new NonSequentialPowerLedger() : null;
                    if (previous?.DatabaseSummary?.PowerRows is { } previousRows) ledger?.Include(previousRows);
                    var collector = reportExecution ? new NonSequentialDetectorCollector(document, collectMoments: false,
                        observer: convergence is null ? null : convergence.Observe) : null;
                    var output = new SessionSink(writer, collector);
                    if (request.Command == NonSequentialTraceCommand.TraceOnly && previous is not null)
                    {
                        branchIdOffset = CopyExistingBranches(
                            previous,
                            output,
                            linkedCancellation.Token);
                    }

                    NonSequentialEnergyBalance running = new(0, 0, 0, 0, 0);
                    Core.NonSequential.NonSequentialBsdfStatistics? scattering = null;
                    long matched = 0;
                    do
                    {
                        INonSequentialTraceSink sink = branchIdOffset > 0 ? new OffsetTraceSink(output, branchIdOffset) : output;
                        result = new NonSequentialDocumentTracer().Trace(
                            document,
                            materials,
                            new NonSequentialDocumentTraceRequest(
                                request.AnalysisRays ? NonSequentialTracePurpose.Analysis : NonSequentialTracePurpose.Layout,
                                request.SourceObjectId,
                                SplitFresnelRays: request.SplitFresnelRays,
                                OutputMode: detectorOnly ? Core.NonSequential.NonSequentialTraceOutputMode.SummaryOnly
                                    : Core.NonSequential.NonSequentialTraceOutputMode.RayDatabase,
                                MaximumRetainedBranches: request.MaximumRetainedBranches,
                                PathFilterExpression: request.PathFilterExpression,
                                SplittingMode: (CoreSplittingMode)(int)splitting,
                                RandomSeed: convergence is null ? randomSeed : checked(baseRandomSeed + batch),
                                MaximumSegmentsPerRay: request.MaximumSegmentsPerRay,
                                MaximumActiveBranches: request.MaximumActiveBranches,
                                MinimumRelativeIntensity: request.MinimumRelativeIntensity,
                                RayCountOverride: request.RayCountOverride,
                                SourceObjectIds: sourceIds)
                            {
                                Control = control,
                                Ledger = ledger,
                                Progress = progress
                            },
                            sink);
                        linkedCancellation.Token.ThrowIfCancellationRequested();
                        if (convergence is null) break;
                        checked
                        {
                            batch++;
                            completedBranches += result.TotalBranchCount;
                            matched += result.MatchedBranchCount;
                            completedSegments += result.TotalSegmentCount;
                        }
                        branchIdOffset = output.MaxBranchId;
                        running = AddEnergy(running, result.EnergyBalance);
                        scattering = MergeBsdfStatistics(scattering, result.BsdfStatistics);
                        var check = convergence.CompleteBatch();
                        lock (_executionGate)
                            _traceProgress = new((long)batch * convergence.RaysPerBatch,
                                (long)convergence.BatchLimit * convergence.RaysPerBatch, completedBranches,
                                completedSegments, timer.Elapsed, false, convergence.Finished, check);
                    } while (!convergence.Finished);
                    frames = collector?.Snapshot();
                    if (convergence is not null)
                    {
                        passCount = batch;
                        result = result with
                        {
                            EnergyBalance = AddEnergy(new(0, 0, 0, 0, 0), running, batch),
                            TotalBranchCount = checked((int)completedBranches), TotalSegmentCount = completedSegments,
                            MatchedBranchCount = checked((int)matched),
                            BsdfStatistics = scattering is null ? null : scattering with
                            {
                                IncomingPowerWatts = scattering.IncomingPowerWatts / batch,
                                ReflectedPowerWatts = scattering.ReflectedPowerWatts / batch,
                                TransmittedPowerWatts = scattering.TransmittedPowerWatts / batch,
                                AbsorbedPowerWatts = scattering.AbsorbedPowerWatts / batch
                            }
                        };
                        frames = frames?.Select(f => NonSequentialConvergence.Average(f, batch)).ToArray();
                    }
                    writer?.FinishChunks();
                    timer.Stop();
                    var prior = previous?.DatabaseSummary;
                    var energy = result.EnergyBalance;
                    var total = prior is null ? energy : AddEnergy(prior.Energy, energy);
                    var summary = new NonSequentialRayDatabaseSummary(passCount, output.SegmentCount, baseRandomSeed,
                        (prior?.Elapsed ?? TimeSpan.Zero) + timer.Elapsed, Array.AsReadOnly(sourceIds.ToArray()), total,
                        prior is not null && prior.BsdfStatistics is null ? null
                            : MergeBsdfStatistics(prior?.BsdfStatistics, result.BsdfStatistics))
                    {
                        PowerRows = previous is { PowerRows: null } ? null : ledger?.Snapshot(convergence is null ? 1 : batch),
                        Convergence = convergence?.Report()
                    };
                    writer?.Complete(summary);
                    var warnings = TraceWarnings(total, summary.Convergence);
                    var state = warnings.Count == 0
                        ? NonSequentialTraceSessionState.Completed
                        : NonSequentialTraceSessionState.Warning;
                    session = new NonSequentialTraceSessionDto(
                        request.Command == NonSequentialTraceCommand.TraceOnly && previous is not null ? previous.Id : Guid.NewGuid(),
                        state,
                        sceneHash,
                        revision,
                        previous?.CreatedUtc ?? DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow,
                        passCount,
                        baseRandomSeed,
                        splitting,
                        summary.SourceObjectIds,
                        output.BranchCount,
                        output.SegmentCount,
                        total.SourcePowerWatts,
                        total.DetectorPowerWatts,
                        total.AbsorbedPowerWatts,
                        total.EscapedPowerWatts,
                        total.TruncatedPowerWatts,
                        0,
                        0,
                        summary.Elapsed,
                        targetPath,
                        ownsDatabase,
                        false,
                        request.PathFilterExpression,
                        warnings,
                        traceConfigurationFingerprint,
                        ToBsdfStatistics(summary.BsdfStatistics))
                    {
                        DeclaredPowerGainWatts = total.DeclaredPowerGainWatts,
                        DatabaseIdentity = writer?.ContentIdentity,
                        DatabaseSummary = summary
                    };

                    response = new NonSequentialTraceRunResultDto(
                        result.TotalBranchCount,
                        result.MatchedBranchCount,
                        result.Branches.Count,
                        result.TotalSegmentCount,
                        energy.SourcePowerWatts,
                        energy.DetectorPowerWatts,
                        energy.AbsorbedPowerWatts,
                        energy.EscapedPowerWatts,
                        energy.TruncatedPowerWatts,
                        detectorOnly ? null : targetPath,
                        0,
                        session.Id,
                        state,
                        timer.Elapsed,
                        passCount,
                        false,
                        warnings,
                        ToBsdfStatistics(result.BsdfStatistics))
                    { DeclaredPowerGainWatts = energy.DeclaredPowerGainWatts, Convergence = summary.Convergence };
                    stream?.Flush(true);
                }
                var published = false;
                lock (Gate)
                {
                    linkedCancellation.Token.ThrowIfCancellationRequested();
                    if (Workspace.DocumentGeneration != documentGeneration || convergence is not null &&
                        sceneHash != NonSequentialSceneHasher.ComputeTrace(Runtime.CurrentNonSequentialDocument, Runtime.CurrentOptic.Materials))
                    {
                        throw new OperationCanceledException("文档已切换，旧非序列追迹结果不会发布。", linkedCancellation.Token);
                    }
                    published = detectorOnly ? targetSession.TryPublishDetectors(session, frames!, publicationGeneration)
                        : targetSession.TryPublish(
                        session,
                        ownsDatabase,
                        publicationGeneration,
                        () =>
                        {
                            linkedCancellation.Token.ThrowIfCancellationRequested();
                            PublishFile(temporaryPath, targetPath);
                        },
                        notifyChanged: false, stagedPath: temporaryPath, frames: frames);
                }
                if (!published)
                {
                    throw new OperationCanceledException("非序列结果会话已更新，旧追迹结果不会发布。", linkedCancellation.Token);
                }
                targetSession.NotifyChanged();
                if (!detectorOnly) response = response with { RayDatabaseBytes = new FileInfo(targetPath).Length };
                return response;
            }
            finally
            {
                if (reportExecution)
                {
                    lock (_executionGate)
                    {
                        _activeTraceControl = null;
                        _traceProgress = null;
                    }
                }
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }, linkedCancellation.Token).ConfigureAwait(false);
    }

    public NonSequentialRayDatabaseDto OpenRayDatabase(string path, string? pathFilterExpression = null)
    {
        var result = InspectRayDatabase(path, pathFilterExpression);
        SelectRayDatabase(path, pathFilterExpression);
        return result;
    }

    public NonSequentialRayDatabaseDto? InspectLatestRayDatabase(string directory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var folder = new DirectoryInfo(directory);
        if (!folder.Exists) return null;
        NonSequentialDocument document;
        OpticalSystemDesign.Core.Materials.MaterialRegistry materials;
        long generation, revision;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
            generation = Workspace.DocumentGeneration;
            revision = Workspace.Revision;
        }
        var hash = NonSequentialSceneHasher.ComputeTrace(document, materials);
        var options = new EnumerationOptions
        {
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        var candidates = folder.EnumerateFiles("*.starrdb", options)
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal);
        foreach (var file in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Inspect only the header and index until the scene and its materials match.
                using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new NonSequentialRayDatabaseReader(stream))
                {
                    if (reader.Header.UsesTraceHash
                        ? !reader.Header.SceneHash.Equals(hash, StringComparison.OrdinalIgnoreCase)
                        : reader.IsStale(document, materials)) continue;
                }
                var result = InspectRayDatabase(file.FullName, cancellationToken: cancellationToken);
                lock (Gate)
                {
                    if (generation != Workspace.DocumentGeneration || revision != Workspace.Revision) return null;
                }
                if (!result.IsStale) return result;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                or System.Text.Json.JsonException or NotSupportedException or OverflowException)
            {
                // A damaged, locked or concurrently moved file must not mask an older usable trace.
            }
        }
        return null;
    }

    public NonSequentialRayDatabaseDto InspectRayDatabase(
        string path,
        string? pathFilterExpression = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        NonSequentialDocument document;
        OpticalSystemDesign.Core.Materials.MaterialRegistry materials;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        if (reader.Summary is not null) _ = reader.GetContentIdentity(cancellationToken);
        long cacheGeneration;
        lock (_cacheGate) cacheGeneration = _cacheGeneration;
        var filter = NonSequentialPathFilter.Parse(pathFilterExpression);
        List<long>? matchedIndices = new();
        IEnumerable<NonSequentialRayBranch> IndexedBranches()
        {
            foreach (var (index, branch) in reader.ReadBranchesWithIndices(filter))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (matchedIndices is { } indices)
                {
                    if (indices.Count < MaximumCachedFilterIndices)
                    {
                        indices.Add(index);
                    }
                    else
                    {
                        matchedIndices = null;
                    }
                }
                yield return branch;
            }
        }
        var paths = NonSequentialPathAnalyzer.Analyze(reader.CreateHeaderDocument(), IndexedBranches())
            .Select(item => new NonSequentialPathSummaryDto(
                item.Path, item.FilterExpression, item.RayCount, item.TotalPowerWatts,
                item.PowerFraction, item.MinimumOpticalPathLength,
                item.AverageOpticalPathLength, item.MaximumOpticalPathLength,
                item.TerminationReason.ToString()))
            .ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var cacheKey = DatabaseCacheKey.Create(
            path,
            pathFilterExpression,
            reader.Header.ComputeCurrentHash(document, materials),
            stream.Length,
            reader.Header,
            reader.BranchCount);
        lock (_cacheGate)
        {
            if (_cacheGeneration == cacheGeneration)
            {
                _filterIndexCache = matchedIndices is null
                    ? null
                    : new FilterIndexCacheEntry(cacheKey, matchedIndices.ToArray());
            }
        }
        return new NonSequentialRayDatabaseDto(
            Path.GetFullPath(path), reader.Header.SceneHash, reader.Header.SourceRevision,
            reader.Header.CreatedUtc, reader.BranchCount, reader.IsStale(document, materials),
            reader.Header.PathFilterExpression, paths);
    }

    public void SelectRayDatabase(string path, string? pathFilterExpression = null) =>
        _analysisSession.Set(path, pathFilterExpression);

    public NonSequentialRayDatabasePageDto GetRayDatabasePage(
        string? path = null,
        int pageIndex = 0,
        int pageSize = 100,
        string? pathFilterExpression = null,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0) throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (pageSize <= 0 || pageSize > 1_000) throw new ArgumentOutOfRangeException(nameof(pageSize));
        path = string.IsNullOrWhiteSpace(path) ? _analysisSession.SelectedPath : Path.GetFullPath(path);
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("当前没有可用的光线数据库。");
        NonSequentialDocument document;
        OpticalSystemDesign.Core.Materials.MaterialRegistry materials;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        cancellationToken.ThrowIfCancellationRequested();
        var filter = NonSequentialPathFilter.Parse(pathFilterExpression ?? _analysisSession.SelectedFilter);
        var sceneHash = reader.Header.ComputeCurrentHash(document, materials);
        var stale = !reader.Header.SceneHash.Equals(sceneHash, StringComparison.OrdinalIgnoreCase);
        var objectMap = DatabaseObjects(reader.Header, stale ? null : document);
        var offset = checked((long)pageIndex * pageSize);
        var selectedFilter = pathFilterExpression ?? _analysisSession.SelectedFilter;
        IReadOnlyList<NonSequentialRayBranch> storedBranches;
        if (string.IsNullOrWhiteSpace(selectedFilter))
        {
            storedBranches = reader.ReadRange(offset, pageSize);
        }
        else
        {
            var cacheKey = DatabaseCacheKey.Create(
                path,
                selectedFilter,
                sceneHash,
                stream.Length,
                reader.Header,
                reader.BranchCount);
            long[]? matchedIndices;
            lock (_cacheGate)
            {
                matchedIndices = _filterIndexCache is { } cached && cached.Key == cacheKey
                    ? cached.Indices
                    : null;
            }
            if (matchedIndices is not null)
            {
                storedBranches = offset >= matchedIndices.LongLength
                    ? Array.Empty<NonSequentialRayBranch>()
                    : reader.ReadIndices(matchedIndices
                        .Skip(checked((int)offset))
                        .Take(pageSize)
                        .ToArray());
            }
            else
            {
                storedBranches = offset >= reader.BranchCount
                    ? Array.Empty<NonSequentialRayBranch>()
                    : SkipLong(WithCancellation(reader.ReadBranches(filter), cancellationToken), offset)
                        .Take(pageSize)
                        .ToArray();
            }
        }
        var branches = storedBranches
            .Select(branch => MapBranch(branch, objectMap))
            .ToArray();
        return new NonSequentialRayDatabasePageDto(
            path, reader.BranchCount, pageIndex, pageSize, stale, branches);

        static IEnumerable<NonSequentialRayBranch> WithCancellation(
            IEnumerable<NonSequentialRayBranch> branches,
            CancellationToken cancellationToken)
        {
            foreach (var branch in branches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return branch;
            }
        }

        static IEnumerable<NonSequentialRayBranch> SkipLong(
            IEnumerable<NonSequentialRayBranch> branches,
            long count)
        {
            using var enumerator = branches.GetEnumerator();
            while (count > 0 && enumerator.MoveNext())
            {
                count--;
            }

            while (enumerator.MoveNext())
            {
                yield return enumerator.Current;
            }
        }
    }

    public NonSequentialDetectorViewDto GetDetectorView(
        NonSequentialDetectorViewRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        NonSequentialDocument document;
        long revision;
        OpticalSystemDesign.Core.Materials.MaterialRegistry materials;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            revision = Workspace.Revision;
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
        }
        var selectedSession = _analysisSession.Snapshot(document, revision, materials);
        var path = string.IsNullOrWhiteSpace(request.RayDatabasePath)
            ? selectedSession?.RayDatabasePath
            : Path.GetFullPath(request.RayDatabasePath);
        if (path is null || path.Length != 0 && !File.Exists(path))
        {
            throw new InvalidOperationException("没有可用的非序列追迹结果。请先运行追迹控制。");
        }
        var detectorObject = document.Objects.SingleOrDefault(item => item.Enabled
            && item.Id == request.DetectorId
            && item.Kind is CoreObjectKind.DetectorRectangle or CoreObjectKind.DetectorVolume)
            ?? throw new InvalidOperationException("指定的矩形探测器不存在或已禁用。");
        var volume = detectorObject.Parameters as Core.NonSequential.DetectorVolumeParameters;
        var displayType = request.DataType;
        if (displayType == NonSequentialDetectorDataType.VolumeAbsorption)
        {
            if (volume is null) throw new ArgumentException("吸收功率仅适用于体素探测器。", nameof(request));
            request = request with { DataType = NonSequentialDetectorDataType.PixelPower };
        }
        if (volume is not null && (request.Space != NonSequentialDetectorSpace.Position ||
            request.DataType is not (NonSequentialDetectorDataType.PixelPower or NonSequentialDetectorDataType.HitCount)))
            throw new ArgumentException("体素探测器仅支持位置空间的功率和命中数。");
        var detector = volume is null ? (CoreDetectorRectangleParameters)detectorObject.Parameters
            : new CoreDetectorRectangleParameters(2 * volume.HalfWidthX, 2 * volume.HalfWidthY, volume.PixelsX, volume.PixelsY);
        if (detector.Polar is not null) request = request with { Space = NonSequentialDetectorSpace.Angle };
        if (request.Space == NonSequentialDetectorSpace.Position && request.DataType == NonSequentialDetectorDataType.RadiantIntensity)
            throw new ArgumentException("位置空间不能显示辐射强度；请选择像素功率、辐照度或命中数。", nameof(request));
        if (request.Space == NonSequentialDetectorSpace.Angle && request.DataType == NonSequentialDetectorDataType.IncoherentIrradiance)
            throw new ArgumentException("角度空间不能显示辐照度；请选择像素功率、辐射强度或命中数。", nameof(request));
        var filterText = request.PathFilterExpression ?? selectedSession?.FilterExpression;
        var frames = ReadDetectorFrames(document, path, materials, filterText, cancellationToken, out var stamp);
        var frame = frames
            .Single(item => item.DetectorId == request.DetectorId);
        if (volume is not null)
            frame = volume.Project(frame, request.VolumeSlice, displayType == NonSequentialDetectorDataType.VolumeAbsorption);
        // Duplicate editor wavelengths share the collector's physical bin. PSF fields
        // use the first matching wavelength, while incident power uses the nearest bin.
        var powerRequest = request;
        var dataRequest = request;
        if (request.WavelengthNumber > 0 && request.WavelengthNumber <= document.Wavelengths.Count)
        {
            var waves = new NonSequentialWavelengthIndex(document.Wavelengths);
            var nm = document.Wavelengths[request.WavelengthNumber - 1].Nanometers;
            powerRequest = request with { WavelengthNumber = waves.FindNearestNumber(nm) };
            dataRequest = detector.PsfWavelengthNumber > 0 &&
                request.DataType is NonSequentialDetectorDataType.CoherentPower or NonSequentialDetectorDataType.RawCoherentPower
                    or NonSequentialDetectorDataType.FieldReal or NonSequentialDetectorDataType.FieldImaginary
                    or NonSequentialDetectorDataType.FieldMagnitude or NonSequentialDetectorDataType.FieldPhase
                ? request with { WavelengthNumber = waves.FindNumber(nm) }
                : powerRequest;
        }
        NonSequentialFieldView? fieldView = null;
        double[] values;
        if (request.DataType is NonSequentialDetectorDataType.FieldReal or NonSequentialDetectorDataType.FieldImaginary
            or NonSequentialDetectorDataType.FieldMagnitude or NonSequentialDetectorDataType.FieldPhase)
        {
            if ((!document.TraceSettings.CoherentDetection && detector.PsfWavelengthNumber == 0) || request.Space != NonSequentialDetectorSpace.Position)
                throw new InvalidOperationException("复振幅/相位需要相干追迹数据库和位置空间。");
            if (request.WavelengthNumber < 1 || request.WavelengthNumber > document.Wavelengths.Count)
                throw new ArgumentException("复振幅/相位必须选择单个波长。");
            var groups = document.Objects.Where(o => o.Enabled && o.Parameters is CoreSourceParameters)
                .Select(o => ((CoreSourceParameters)o.Parameters).Physics?.CoherenceGroup ?? o.Id.ToString("N")).Distinct(StringComparer.Ordinal).ToArray();
            if (request.CoherenceGroup is { } explicitGroup && !groups.Contains(explicitGroup, StringComparer.Ordinal))
                throw new ArgumentException("选择的相干组不存在或已禁用。");
            var group = request.CoherenceGroup ?? (groups.Length == 1 ? groups[0] : null);
            var kind = request.DataType switch
            {
                NonSequentialDetectorDataType.FieldReal => NonSequentialFieldViewKind.Real,
                NonSequentialDetectorDataType.FieldImaginary => NonSequentialFieldViewKind.Imaginary,
                NonSequentialDetectorDataType.FieldMagnitude => NonSequentialFieldViewKind.Magnitude,
                _ => NonSequentialFieldViewKind.PhaseDegrees
            };
            fieldView = NonSequentialFieldViewBuilder.Extract(frame, dataRequest.WavelengthNumber, group,
                request.CoherentMode, request.FieldComponent, kind, cancellationToken);
            if (dataRequest.WavelengthNumber != request.WavelengthNumber)
                fieldView = fieldView with { Selection = fieldView.Selection with { WavelengthNumber = request.WavelengthNumber } };
            values = fieldView.Values.ToArray();
        }
        else values = BuildDetectorValues(frame, detector, dataRequest, cancellationToken,
            document.TraceSettings.UsePolarization || document.TraceSettings.CoherentDetection,
            document.TraceSettings.CoherentDetection || detector.PsfWavelengthNumber > 0);
        var xMin = request.Space == NonSequentialDetectorSpace.Position ? -detector.WidthMillimeters / 2 : detector.AngularXMinDegrees;
        var xMax = request.Space == NonSequentialDetectorSpace.Position ? detector.WidthMillimeters / 2 : detector.AngularXMaxDegrees;
        var yMin = request.Space == NonSequentialDetectorSpace.Position ? -detector.HeightMillimeters / 2 : detector.AngularYMinDegrees;
        var yMax = request.Space == NonSequentialDetectorSpace.Position ? detector.HeightMillimeters / 2 : detector.AngularYMaxDegrees;
        if (detector.Polar is { } polar)
        {
            xMin = 0; xMax = polar.MaximumAngleDegrees; yMin = 0; yMax = 360;
        }
        var statistics = Statistics(values, frame, powerRequest, xMin, xMax, yMin, yMax, cancellationToken, detector.Polar is not null);
        var xProfile = new double[frame.PixelsX];
        var yProfile = new double[frame.PixelsY];
        for (var y = 0; y < frame.PixelsY; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < frame.PixelsX; x++)
            {
                var value = values[y * frame.PixelsX + x];
                xProfile[x] += fieldView is null ? value : double.NaN;
                yProfile[y] += fieldView is null ? value : double.NaN;
            }
        }
        var valueUnit = fieldView?.Unit ?? (request.DataType switch
        {
            NonSequentialDetectorDataType.PixelPower => "W",
            NonSequentialDetectorDataType.IncoherentIrradiance => "W/mm²",
            NonSequentialDetectorDataType.HitCount => "count",
            >= NonSequentialDetectorDataType.CoherentPower => "W",
            _ => "W/sr"
        });
        var selectedSessionIsStale = selectedSession is not null
            && path.Equals(selectedSession.RayDatabasePath, StringComparison.OrdinalIgnoreCase)
            && selectedSession.IsStale;
        return new NonSequentialDetectorViewDto(
            frame.DetectorId, detectorObject.Name, frame.PixelsX, frame.PixelsY,
            xMin, xMax, yMin, yMax,
            request.Space == NonSequentialDetectorSpace.Position ? "mm" : "deg",
            request.Space == NonSequentialDetectorSpace.Position ? "mm" : "deg",
            valueUnit, values, xProfile, yProfile, statistics,
            selectedSessionIsStale, path)
        {
            DataType = displayType,
            RegionRequest = request with
            {
                DataType = displayType, RayDatabasePath = path, PathFilterExpression = filterText ?? string.Empty,
                DatabaseStamp = stamp
            },
            RegionPower = request.DataType == NonSequentialDetectorDataType.PixelPower ? values :
                BuildDetectorValues(frame, detector, powerRequest with { DataType = NonSequentialDetectorDataType.PixelPower },
                    cancellationToken, false, false),
            PolarGrid = detector.Polar is not null,
            Space = request.Space,
            Mirroring = detector.Mirroring,
            FieldSelection = fieldView?.Selection,
            ValidPixels = fieldView?.Valid,
            Rgb = detector.RecordColor && (request.Space == NonSequentialDetectorSpace.Position || detector.Polar is not null)
                    && request.DataType is NonSequentialDetectorDataType.PixelPower or NonSequentialDetectorDataType.IncoherentIrradiance
                    ? NonSequentialColorimetry.DetectorRgb(frame, document, powerRequest.WavelengthNumber) : null
        };
    }

    private static string CreateTraceConfigurationFingerprint(
        NonSequentialTraceRunRequestDto request,
        NonSequentialDocument document,
        IReadOnlyList<Guid> sourceIds,
        OpticalSystemDesign.Application.Contracts.NonSequentialSplittingMode splitting,
        int randomSeed)
    {
        var text = string.Join("|",
            request.AnalysisRays,
            request.RayCountOverride?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "object",
            randomSeed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            splitting,
            (request.MaximumSegmentsPerRay ?? document.TraceSettings.MaximumSegmentsPerRay)
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
            (request.MaximumActiveBranches ?? document.TraceSettings.MaximumActiveBranches)
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
            (request.MinimumRelativeIntensity ?? document.TraceSettings.MinimumRelativeIntensity)
                .ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            request.PathFilterExpression ?? string.Empty,
            string.Join(",", sourceIds.OrderBy(id => id).Select(id => id.ToString("N"))));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static IReadOnlyList<Guid> ResolveSourceIds(
        NonSequentialDocument document,
        NonSequentialTraceRunRequestDto request)
    {
        var available = document.Objects.Where(item => item.Enabled && item.Parameters is CoreSourceParameters)
            .Select(item => item.Id).ToArray();
        if (request.SourceObjectIds is { Count: > 0 })
        {
            var unknown = request.SourceObjectIds.Where(id => !available.Contains(id)).ToArray();
            if (unknown.Length > 0) throw new InvalidOperationException("追迹请求包含不存在或未启用的光源对象。");
            return request.SourceObjectIds.Distinct().ToArray();
        }
        if (request.SourceObjectId is Guid sourceId)
        {
            if (!available.Contains(sourceId)) throw new InvalidOperationException("指定光源不存在或未启用。");
            return new[] { sourceId };
        }
        return available;
    }

    internal static IReadOnlyList<string> TraceWarnings(NonSequentialEnergyBalance energy, ConvergenceReport? report = null)
    {
        var warnings = new List<string>();
        if (report is { Converged: false })
        {
            var check = report.History[^1];
            var failing = report.Targets.Where((_, i) => !check.Estimates[i].Passed).Select(t => t.Name).ToArray();
            var reason = check.Batch < 8 ? "尚不足 8 个批次" : failing.Length == 0
                ? $"还需连续达标 {3 - check.Streak} 次" : "未达标目标 " + string.Join("、", failing);
            warnings.Add($"{report.StopReason}。{reason}。{report.SamplingWarning}");
        }
        if (energy.DeclaredPowerGainWatts > 0)
            warnings.Add($"衍射效率表额外指定 {energy.DeclaredPowerGainWatts:G6} W 功率；这不是被动系统。");
        if (energy.TruncatedPowerWatts > Math.Max(1e-15, energy.SourcePowerWatts * 1e-9))
            warnings.Add($"有 {energy.TruncatedPowerWatts:G6} W 因能量、段数或分支上限被截断。");
        return warnings.AsReadOnly();
    }

    private IReadOnlyList<NonSequentialDetectorFrame> ReadDetectorFrames(NonSequentialDocument document,
        string path, Core.Materials.MaterialRegistry materials, string? filterText, CancellationToken cancellationToken,
        out DetectorDatabaseStamp? stamp)
    {
        stamp = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (path.Length == 0)
            return _analysisSession.PublishedFrames(path, filterText, NonSequentialSceneHasher.ComputeTrace(document, materials), null, null)
                ?? throw new InvalidOperationException("仅探测器结果已过期或路径筛选已改变，请清空并重新追迹。");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        var sceneHash = reader.Header.ComputeCurrentHash(document, materials);
        if (!reader.Header.SceneHash.Equals(sceneHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("光线数据库与当前场景或材料不一致，请重新追迹后查看探测器结果。");
        var key = DatabaseCacheKey.Create(path, filterText, sceneHash, stream.Length, reader.Header, reader.BranchCount)
            with
        { ModifiedUtcTicks = File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks, SummaryIdentity = reader.SummaryIdentity };
        stamp = new(key.DatabaseCreatedUtcTicks, key.ModifiedUtcTicks, key.Length, key.BranchCount, key.SummaryIdentity);
        long generation;
        lock (_cacheGate)
        {
            generation = _cacheGeneration;
            if (_detectorFrameCache is { } cached && cached.Key == key) return cached.Frames;
        }
        var frames = _analysisSession.PublishedFrames(path, filterText, sceneHash, stream, reader)
            ?? NonSequentialDetectorReconstruction.Reconstruct(document,
                reader.ReadBranches(NonSequentialPathFilter.Parse(filterText)), cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_cacheGate)
            if (_cacheGeneration == generation) _detectorFrameCache = new DetectorFrameCacheEntry(key, frames);
        return frames;
    }

    private static long CopyExistingBranches(
        NonSequentialTraceSessionDto previous,
        INonSequentialTraceSink writer,
        CancellationToken cancellationToken)
    {
        long maximumBranchId = 0;
        using var input = new FileStream(previous.RayDatabasePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(input);
        // Verify the opened snapshot, including chunk digests. The path may
        // have been replaced since publication, even by a trace of the same scene.
        cancellationToken.ThrowIfCancellationRequested();
        if (previous.DatabaseSummary is null || reader.Header.SceneHash != previous.SceneHash
            || reader.BranchCount != previous.BranchCount || reader.GetContentIdentity(cancellationToken) != previous.DatabaseIdentity)
            throw new InvalidOperationException("上次追迹的光线数据库已被替换或改变，请执行“清空并追迹”。");
        foreach (var branch in reader.ReadBranches())
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.OnBranch(branch);
            maximumBranchId = Math.Max(maximumBranchId, branch.Id);
        }
        return maximumBranchId;
    }

    private static string CreateManagedDatabasePath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpticalSystemDesign", "NonSequential");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $"trace-{Guid.NewGuid():N}.starrdb");
    }

    private static void PublishFile(string temporaryPath, string targetPath)
    {
        // The no-replace move also closes the race after the initial path check.
        File.Move(temporaryPath, targetPath, overwrite: false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        _analysisSession.Changed -= OnAnalysisSessionChanged;
        _layoutSession.Changed -= OnLayoutSessionChanged;
        // Pending asynchronous operations still release these gates in finally.
        // They have no allocated wait handles and are reclaimed with the service.
    }

    private void NotifySessionObservers(
        EventHandler<NonSequentialTraceSessionDto?>? observers,
        NonSequentialTraceSessionDto? session,
        string eventName)
    {
        if (observers is null)
        {
            return;
        }

        foreach (EventHandler<NonSequentialTraceSessionDto?> observer in observers.GetInvocationList())
        {
            try
            {
                observer(this, session);
            }
            catch (Exception exception)
            {
                Trace.TraceError($"Non-sequential {eventName} observer failed: {exception}");
            }
        }
    }

    private static Dictionary<Guid, NonSequentialRayDatabaseObject> DatabaseObjects(
        NonSequentialRayDatabaseHeader header, NonSequentialDocument? current)
    {
        // Stale databases keep their original labels. Matching ones follow editor renames by ID.
        var objects = header.Objects.ToDictionary(item => item.Id);
        if (current is not null)
            foreach (var item in current.Objects)
                if (objects.TryGetValue(item.Id, out var stored) && stored.Name != item.Name)
                    objects[item.Id] = stored with { Name = item.Name };
        return objects;
    }

    private static NonSequentialRayBranchDto MapBranch(
        NonSequentialRayBranch branch,
        IReadOnlyDictionary<Guid, NonSequentialRayDatabaseObject> objects)
    {
        return new NonSequentialRayBranchDto(
            branch.Id, branch.ParentId, branch.Level, branch.SourceObjectId,
            branch.TerminationReason.ToString(), branch.FinalIntensity, branch.WavelengthNanometers,
            branch.Segments.Select(segment =>
            {
                var item = segment.ObjectId is Guid id && objects.TryGetValue(id, out var value) ? value : null;
                return new NonSequentialRaySegmentDto(
                    segment.BranchId, segment.ObjectId, item?.ObjectNumber ?? 0, item?.Name ?? "-",
                    segment.FaceNumber, segment.InteractionKind?.ToString() ?? "-",
                    segment.End.X, segment.End.Y, segment.End.Z,
                    segment.OutgoingDirection.X, segment.OutgoingDirection.Y, segment.OutgoingDirection.Z,
                    segment.Intensity, segment.WavelengthNanometers,
                    segment.CumulativePathLength, segment.CumulativeOpticalPathLength);
            }).ToArray());
    }

    private static double[] BuildDetectorValues(
        NonSequentialDetectorFrame frame,
        CoreDetectorRectangleParameters detector,
        NonSequentialDetectorViewRequestDto request,
        CancellationToken cancellationToken, bool polarized, bool coherentEnabled)
    {
        if ((request.DataType is NonSequentialDetectorDataType.CoherentPower or NonSequentialDetectorDataType.RawCoherentPower) && !coherentEnabled)
            throw new InvalidOperationException("当前数据库未计算相干场，请启用相干探测并重新追迹。");
        if (request.DataType >= NonSequentialDetectorDataType.StokesI && !polarized)
            throw new InvalidOperationException("当前数据库未计算偏振场，请启用偏振并重新追迹。");
        if (request.Space == NonSequentialDetectorSpace.Angle && (int)request.DataType >= (int)NonSequentialDetectorDataType.CoherentPower)
            throw new ArgumentException("相干和 Stokes 数据使用位置像素，请选择位置空间。", nameof(request));
        var length = frame.PixelsX * frame.PixelsY;
        var selectedWavelengths = request.WavelengthNumber > 0
            ? new[] { request.WavelengthNumber }
            : frame.PowerByWavelength.Keys.ToArray();
        var values = new double[length];
        foreach (var wavelength in selectedWavelengths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((int)request.DataType >= (int)NonSequentialDetectorDataType.CoherentPower)
            {
                IReadOnlyList<double>? fieldPixels = null;
                if (request.DataType is NonSequentialDetectorDataType.CoherentPower or NonSequentialDetectorDataType.RawCoherentPower)
                {
                    if (frame.CoherentByWavelength?.TryGetValue(wavelength, out var coherent) == true)
                        fieldPixels = request.DataType == NonSequentialDetectorDataType.CoherentPower ? coherent.PowerWatts : coherent.RawPowerWatts;
                }
                else if (frame.StokesByWavelength?.TryGetValue(wavelength, out var stokes) == true)
                    fieldPixels = request.DataType switch
                    {
                        NonSequentialDetectorDataType.StokesI => stokes.I,
                        NonSequentialDetectorDataType.StokesQ => stokes.Q,
                        NonSequentialDetectorDataType.StokesU => stokes.U,
                        NonSequentialDetectorDataType.StokesV => stokes.V,
                        NonSequentialDetectorDataType.LongitudinalPower => stokes.LongitudinalPowerWatts,
                        _ => null
                    };
                if (fieldPixels is not null) for (var index = 0; index < length; index++) values[index] += fieldPixels[index];
                continue;
            }
            if (request.DataType == NonSequentialDetectorDataType.HitCount)
            {
                var hitMap = request.Space == NonSequentialDetectorSpace.Angle
                    ? frame.AngularHitCountByWavelength
                    : frame.HitCountByWavelength;
                if (hitMap is null
                    || !hitMap.TryGetValue(wavelength, out var hits)) continue;
                for (var index = 0; index < length; index++) values[index] += hits[index];
                continue;
            }
            var source = request.Space == NonSequentialDetectorSpace.Angle
                ? frame.AngularPowerByWavelength
                : frame.PowerByWavelength;
            if (source is null || !source.TryGetValue(wavelength, out var pixels)) continue;
            for (var index = 0; index < length; index++) values[index] += pixels[index];
        }
        if (request.DataType == NonSequentialDetectorDataType.IncoherentIrradiance)
        {
            var area = detector.WidthMillimeters / frame.PixelsX * detector.HeightMillimeters / frame.PixelsY;
            for (var index = 0; index < length; index++) values[index] /= area;
        }
        else if (request.DataType == NonSequentialDetectorDataType.RadiantIntensity)
        {
            for (var y = 0; y < frame.PixelsY; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = 0; x < frame.PixelsX; x++)
                {
                    var solidAngle = NonSequentialDetectorAngles.PixelSolidAngle(detector, x, y);
                    var index = y * frame.PixelsX + x;
                    if (solidAngle == 0 && values[index] != 0)
                        throw new InvalidOperationException("探测器角像素超出入射半球，无法归一化其功率。");
                    values[index] = solidAngle > 0 ? values[index] / solidAngle : 0;
                }
            }
        }
        return values;
    }

    private static NonSequentialDetectorStatisticsDto Statistics(
        IReadOnlyList<double> values,
        NonSequentialDetectorFrame frame,
        NonSequentialDetectorViewRequestDto request,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        CancellationToken cancellationToken, bool polarGrid = false)
    {
        var selectedWavelengths = request.WavelengthNumber > 0
            ? new[] { request.WavelengthNumber }
            : frame.PowerByWavelength.Keys.ToArray();
        IReadOnlyList<double> weights = values;
        if (request.DataType >= NonSequentialDetectorDataType.CoherentPower || request.DataType == NonSequentialDetectorDataType.RadiantIntensity)
        {
            var physicalWeights = new double[values.Count];
            var flux = request.Space == NonSequentialDetectorSpace.Angle ? frame.AngularPowerByWavelength : frame.PowerByWavelength;
            foreach (var w in selectedWavelengths)
                if (flux?.TryGetValue(w, out var pixels) == true)
                    for (var i = 0; i < physicalWeights.Length; i++) physicalWeights[i] += pixels[i];
            weights = physicalWeights;
        }
        var total = weights.Sum();
        var centroidX = 0.0;
        var centroidY = 0.0;
        double X(int x) => polarGrid ? xMin + x * (xMax - xMin) / (frame.PixelsX - 1) : xMin + (x + .5) * (xMax - xMin) / frame.PixelsX;
        double Y(int y) => yMin + (y + (polarGrid ? 0 : .5)) * (yMax - yMin) / frame.PixelsY;
        if (total > 0)
        {
            for (var y = 0; y < frame.PixelsY; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = 0; x < frame.PixelsX; x++)
                {
                    var weight = weights[y * frame.PixelsX + x];
                    centroidX += X(x) * weight;
                    centroidY += Y(y) * weight;
                }
            }
            centroidX /= total;
            centroidY /= total;
        }
        var varianceX = 0.0;
        var varianceY = 0.0;
        if (total > 0)
        {
            for (var y = 0; y < frame.PixelsY; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = 0; x < frame.PixelsX; x++)
                {
                    var weight = weights[y * frame.PixelsX + x];
                    var px = X(x);
                    var py = Y(y);
                    varianceX += (px - centroidX) * (px - centroidX) * weight;
                    varianceY += (py - centroidY) * (py - centroidY) * weight;
                }
            }
        }
        var maximum = values.Where(double.IsFinite).DefaultIfEmpty(0).Max();
        var weightMaximum = weights.Count == 0 ? 0 : weights.Max();
        var weightMinimum = weights.Count == 0 ? 0 : weights.Min();
        var uniformity = weightMaximum + weightMinimum <= 0 ? 0 : 1 - (weightMaximum - weightMinimum) / (weightMaximum + weightMinimum);
        var totalPower = selectedWavelengths.Sum(wavelength =>
            frame.PowerByWavelength.TryGetValue(wavelength, out var pixels) ? pixels.Sum() : 0);
        var hitMap = request.Space == NonSequentialDetectorSpace.Angle
            ? frame.AngularHitCountByWavelength
            : frame.HitCountByWavelength;
        var hits = selectedWavelengths.Sum(wavelength =>
            hitMap is not null && hitMap.TryGetValue(wavelength, out var items) ? items.Sum() : 0);
        return new NonSequentialDetectorStatisticsDto(
            totalPower, hits, maximum, centroidX, centroidY,
            total <= 0 ? 0 : Math.Sqrt(varianceX / total),
            total <= 0 ? 0 : Math.Sqrt(varianceY / total),
            uniformity);
    }

    // Consume exactly the same filtered, offset branches as offline detector replay.
    private sealed class SessionSink(NonSequentialRayDatabaseWriter? writer, NonSequentialDetectorCollector? collector)
        : INonSequentialTraceSink
    {
        public long MaxBranchId { get; private set; }
        public long BranchCount { get; private set; }
        public long SegmentCount { get; private set; }
        public void OnBranch(NonSequentialRayBranch branch)
        {
            MaxBranchId = Math.Max(MaxBranchId, branch.Id);
            writer?.OnBranch(branch);
            collector?.OnBranch(branch);
            BranchCount++;
            SegmentCount += branch.Segments.Count;
        }
    }

    private sealed class OffsetTraceSink : INonSequentialTraceSink
    {
        private readonly INonSequentialTraceSink _inner;
        private readonly long _offset;

        public OffsetTraceSink(INonSequentialTraceSink inner, long offset)
        {
            _inner = inner;
            _offset = offset;
        }

        public void OnBranch(NonSequentialRayBranch branch)
        {
            var id = checked(branch.Id + _offset);
            _inner.OnBranch(branch with
            {
                Id = id,
                ParentId = branch.ParentId is long parentId ? checked(parentId + _offset) : null,
                Segments = branch.Segments.Select(segment => segment with
                {
                    BranchId = checked(segment.BranchId + _offset)
                }).ToArray()
            });
        }
    }

    private sealed record FilterIndexCacheEntry(DatabaseCacheKey Key, long[] Indices);

    private sealed record DetectorFrameCacheEntry(
        DatabaseCacheKey Key,
        IReadOnlyList<NonSequentialDetectorFrame> Frames);

    private readonly record struct DatabaseCacheKey(
        string Path,
        long Length,
        string DatabaseSceneHash,
        long DatabaseCreatedUtcTicks,
        long BranchCount,
        long SourceRevision,
        string Filter,
        string SceneHash)
    {
        public long ModifiedUtcTicks { get; init; }
        public string? SummaryIdentity { get; init; }

        public static DatabaseCacheKey Create(
            string path,
            string? filter,
            string sceneHash,
            long length,
            NonSequentialRayDatabaseHeader header,
            long branchCount)
        {
            var fullPath = System.IO.Path.GetFullPath(path);
            return new DatabaseCacheKey(
                fullPath,
                length,
                header.SceneHash,
                header.CreatedUtc.UtcTicks,
                branchCount,
                header.SourceRevision,
                filter?.Trim() ?? string.Empty,
                sceneHash);
        }
    }
}
