using System.Runtime.ExceptionServices;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Mapping;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Services;

internal sealed class WorkspaceCoordinator : IWorkspaceEventStream, IDisposable
{
    private readonly IOpticContext _context;
    private readonly Action<Optic> _automaticSemiDiameterUpdater;
    private WorkspaceChangeCategory _pendingCategory = WorkspaceChangeCategory.Prescription;
    private long _documentGeneration;
    private long _revision;
    private long _savedRevision;
    private int _mutationDepth;
    private bool _deferredEvent;
    private bool _deferredFileSwitch;
    private bool _disposed;

    public WorkspaceCoordinator(IOpticContext context)
        : this(context, AutomaticSemiDiameterSolver.Update)
    {
    }

    internal WorkspaceCoordinator(
        IOpticContext context,
        Action<Optic> automaticSemiDiameterUpdater)
    {
        _context = context;
        _automaticSemiDiameterUpdater = automaticSemiDiameterUpdater
            ?? throw new ArgumentNullException(nameof(automaticSemiDiameterUpdater));
        Runtime.OpticLoaded += OnOpticLoaded;
        Runtime.OpticChanged += OnOpticChanged;
        Runtime.StatusChanged += OnStatusChanged;
    }

    public event EventHandler<WorkspaceChangedEventArgs>? Changed;

    public event EventHandler? StatusChanged;

    public object Gate => _context.SyncRoot;

    public WorkbenchRuntime Runtime => _context.Runtime;

    public long Revision => Interlocked.Read(ref _revision);

    public long DocumentGeneration => Interlocked.Read(ref _documentGeneration);

    public string? CurrentPath { get; set; }

    public DocumentRecoveryState GetRecoveryState()
    {
        lock (Gate)
            return new(Runtime.CurrentOptic.Name, CurrentPath, Revision, DocumentGeneration,
                Revision != Interlocked.Read(ref _savedRevision));
    }

    public OpticalDocumentSnapshot GetDocumentSnapshot()
    {
        lock (Gate)
        {
            var optic = Runtime.CurrentOptic;
            var computable = OpticCapabilityPreflight.Inspect(optic).Count == 0;
            var missingGlasses = optic.SurfaceGroup.Items
                .Where(surface => surface.MaterialAfter is UnresolvedMaterial)
                .GroupBy(surface => surface.MaterialAfter.Name)
                .Select(group => $"{group.Key}（表面 {string.Join("、", group.Select(surface => surface.Number))}）")
                .ToArray();
            var status = missingGlasses.Length == 0 ? Runtime.Status
                : $"找不到玻璃：{string.Join("；", missingGlasses)}。请匹配材料后再计算。 | {Runtime.Status}";
            var scene = Runtime.CurrentNonSequentialDocument;
            return new OpticalDocumentSnapshot(
                optic.Name,
                CurrentPath,
                Revision,
                status,
                Runtime.CanUndo,
                Runtime.CanRedo,
                EstimateParaxial(optic.Paraxial.EstimateEffectiveFocalLength),
                EstimateParaxial(optic.Paraxial.EstimateFNumber),
                optic.Aperture.Value,
                optic.SurfaceGroup.TotalTrack,
                optic.SurfaceGroup.Items.Count,
                optic.Fields.Count,
                optic.Wavelengths.Count,
                EstimateParaxial(optic.Paraxial.EstimateEntrancePupilDiameter),
                Revision != Interlocked.Read(ref _savedRevision), optic.LensLengthUnit.ToDto(),
                optic.Aperture.Kind is Core.Apertures.ApertureKind.EntrancePupilDiameter or Core.Apertures.ApertureKind.FloatByStopSize)
            {
                NonSequential = new(scene.Name, scene.Objects.Count, scene.Wavelengths.Count, scene.ZemaxSource is not null)
            };

            double EstimateParaxial(Func<double> estimate)
            {
                if (!computable) return double.NaN;
                try { return estimate(); }
                catch (NotSupportedException) { return double.NaN; }
            }
        }
    }

    public CancellationTokenSource LinkDocumentToken(CancellationToken cancellationToken)
    {
        return _context.LinkDocumentToken(cancellationToken);
    }

    public void ReplaceDocument(
        WorkspaceChangeCategory category,
        Action action,
        string? path = null,
        CancellationToken cancellationToken = default,
        Action? validateBeforeReplace = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        string? previousPath = null;
        var pathCaptured = false;
        MutateTransactional(
            category,
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                validateBeforeReplace?.Invoke();
                previousPath = CurrentPath;
                pathCaptured = true;
                CancelDocumentTasks();
                CurrentPath = path;
                action();
            },
            cancellationToken,
            rollbackState: () =>
            {
                if (pathCaptured)
                {
                    CurrentPath = previousPath;
                }
            });
    }

    public void CancelDocumentTasks()
    {
        _context.CancelDocumentTasks();
    }

    public void MarkSavedRevision(long revision)
    {
        var currentRevision = Revision;
        if (revision < 0 || revision > currentRevision)
        {
            throw new ArgumentOutOfRangeException(nameof(revision));
        }

        var savedRevision = Interlocked.Read(ref _savedRevision);
        if (revision > savedRevision)
        {
            Interlocked.Exchange(ref _savedRevision, revision);
        }
    }

    public void Mutate(WorkspaceChangeCategory category, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        WorkspaceChangedEventArgs? change = null;
        Exception? pendingException = null;
        lock (Gate)
        {
            _pendingCategory = category;
            _mutationDepth++;
            try
            {
                action();
            }
            catch (Exception exception)
            {
                pendingException = exception;
            }
            finally
            {
                try
                {
                    if (pendingException is null
                        && _mutationDepth == 1
                        && UpdatesAutomaticSemiDiameters(category))
                    {
                        RefreshAutomaticSemiDiameters();
                    }
                }
                catch (Exception exception) when (pendingException is null)
                {
                    pendingException = exception;
                }
                finally
                {
                    change = CompleteMutation();
                }
            }
        }

        Publish(change);
        if (pendingException is not null)
        {
            ExceptionDispatchInfo.Capture(pendingException).Throw();
        }
    }

    public T Mutate<T>(WorkspaceChangeCategory category, Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        WorkspaceChangedEventArgs? change = null;
        Exception? pendingException = null;
        T result = default!;
        lock (Gate)
        {
            _pendingCategory = category;
            _mutationDepth++;
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                pendingException = exception;
            }
            finally
            {
                try
                {
                    if (pendingException is null
                        && _mutationDepth == 1
                        && UpdatesAutomaticSemiDiameters(category))
                    {
                        RefreshAutomaticSemiDiameters();
                    }
                }
                catch (Exception exception) when (pendingException is null)
                {
                    pendingException = exception;
                }
                finally
                {
                    change = CompleteMutation();
                }
            }
        }

        Publish(change);
        if (pendingException is not null)
        {
            ExceptionDispatchInfo.Capture(pendingException).Throw();
        }

        return result;
    }

    public void MutateTransactional(
        WorkspaceChangeCategory category,
        Action action,
        CancellationToken automaticSemiDiameterCancellationToken = default,
        Action? rollbackState = null,
        bool refreshAutomaticSemiDiameters = true)
    {
        ArgumentNullException.ThrowIfNull(action);
        WorkspaceChangedEventArgs? change = null;
        Exception? pendingException = null;
        lock (Gate)
        {
            var previousCategory = _pendingCategory;
            var previousDeferredEvent = _deferredEvent;
            var previousDeferredFileSwitch = _deferredFileSwitch;
            var previousDocumentGeneration = _documentGeneration;
            _pendingCategory = category;
            _mutationDepth++;
            try
            {
                Runtime.ExecuteTransactionalEdit(() =>
                {
                    automaticSemiDiameterCancellationToken.ThrowIfCancellationRequested();
                    action();
                    if (refreshAutomaticSemiDiameters && _mutationDepth == 1 && UpdatesAutomaticSemiDiameters(category))
                    {
                        RefreshAutomaticSemiDiameters(automaticSemiDiameterCancellationToken);
                        automaticSemiDiameterCancellationToken.ThrowIfCancellationRequested();
                    }
                });
            }
            catch (Exception exception)
            {
                _deferredEvent = previousDeferredEvent;
                _deferredFileSwitch = previousDeferredFileSwitch;
                Interlocked.Exchange(ref _documentGeneration, previousDocumentGeneration);
                try
                {
                    rollbackState?.Invoke();
                    pendingException = exception;
                }
                catch (Exception rollbackException)
                {
                    pendingException = new AggregateException(
                        "The workspace mutation failed and its external state could not be fully restored.",
                        exception,
                        rollbackException);
                }
            }
            finally
            {
                change = CompleteMutation();
                if (_mutationDepth > 0)
                {
                    _pendingCategory = previousCategory;
                }
            }
        }

        Publish(change);
        if (pendingException is not null)
        {
            ExceptionDispatchInfo.Capture(pendingException).Throw();
        }
    }

    public T MutateTransactional<T>(
        WorkspaceChangeCategory category,
        Func<T> action,
        CancellationToken automaticSemiDiameterCancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        T result = default!;
        MutateTransactional(
            category,
            () =>
            {
                result = action();
            },
            automaticSemiDiameterCancellationToken);
        return result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Runtime.OpticLoaded -= OnOpticLoaded;
        Runtime.OpticChanged -= OnOpticChanged;
        Runtime.StatusChanged -= OnStatusChanged;
        _context.Dispose();
    }

    private void OnOpticLoaded(object? sender, EventArgs args)
    {
        var documentReplaced = _pendingCategory == WorkspaceChangeCategory.Document;
        if (documentReplaced)
        {
            Interlocked.Increment(ref _documentGeneration);
        }

        if (_mutationDepth > 0)
        {
            _deferredEvent = true;
            _deferredFileSwitch = true;
            return;
        }

        RefreshAutomaticSemiDiameters();
        Publish(CreateChangeEvent(
            _pendingCategory,
            fileSwitched: true,
            markCurrentRevisionSaved: documentReplaced && CurrentPath is not null));
    }

    private void OnOpticChanged(object? sender, EventArgs args)
    {
        if (_mutationDepth > 0)
        {
            _deferredEvent = true;
            return;
        }

        Publish(CreateChangeEvent(_pendingCategory, fileSwitched: false));
    }

    private void OnStatusChanged(object? sender, EventArgs args)
    {
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private WorkspaceChangedEventArgs CreateChangeEvent(
        WorkspaceChangeCategory category,
        bool fileSwitched,
        bool markCurrentRevisionSaved = false)
    {
        var revision = Interlocked.Increment(ref _revision);
        if (markCurrentRevisionSaved)
        {
            Interlocked.Exchange(ref _savedRevision, revision);
        }

        return new WorkspaceChangedEventArgs(
            revision,
            category,
            Runtime.Status,
            fileSwitched);
    }

    private void Publish(WorkspaceChangedEventArgs? change)
    {
        if (change is null)
        {
            return;
        }

        using var cancellationScope = ComputationCancellation.Push(CancellationToken.None);
        Changed?.Invoke(this, change);
    }

    public void RefreshAutomaticSemiDiameters(CancellationToken cancellationToken = default)
        => RefreshAutomaticSemiDiameters(Runtime, cancellationToken);

    internal void RefreshAutomaticSemiDiameters(WorkbenchRuntime runtime, CancellationToken cancellationToken)
    {
        using var cancellationScope = ComputationCancellation.Push(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _automaticSemiDiameterUpdater(runtime.CurrentOptic);
        runtime.SynchronizeConfigurationPickups();
        runtime.ResolveMaximumSemiDiameters();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static bool UpdatesAutomaticSemiDiameters(WorkspaceChangeCategory category) => category is
        WorkspaceChangeCategory.Document
        or WorkspaceChangeCategory.Prescription
        or WorkspaceChangeCategory.Surface
        or WorkspaceChangeCategory.Field
        or WorkspaceChangeCategory.Wavelength
        or WorkspaceChangeCategory.SystemSettings
        or WorkspaceChangeCategory.Configuration
        or WorkspaceChangeCategory.Optimization;

    private WorkspaceChangedEventArgs? CompleteMutation()
    {
        _mutationDepth--;
        if (_mutationDepth != 0 || !_deferredEvent)
        {
            return null;
        }

        var fileSwitched = _deferredFileSwitch;
        _deferredEvent = false;
        _deferredFileSwitch = false;
        return CreateChangeEvent(
            _pendingCategory,
            fileSwitched,
            markCurrentRevisionSaved: _pendingCategory == WorkspaceChangeCategory.Document
                && CurrentPath is not null);
    }
}
