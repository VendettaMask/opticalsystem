using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Visualization;
using static OpticalSystemDesign.Application.Services.WorkbenchMapper;
using ContractAnalysisColorMap = OpticalSystemDesign.Application.Contracts.AnalysisColorMap;
using ContractAnalysisLineStyle = OpticalSystemDesign.Application.Contracts.AnalysisLineStyle;
using ContractAnalysisMarkerStyle = OpticalSystemDesign.Application.Contracts.AnalysisMarkerStyle;
using ContractAnalysisParameterDescriptor = OpticalSystemDesign.Application.Contracts.AnalysisParameterDescriptor;
using ContractAnalysisParameterKind = OpticalSystemDesign.Application.Contracts.AnalysisParameterKind;
using ContractAnalysisSeriesKind = OpticalSystemDesign.Application.Contracts.AnalysisSeriesKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class AnalysisService : WorkbenchServiceBase, IAnalysisService
{
    private readonly RayTraceCache _rayTraceCache = new();
    private readonly IWorkbenchModeService _modes;
    private readonly NonSequentialAnalysisSession? _nonSequentialAnalysisSession;

    public AnalysisService(
        WorkspaceCoordinator workspace,
        IWorkbenchModeService modes,
        NonSequentialAnalysisSession? nonSequentialAnalysisSession = null)
        : base(workspace)
    {
        _modes = modes ?? throw new ArgumentNullException(nameof(modes));
        _nonSequentialAnalysisSession = nonSequentialAnalysisSession;
    }

    public IReadOnlyList<string> AnalysisNames => WorkbenchAnalysisCatalog
        .DescriptorsForMode(_modes.CurrentMode)
        .Select(descriptor => descriptor.DisplayName)
        .ToArray();

    public string CanonicalKey(string analysisName) => WorkbenchAnalysisCatalog.CanonicalKey(analysisName);

    public IReadOnlyList<ContractAnalysisParameterDescriptor> GetParameters(
        string analysisName, IReadOnlyDictionary<string, string>? settings = null)
    {
        EnsureAvailable(analysisName);
        lock (Gate)
        {
            var navigation = Runtime.GetMultiConfigurationNavigation();
            var worker = Runtime;
            var selection = AnalysisConfigurationSelection.Read(analysisName, settings);
            if (_modes.CurrentMode == OpticalWorkbenchMode.Sequential && navigation.Count > 1
                && selection is not (AnalysisConfigurationSelection.Current or AnalysisConfigurationSelection.All))
            {
                var index = AnalysisConfigurationSelection.Resolve(selection, navigation.ActiveIndex, navigation.Count);
                var document = Runtime.CaptureDocument();
                worker = CanonicalKey(analysisName) == "Interferogram"
                    ? WorkbenchRuntime.CreateComputationRuntime(document with { ActiveOptic = document.Configurations[index], ActiveConfigurationIndex = index })
                    : new WorkbenchRuntime(document.Configurations[index]);
            }
            var parameters = worker.GetAnalysisParameters(analysisName).Select(parameter => new ContractAnalysisParameterDescriptor(
                parameter.Key,
                parameter.DisplayName,
                (ContractAnalysisParameterKind)(int)parameter.Kind,
                parameter.DefaultValue,
                parameter.Minimum,
                parameter.Maximum,
                parameter.Increment,
                parameter.Choices)).ToList();
            if (CanonicalKey(analysisName) == "Geometric Image Analysis")
            {
                var legacy = settings?.GetValueOrDefault("DetectorPixels") == "0";
                var kernel = new HashSet<string> { "NumRays", "Oversampling", "GuardBand", "RelativeIllumination", "AberrationMode" };
                var physical = new HashSet<string> { "DisplayAs", "SourceDistribution", "RotationDegrees", "OddParity", "UsePolarization", "NA", "TotalWatts", "Reference", "PixelInterpolation", "RemoveVignettingFactors", "DeleteVignetted", "ScatterRays" };
                parameters.RemoveAll(parameter => legacy ? physical.Contains(parameter.Key) : kernel.Contains(parameter.Key));
            }
            if (CanonicalKey(analysisName) == "MTF")
                for (var index = 0; index < parameters.Count; index++)
                    parameters[index] = FftMtfSelector(parameters[index], worker.CurrentOptic);
            if (CanonicalKey(analysisName) == "Geometric Image Analysis")
                for (var index = 0; index < parameters.Count; index++)
                    if (parameters[index].Key == "DisplayAs")
                        parameters[index] = parameters[index] with
                        {
                            ChoiceLabels = new Dictionary<string, string>
                            { ["GrayScale"] = "灰度", ["FalseColor"] = "伪彩色", ["SpotDiagram"] = "点列图" }
                        };
                    else if (parameters[index].Key == "SourceDistribution")
                        parameters[index] = parameters[index] with
                        {
                            ChoiceLabels = new Dictionary<string, string>
                            { ["Uniform"] = "均匀", ["Lambertian"] = "朗伯光源" }
                        };
                    else if (parameters[index].Key == "Reference")
                        parameters[index] = parameters[index] with
                        {
                            ChoiceLabels = new Dictionary<string, string>
                            { ["ChiefRay"] = "主光线", ["SurfaceVertex"] = "表面顶点", ["PrimaryChiefRay"] = "主波长主光线", ["Centroid"] = "质心" }
                        };
            if (navigation.Count == 1 && CanonicalKey(analysisName) == "Interferogram" && settings is not null)
            {
                // An older saved selection of configuration 1 remains fixed to 1.
                // Give it the sole current-beam label without adding a duplicate item
                // or converting its identity into the follow-current sentinel -1.
                for (var index = 0; index < parameters.Count; index++)
                {
                    var parameter = parameters[index];
                    if (parameter.Key is not ("Beam1" or "Beam2")
                        || !settings.TryGetValue(parameter.Key, out var savedBeam) || savedBeam != "1") continue;
                    const string current = "-1 - 当前结构";
                    var choices = parameter.Choices!.Select(choice => choice == current ? "1" : choice).ToArray();
                    parameters[index] = parameter with
                    {
                        DefaultValue = parameter.DefaultValue == current ? "1" : parameter.DefaultValue,
                        Choices = choices,
                        ChoiceLabels = choices.ToDictionary(choice => choice, choice => choice == "1" ? current : choice)
                    };
                }
            }
            if (_modes.CurrentMode == OpticalWorkbenchMode.Sequential && navigation.Count > 1)
                parameters.Insert(0, AnalysisConfigurationSelection.Descriptor(analysisName, navigation.Count));
            return parameters;
        }
    }

    private static ContractAnalysisParameterDescriptor FftMtfSelector(
        ContractAnalysisParameterDescriptor parameter, Optic optic)
    {
        if (parameter.Key == "Sampling")
            return parameter with { ChoiceLabels = parameter.Choices!.ToDictionary(n => n, n => $"{n} x {n}") };

        IEnumerable<int> numbers;
        string name;
        switch (parameter.Key)
        {
            case "WavelengthNumber":
                name = "波长";
                numbers = Enumerable.Range(1, optic.Wavelengths.Count);
                break;
            case "FieldNumber":
                name = "视场";
                numbers = Enumerable.Range(1, optic.Fields.Count);
                break;
            case "SurfaceNumber":
                name = "表面";
                numbers = optic.SurfaceGroup.Items.Skip(1).Select(surface => surface.Number);
                break;
            default:
                return parameter;
        }
        var choices = numbers.Prepend(0).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        return parameter with
        {
            DisplayName = name,
            Kind = ContractAnalysisParameterKind.Choice,
            Choices = choices,
            ChoiceLabels = new Dictionary<string, string> { ["0"] = parameter.Key == "SurfaceNumber" ? "像面" : "所有" }
        };
    }

    public Dictionary<string, string> MergeSettings(
        string analysisName,
        IReadOnlyDictionary<string, string>? saved)
    {
        EnsureAvailable(analysisName);
        GeometricImageImportPolicy.Validate(analysisName, saved);
        var available = GetParameters(analysisName).FirstOrDefault(parameter => parameter.Key == AnalysisConfigurationSelection.Key);
        var applicable = WorkbenchRuntime.MigrateAnalysisSettings(analysisName, saved)
            ?.ToDictionary(item => item.Key, item => item.Value);
        if (applicable is not null && applicable.TryGetValue(AnalysisConfigurationSelection.Key, out var selection)
            && available?.Choices?.Contains(selection, StringComparer.Ordinal) != true)
            applicable[AnalysisConfigurationSelection.Key] = AnalysisConfigurationSelection.Current;
        var parameters = GetParameters(analysisName, applicable);
        if (CanonicalKey(analysisName) == "Image Simulation" && applicable?.TryGetValue("FieldNumber", out var field) == true
            && int.TryParse(field, out var number))
        {
            var choices = parameters.First(p => p.Key == "FieldNumber").Choices;
            if (choices is not null && number >= 1 && number <= choices.Count)
                applicable["FieldNumber"] = choices[number - 1];
        }
        var merged = parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue);
        if (applicable is not null)
            foreach (var item in applicable)
                if (merged.ContainsKey(item.Key)) merged[item.Key] = item.Value;
        if (applicable is not null)
            FiberCouplingImportPolicy.Preserve(CanonicalKey(analysisName), applicable, merged);
        return merged;
    }

    public Task<AnalysisResultDto> RunAsync(
        AnalysisRequestDto request,
        CancellationToken cancellationToken = default,
        IProgress<AnalysisProgressDto>? progress = null)
    {
        EnsureAvailable(request.AnalysisKey);
        // Pre-cancelled requests never reach the worker's completion logger.
        if (cancellationToken.IsCancellationRequested)
            System.Diagnostics.Trace.TraceInformation($"Analysis {request.AnalysisKey} instance={request.InstanceId:N} run={request.Generation} cancelled.");
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new(AnalysisComputationStage.Preparing));
        Optic snapshot;
        NonSequentialDocument nonSequentialSnapshot;
        LoadedOpticalDocument? configurationSnapshot;
        OpticalDocumentSnapshot sourceDocument;
        long sourceRevision;
        CancellationTokenSource linked;
        lock (Gate)
        {
            // Freeze UI-owned settings together with the document. The worker
            // must not observe edits made after this request was submitted.
            request = request with { Settings = new Dictionary<string, string>(request.Settings, StringComparer.Ordinal) };
            sourceRevision = Workspace.Revision;
            sourceDocument = Workspace.GetDocumentSnapshot();
            snapshot = Optic.FromSnapshot(Runtime.CurrentOptic.ToSnapshot());
            nonSequentialSnapshot = Runtime.CurrentNonSequentialDocument.Clone();
            snapshot.ConfigureRayTraceCache(_rayTraceCache, sourceRevision);
            // Freeze inactive optics too. Distinct configurations must never
            // share the current optic's ray-cache identity.
            configurationSnapshot = _modes.CurrentMode == OpticalWorkbenchMode.Sequential
                && (Runtime.GetMultiConfigurationNavigation().Count > 1
                    || CanonicalKey(request.AnalysisKey) == "Configuration Matrix Spot Diagram")
                ? Runtime.CaptureDocument() : null;
            linked = Workspace.LinkDocumentToken(cancellationToken);
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var operation = $"Analysis {request.AnalysisKey} instance={request.InstanceId:N} run={request.Generation} revision={sourceRevision}";
        System.Diagnostics.Trace.TraceInformation($"{operation} started. GPU preference={(request.UseGpuAcceleration ? "automatic" : "off")}");
        var worker = RunAnalysisWorkerAsync(
            snapshot,
            nonSequentialSnapshot,
            configurationSnapshot,
            sourceDocument,
            sourceRevision,
            request,
            linked,
            _nonSequentialAnalysisSession, progress);
        return LogAnalysisCompletionAsync(worker, operation, started);
    }

    private static async Task<AnalysisResultDto> LogAnalysisCompletionAsync(Task<AnalysisResultDto> worker, string operation, long started)
    {
        try
        {
            var result = await worker.ConfigureAwait(false);
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var message = $"{operation} {result.View.Outcome} in {elapsed:F0} ms. Device={result.Provenance.GpuDeviceUsed ?? "CPU"}";
            if (result.View.Outcome == Contracts.AnalysisOutcome.Success)
                System.Diagnostics.Trace.TraceInformation(message);
            else
                System.Diagnostics.Trace.TraceWarning($"{message}. {result.View.OutcomeReason}");
            return result;
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"{operation} cancelled.");
            throw;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError($"{operation} failed. {error}");
            throw;
        }
    }

    private void EnsureAvailable(string analysisName)
    {
        if (WorkbenchAnalysisCatalog.IsRetiredAnalysis(analysisName))
            throw new InvalidOperationException("通用 Zernike 系数入口已移除，请选择 Zernike Fringe、Standard 或 Annular 系数分析。");
        if (!WorkbenchAnalysisCatalog.IsAvailableInMode(analysisName, _modes.CurrentMode))
        {
            throw new InvalidOperationException(
                $"分析“{WorkbenchAnalysisCatalog.DisplayName(WorkbenchAnalysisCatalog.CanonicalKey(analysisName))}”不属于当前{(_modes.CurrentMode == OpticalWorkbenchMode.NonSequential ? "非序列" : "顺序")}模式。");
        }
    }

    private static async Task<AnalysisResultDto> RunAnalysisWorkerAsync(
        Optic snapshot,
        NonSequentialDocument nonSequentialSnapshot,
        LoadedOpticalDocument? configurationSnapshot,
        OpticalDocumentSnapshot sourceDocument,
        long sourceRevision,
        AnalysisRequestDto request,
        CancellationTokenSource linked,
        NonSequentialAnalysisSession? analysisSession,
        IProgress<AnalysisProgressDto>? progress)
    {
        using (linked)
        {
            return await Task.Run(() =>
            {
                linked.Token.ThrowIfCancellationRequested();
                using var progressScope = ComputationProgress.Push(new AnalysisProgressObserver(progress));
                progress?.Report(new(AnalysisComputationStage.Computing));
                var canonicalAnalysisKey = WorkbenchAnalysisCatalog.CanonicalKey(request.AnalysisKey);
                using var gpu = new AnalysisGpuSession(request.UseGpuAcceleration);
                var selection = AnalysisConfigurationSelection.Read(canonicalAnalysisKey, request.Settings);
                var count = configurationSnapshot?.Configurations.Count ?? 1;
                var activeIndex = configurationSnapshot?.ActiveConfigurationIndex ?? 0;
                AnalysisConfigurationSelection.Validate(canonicalAnalysisKey, selection, activeIndex, count);
                var selectedIndex = AnalysisConfigurationSelection.Resolve(selection, activeIndex, count);
                var selectedOptic = configurationSnapshot?.Configurations[selectedIndex] ?? snapshot;
                var parameterWorker = canonicalAnalysisKey == "Interferogram" && configurationSnapshot is not null
                    ? WorkbenchRuntime.CreateComputationRuntime(configurationSnapshot with { ActiveOptic = selectedOptic, ActiveConfigurationIndex = selectedIndex })
                    : selection == AnalysisConfigurationSelection.All
                    && canonicalAnalysisKey == "Configuration Matrix Spot Diagram" && configurationSnapshot is not null
                    ? WorkbenchRuntime.CreateComputationRuntime(configurationSnapshot)
                    : new WorkbenchRuntime(selectedOptic, nonSequentialSnapshot);
                parameterWorker.AnalysisDocumentPath = sourceDocument.Path;
                var normalizedSettings = NormalizeAnalysisSettings(
                    parameterWorker,
                    canonicalAnalysisKey,
                    request.Settings);
                if (count > 1)
                {
                    if (selection == AnalysisConfigurationSelection.All)
                        foreach (var (optic, index) in configurationSnapshot!.Configurations.Select((optic, index) => (optic, index)))
                            ValidateConfigurationInputs(optic, normalizedSettings, index + 1);
                    else ValidateConfigurationInputs(selectedOptic, normalizedSettings, selectedIndex + 1);
                }
                Guid? selectedSourceId = null;
                if (canonicalAnalysisKey == "Non-Sequential Detector Viewer"
                    && normalizedSettings.TryGetValue("SourceNumber", out var sourceText)
                    && int.TryParse(sourceText, out var sourceNumber)
                    && sourceNumber > 0)
                {
                    var sources = nonSequentialSnapshot.Objects
                        .Where(item => item.Enabled
                            && item.Parameters is OpticalSystemDesign.Core.NonSequential.SourceParameters)
                        .ToArray();
                    if (sources.Length > 0)
                    {
                        selectedSourceId = sources[Math.Clamp(sourceNumber - 1, 0, sources.Length - 1)].Id;
                    }
                }
                var databaseDetectors = canonicalAnalysisKey == "Non-Sequential Detector Viewer"
                    ? analysisSession?.ReconstructDetectors(nonSequentialSnapshot, selectedSourceId, selectedOptic.Materials)
                    : null;
                var worker = databaseDetectors is null ? parameterWorker
                    : new WorkbenchRuntime(selectedOptic, nonSequentialSnapshot, databaseDetectors);
                var view = selection == AnalysisConfigurationSelection.All && count > 1
                    && AnalysisConfigurationSelection.AllDisplay(canonicalAnalysisKey) == AnalysisConfigurationDisplay.Overlay
                    ? BuildConfigurationOverlay(configurationSnapshot!, canonicalAnalysisKey, request.Settings, linked.Token)
                    : ToAnalysisViewDto(worker.BuildAnalysisView(canonicalAnalysisKey, normalizedSettings, linked.Token)) with
                    {
                        PresentationKind = WorkbenchAnalysisCatalog.PresentationKind(canonicalAnalysisKey)
                    };
                if (canonicalAnalysisKey == "Configuration Matrix Spot Diagram" && selection != AnalysisConfigurationSelection.All)
                    view = RemapSingleConfigurationMatrix(view, selectedIndex + 1);
                var numbers = selection == AnalysisConfigurationSelection.All
                    ? Enumerable.Range(1, count).ToArray() : [selectedIndex + 1];
                if (count > 1)
                    view = DescribeConfiguration(view, new(selection, count, numbers,
                        selection == AnalysisConfigurationSelection.All
                            ? AnalysisConfigurationSelection.AllDisplay(canonicalAnalysisKey) : AnalysisConfigurationDisplay.Single));
                ComputationProgress.Report(ComputationStage.PreparingResults);
                var summary = SourceSummary(sourceDocument, selectedOptic);
                var scene = view.PresentationKind == AnalysisPresentationKind.CardinalPoints
                    && view.Outcome == Contracts.AnalysisOutcome.Success
                    ? new SceneDto(sourceRevision, SceneDimension.TwoDimensional,
                        ToScene2Dto(new Layout2DBuilder(selectedOptic).Build(options: new LayoutBuildOptions(
                            LowerPupil: -1, UpperPupil: 1, MarginalAndChiefOnly: true))), null, summary)
                    : null;
                var fingerprintSettings = normalizedSettings.ToDictionary(item => item.Key, item => item.Value);
                if (count > 1) fingerprintSettings[AnalysisConfigurationSelection.Key] = selection;
                linked.Token.ThrowIfCancellationRequested();
                return new AnalysisResultDto(
                    request.InstanceId,
                    request.Generation,
                    sourceRevision,
                    view,
                    new AnalysisExecutionProvenanceDto(
                        canonicalAnalysisKey,
                        CreateRequestFingerprint(canonicalAnalysisKey, fingerprintSettings),
                        "Application.WorkbenchRuntime.BuildAnalysisView/v1")
                    { GpuDeviceUsed = gpu.UsedDevice }, summary, scene);
            }, linked.Token).ConfigureAwait(false);
        }
    }

    private static IReadOnlyDictionary<string, string> NormalizeAnalysisSettings(
        WorkbenchRuntime worker,
        string canonicalAnalysisKey,
        IReadOnlyDictionary<string, string> settings)
    {
        GeometricImageImportPolicy.Validate(canonicalAnalysisKey, settings);
        var descriptors = worker.GetAnalysisParameters(canonicalAnalysisKey)
            .ToDictionary(parameter => parameter.Key, StringComparer.Ordinal);
        var merged = worker.MergeAnalysisSettings(canonicalAnalysisKey, settings);
        foreach (var key in merged.Keys.ToArray())
        {
            if (!descriptors.TryGetValue(key, out var descriptor))
            {
                merged.Remove(key);
                continue;
            }

            var normalized = descriptor.Kind switch
            {
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.Integer when int.TryParse(
                    merged[key],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var integer) && integer >= descriptor.Minimum && integer <= descriptor.Maximum =>
                    integer.ToString(CultureInfo.InvariantCulture),
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.Double when double.TryParse(
                    merged[key],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var number) && double.IsFinite(number)
                    && number >= descriptor.Minimum && number <= descriptor.Maximum =>
                    number.ToString("R", CultureInfo.InvariantCulture),
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.Boolean when bool.TryParse(merged[key], out var flag) =>
                    flag ? "true" : "false",
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.Choice => NormalizeChoice(descriptor, merged[key],
                    canonicalAnalysisKey == "Interferogram" && key is ("Beam1" or "Beam2")
                    && worker.GetMultiConfigurationNavigation().Count == 1),
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.File => merged[key].Trim(),
                OpticalSystemDesign.Application.Runtime.AnalysisParameterKind.Text => merged[key].Trim(),
                _ => throw InvalidParameter(descriptor, merged[key])
            };
            merged[key] = normalized;
        }

        // An unresolved native option is part of request/cache identity even
        // though it has no editable parameter control. Do not normalize it away.
        FiberCouplingImportPolicy.Preserve(canonicalAnalysisKey, settings, merged);
        return merged;

        static string NormalizeChoice(
            OpticalSystemDesign.Application.Runtime.AnalysisParameterDescriptor descriptor,
            string value,
            bool allowFixedSingleBeam)
        {
            var normalized = value.Trim();
            // Configuration 1 still exists even when the single-configuration
            // menu omits that duplicate source. Keep legacy requests executable.
            return descriptor.Choices?.Contains(normalized, StringComparer.Ordinal) == true
                || (allowFixedSingleBeam && normalized == "1")
                ? normalized
                : throw InvalidParameter(descriptor, value);
        }

        static ArgumentException InvalidParameter(
            OpticalSystemDesign.Application.Runtime.AnalysisParameterDescriptor descriptor,
            string value) => new(
                $"Analysis parameter '{descriptor.Key}' has invalid value '{value}'.",
                descriptor.Key);
    }

    private static string CreateRequestFingerprint(
        string canonicalAnalysisKey,
        IReadOnlyDictionary<string, string> settings)
    {
        var canonical = new StringBuilder(canonicalAnalysisKey.Length + (settings.Count * 32));
        canonical.Append(canonicalAnalysisKey.Length).Append(':').Append(canonicalAnalysisKey);
        foreach (var setting in settings.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            canonical.Append('|')
                .Append(setting.Key.Length).Append(':').Append(setting.Key)
                .Append('=')
                .Append(setting.Value.Length).Append(':').Append(setting.Value);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }
}
