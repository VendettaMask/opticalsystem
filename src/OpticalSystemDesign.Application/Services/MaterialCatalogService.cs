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
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Visualization;
using ContractAnalysisColorMap = OpticalSystemDesign.Application.Contracts.AnalysisColorMap;
using ContractAnalysisLineStyle = OpticalSystemDesign.Application.Contracts.AnalysisLineStyle;
using ContractAnalysisMarkerStyle = OpticalSystemDesign.Application.Contracts.AnalysisMarkerStyle;
using ContractAnalysisParameterDescriptor = OpticalSystemDesign.Application.Contracts.AnalysisParameterDescriptor;
using ContractAnalysisParameterKind = OpticalSystemDesign.Application.Contracts.AnalysisParameterKind;
using ContractAnalysisSeriesKind = OpticalSystemDesign.Application.Contracts.AnalysisSeriesKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class MaterialCatalogService : IMaterialCatalogService
{
    private readonly WorkspaceCoordinator _workspace;
    private readonly string? _userCatalogDirectory;
    public string? UserCatalogDirectory => _userCatalogDirectory;

    public MaterialCatalogService(
        WorkspaceCoordinator workspace,
        string? userCatalogDirectory)
    {
        _workspace = workspace;
        _userCatalogDirectory = userCatalogDirectory;
    }

    private object _gate => _workspace.Gate;

    private WorkbenchRuntime _runtime => _workspace.Runtime;

    public IReadOnlyList<MaterialCatalogDto> GetCatalogs()
    {
        return GetGlasses()
            .GroupBy(glass => glass.Manufacturer, StringComparer.OrdinalIgnoreCase)
            .Select(group => new MaterialCatalogDto(group.Key, group.Count()))
            .OrderBy(catalog => catalog.Manufacturer, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<string> GetCatalogNames()
    {
        lock (_gate)
        {
            return _runtime.CurrentOptic.Materials.GlassManufacturers.ToArray();
        }
    }

    public IReadOnlyList<GlassMaterialDto> GetGlasses()
    {
        lock (_gate)
        {
            return CatalogGlasses()
                .Select(ToGlassMaterialDto)
                .OrderBy(glass => glass.Manufacturer, StringComparer.OrdinalIgnoreCase)
                .ThenBy(glass => glass.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public AnalysisViewDto Analyze(MaterialAnalysisRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var cancellation = ComputationCancellation.Push(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var glasses = CatalogGlasses()
                .Where(glass => string.IsNullOrWhiteSpace(request.Manufacturer)
                    || glass.Manufacturer.Equals(request.Manufacturer, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var selected = SelectGlass(glasses, request.GlassName);
            return request.Kind switch
            {
                MaterialAnalysisKind.DispersionDiagram => BuildDispersionDiagram(
                    selected,
                    request.SampleCount),
                MaterialAnalysisKind.GlassMap => BuildGlassMap(glasses, selected),
                MaterialAnalysisKind.AthermalGlassMap => BuildAthermalGlassMap(glasses, selected),
                MaterialAnalysisKind.InternalTransmission => BuildInternalTransmission(
                    selected,
                    request.ThicknessMillimeters),
                MaterialAnalysisKind.DispersionVsWavelength => BuildDispersionVsWavelength(
                    selected,
                    request.SampleCount),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(request),
                    request.Kind,
                    "The material analysis kind is invalid.")
            };
        }
    }

    public GlassMaterialDto? FindGlass(string materialName)
    {
        lock (_gate)
        {
            var optic = _runtime.CurrentOptic;
            return optic.Materials.TryResolve(materialName, optic.GlassCatalogs, out var material)
                && material is CatalogGlassMaterial glass
                ? ToGlassMaterialDto(glass)
                : null;
        }
    }

    private IReadOnlyList<CatalogGlassMaterial> CatalogGlasses()
    {
        var materials = _runtime.CurrentOptic.Materials;
        var glasses = new Dictionary<string, CatalogGlassMaterial>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in materials.Names)
        {
            CatalogGlassMaterial? glass;
            if (materials.TryResolveExternalGlass(name, preferredManufacturers: null, out var externalGlass))
            {
                glass = externalGlass;
            }
            else if (materials.TryResolve(name, preferredManufacturers: null, out var resolved) &&
                resolved is CatalogGlassMaterial catalogGlass)
            {
                glass = catalogGlass;
            }
            else
            {
                continue;
            }

            glasses[$"{glass.Manufacturer}:{glass.CatalogName}"] = glass;
        }

        return glasses.Values.ToArray();
    }

    public GlassConstantsDto? CalculateGlassConstants(string materialName, bool useCatalogDefinition = false)
    {
        lock (_gate)
        {
            var optic = _runtime.CurrentOptic;
            CatalogGlassMaterial glass;
            if (useCatalogDefinition && optic.Materials.TryResolveExternalGlass(materialName, optic.GlassCatalogs, out var catalogGlass))
                glass = catalogGlass;
            else if (optic.Materials.TryResolve(materialName, optic.GlassCatalogs, out var material)
                && material is CatalogGlassMaterial resolvedGlass) glass = resolvedGlass;
            else return null;
            var result = CatalogGlassConstants.Calculate(glass);
            return new(result.IndexF, result.IndexD, result.IndexC, result.AbbeNumber, MapConstantsStatus(result.Status));
        }
    }

    internal static GlassMaterialDto ToGlassMaterialDto(CatalogGlassMaterial glass)
    {
        var calculated = CatalogGlassConstants.Calculate(glass);
        double? referenceIndex = glass.ZemaxData is { ReferenceIndexD: > 0 } index && double.IsFinite(index.ReferenceIndexD)
            ? index.ReferenceIndexD : null;
        double? referenceAbbe = glass.ZemaxData is { ReferenceAbbeNumber: > 0 } abbe && double.IsFinite(abbe.ReferenceAbbeNumber)
            ? abbe.ReferenceAbbeNumber : null;
        var hasD = TryIndex(glass, CatalogGlassConstants.WavelengthD, out var actualD);
        var refractiveIndexD = referenceIndex ?? (hasD ? actualD : double.NaN);
        // Vd must use the same model's F/d/C values, never a rounded catalog nd.
        var abbeNumber = referenceAbbe ?? calculated.AbbeNumber ?? double.NaN;
        double? derivative = hasD && CatalogThermalOptics.TryReferenceThermalPower(glass,
            CatalogGlassConstants.WavelengthD, actualD, out _, out var dnDt) ? dnDt : null;
        return new GlassMaterialDto(
            glass.CatalogName,
            glass.Manufacturer,
            glass.Formula,
            refractiveIndexD,
            abbeNumber,
            glass.MinimumWavelengthNanometers / 1000.0,
            glass.MaximumWavelengthNanometers / 1000.0,
            glass.Coefficients.ToArray(),
            glass.RefractiveIndices.Count,
            glass.ExtinctionCoefficients.Count,
            glass.ZemaxData?.DispersionFormulaNumber,
            GlassStatus(glass.ZemaxData?.Status),
            glass.ZemaxData?.Comment ?? string.Empty,
            glass.ZemaxData?.ExcludeSubstitution ?? false,
            glass.ZemaxData?.MeltFrequency ?? 0,
            glass.ZemaxData?.ThermalExpansionLow,
            glass.ZemaxData?.ThermalExpansionHigh,
            glass.ZemaxData?.Density,
            glass.ZemaxData?.RelativePartialDispersionDeviation,
            glass.ZemaxData?.ThermalCoefficients.ToArray() ?? Array.Empty<double>(),
            glass.ZemaxData?.MechanicalData.ToArray() ?? Array.Empty<double>(),
            glass.ZemaxData?.OtherData.ToArray() ?? Array.Empty<double>(),
            glass.ZemaxData?.InternalTransmissions.Count ?? 0,
            glass.ZemaxData?.StressData.Count ?? 0,
            referenceIndex, referenceAbbe, MapConstantsStatus(calculated.Status),
            derivative.HasValue && CatalogThermalOptics.RequiresSourceReview(derivative.Value), derivative);
    }

    private static GlassConstantsCalculationStatus MapConstantsStatus(GlassConstantsStatus status) => status switch
    {
        GlassConstantsStatus.Available => GlassConstantsCalculationStatus.Available,
        GlassConstantsStatus.WavelengthOutOfRange => GlassConstantsCalculationStatus.WavelengthOutOfRange,
        GlassConstantsStatus.UnsupportedModel => GlassConstantsCalculationStatus.UnsupportedModel,
        GlassConstantsStatus.UndefinedAbbeNumber => GlassConstantsCalculationStatus.UndefinedAbbeNumber,
        _ => GlassConstantsCalculationStatus.InvalidIndex
    };

    private static CatalogGlassMaterial? SelectGlass(
        IReadOnlyList<CatalogGlassMaterial> glasses,
        string? glassName)
    {
        if (!string.IsNullOrWhiteSpace(glassName))
        {
            var match = glasses.FirstOrDefault(glass =>
                glass.CatalogName.Equals(glassName, StringComparison.OrdinalIgnoreCase)
                || GlassLabel(glass).Equals(glassName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return glasses.FirstOrDefault(glass =>
                glass.CatalogName.Equals("N-BK7", StringComparison.OrdinalIgnoreCase))
            ?? glasses.OrderBy(glass => glass.CatalogName, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    public async Task<MaterialCatalogImportResultDto> ImportZemaxCatalogAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (_userCatalogDirectory is null)
        {
            throw new InvalidOperationException("No user glass-catalog directory is configured.");
        }

        var document = await ZemaxAgfCatalogReader.ImportFileAsync(path, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(_userCatalogDirectory);
        var fileName = string.Concat(document.CatalogName.Select(character =>
            char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_'));
        var destination = Path.Combine(
            _userCatalogDirectory,
            $"{fileName}{OpticalSystemDesignGlassCatalogStore.Extension}");
        await OpticalSystemDesignGlassCatalogStore.SaveAsync(document, destination, cancellationToken).ConfigureAwait(false);
        ExternalGlassCatalogDatabase.Register(document);
        return new MaterialCatalogImportResultDto(document.CatalogName, document.Glasses.Count, destination);
    }

    internal static void LoadUserCatalogs(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(
            directory,
            $"*{OpticalSystemDesignGlassCatalogStore.Extension}",
            SearchOption.TopDirectoryOnly))
        {
            try
            {
                ExternalGlassCatalogDatabase.Register(OpticalSystemDesignGlassCatalogStore.Load(path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
            }
        }
    }

    private static string GlassStatus(int? status) => status switch
    {
        0 => "标准",
        1 => "首选",
        2 => "废弃",
        3 => "特殊",
        4 => "熔融",
        _ => "内置只读"
    };

}
