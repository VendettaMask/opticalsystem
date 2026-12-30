namespace OpticalSystemDesign.Application.Contracts;

public interface IWorkspaceEventStream
{
    event EventHandler<WorkspaceChangedEventArgs>? Changed;

    event EventHandler? StatusChanged;

    long Revision { get; }
}

public interface IWorkbenchModeService
{
    event EventHandler<WorkbenchModeChangedEventArgs>? ModeChanged;

    OpticalWorkbenchMode CurrentMode { get; }

    void SwitchTo(OpticalWorkbenchMode mode);
}

public interface INonSequentialDocumentService
{
    Core.Optic CaptureStrayLightLens();

    NonSequentialDocumentDto GetDocument();
    void SelectTextConfiguration(int index);

    IReadOnlyList<NonSequentialObjectKind> GetObjectKinds();

    NonSequentialObjectParameters GetDefaultParameters(NonSequentialObjectKind kind);

    IReadOnlyList<string> GetMaterialNames();

    Guid AddObject(NonSequentialObjectKind kind, int? insertionIndex = null);

    Guid AddPrism(Core.NonSequential.NonSequentialPrism design, string material, double z = 0, int? insertionIndex = null);
    Guid AddPrisms(IReadOnlyList<PrismPlacement> parts, int? insertionIndex = null);

    Guid DuplicateObject(Guid id);

    Guid PasteObject(NonSequentialObjectUpdateDto template, int insertionIndex);

    void DeleteObject(Guid id);
    void DeleteObjects(IReadOnlyList<Guid> ids);

    void MoveObject(Guid id, int destinationIndex);

    Core.Backend.Vector3D GetWorldOrigin(Guid id);
    Core.Backend.Matrix3x3 GetWorldBasis(Guid id);
    void TransformObjects(IReadOnlyList<Guid> ids, Core.NonSequential.NonSequentialTransform transform);

    void UpdateObject(NonSequentialObjectUpdateDto update);

    IReadOnlyList<int> CoincidentSphericalSheets(Guid id);

    void UpdateWithCoincidentSheets(NonSequentialObjectUpdateDto update);

    void UpdateObjects(IReadOnlyList<NonSequentialObjectUpdateDto> updates);

    void UpdateOrganization(Core.NonSequential.NonSequentialOrganization organization);

    Task<NonSequentialSurfaceBsdf> ImportMeasuredBsdfAsync(Guid objectId, string path, CancellationToken cancellationToken = default, BsdfImportOptions? options = null);

    void UpdateWavelengths(IReadOnlyList<NonSequentialWavelengthDto> wavelengths);

    void UpdateSceneSettings(NonSequentialSceneSettingsDto settings, string expectedSceneIdentity, long expectedRevision);

    void UpdatePhysicsSettings(bool usePolarization, bool coherentDetection);

    Task<Core.NonSequential.NonSequentialDesignResult> OptimizeAsync(
        IReadOnlyList<Core.NonSequential.NonSequentialDesignVariable> variables,
        IReadOnlyList<Core.NonSequential.NonSequentialDesignTarget> targets,
        Core.NonSequential.NonSequentialDesignSettings settings,
        IProgress<Core.NonSequential.NonSequentialDesignProgress>? progress = null, CancellationToken cancellationToken = default);

    Task<Core.NonSequential.NonSequentialToleranceResult> ToleranceAsync(
        IReadOnlyList<Core.NonSequential.NonSequentialToleranceVariable> tolerances,
        IReadOnlyList<Core.NonSequential.NonSequentialDesignTarget> targets,
        Core.NonSequential.NonSequentialToleranceSettings settings,
        IReadOnlyList<Core.NonSequential.NonSequentialDesignVariable>? compensators = null,
        IProgress<Core.NonSequential.NonSequentialDesignProgress>? progress = null, CancellationToken cancellationToken = default);

    void ApplyDesignResult(Core.NonSequential.NonSequentialDesignResult result);

    string GetDesignSceneIdentity();

    Task SaveDesignExperimentAsync(string path, Core.NonSequential.NonSequentialDesignExperiment plan,
        Core.NonSequential.NonSequentialDesignResult? optimization = null, Core.NonSequential.NonSequentialToleranceResult? tolerance = null,
        CancellationToken cancellationToken = default);

    Task<Core.NonSequential.NonSequentialDesignReplayResult> ReplayDesignExperimentAsync(string path,
        IProgress<Core.NonSequential.NonSequentialDesignProgress>? progress = null, CancellationToken cancellationToken = default);

    Task<Core.FileIO.ZemaxNscImportResult> InspectZemaxNscAsync(string path, CancellationToken cancellationToken = default);

    Task<Core.FileIO.ZemaxNscMeritResult> EvaluateOriginalMeritAsync(CancellationToken cancellationToken = default);

    void OpenZemaxNscDocument(Core.FileIO.ZemaxNscImportResult result, string expectedSceneIdentity, bool sourceEdit = false);

    void ApplyZemaxNscImport(Core.FileIO.ZemaxNscImportResult result, string expectedSceneIdentity);

    NonSequentialConversionResultDto ConvertFromSequential();

    NonSequentialConversionResultDto ConvertFromSequential(long expectedRevision);

    Task<NonSequentialMeshImportResultDto> ImportStlAsync(
        string path,
        NonSequentialMeshImportOptionsDto options,
        CancellationToken cancellationToken = default);

    Task<NonSequentialTraceRunResultDto> TraceAsync(
        NonSequentialTraceRunRequestDto request,
        CancellationToken cancellationToken = default);

    NonSequentialRayDatabaseDto OpenRayDatabase(string path, string? pathFilterExpression = null);
}

public interface INonSequentialAnalysisService
{
    event EventHandler<NonSequentialTraceSessionDto?>? SessionChanged;

    event EventHandler<NonSequentialTraceSessionDto?>? LayoutSessionChanged;

    NonSequentialTraceSessionDto? GetCurrentSession();

    NonSequentialTraceSessionDto? GetCurrentLayoutSession();

    Task<NonSequentialTraceSessionDto> PrepareLayoutSessionAsync(CancellationToken cancellationToken = default);

    Task<NonSequentialTraceSessionDto> RefreshLayoutSessionAsync(CancellationToken cancellationToken = default);

    [Obsolete("Compatibility alias. Layout tracing must be an explicit user action; use PrepareLayoutSessionAsync.")]
    Task<NonSequentialTraceSessionDto> EnsureLayoutSessionAsync(CancellationToken cancellationToken = default);

    Task<NonSequentialTraceRunResultDto> TraceAsync(
        NonSequentialTraceRunRequestDto request,
        CancellationToken cancellationToken = default);

    Task ClearDetectorsAsync(CancellationToken cancellationToken = default);

    Core.NonSequential.RegionTrace TraceRegion(NonSequentialDetectorViewRequestDto request,
        Core.NonSequential.DetectorRegion region, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    NonSequentialTraceProgressDto? GetTraceProgress();

    void PauseTrace();

    void ResumeTrace();

    NonSequentialRayDatabaseDto OpenRayDatabase(string path, string? pathFilterExpression = null);

    NonSequentialRayDatabaseDto? InspectLatestRayDatabase(string directory, CancellationToken cancellationToken = default);

    NonSequentialRayDatabaseDto InspectRayDatabase(
        string path,
        string? pathFilterExpression = null,
        CancellationToken cancellationToken = default);

    void SelectRayDatabase(string path, string? pathFilterExpression = null);

    NonSequentialRayDatabasePageDto GetRayDatabasePage(
        string? path = null,
        int pageIndex = 0,
        int pageSize = 100,
        string? pathFilterExpression = null,
        CancellationToken cancellationToken = default);

    NonSequentialRayBranchDetailsDto GetRayDatabaseBranch(
        string path,
        long branchId,
        CancellationToken cancellationToken = default);

    NonSequentialBranchPowerDto GetRayDatabaseBranchPower(
        string path,
        long branchId,
        CancellationToken cancellationToken = default);

    NonSequentialDetectorViewDto GetDetectorView(
        NonSequentialDetectorViewRequestDto request,
        CancellationToken cancellationToken = default);
}

public interface IOpticalDocumentService
{
    OpticalDocumentSnapshot GetSnapshot();

    string? CurrentPath { get; }

    void NewBlank();

    void NewCooke();

    void NewTessar();

    Task OpenAsync(string path, CancellationToken cancellationToken = default);

    Task OpenStockLensAsync(string lensId, CancellationToken cancellationToken = default);

    Task SaveAsync(string path, CancellationToken cancellationToken = default);

    DocumentRecoveryState GetRecoveryState();

    Task<DocumentRecoveryState?> WriteRecoveryCopyAsync(string path, CancellationToken cancellationToken = default);

    Task RestoreRecoveryCopyAsync(string path, CancellationToken cancellationToken = default);

    bool Undo();

    bool Redo();
}

public interface IPrescriptionService
{
    ProjectCoatings CaptureCoatings(OpticalWorkbenchMode mode);

    Task<LensDfmReportDto> AnalyzeLensDfmAsync(LensDfmRequestDto request, CancellationToken cancellationToken);

    PrescriptionOptionsDto GetOptions();

    IReadOnlyList<SurfaceRowDto> GetSurfaces();

    void SetRadiusSolve(int surfaceNumber, RadiusSolveUpdateDto update, long? expectedRevision = null);

    void SetThicknessSolve(int surfaceNumber, ThicknessSolveUpdateDto update, long? expectedRevision = null);

    void SetSemiDiameterSolve(int surfaceNumber, SemiDiameterSolveUpdateDto update, long? expectedRevision = null);

    SystemSettingsDto GetSystemSettings();
    LensScaleSettingsDto GetLensScaleSettings();
    void ScaleLens(LensScaleRequestDto request, long expectedRevision);

    PolarizationSettingsDto GetPolarizationSettings();

    void UpdatePolarizationSettings(PolarizationSettingsDto settings);

    EnvironmentSettingsDto GetEnvironmentSettings();

    IReadOnlyList<string> GetGlassCatalogs();

    IReadOnlyList<FieldRowDto> GetFields();

    IReadOnlyList<WavelengthRowDto> GetWavelengths();

    void AddSurface();

    /// <summary>Inserts above/below the specified row and returns the new surface number.</summary>
    int InsertSurface(int surfaceNumber, bool after);
    int CopiedSurfaceCount { get; }
    void CopySurfaces(IReadOnlyList<int> surfaceNumbers, long expectedRevision);
    int PasteSurfaces(int insertionNumber, long expectedRevision);

    void RemoveSurface(int surfaceNumber);

    CoordinateBreakEditDto GetCoordinateBreak(int surfaceNumber);
    int InsertCoordinateBreak(int surfaceNumber, bool after, long expectedRevision);
    void UpdateCoordinateBreak(int surfaceNumber, CoordinateBreakSettingsDto settings, long expectedRevision);

    void UpdateSurface(SurfaceRowDto surface);

    void UpdateSurfaceComponents(int surfaceNumber, SurfaceComponentUpdateDto update);

    void UpdateSurfaceDrawingSettings(int surfaceNumber, SurfaceDrawingOptionsDto drawing, string? surfaceColor = null);

    IReadOnlyList<GradientIndexProfileOptionDto> GetGradientIndexProfiles();

    GradientIndexMaterialEditDto? GetGradientIndexMaterial(int surfaceNumber);

    void UpdateGradientIndexMaterial(int surfaceNumber, GradientIndexMaterialEditDto material, long expectedRevision);

    IReadOnlyList<CoatingLayerEditDto> GetCoatingLayers(int surfaceNumber);

    void UpdateCoatingLayers(int surfaceNumber, IReadOnlyList<CoatingLayerEditDto> layers, long expectedRevision);

    void AddField();

    void RemoveField(int index, long? expectedRevision = null);

    void UpdateField(FieldRowDto field, long? expectedRevision = null);

    void SetFieldDefinition(string definition, long expectedRevision);

    void AddWavelength();

    void RemoveWavelength(int index);

    void UpdateWavelength(WavelengthRowDto wavelength);

    void UpdateSystemSettings(SystemSettingsDto settings);

    void UpdateEnvironmentSettings(EnvironmentSettingsDto settings);

    void UpdateGlassCatalogs(IReadOnlyList<string> catalogs);
}

public interface IAnalysisService
{
    void SaveMeritAnalysisSettings(string analysisName, IReadOnlyDictionary<string, string> settings);

    IReadOnlyList<string> AnalysisNames { get; }

    string CanonicalKey(string analysisName);

    IReadOnlyList<AnalysisParameterDescriptor> GetParameters(
        string analysisName, IReadOnlyDictionary<string, string>? settings = null);

    Dictionary<string, string> MergeSettings(string analysisName, IReadOnlyDictionary<string, string>? saved);

    Task<AnalysisResultDto> RunAsync(AnalysisRequestDto request, CancellationToken cancellationToken = default,
        IProgress<AnalysisProgressDto>? progress = null);
}

public interface IVisualizationService
{
    VisualizationOptionsDto GetVisualizationOptions(int? configurationIndex = null, bool includeAllConfigurations = false);

    Task<SceneDto> BuildSceneAsync(SceneDimension dimension, CancellationToken cancellationToken = default);

    Task<SceneDto> BuildSceneAsync(
        VisualizationRequestDto request,
        CancellationToken cancellationToken = default);
}

public interface ICadExportService
{
    Task<CadExportResultDto> ExportAsync(
        string path,
        CadExportOptionsDto? options = null,
        CancellationToken cancellationToken = default);
}

public sealed record LocalOptimizationPreviewDto(int TargetCount, int VariableCount, double Merit, bool UsesDefault);

public interface IOptimizationService
{
    IReadOnlyList<DesignGlassTargetDto> GetDesignGlassTargets() => [];
    Task<DesignReviewDto> CompareDesignsAsync(DesignRequestDto request, IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
    void ApplyDesign(DesignReviewDto review, int candidateIndex) => throw new NotSupportedException();
    IReadOnlyList<ConstructionHologramDto> GetConstructionHolograms() => [];
    Task BindConstructionHologramAsync(int surfaceNumber, string firstPath, string secondPath, int order, long expectedRevision,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
    IReadOnlyList<UserOperandProgramDto> GetUserOperandPrograms() => [];
    UserOperandProgramDto BindUserOperandProgram(int number, string path) => throw new NotSupportedException();
    void RestoreUserOperandProgram(UserOperandProgramDto binding) => throw new NotSupportedException();
    void RemoveUserOperandProgram(int number) => throw new NotSupportedException();
    IReadOnlyList<MeritMacroDto> GetMeritMacros();

    void SaveMeritMacro(int number, string source);

    void RemoveMeritMacro(int number);
    Task<MeritMacroPreviewDto> PreviewMeritMacroAsync(string source, IReadOnlyList<double> arguments, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    IReadOnlyList<OptimizationVariableResultDto> GetMarkedVariables();
    IReadOnlyList<string> OptimizerNames { get; }

    IReadOnlyList<MeritOperandTypeDto> GetMeritOperandTypes();

    IReadOnlyList<MeritOperandRowDto> GetMeritFunction();

    void SetMeritFunction(IReadOnlyList<MeritOperandRowDto> operands);

    void GenerateDefaultMeritFunction(MeritFunctionPreset preset);

    void GenerateMeritFunction(OptimizationWizardSettingsDto settings);

    OptimizationVariableUpdateResultDto UpdateAllSurfaceVariables(
        OptimizationVariableUpdateMode mode);

    Task<QuickFocusResultDto> QuickFocusAsync(
        CancellationToken cancellationToken = default);

    Task<QuickAdjustResultDto> PreviewQuickAdjustAsync(QuickAdjustRequestDto request,
        CancellationToken cancellationToken = default);

    void ApplyQuickAdjust(QuickAdjustResultDto preview);

    Task<OptimizationResultDto> OptimizeSurfaceRadiusAsync(
        int surfaceNumber,
        string optimizerName,
        int maxIterations,
        CancellationToken cancellationToken = default);

    Task<OptimizationRunResultDto> OptimizeVariablesAsync(
        string optimizerName,
        int maxIterations,
        CancellationToken cancellationToken = default);

    Task<LocalOptimizationPreviewDto> PreviewLocalOptimizationAsync(CancellationToken cancellationToken = default);

    /// <param name="maxIterations">Null selects convergence-driven automatic iterations.</param>
    Task<OptimizationRunResultDto> RunLocalOptimizationAsync(string optimizerName, int? maxIterations,
        int processorCount, Action<double>? report, CancellationToken cancellationToken = default);
}

public interface ITolerancingService
{
    IReadOnlyList<int> GetSurfaceKeys();
    IReadOnlyList<ToleranceOperandDto> GetImportedOperands();
    ToleranceTableImportDto GetImportedTable() => new(GetImportedOperands());
    async Task<ToleranceTableImportDto> ReadTableWithConfigurationsAsync(string path, CancellationToken cancellationToken = default)
        => new(await ReadToleranceTableAsync(path, cancellationToken).ConfigureAwait(false));
    Task<IReadOnlyList<ToleranceOperandDto>> ReadToleranceTableAsync(string path, CancellationToken cancellationToken = default);
    void SaveMeritSettings(int fileNumber, TolerancingRequestDto request);
    ToleranceMeritTableDto CaptureMeritTable(string name);
    ToleranceValidationResultDto ValidateStudy(TolerancingRequestDto request);
    IReadOnlyList<ToleranceOperandDto> GenerateWizard(ToleranceWizardSettingsDto settings);

    ToleranceValidationResultDto ValidateOperands(IReadOnlyList<ToleranceOperandDto> operands);

    Task<TolerancingResultDto> RunAsync(TolerancingRequestDto request, CancellationToken cancellationToken = default);
    Task SaveSampleAsync(ToleranceSampleDto sample, string path, CancellationToken cancellationToken = default);
    Task<ToleranceSampleReplayDto> ReplaySampleAsync(string path, CancellationToken cancellationToken = default);
}

public interface IMultiConfigurationService
{
    void MakeThermal(int count, double minimum, double maximum, bool retainExisting, bool sortBySurface, long expectedRevision);
    MultiConfigurationNavigationDto GetNavigationState();
    IReadOnlyList<double> GetApertureValues();
    IReadOnlyList<MultiConfigurationThicknessRowDto> GetThicknessDifferences();

    IReadOnlyList<MultiConfigurationOperandRowDto> GetOperandRows();
    void ReplaceOperandRows(IReadOnlyList<MultiConfigurationOperandBindingDto> rows, long expectedRevision);
    void PasteOperandValues(int oneBasedRow, MultiConfigurationOperandRowDto source, long expectedRevision);
    void PasteOperandValues(IReadOnlyList<(int Row, MultiConfigurationOperandRowDto Source)> changes, long expectedRevision);
    void SetOperandValue(int oneBasedRow, int configurationIndex, double value, long expectedRevision);
    void SetOperandTextValue(int oneBasedRow, int configurationIndex, string value, long expectedRevision);
    void SetOperandVariable(int oneBasedRow, int configurationIndex, bool enabled, long expectedRevision);
    void SetOperandPickup(int oneBasedRow, int configurationIndex, MultiConfigurationPickupDto? pickup, long expectedRevision);

    IReadOnlyList<MultiConfigurationRowDto> GetRows();

    int Add();

    void Activate(int configurationIndex);

    void SetThickness(int configurationIndex, int surfaceNumber, double thickness, long? expectedRevision = null);
}

public interface IMaterialCatalogService
{
    string? UserCatalogDirectory => null;

    IReadOnlyList<MaterialCatalogDto> GetCatalogs();

    IReadOnlyList<string> GetCatalogNames();

    IReadOnlyList<GlassMaterialDto> GetGlasses();

    /// <summary>Resolves a catalog glass using its qualified name or the current project's catalog order.</summary>
    GlassMaterialDto? FindGlass(string materialName);

    /// <summary>Evaluates F-d-C indices and Vd from the resolved model within its declared range; never substitutes catalog reference constants.</summary>
    /// <param name="useCatalogDefinition">Use the complete external catalog shown by GetGlasses; false preserves project material resolution and saved definitions.</param>
    GlassConstantsDto? CalculateGlassConstants(string materialName, bool useCatalogDefinition = false);

    AnalysisViewDto Analyze(MaterialAnalysisRequestDto request, CancellationToken cancellationToken = default);

    Task<MaterialCatalogImportResultDto> ImportZemaxCatalogAsync(
        string path,
        CancellationToken cancellationToken = default);
}

public interface ILensLibraryService
{
    string LibraryDirectory { get; }
    string? LocalStockModelDirectory => null;

    IReadOnlyList<LensLibraryEntryDto> GetLenses();

    IReadOnlyList<CommercialLensEntryDto> GetCommercialLenses();

    string? GetNativeProjectPath(string lensId);

    string? GetCommercialNativeProjectPath(string lensId);

    Task<SceneDto?> BuildPreviewAsync(
        string lensId,
        CancellationToken cancellationToken = default);

    Task<SceneDto?> BuildCommercialPreviewAsync(
        string lensId,
        CancellationToken cancellationToken = default);
}

public interface IWorkbenchApplication : IDisposable
{
    IProjectArchiveService ProjectArchives { get; }
    DesignReportSnapshot CaptureReportSnapshot();

    IPerformanceTestService Performance { get; }
    IWorkbenchModeService Modes { get; }

    INonSequentialDocumentService NonSequential { get; }

    INonSequentialAnalysisService NonSequentialAnalysis { get; }

    IOpticalDocumentService Documents { get; }

    IPrescriptionService Prescription { get; }

    IAnalysisService Analyses { get; }

    IVisualizationService Visualization { get; }

    ICadExportService CadExport { get; }

    IOptimizationService Optimization { get; }

    ITolerancingService Tolerancing { get; }

    IOpticalAssemblyService OpticalAssembly { get; }

    ICameraImagingService CameraImaging { get; }

    IMultiConfigurationService MultiConfiguration { get; }

    IMaterialCatalogService Materials { get; }

    ILensLibraryService Lenses { get; }

    IWorkspaceEventStream Events { get; }
}
