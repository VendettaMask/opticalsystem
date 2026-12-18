using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    public string BuildAnalysisReport()
    {
        return BuildAnalysisReport("Prescription Report");
    }

    public string BuildAnalysisReport(string analysisName)
    {
        return BuildAnalysisView(analysisName).ReportText;
    }

    public AnalysisView BuildAnalysisView(string analysisName)
    {
        return BuildAnalysisView(analysisName, null);
    }

    public AnalysisView BuildAnalysisView(string analysisName, IReadOnlyDictionary<string, string>? settings)
    {
        return BuildAnalysisView(analysisName, settings, CancellationToken.None);
    }

    public AnalysisView BuildAnalysisView(
        string analysisName,
        IReadOnlyDictionary<string, string>? settings,
        CancellationToken cancellationToken)
    {
        var data = BuildAnalysisData(analysisName, settings, cancellationToken);
        ComputationProgress.Report(ComputationStage.PreparingResults);
        var canonicalName = WorkbenchAnalysisCatalog.CanonicalKey(analysisName);
        var rows = DisplayAnalysisValues(canonicalName, data)
            .Where(item => item.Value is not IReadOnlyList<AnalysisSeries>)
            .Where(item => canonicalName != "Interferogram" || item.Key is not ("ContourLevels" or "FieldIsAngular"))
            .Select(item => FormatAnalysisRow(canonicalName, item, data))
            .ToArray();
        var plotSeries = data.PlotSeries;
        var view = new AnalysisView(
            DisplayAnalysisName(data.Name),
            rows,
            data.ReportText ?? FormatAnalysisData(canonicalName, data),
            plotSeries.FirstOrDefault(),
            plotSeries,
            data.PlotOptions ?? new AnalysisPlotOptions(),
            data.PlotPanes ?? Array.Empty<AnalysisPlotPane>(),
            data.PlotPaneColumns,
            data.Table,
            InterferogramSummary: canonicalName == "Interferogram" ? BuildInterferogramSummary(data) : null,
            Outcome: data.Outcome,
            OutcomeReason: data.OutcomeReason,
            ReportSections: data.ReportSections)
        {
            SurfaceDisplay = data.SurfaceDisplay is { } display ? (Contracts.ScalarMapDisplay)(int)display : null,
            SurfaceSummary = data.Outcome == AnalysisOutcome.Success && Enum.GetValues<SurfaceAnalysisKind>().Any(k => SurfaceAnalysis.Key(k) == canonicalName)
                ? new Contracts.SurfaceAnalysisSummaryDto((int)data.Values["SurfaceIndex"], (int)data.Values["Sampling"],
                    (int)data.Values["ValidSampleCount"], (double)data.Values["Minimum"], (double)data.Values["Maximum"],
                    (Contracts.AnalysisAxisUnit)(int)(data.PlotSeries[0].Kind == AnalysisSeriesKind.Line
                        ? data.PlotSeries[0].YUnit : data.PlotSeries[0].ValueUnit)) : null,
            PolarizationInput = data.PolarizationInput is { } input ? new Contracts.PolarizationInputDiagramDto(
                input.Jx, input.Jy, input.XPhaseDegrees, input.YPhaseDegrees, input.ReferenceAxis,
                input.Points.Select(p => new Contracts.AnalysisPointDto(p.X, p.Y)).ToArray()) : null,
            TelecentricitySummary = canonicalName == "Telecentricity" && data.Outcome == AnalysisOutcome.Success
                ? new Contracts.TelecentricitySummaryDto((double)data.Values["MaximumObjectTelecentricityDegrees"],
                    (double)data.Values["MaximumImageTelecentricityDegrees"]) : null,
            FullFieldSpotSummary = canonicalName == "Full Field Spot Diagram" && data.Outcome == AnalysisOutcome.Success
                ? BuildFullFieldSpotSummary(data) : null,
            ColorFocusShiftSummary = canonicalName == "Color Focus Shift" && data.Outcome == AnalysisOutcome.Success
                ? BuildColorFocusShiftSummary(data) : null,
            FoucaultSummary = canonicalName == "Foucault Analysis" && data.Outcome == AnalysisOutcome.Success
                && data.Values.GetValueOrDefault("KnifeCoordinateUnit") is AnalysisAxisUnit knifeUnit
                ? new Contracts.FoucaultSummaryDto(Convert.ToDouble(data.Values[knifeUnit == AnalysisAxisUnit.Milliradian
                    ? "KnifePositionMilliradians" : "KnifePositionMicrometers"]),
                    (Contracts.AnalysisAxisUnit)(int)knifeUnit) : null,
            DiffractionEnergySummary = canonicalName == "Diffraction Encircled Energy" && data.Outcome == AnalysisOutcome.Success
                && data.PlotSeries.Count > 0 && data.Values.GetValueOrDefault("PupilSampling") is int
                ? BuildDiffractionEnergySummary(data) : null,
            PsfImageSummary = canonicalName == "Huygens PSF" && data.Outcome == AnalysisOutcome.Success
                ? BuildPsfImageSummary(data) : null
        };
        if (data.Outcome != AnalysisOutcome.Success) return view;
        return canonicalName switch
        {
            "Y-Ybar" => FormatYYbarView(view, data),
            "Angle vs Image Height" => FormatIncidentAngleView(view, data),
            _ => view
        };
    }

    /// <summary>Runs the same canonical request as the UI and preserves unrounded, typed numerical output.</summary>
    public AnalysisData BuildAnalysisData(
        string analysisName,
        IReadOnlyDictionary<string, string>? settings = null,
        CancellationToken cancellationToken = default)
    {
        // The batch runner sets a deadline for the whole request. Passing a
        // default token to BaseAnalysis would shadow it during FFT refinement.
        if (!cancellationToken.CanBeCanceled) cancellationToken = ComputationCancellation.Current;
        cancellationToken.ThrowIfCancellationRequested();
        if (!WorkbenchAnalysisCatalog.TryGetDescriptor(analysisName, out var descriptor))
        {
            throw new UnknownAnalysisException(analysisName);
        }
        var canonicalName = descriptor.CanonicalKey;
        OpticCapabilityPreflight.EnsureSupported(
            CurrentOptic,
            OpticCapabilityOperation.Analysis,
            canonicalName);
        settings ??= new Dictionary<string, string>();
        if (canonicalName == "Image Simulation" && settings.TryGetValue("OutputFile", out var destination)
            && !string.IsNullOrWhiteSpace(destination)) LosslessImageOutput.RequirePngOrBmp(destination);
        var analysis = CreateAnalysis(canonicalName, settings);
        var energyAnalysis = canonicalName == "Diffraction Encircled Energy";
        var supportsPhaseRecovery = energyAnalysis || canonicalName is "PSF" or "MTF" or "FFT PSF Cross Section";
        var pupilSamplingKey = energyAnalysis ? "PupilSampling" : "Sampling";
        var samplingMode = settings.GetValueOrDefault("FourierSamplingMode");
        // Desktop FFT MTF computes the selected grid once. The numerical API
        // can still explicitly request recovery or supply a legacy recovery budget.
        var defaultRecovery = canonicalName != "MTF" || settings.ContainsKey("FourierMaximumSampling");
        var automatic = supportsPhaseRecovery && (samplingMode is "Automatic" or "按需加密"
            || samplingMode is null && defaultRecovery);
        if (!automatic && samplingMode is not (null or "Fixed" or "固定采样"))
        {
            var mode = samplingMode switch
            {
                "ValidateRequested" or "验证原采样" => FourierSamplingMode.ValidateRequested,
                "Adaptive" or "自适应精度" => FourierSamplingMode.Adaptive,
                _ => throw new ArgumentException("Unknown Fourier sampling mode.", nameof(settings))
            };
            if (!supportsPhaseRecovery)
                throw new NotSupportedException("Result-level Fourier validation supports FFT PSF, its cross section, FFT MTF and diffraction energy.");
            var requested = SettingInt(pupilSamplingKey, SettingInt("NumRays", 64));
            if (!FourierResultValidationAnalysis.CanValidateSource(CurrentOptic))
                return AnalysisData.Unavailable(canonicalName, "This optical source cannot be identified losslessly for Fourier validation.");
            analysis = CreateFourierValidation(pupilSamplingKey, requested, mode, SettingInt("FourierMaximumSampling", 1024));
        }
        if (automatic && canonicalName == "MTF" && FourierResultValidationAnalysis.CanValidateSource(CurrentOptic))
        {
            var requested = SettingInt(pupilSamplingKey, SettingInt("NumRays", 64));
            var limit = DefaultFourierRecoveryLimit(canonicalName);
            var maximum = Math.Min(limit, SettingInt("FourierMaximumSampling", limit));
            if (requested < maximum)
                analysis = CreateFourierValidation(pupilSamplingKey, requested, FourierSamplingMode.Adaptive, maximum, recoveryOnly: true);
        }
        using var fftSamplingScope = FftPupilSampling.RequireResolvedResults();
        AnalysisData data;
        try { data = analysis.GenerateData(cancellationToken); }
        catch (FftPupilSamplingException error)
        {
            // Angular MTF and cumulative energy validate their own fixed
            // physical domains. Other angular Fourier outputs retain their
            // separate eligibility gates until their domain recovery is proven.
            if (automatic && (!CurrentOptic.ImageSpaceAfocal || canonicalName is "MTF" or "Diffraction Encircled Energy")
                && error.Diagnostics is { Status: FftPhaseSamplingStatus.UndersampledPhase } measured
                && double.IsFinite(measured.MaximumStepWaves))
            {
                var requested = SettingInt(pupilSamplingKey, SettingInt("NumRays", 64));
                var defaultLimit = DefaultFourierRecoveryLimit(canonicalName);
                var maximum = Math.Min(defaultLimit, SettingInt("FourierMaximumSampling", defaultLimit));
                if (requested < maximum && FourierResultValidationAnalysis.CanValidateSource(CurrentOptic))
                {
                    var refined = CreateFourierValidation(pupilSamplingKey, requested, FourierSamplingMode.Adaptive, maximum)
                        .GenerateData(cancellationToken);
                    return refined with
                    {
                        Values = new Dictionary<string, object>(refined.Values)
                        {
                            ["RequestedPupilPhaseSampling"] = measured
                        }
                    };
                }
            }
            if (canonicalName == "MTF" && !automatic && error.Diagnostics.Status == FftPhaseSamplingStatus.UndersampledPhase
                && !settings.ContainsKey("NumRays"))
            {
                var n = SettingInt("Sampling", 64);
                var reason = FormattableString.Invariant($"FFT MTF：{n}×{n} 光瞳采样的相邻节点最大相位差为 {error.Diagnostics.MaximumStepWaves:G5} 波，超过 {FftPupilSampling.MaximumAdjacentStepWaves:G2} 波。请提高采样后重新计算。");
                return new AnalysisData(canonicalName, new Dictionary<string, object>
                {
                    ["PupilSampling"] = n,
                    ["PupilPhaseSampling"] = error.Diagnostics,
                    ["Status"] = reason
                }, Outcome: AnalysisOutcome.Unavailable, OutcomeReason: reason);
            }
            data = new AnalysisData(canonicalName, new Dictionary<string, object>
            {
                ["Status"] = error.Message,
                ["PupilPhaseSampling"] = error.Diagnostics
            }, Outcome: AnalysisOutcome.Unavailable, OutcomeReason: error.Message);
        }
        if (string.Equals(canonicalName, "Image Simulation", StringComparison.Ordinal)
            && data.Outcome == AnalysisOutcome.Success
            && settings.TryGetValue("OutputFile", out var outputFile)
            && !string.IsNullOrWhiteSpace(outputFile))
        {
            ImageFileLoader.SaveAnalysisRaster(data, outputFile);
        }

        return data;

        int SettingInt(string key, int fallback) => settings.TryGetValue(key, out var text)
            && int.TryParse(text.Split(' ', 'x', '×')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        FourierResultValidationAnalysis CreateFourierValidation(string samplingKey, int requested, FourierSamplingMode mode, int maximum,
            bool recoveryOnly = false)
        {
            var accuracy = settings.TryGetValue("FourierRelativeAccuracy", out var text)
                && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : .001;
            // Automatic MTF starts with the same frozen computation optic,
            // preserving its ray-cache binding and completed requested trial.
            var validationOptic = recoveryOnly ? CurrentOptic : CurrentOptic.Clone();
            var validationRuntime = new WorkbenchRuntime(validationOptic);
            return new FourierResultValidationAnalysis(validationOptic, canonicalName, requested, n =>
            {
                var refined = new Dictionary<string, string>(settings) { [samplingKey] = n.ToString(CultureInfo.InvariantCulture) };
                return validationRuntime.CreateAnalysis(canonicalName, refined);
            }, new(mode, maximum, accuracy))
            { RecoverOnlyIfRequired = recoveryOnly };
        }
    }

    private Contracts.DiffractionEnergySummaryDto BuildDiffractionEnergySummary(AnalysisData data)
    {
        var actual = (int)data.Values["PupilSampling"];
        var report = data.Values.GetValueOrDefault("FourierSamplingValidation") as FourierValidationReport;
        var selection = (int)data.Values["WavelengthNumber"];
        var waves = CurrentOptic.Wavelengths.Where((_, index) => selection <= 0
            || index == Math.Clamp(selection - 1, 0, CurrentOptic.Wavelengths.Count - 1)).ToArray();
        var angular = data.PlotSeries[0].XUnit == AnalysisAxisUnit.Milliradian;
        return new(report?.RequestedPupilSampling ?? actual, actual, (int)data.Values["FieldCount"], waves.Length,
            waves.Min(w => w.Micrometers), waves.Max(w => w.Micrometers), (string)data.Values["Reference"],
            angular ? Contracts.AnalysisAxisUnit.Milliradian : Contracts.AnalysisAxisUnit.Micrometer,
            (double)data.Values[angular ? "MaximumDistanceMilliradians" : "MaximumDistanceMicrometers"],
            report?.Validated == true, report?.Steps.LastOrDefault()?.RelativeRmsChange, report?.RelativeRmsAccuracy);
    }

    private static int DefaultFourierRecoveryLimit(string analysis) => analysis switch
    {
        "FFT PSF Cross Section" => 4096,
        "Diffraction Encircled Energy" => 2048,
        _ => 2048
    };

    private Contracts.FullFieldSpotSummaryDto BuildFullFieldSpotSummary(AnalysisData data)
    {
        // Read canonical, unrounded computation values; formatted/localized
        // table rows are presentation text and never define footer semantics.
        var unit = data.PlotSeries.First().XUnit;
        var reference = data.Values["Reference"] as string;
        var chief = reference is "主光线" || string.Equals(reference, "chief", StringComparison.OrdinalIgnoreCase);
        var grouping = data.Values["ColorRaysBy"] as string;
        var byField = grouping is "视场" || string.Equals(grouping, "field", StringComparison.OrdinalIgnoreCase);
        var surfaceNumber = (int)data.Values["SurfaceNumber"];
        return new Contracts.FullFieldSpotSummaryDto(
            (double)data.Values["RmsRadius"], (double)data.Values["GeometricRadius"],
            (double)data.Values[unit == Core.Analysis.AnalysisAxisUnit.Milliradian ? "ScaleBarMilliradians" : "ScaleBarMicrometers"],
            (Contracts.AnalysisAxisUnit)(int)unit,
            chief ? Contracts.SpotReferenceKind.ChiefRay : Contracts.SpotReferenceKind.Centroid,
            byField ? Contracts.SpotColorGrouping.Field : Contracts.SpotColorGrouping.Wavelength,
            surfaceNumber,
            surfaceNumber == CurrentOptic.SurfaceGroup.Items[^1].Number,
            chief ? 1 : null);
    }

    private static Contracts.ColorFocusShiftSummaryDto BuildColorFocusShiftSummary(AnalysisData data)
    {
        var unit = data.PlotSeries.First().XUnit;
        var afocal = unit == Core.Analysis.AnalysisAxisUnit.Diopter;
        return new Contracts.ColorFocusShiftSummaryDto(
            (double)data.Values[afocal ? "MaximumFocalShiftChangeDiopters" : "MaximumFocalShiftChangeMicrometers"],
            afocal ? null : (double)data.Values["DiffractionLimitChangeMicrometers"],
            (double)data.Values["PupilZone"],
            (Contracts.AnalysisAxisUnit)(int)unit);
    }

    private Contracts.InterferogramSummaryDto BuildInterferogramSummary(AnalysisData data)
    {
        // Preserve typed, unrounded result metadata; do not parse localized rows
        // or mistake normalized Hy for a physical field height/angle.
        double? Number(string key) => data.Values.TryGetValue(key, out var value)
            && value is double number && double.IsFinite(number) ? number : null;
        var radius = FieldCoordinates.MaximumRadius(CurrentOptic.Fields);
        var surfaceNumber = data.Values.TryGetValue("SurfaceNumber", out var surface) && surface is int number
            ? (int?)number : null;
        return new Contracts.InterferogramSummaryDto(
            Number("WavelengthMicrometers"),
            Number("FieldX") ?? Number("FieldHx") * radius,
            Number("FieldY") ?? Number("FieldHy") * radius,
            (data.Values.GetValueOrDefault("FieldIsAngular") as bool? ?? CurrentOptic.FieldDefinition == FieldDefinitionKind.Angle)
                ? Contracts.AnalysisAxisUnit.Degree : Contracts.AnalysisAxisUnit.Millimeter,
            Number("PeakToValleyWaves"),
            surfaceNumber,
            surfaceNumber.HasValue && surfaceNumber == CurrentOptic.SurfaceGroup.Items.LastOrDefault()?.Number,
            Number("PupilDiameterMillimeters"), Number("ScaleFactor"), Number("XTilt"), Number("YTilt"),
            data.Values.GetValueOrDefault("DisplayAs") as string,
            data.Values.GetValueOrDefault("ContourLevels") as double[]);
    }

    public string CanonicalAnalysisKey(string analysisName)
    {
        return CanonicalAnalysisName(analysisName);
    }

    public Dictionary<string, string> MergeAnalysisSettings(
        string analysisName,
        IReadOnlyDictionary<string, string>? saved)
    {
        GeometricImageImportPolicy.Validate(analysisName, saved);
        var merged = GetAnalysisParameters(analysisName)
            .ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue);
        saved = MigrateAnalysisSettings(analysisName, saved);
        if (saved is not null)
        {
            foreach (var item in saved)
            {
                if (merged.ContainsKey(item.Key))
                {
                    merged[item.Key] = item.Value;
                }
            }
        }

        return merged;
    }

    private static readonly string[] FourierFieldFrequencyKeys = Enumerable.Range(1, 6)
        .Select(slot => $"Frequency{slot}").ToArray();

    internal static IReadOnlyDictionary<string, string>? MigrateAnalysisSettings(
        string analysisName, IReadOnlyDictionary<string, string>? saved)
    {
        if (WorkbenchAnalysisCatalog.CanonicalKey(analysisName) == "Geometric Image Analysis"
            && saved is { Count: > 0 } && !saved.ContainsKey("Reference"))
        {
            var legacy = new Dictionary<string, string>(saved);
            // Missing historical settings must not acquire the newer direct-trace defaults.
            legacy.TryAdd("DetectorPixels", "0");
            legacy.TryAdd("FieldHeight", "0");
            return legacy;
        }
        if (WorkbenchAnalysisCatalog.CanonicalKey(analysisName) != "Fourier MTF vs Field"
            || saved is null || !saved.TryGetValue("SpatialFrequency", out var frequency)
            || FourierFieldFrequencyKeys.Any(saved.ContainsKey))
            return saved;

        var migrated = new Dictionary<string, string>(saved);
        foreach (var key in FourierFieldFrequencyKeys) migrated[key] = "0";
        migrated["Frequency1"] = frequency;
        return migrated;
    }

    private BaseAnalysis CreateAnalysis(
        string name,
        IReadOnlyDictionary<string, string> settings)
    {
        // Fallback values in this Application-layer factory are Workbench UI
        // presets. Some intentionally reproduce a committed comparison capture,
        // but they are not universal Zemax defaults or file-format rules.
        int Int(string key, int fallback)
        {
            return TryReadInt(settings, key, fallback);
        }

        double Double(string key, double fallback)
        {
            return TryReadDouble(settings, key, fallback);
        }

        bool Bool(string key, bool fallback)
        {
            return TryReadBool(settings, key, fallback);
        }

        string Text(string key, string fallback)
        {
            return settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value
                : fallback;
        }

        AfocalHuygensIntegration AfocalIntegration() => Text("AfocalIntegration", "NativeFiniteCell") switch
        {
            "NativeFiniteCell" or "原生有限单元" => AfocalHuygensIntegration.NativeFiniteCell,
            "GaussianPupil" or "高阶圆瞳积分" => AfocalHuygensIntegration.GaussianPupil,
            "CheckedGaussianPupil" or "收敛校验圆瞳积分" => AfocalHuygensIntegration.CheckedGaussianPupil,
            var value => throw new ArgumentException($"Unknown afocal Huygens integration: {value}")
        };

        int LeadingInt(string key, int fallback)
        {
            var value = Text(key, fallback.ToString(CultureInfo.InvariantCulture)).TrimStart();
            var digits = new string(value.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
                ? result
                : fallback;
        }

        int SignedLeadingInt(string key, int fallback) => int.TryParse(
            Text(key, fallback.ToString(CultureInfo.InvariantCulture)).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        RgbImage? OptionalImageSource() => string.IsNullOrWhiteSpace(Text("SourceFile", ""))
            ? null : LoadImageSimulationSource(Text("SourceFile", ""));

        IReadOnlyList<double> ImageSimulationWavelengths(bool primaryDefault = false)
        {
            var selection = Text("WavelengthNumber", primaryDefault
                ? Math.Max(1, CurrentOptic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1).ToString(CultureInfo.InvariantCulture)
                : "RGB");
            if (!string.Equals(selection, "RGB", StringComparison.OrdinalIgnoreCase))
            {
                var index = Math.Clamp(LeadingInt("WavelengthNumber", 1) - 1, 0, Math.Max(0, CurrentOptic.Wavelengths.Count - 1));
                return CurrentOptic.Wavelengths.Count == 0
                    ? new[] { 0.55 }
                    : new[] { CurrentOptic.Wavelengths[index].Micrometers };
            }

            if (!primaryDefault) return ImageSimulationConfig.RgbWavelengthsMicrometers;
            var values = CurrentOptic.Wavelengths.OrderByDescending(wavelength => wavelength.Micrometers)
                .Take(3).Select(wavelength => wavelength.Micrometers).ToArray();
            return values.Length == 0 ? new[] { 0.65, 0.55, 0.45 } : values;
        }

        (double X, double Y) ImageSimulationFieldCenter()
        {
            if (CurrentOptic.Fields.Count == 0)
            {
                return (0, 0);
            }

            var index = Math.Clamp(
                LeadingInt("FieldNumber", 1) - 1,
                0,
                CurrentOptic.Fields.Count - 1);
            var field = CurrentOptic.Fields[index];
            return FieldCoordinates.Normalize(CurrentOptic.Fields, field.X, field.Y);
        }

        int? OptionalGridSize()
        {
            var gridSize = Int("GridSize", 0);
            return gridSize <= 0 ? null : gridSize;
        }

        double? OptionalFrequency()
        {
            var frequency = Double("MaximumFrequency", 0);
            return frequency <= 0 ? null : frequency;
        }

        double HuygensImageDelta() => CurrentOptic.ImageSpaceAfocal
            ? Double("ImageDeltaMilliradians", Double("ImageDeltaMicrometers", 0))
            : Double("ImageDeltaMicrometers", 0) / 1000.0;

        MtfComputationSettings MtfScanSettings(
            bool zemaxCompatible = true,
            bool useHuygensImageSampling = false)
        {
            var imageDeltaMicrometers = Double("ImageDeltaMicrometers", 0);
            var pupilSampling = Int("Sampling", Int("PupilSampling", 64));
            return new MtfComputationSettings(
                PupilSampling: pupilSampling,
                ImageSize: zemaxCompatible && !useHuygensImageSampling
                    ? checked(pupilSampling * 2)
                    : Int("ImageSampling", Int("ImageSize", 64)),
                PixelPitchMillimeters: (useHuygensImageSampling ? HuygensImageDelta() : imageDeltaMicrometers) > 0
                    ? useHuygensImageSampling ? HuygensImageDelta() : imageDeltaMicrometers / 1000.0
                    : useHuygensImageSampling
                        ? 0
                        : Double("PixelPitchMillimeters", 0.005),
                GeometricRayCount: Int("Sampling", Int("PupilSampling", 64)),
                Distribution: Text("Distribution", "uniform"),
                ScaleGeometricByDiffractionLimit: Bool("ScaleByDiffractionLimit", true),
                UsePolarization: Bool("UsePolarization", false),
                ZemaxCompatible: zemaxCompatible,
                UseZemaxHuygensSemantics: useHuygensImageSampling);
        }

        SpotDiagramSettings SpotSettings()
        {
            return new SpotDiagramSettings(
                RayDensity: Int("RayDensity", Int("NumRings", 6)),
                Pattern: Text("Pattern", Text("Distribution", "hexapolar")) switch
                {
                    "六边" => "hexapolar",
                    "矩形" => "uniform",
                    "随机" => "random",
                    "Sobol" => "sobol",
                    "环形" => "ring",
                    var value => value
                },
                WavelengthNumber: Int("WavelengthNumber", 0),
                FieldNumber: Int("FieldNumber", 0),
                SurfaceNumber: Int("SurfaceNumber", -1),
                ColorRaysBy: Text("ColorRaysBy", "波长"),
                Reference: Text("Reference", "主光线"),
                UsePolarization: Bool("UsePolarization", false),
                DirectionCosines: Bool("DirectionCosines", false),
                ShowAiryDisk: Bool("ShowAiryDisk", false),
                DisplayScale: Text("DisplayScale", "比例尺"),
                PlotScaleMicrometers: Double("PlotScaleMicrometers", 0),
                ScatterRays: Bool("ScatterRays", false),
                UseSymbols: Bool("UseSymbols", true),
                Magnification: Double("Magnification", 1),
                IgnoreLateralColor: Bool("IgnoreLateralColor", false));
        }

        // A retained path is inert in built-in mode; an empty external path must still reach validation.
        var imageSimulationSourceFile = Text("SourceMode", "内置图像") == "外部位图"
            ? Text("SourceFile", string.Empty)
            : null;
        var previewReduction = imageSimulationSourceFile is not null ? Int("PreviewReduction", 1) : 1;
        if (previewReduction is not (1 or 2 or 4 or 8)) throw new ArgumentOutOfRangeException(nameof(previewReduction));
        var axis = Text("Axis", "Y").Equals("X", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        return name switch
        {
            "Single Ray Trace" => new SingleRayTraceAnalysis(
                CurrentOptic,
                Int("FieldNumber", 0),
                Double("Hx", 0),
                Double("Hy", 0),
                Int("WavelengthNumber", 1),
                Double("Px", 0),
                Double("Py", 0),
                Bool("GlobalCoordinates", false),
                Text("Type", "方向余弦"),
                Bool("UseRayAiming", true),
                Bool("ShowRaySegments", false)),
            "Non-Sequential Ray Trace" => new NonSequentialRayTraceAnalysis(
                CurrentOptic,
                CurrentNonSequentialDocument,
                Int("SourceNumber", 0),
                Bool("DirectRay", false),
                Double("X", 0),
                Double("Y", 0),
                Double("Z", 0),
                Double("L", 0),
                Double("M", 0),
                Double("N", 1),
                Int("WavelengthNumber", 1),
                Double("PowerWatts", 1),
                Bool("LayoutRays", false),
                Bool("SplitFresnelRays", true)),
            "Non-Sequential Detector Viewer" => new NonSequentialDetectorViewerAnalysis(
                CurrentOptic,
                CurrentNonSequentialDocument,
                Int("DetectorNumber", 1),
                Int("SourceNumber", 0),
                _databaseDetectorFrames),
            NonSequentialPstScanAnalysis.Key => new NonSequentialPstScanAnalysis(CurrentOptic,
                CurrentNonSequentialDocument, new NonSequentialPstOptions(
                    DetectorNumber: Int("DetectorNumber", CurrentNonSequentialDocument.Objects
                        .Select((o, i) => (Object: o, Number: i + 1))
                        .FirstOrDefault(p => NonSequentialPstScan.IsEligibleDetector(p.Object)).Number),
                    EntranceX: Double("EntranceX", 0), EntranceY: Double("EntranceY", 0), EntranceZ: Double("EntranceZ", 0),
                    EntranceRadius: Double("EntranceRadius", 5), ThetaStart: Double("ThetaStart", 0),
                    ThetaEnd: Double("ThetaEnd", 60), ThetaStep: Double("ThetaStep", 10),
                    PhiStart: Double("PhiStart", 0), AzimuthCount: Int("AzimuthCount", 1),
                    Irradiance: Double("Irradiance", 1), Rays: Int("Rays", 10000),
                    Cutoff: Double("Cutoff", CurrentNonSequentialDocument.TraceSettings.MinimumRelativeIntensity),
                    Seed: Int("Seed", CurrentNonSequentialDocument.TraceSettings.RandomSeed),
                    RefinePeak: Bool("RefinePeak", true), CheckStability: Bool("CheckStability", true),
                    PathFilter: Text("PathFilter", ""))),
            "First Order" => new FirstOrderAnalysis(CurrentOptic),
            "Seidel Coefficients" => new SeidelCoefficientsAnalysis(
                CurrentOptic,
                Int("WavelengthNumber", 0)),
            "Seidel Diagram" => new SeidelDiagramAnalysis(
                CurrentOptic,
                Int("WavelengthNumber", 0),
                Double("MaximumAberration", 0),
                Double("GridInterval", 0.01)),
            "Spot Diagram" => new SpotDiagramAnalysis(CurrentOptic, SpotSettings()),
            "Full Field Spot Diagram" => new SpotDiagramVariantAnalysis(
                CurrentOptic,
                SpotDiagramVariant.FullField,
                SpotSettings()),
            "Matrix Spot Diagram" => new SpotDiagramVariantAnalysis(
                CurrentOptic,
                SpotDiagramVariant.Matrix,
                SpotSettings()),
            "Configuration Matrix Spot Diagram" => new SpotDiagramVariantAnalysis(
                CurrentOptic,
                SpotDiagramVariant.ConfigurationMatrix,
                SpotSettings(),
                _multiConfiguration.Configurations.Select((optic, index) =>
                    index == _activeConfigurationIndex ? CurrentOptic : optic).ToArray()),
            "Ray Fan" => new RayFanAnalysis(
                CurrentOptic,
                numPoints: 256,
                plotScaleMicrometers: Double("PlotScaleMicrometers", 0),
                numberOfRaysEachSide: Int("NumberOfRays", 20),
                useDashes: Bool("UseDashes", false),
                vignettedPupil: Bool("VignettedPupil", true),
                checkApertures: Bool("CheckApertures", true),
                wavelengthNumber: Int("WavelengthNumber", 0),
                fieldNumber: Int("FieldNumber", 0),
                tangentialAberration: Text("TangentialAberration", "Y Aberration"),
                sagittalAberration: Text("SagittalAberration", "X Aberration"),
                surfaceNumber: Int("SurfaceNumber", -1),
                zemaxCompatible: true),
            "Footprint Diagram" => new FootprintDiagramAnalysis(
                CurrentOptic,
                Int("RayDensity", 10),
                Int("SurfaceNumber", -1),
                Int("WavelengthNumber", 0),
                Int("FieldNumber", 0),
                Bool("DeleteVignetted", false),
                Bool("UseSymbols", true),
                Text("ColorRaysBy", "视场")),
            "Field Curvature and Distortion" => new FieldCurvatureAndDistortionAnalysis(
                CurrentOptic,
                Int("NumPoints", 128),
                Double("ParabasalDelta", CurrentOptic.ImageSpaceAfocal ? FieldCurvatureMetrics.DefaultAfocalPupilDelta : 1e-3),
                Double("MaximumCurvature", 0),
                Text("DistortionType", "F-Tan(Theta)"),
                Int("WavelengthNumber", 0),
                Text("ScanDirection", "+y"),
                Text("DisplayMode", "百分比"),
                Int("ReferenceFieldNumber", 1),
                Bool("IgnoreVignettingFactors", true),
                Double("MaximumDistortion", 0),
                Bool("ChiefRayParabasal", !CurrentOptic.ImageSpaceAfocal) ? ParabasalRayPair.ChiefAndPositive : ParabasalRayPair.Symmetric),
            "Grid Distortion" => new GridDistortionAnalysis(
                CurrentOptic,
                Int("NumPoints", 13),
                Int("WavelengthNumber", 1),
                Int("ReferenceFieldNumber", 1),
                Text("DisplayMode", "截面"),
                Double("Scale", 1),
                Double("HeightWidthAspect", 1),
                Bool("SymmetricMagnification", false),
                Double("FieldWidth", 0)),
            "Field Curvature" => new FieldCurvatureAnalysis(
                CurrentOptic,
                Int("NumPoints", 128),
                Double("ParabasalDelta", CurrentOptic.ImageSpaceAfocal ? FieldCurvatureMetrics.DefaultAfocalPupilDelta : 1e-3),
                Double("MaximumCurvature", 0),
                Int("WavelengthNumber", 0),
                Text("ScanDirection", "+y"),
                Bool("IgnoreVignettingFactors", true),
                Bool("ChiefRayParabasal", !CurrentOptic.ImageSpaceAfocal) ? ParabasalRayPair.ChiefAndPositive : ParabasalRayPair.Symmetric),
            "Color Focus Shift" => new ColorFocusShiftAnalysis(
                CurrentOptic,
                Double("MaximumShift", 0),
                Double("PupilZone", 0)),
            "Lateral Color" => new LateralColorAnalysis(
                CurrentOptic,
                Double("GraphScale", 0),
                Bool("AllWavelengths", false),
                Bool("UseRealRays", true),
                Bool("ShowAiryDisk", true)),
            "Axial Aberration" => new AxialAberrationAnalysis(
                CurrentOptic,
                Double("GraphScale", 0),
                Int("WavelengthNumber", 0),
                Bool("UseDashes", false)),
            "Full Field Aberration" => new FullFieldAberrationAnalysis(
                CurrentOptic,
                Text("FieldShape", "椭圆"),
                Double("XFieldWidth", FieldCoordinates.MaximumRadius(CurrentOptic.Fields)),
                Double("YFieldWidth", FieldCoordinates.MaximumRadius(CurrentOptic.Fields)),
                Int("MaximumTerm", 37),
                Text("Aberration", "离焦"),
                LeadingInt("FieldNumber", 1),
                Int("WavelengthNumber", 0),
                Int("XFieldSamples", 11),
                Int("YFieldSamples", 11),
                LeadingInt("PupilSampling", 32),
                Text("DisplayAs", "颜色图"),
                Text("DisplayMode", "绝对值")),
            "Encircled Energy" => new EncircledEnergyAnalysis(
                CurrentOptic,
                Int("NumRays", 10_000),
                Text("Distribution", "sobol"),
                Int("NumPoints", 256),
                Int("WavelengthNumber", 0),
                Text("Reference", "centroid"),
                Double("MaximumDistanceMicrometers", 0),
                Bool("MultiplyByDiffractionLimit", true))
            {
                ZemaxCompatibleOutput = Bool("ZemaxCompatibleOutput", true),
                UseNativeAfocalReferenceRay = Bool("UseNativeAfocalReferenceRay", Bool("ZemaxCompatibleOutput", true))
            },
            "Diffraction Encircled Energy" => new DiffractionEncircledEnergyAnalysis(
                CurrentOptic,
                LeadingInt("PupilSampling", 64),
                LeadingInt("ImageSampling", 128),
                Int("NumPoints", 401),
                Int("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 0),
                Text("Type", "encircled"),
                Text("Reference", "centroid"),
                Double("MaximumDistanceMicrometers", 0)),
            "Geometric Line Edge Spread" => new GeometricLineEdgeSpreadAnalysis(
                CurrentOptic,
                LeadingInt("PupilSampling", 32),
                Int("NumPoints", 257),
                Int("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Text("Orientation", "X"),
                Text("Display", "line and edge"),
                Double("MaximumRadiusMicrometers", 0)),
            "Extended Source Encircled Energy" => new ExtendedSourceEncircledEnergyAnalysis(
                CurrentOptic,
                Double("FieldSize", 0),
                Int("SourceSampling", 5),
                Int("NumRays", 5000),
                Int("NumPoints", 256),
                Int("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Text("Type", "encircled"),
                Text("Reference", "centroid"),
                Double("MaximumDistanceMicrometers", 0),
                LoadExtendedSourceImage(Text("SourceFile", string.Empty)),
                string.IsNullOrWhiteSpace(Text("SourceFile", string.Empty))
                    ? "uniform square"
                    : Path.GetFileName(Text("SourceFile", string.Empty)))
            { ZemaxCompatibleOutput = Bool("ZemaxCompatibleOutput", true) },
            "Pupil Aberration" => new PupilAberrationAnalysis(
                CurrentOptic,
                settings.ContainsKey("NumberOfRays")
                    ? (Int("NumberOfRays", 20) * 2) + 1
                    : Int("NumPoints", 41)),
            "RMS vs Field" => new RmsVsFieldAnalysis(
                CurrentOptic,
                Int("NumFields", 64),
                Int("NumRings", 6),
                Text("Distribution", "hexapolar"),
                Text("Method", "GQ"),
                Text("Data", "wavefront"),
                Text("Reference", "chief"),
                Int("WavelengthNumber", 0),
                Bool("ShowDiffractionLimit", false),
                Bool("UsePolarization", false),
                Bool("RemoveVignetting", true),
                Int("FieldDensity", 15),
                Text("ScanDirection", "+y"))
            { GaussianAzimuthalSamples = Int("GaussianAzimuthalSamples", 6) },
            "RMS vs Wavelength" => new RmsVsWavelengthAnalysis(
                CurrentOptic,
                Int("WaveDensity", 21),
                Int("NumRings", 6),
                Text("Distribution", "hexapolar"),
                Int("FieldNumber", 0),
                Text("Reference", "centroid"),
                Text("Method", "GQ"),
                Text("Data", "spot"),
                Bool("ShowDiffractionLimit", false),
                Bool("UsePolarization", false),
                Bool("RemoveVignetting", true))
            { GaussianAzimuthalSamples = Int("GaussianAzimuthalSamples", 6) },
            "RMS vs Focus" => new RmsVsFocusAnalysis(
                CurrentOptic,
                Int("FocusDensity", 16),
                Double("MinimumFocus", -0.01),
                Double("MaximumFocus", 0.01),
                Int("NumRings", 6),
                Text("Distribution", "hexapolar"),
                Int("WavelengthNumber", 0),
                Text("Reference", "chief"),
                Text("Method", "GQ"),
                Text("Data", "wavefront"),
                Bool("ShowDiffractionLimit", false),
                Bool("UsePolarization", false),
                Bool("RemoveVignetting", true))
            { GaussianAzimuthalSamples = Int("GaussianAzimuthalSamples", 6) },
            "RMS Field Map" => new RmsFieldMapAnalysis(
                CurrentOptic,
                Int("XFieldSamples", 11),
                Int("YFieldSamples", 11),
                Double("XFieldWidth", 0),
                Double("YFieldWidth", 0),
                Int("NumRings", 6),
                Text("Distribution", "hexapolar"),
                Int("WavelengthNumber", 0),
                Text("Reference", "centroid"),
                Text("Method", "GQ"),
                Text("Data", "spot"),
                Bool("UsePolarization", false),
                Bool("RemoveVignetting", true))
            { GaussianAzimuthalSamples = Int("GaussianAzimuthalSamples", 6) },
            "RMS Wavefront vs Field" => new RmsWavefrontVsFieldAnalysis(
                CurrentOptic,
                Int("NumFields", 32),
                Int("RayDensity", Int("NumRings", 6)),
                Int("FieldDensity", 15),
                Text("Method", "GQ"),
                Text("Reference", "chief"),
                Int("WavelengthNumber", 0),
                Text("ScanType", "+y"),
                Bool("RemoveVignettingFactors", true),
                zemaxCompatibleOutput: true,
                usePolarization: Bool("UsePolarization", false))
            { GaussianAzimuthalSamples = Int("GaussianAzimuthalSamples", 6) },
            "Zernike vs Field" => new ZernikeVsFieldAnalysis(
                CurrentOptic,
                Int("FieldDensity", 20),
                Int("NumRings", 12),
                Int("ZernikeTerms", 8),
                LeadingInt("WavelengthNumber", 0),
                fitTermCount: ZernikeFitEngine.MaximumFringeTerm),
            "Through Focus" => new ThroughFocusAnalysis(
                CurrentOptic,
                new ThroughFocusSpotSettings(
                    RayDensity: Int("RayDensity", Int("NumRings", 6)),
                    Pattern: Text("Pattern", Text("Distribution", "hexapolar")) switch
                    {
                        "六边" => "hexapolar",
                        "矩形" => "uniform",
                        "随机" => "random",
                        "Sobol" => "sobol",
                        "环形" => "ring",
                        var value => value
                    },
                    DefocusStepMicrometers: Double(
                        "DefocusStepMicrometers",
                        Double("FocusStep", 0.05) * 1000),
                    FocusPlaneCount: 5,
                    WavelengthNumber: Int("WavelengthNumber", 0),
                    FieldNumber: Int("FieldNumber", 0),
                    SurfaceNumber: Int("SurfaceNumber", -1),
                    ColorRaysBy: Text("ColorRaysBy", "波长"),
                    Reference: Text("Reference", "主光线"),
                    UsePolarization: Bool("UsePolarization", false),
                    ShowAiryDisk: Bool("ShowAiryDisk", false),
                    DisplayScale: Text("DisplayScale", "比例尺"),
                    PlotScaleMicrometers: Double("PlotScaleMicrometers", 0),
                    ScatterRays: Bool("ScatterRays", false),
                    UseSymbols: Bool("UseSymbols", true))),
            "Fourier Through Focus MTF" => new MtfThroughFocusAnalysis(CurrentOptic, MtfComputationMethod.Fourier,
                Double("Frequency", Double("SpatialFrequency", MtfScanFrequencyPreset(0))),
                Double("DeltaFocus", Double("FocusStep", 0.1)),
                Int("NumberOfSteps", Int("Steps", Int("FocusPlaneCount", 5))),
                MtfScanSettings(zemaxCompatible: true),
                Int("WavelengthNumber", 0), Int("FieldNumber", 0),
                Text("Type", "调制"), Bool("UseDashes", false)),
            "Huygens Through Focus MTF" => new MtfThroughFocusAnalysis(CurrentOptic, MtfComputationMethod.Huygens,
                Double("SpatialFrequency", MtfScanFrequencyPreset(20)), Double("DeltaFocus", Double("FocusStep", 0.1)),
                Int("Steps", Int("FocusPlaneCount", 5)), MtfScanSettings(useHuygensImageSampling: true) with
                { UseCheckedFocusedPupil = Bool("UseCheckedFocusedPupil", false) },
                Int("WavelengthNumber", 0), Int("FieldNumber", 0)),
            "Geometric Through Focus MTF" => new MtfThroughFocusAnalysis(CurrentOptic, MtfComputationMethod.Geometric,
                Double("SpatialFrequency", MtfScanFrequencyPreset(50)), Double("DeltaFocus", Double("FocusStep", 0.1)),
                Int("Steps", Int("FocusPlaneCount", 5)), MtfScanSettings(),
                Int("WavelengthNumber", 0), Int("FieldNumber", 0)),
            "Fourier MTF vs Field" => new MtfVsFieldAnalysis(CurrentOptic, MtfComputationMethod.Fourier,
                Double("SpatialFrequency", MtfScanFrequencyPreset(20)), Int("FieldDensity", Int("FieldPointCount", 21)), MtfScanSettings(),
                Int("WavelengthNumber", 0),
                FourierFieldFrequencyKeys.Any(settings.ContainsKey)
                    ? FourierFieldFrequencyKeys.Select((key, index) => Double(key, MtfFieldFrequencyPreset(index + 1)))
                        .Where(frequency => frequency != 0).ToArray()
                    : CurrentOptic.ImageSpaceAfocal && !settings.ContainsKey("SpatialFrequency")
                        ? Enumerable.Range(1, 6).Select(MtfFieldFrequencyPreset).ToArray() : null,
                Text("ScanType", "+y"), Bool("RemoveVignettingFactors", true), zemaxCompatibleOutput: true),
            "Huygens MTF vs Field" => new MtfVsFieldAnalysis(CurrentOptic, MtfComputationMethod.Huygens,
                Double("Frequency1", MtfFieldFrequencyPreset(1)), Int("FieldDensity", 10),
                MtfScanSettings(useHuygensImageSampling: true),
                Int("WavelengthNumber", 0),
                new[]
                {
                    Double("Frequency1", MtfFieldFrequencyPreset(1)),
                    Double("Frequency2", MtfFieldFrequencyPreset(2)),
                    Double("Frequency3", MtfFieldFrequencyPreset(3)),
                    Double("Frequency4", MtfFieldFrequencyPreset(4)),
                    Double("Frequency5", MtfFieldFrequencyPreset(5)),
                    Double("Frequency6", MtfFieldFrequencyPreset(6))
                },
                Text("ScanType", "+y"),
                Bool("RemoveVignettingFactors", true),
                zemaxCompatibleOutput: true,
                useDashes: Bool("UseDashes", false)),
            "Geometric MTF vs Field" => new MtfVsFieldAnalysis(CurrentOptic, MtfComputationMethod.Geometric,
                Double("Frequency1", Double("SpatialFrequency", MtfScanFrequencyPreset(20))), Int("FieldDensity", Int("FieldPointCount", 21)), MtfScanSettings(),
                Int("WavelengthNumber", 0),
                Enumerable.Range(1, 6).Any(i => settings.ContainsKey($"Frequency{i}"))
                    ? Enumerable.Range(1, 6).Select(i => Double("Frequency" + i, MtfFieldFrequencyPreset(i))).ToArray()
                    : CurrentOptic.ImageSpaceAfocal && !settings.ContainsKey("SpatialFrequency") ? Enumerable.Range(1, 6).Select(MtfFieldFrequencyPreset).ToArray() : null,
                Text("ScanType", "+y"), Bool("RemoveVignettingFactors", true), zemaxCompatibleOutput: true),
            "FFT Surface MTF" => new MtfSurfaceAnalysis(CurrentOptic, MtfComputationMethod.Fourier, MtfScanSettings(),
                Int("FieldNumber", 1), Int("WavelengthNumber", 0), Text("ShowAs", "表面"),
                Enum.Parse<FftMtfDataType>(Text("Type", "Modulation")), Double("Rotation", 0), Double("DisplayScale", 1)),
            "Huygens Surface MTF" => new MtfSurfaceAnalysis(CurrentOptic, MtfComputationMethod.Huygens,
                MtfScanSettings(useHuygensImageSampling: true) with
                {
                    PupilSampling = Int("Sampling", 32),
                    ImageSize = Int("ImageSampling", 32)
                },
                Int("FieldNumber", 1), Int("WavelengthNumber", 0), Text("ShowAs", "伪彩色")),
            "FFT MTF Map" or "Geometric MTF Map" => new MtfFieldMapAnalysis(CurrentOptic,
                name == "FFT MTF Map" ? MtfComputationMethod.Fourier : MtfComputationMethod.Geometric,
                MtfScanSettings() with
                {
                    PupilSampling = Int("Sampling", 32),
                    GeometricRayCount = Int("Sampling", 32)
                },
                new MtfFieldMapSettings(Double("SpatialFrequency", 20),
                    Int("XFieldSamples", 9), Int("YFieldSamples", 9), Double("XFieldWidth", 0), Double("YFieldWidth", 0),
                    Int("ReferenceFieldNumber", 0), Int("WavelengthNumber", 0), Text("Data", "Average"), Text("ShowAs", "伪彩色"),
                    Bool("RemoveVignettingFactors", true), Bool("FixedColorScale", false))),
            "Telecentricity" => new TelecentricityAnalysis(CurrentOptic, Int("WavelengthNumber", 0)),
            "Angle vs Image Height" => new IncidentAngleVsImageHeightAnalysis(
                CurrentOptic,
                Int("FieldDensity", 20),
                Int("WavelengthNumber", 0)),
            "Angle vs Image Height - Through Pupil" => new IncidentAngleVsHeightAnalysis(
                CurrentOptic,
                AngleScanMode.ThroughPupil,
                Int("SurfaceIndex", -1),
                axis,
                Int("NumPoints", 128)),
            "Angle vs Image Height - Through Field" => new IncidentAngleVsHeightAnalysis(
                CurrentOptic,
                AngleScanMode.ThroughField,
                Int("SurfaceIndex", -1),
                axis,
                Int("NumPoints", 128)),
            "Cardinal Points Data" => new CardinalPointsDataAnalysis(
                CurrentOptic,
                Int(
                    "ReferenceSurfaceNumber",
                    CurrentOptic.SurfaceGroup.Items.LastOrDefault()?.Number ?? 0)),
            "Vignetting Diagram" => new VignettingDiagramAnalysis(CurrentOptic,
                Int("RayDensity", 10), Int("FieldDensity", 21)),
            "Relative Illumination" => new RelativeIlluminationAnalysis(
                CurrentOptic,
                Int("RayDensity", 10),
                Int("FieldDensity", 21),
                Int("WavelengthNumber", 0),
                Text("ScanDirection", "+y"),
                Bool("RemoveVignettingFactors", true),
                Bool("UsePolarization", false),
                includeScalarTransmission: Bool("UsePolarization", false),
                sampling: IlluminationSamplingKind.FiniteImageCosine),
            "Incoherent Irradiance" => new IncoherentIrradianceAnalysis(
                CurrentOptic,
                Int("NumRays", 5),
                Int("ResolutionX", 128),
                Int("ResolutionY", 128),
                Int("DetectorSurfaceIndex", -1),
                Text("Distribution", "random"),
                Bool("Normalized", true),
                useSurfaceSamplingWindow: Bool("UseSurfaceSamplingWindow", true)),
            "Radiant Intensity" => new RadiantIntensityAnalysis(
                CurrentOptic,
                Int("AngularBinsX", 101),
                Int("AngularBinsY", 101),
                useAbsoluteUnits: Bool("UseAbsoluteUnits", true),
                referenceSurfaceIndex: Int("ReferenceSurfaceIndex", -1),
                numRays: Int("NumRays", 2048),
                distribution: Text("Distribution", "random")),
            "Y-Ybar" => new YYbarAnalysis(CurrentOptic, zemaxCompatible: Bool("ZemaxCompatible", true)),
            "PSF" => new PsfAnalysis(
                CurrentOptic,
                LeadingInt("Sampling", Int("NumRays", 64)),
                settings.ContainsKey("Sampling") ? LeadingInt("Sampling", 64) * 2 : Int("NumRays", 64) * 2,
                LeadingInt("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                LeadingInt("SurfaceNumber", -1),
                Double("ImageDeltaMicrometers", 0),
                Double("Rotation", 0),
                Text("Type", "线性"),
                Text("DisplayAs", "伪彩色"),
                Bool("UsePolarization", false),
                Bool("Normalized", false),
                zemaxCompatible: true,
                displaySize: LeadingInt("Display", Int("GridSize", 128))),
            "FFT PSF Cross Section" => new FftPsfCrossSectionAnalysis(
                CurrentOptic,
                LeadingInt("Sampling", Int("NumRays", 64)),
                settings.ContainsKey("Sampling")
                    ? LeadingInt("Sampling", 64) * 2
                    : OptionalGridSize(),
                Text("Row", "中心"),
                Double("GraphScaleMicrometers", 0),
                LeadingInt("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Text("Type", "X-线性"),
                Bool("UsePolarization", false),
                Bool("Normalized", false)),
            "FFT Line Edge Spread" => new FftLineEdgeSpreadAnalysis(
                CurrentOptic,
                LeadingInt("Sampling", Int("NumRays", 64)),
                settings.ContainsKey("Sampling")
                    ? LeadingInt("Sampling", 64) * 2
                    : OptionalGridSize(),
                Text("Spread", "线"),
                Double("GraphScaleMicrometers", 0),
                LeadingInt("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Text("Type", "X-线性"),
                Bool("UsePolarization", false),
                Bool("UseCoherentPsf", false)),
            "Huygens PSF" => new HuygensPsfAnalysis(
                CurrentOptic,
                LeadingInt("PupilSampling", Int("NumRays", 32)),
                LeadingInt("ImageSampling", Int("ImageSize", 32)),
                HuygensImageDelta(),
                LeadingInt("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Double("Rotation", 0),
                Text("Type", "线性"),
                Text("DisplayAs", "伪彩色"),
                Bool("UsePolarization", false),
                Bool("Normalized", false),
                Bool("UseCentroid", false))
            { AfocalIntegration = AfocalIntegration(), UseCheckedFocusedPupil = Bool("UseCheckedFocusedPupil", false) },
            "Huygens PSF Cross Section" => new HuygensPsfCrossSectionAnalysis(
                CurrentOptic,
                Int("PupilSampling", Int("NumRays", 32)),
                Int("ImageSampling", Int("ImageSize", 32)),
                HuygensImageDelta(),
                Int("WavelengthNumber", 0),
                Int("FieldNumber", 1),
                settings.ContainsKey("ProfileType")
                    ? Text("ProfileType", "X")
                    : settings.ContainsKey("NumRays") ? "Both" : "X",
                Bool("UsePolarization", false),
                Bool("UseCentroid", false))
            { AfocalIntegration = AfocalIntegration(), UseCheckedFocusedPupil = Bool("UseCheckedFocusedPupil", false) },
            "MTF" => new MtfAnalysis(
                CurrentOptic,
                Int("Sampling", Int("NumRays", 64)),
                settings.ContainsKey("Sampling") ? checked(Int("Sampling", 64) * 2)
                    : OptionalGridSize() ?? (settings.ContainsKey("NumRays") ? null : 128),
                OptionalFrequency(),
                Int("WavelengthNumber", 0),
                Int("FieldNumber", 0),
                Int("SurfaceNumber", 0),
                Text("Type", "调制"),
                Bool("ShowDiffractionLimit", false),
                Bool("UsePolarization", false),
                Bool("UseDashes", false),
                zemaxCompatible: true),
            "Huygens MTF" => new HuygensMtfAnalysis(
                CurrentOptic,
                Int("PupilSampling", Int("NumRays", 32)),
                Int("ImageSampling", Int("ImageSize", 32)),
                HuygensImageDelta(),
                maximumFrequency: OptionalFrequency(),
                wavelengthNumber: Int("WavelengthNumber", 0),
                fieldNumber: Int("FieldNumber", 0),
                zemaxCompatible: true)
            { AfocalIntegration = AfocalIntegration() },
            "Geometric MTF" => new GeometricMtfAnalysis(
                CurrentOptic,
                Int("NumRays", 32),
                Text("Distribution", "uniform"),
                Int("PlotPointCount", 128),
                OptionalFrequency(),
                Bool("ScaleByDiffractionLimit", true),
                Int("WavelengthNumber", 0),
                Int("FieldNumber", 0)),
            "Sampled MTF" => new SampledMtfAnalysis(
                CurrentOptic,
                Int("PupilSampling", 32),
                Int("ZernikeTerms", 37),
                Int("PlotPointCount", 128),
                OptionalFrequency()),
            "Contrast Loss Map" => new ContrastLossMapAnalysis(
                CurrentOptic,
                Int("Sampling", 97),
                Double("Frequency", 0),
                Bool("Normalize", false),
                LeadingInt("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1),
                Bool("ShowOPD", false)),
            "Optical Path Difference" => new OpticalPathDifferenceAnalysis(
                CurrentOptic,
                graphScaleWaves: Double("GraphScale", 0),
                numberOfRaysEachSide: Int("NumberOfRays", 20),
                useDashes: Bool("UseDashes", false),
                vignettedPupil: Bool("VignettedPupil", true),
                checkApertures: Bool("CheckApertures", true),
                wavelengthNumber: Int("WavelengthNumber", 0),
                fieldNumber: Int("FieldNumber", 0),
                surfaceNumber: Int("SurfaceNumber", -1)),
            "Wavefront Map" or "Wavefront" => new WavefrontAnalysis(
                CurrentOptic,
                pupilSampling: LeadingInt("Sampling", 64),
                mapSize: LeadingInt("Sampling", 64),
                wavelengthNumber: LeadingInt("WavelengthNumber", 0),
                fieldNumber: LeadingInt("FieldNumber", 1),
                removeTilt: Bool("RemoveTilt", false),
                rotationDegrees: Double("Rotation", 0),
                displayScale: Double("DisplayScale", 1),
                apodization: Text("Apodization", "无"),
                referenceChiefRay: Bool("ReferenceChiefRay", false),
                referenceToPrimary: Bool("ReferenceToPrimary", false),
                useExitPupilShape: Bool("UseExitPupilShape", true),
                surfaceNumber: LeadingInt("SurfaceNumber", -1),
                displayAs: Text("DisplayAs", "表面"),
                pupilSx: Double("PupilSx", 0),
                pupilSy: Double("PupilSy", 0),
                pupilSr: Double("PupilSr", 1),
                name: name,
                sampleProjectedExitPupil: true,
                exitPupilGeometry: Text("ExitPupilGeometry", "F 数近似") switch
                {
                    "三维光阑像" => ExitPupilGeometryMode.GeometricStopImage,
                    "F 数近似" => ExitPupilGeometryMode.WorkingFNumber,
                    _ => throw new ArgumentException("Unknown exit-pupil geometry mode.")
                }),
            "Physical Optics Propagation" => new PhysicalOpticsAnalysis(CurrentOptic, CapturePhysicalOpticsSettings(settings)),
            "Foucault Analysis" => new FoucaultAnalysis(
                CurrentOptic,
                sampling: LeadingInt("Sampling", 32),
                type: Text("Type", "线性"),
                displayAs: Text("DisplayAs", "灰度"),
                knifeEdge: Text("KnifeEdge", "水平线上"),
                dataSource: Text("DataSource", "计算的"),
                wavelengthNumber: LeadingInt("WavelengthNumber", 0),
                fieldNumber: LeadingInt("FieldNumber", 1),
                positionMicrometers: Double("YPositionMicrometers", 0),
                usePolarization: Bool("UsePolarization", false),
                propagationMode: Text("FoucaultPropagation", "焦面 FFT 再成像") switch
                {
                    "焦面 FFT 再成像" => FoucaultPropagationMode.FocalFourierReimage,
                    "物理平面标量角谱" => FoucaultPropagationMode.SpatialAngularSpectrum,
                    "物理平面矢量角谱" => FoucaultPropagationMode.VectorAngularSpectrum,
                    _ => throw new ArgumentException("Unknown Foucault propagation mode.")
                },
                knifeDistanceMillimeters: Double("KnifeDistanceMillimeters", 0),
                observationDistanceMillimeters: Double("ObservationDistanceMillimeters", 0),
                observationHalfWidthMillimeters: Double("ObservationHalfWidthMillimeters", 0),
                reference: LoadFoucaultReference(Text("ReferenceFile", ""), LeadingInt("Sampling", 32))),
            "Interferogram" => new InterferogramAnalysis(CurrentOptic, new InterferogramSettings(
                Sampling: LeadingInt("Sampling", 64), SurfaceNumber: SignedLeadingInt("SurfaceNumber", -1),
                ScaleFactor: Double("ScaleFactor", 1), ShowAs: Text("ShowAs", "灰度"),
                WavelengthNumber: LeadingInt("WavelengthNumber", 0), FieldNumber: LeadingInt("FieldNumber", 1),
                XTilt: Double("XTilt", 0), YTilt: Double("YTilt", 0),
                Beam1: SignedLeadingInt("Beam1", -1), Beam2: SignedLeadingInt("Beam2", 0),
                RefBeamToVertex: Bool("RefBeamToVertex", false), UseExitPupilShape: Bool("UseExitPupilShape", true),
                ConsiderPathLengthDifference: Bool("ConsiderPathLengthDifference", false),
                ContourFormat: Text("ContourFormat", ""), Sx: Double("PupilSx", 0), Sy: Double("PupilSy", 0), Sr: Double("PupilSr", 1)),
                _multiConfiguration.Configurations.Select((optic, index) => index == _activeConfigurationIndex ? CurrentOptic : optic).ToArray()),
            "Centroid Sphere Wavefront" => new ReferenceSphereWavefrontAnalysis(
                CurrentOptic,
                ReferenceSphereStrategy.CentroidSphere,
                Int("NumRings", 8),
                Int("MapSize", 65),
                Double("RobustTrimStandardDeviations", 3),
                Int("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1)),
            "Best Fit Sphere Wavefront" => new ReferenceSphereWavefrontAnalysis(
                CurrentOptic,
                ReferenceSphereStrategy.BestFitSphere,
                Int("NumRings", 8),
                Int("MapSize", 65),
                Double("RobustTrimStandardDeviations", 3),
                Int("WavelengthNumber", 0),
                LeadingInt("FieldNumber", 1)),
            "Zernike Fringe" => new ZernikeAnalysis(
                CurrentOptic,
                ZernikeAnalysisKind.ZemaxFringe,
                LeadingInt("PupilSampling", 32),
                Int("ZernikeTerms", 37),
                mapSize: 65,
                wavelengthNumber: LeadingInt("WavelengthNumber", 0),
                fieldNumber: LeadingInt("FieldNumber", 1),
                name: "Zernike Fringe"),
            "Zernike Standard" => new ZernikeAnalysis(
                CurrentOptic,
                ZernikeAnalysisKind.Standard,
                settings.ContainsKey("NumRings") && !settings.ContainsKey("PupilSampling")
                    ? Int("NumRings", 15) : LeadingInt("PupilSampling", 32),
                Int("ZernikeTerms", 37),
                mapSize: 65,
                wavelengthNumber: LeadingInt("WavelengthNumber", 0),
                fieldNumber: LeadingInt("FieldNumber", 1),
                name: "Zernike Standard",
                zemaxCompatibleSampling: !settings.ContainsKey("NumRings") || settings.ContainsKey("PupilSampling")),
            "Zernike Annular" => new ZernikeAnalysis(
                CurrentOptic,
                ZernikeAnalysisKind.Annular,
                settings.ContainsKey("NumRings") && !settings.ContainsKey("PupilSampling")
                    ? Int("NumRings", 15) : LeadingInt("PupilSampling", 32),
                Int("ZernikeTerms", 37),
                mapSize: 65,
                wavelengthNumber: LeadingInt("WavelengthNumber", 0),
                fieldNumber: LeadingInt("FieldNumber", 1),
                name: "Zernike Annular",
                obscurationRatio: Double("ObscurationRatio", 0.5),
                zemaxCompatibleSampling: !settings.ContainsKey("NumRings") || settings.ContainsKey("PupilSampling")),
            "Zernike" => new ZernikeAnalysis(
                CurrentOptic,
                settings.ContainsKey("Sampling") ? ZernikeAnalysisKind.ZemaxFringe : ZernikeAnalysisKind.Fringe,
                Int("Sampling", Int("NumRings", 15)),
                Int("ZernikeTerms", 37),
                Int("MapSize", 65), Int("WavelengthNumber", 0), Int("FieldNumber", 0), name: "Zernike"),
            "Geometric Image Analysis" => new GeometricImageAnalysis(
                CurrentOptic,
                ParseImageSourcePattern(Text("SourceImage", "分辨率靶标")),
                Int("ImageSize", 64),
                Int("NumRays", 8),
                Double("FieldHeight", 1),
                Int("Oversampling", 1),
                Int("GuardBand", 4),
                Bool("RelativeIllumination", true),
                Text("AberrationMode", "Geometric"), OptionalImageSource(), Int("DetectorPixels", 100),
                Double("DetectorWidthMm", 0), Int("RaysX1000", 50),
                LeadingInt("FieldNumber", 1), LeadingInt("WavelengthNumber", 0), LeadingInt("SurfaceNumber", 0),
                Enum.Parse<GeometricImageDisplay>(Text("DisplayAs", "GrayScale")),
                CaptureGeometricTraceSettings(settings), ReadImageCoating),
            "Geometric Bitmap Image Analysis" => new GeometricBitmapImageAnalysis(
                CurrentOptic,
                Int("ImageSize", 64),
                Int("RaysPerPixel", 8),
                Double("FieldHeight", 0),
                Int("Oversampling", 1),
                Int("GuardBand", 4),
                Bool("RelativeIllumination", true),
                Text("AberrationMode", "Geometric"), OptionalImageSource()),
            "Light Source Analysis" => new LightSourceAnalysis(
                CurrentOptic,
                Int("Resolution", 65),
                Int("NumRays", 2048)),
            "Partially Coherent Image Analysis" => new PartiallyCoherentImageAnalysis(
                CurrentOptic,
                Int("ImageSize", 64),
                LeadingInt("PupilSampling", 16),
                Double("Coherence", 0.5),
                Double("FieldHeight", 0),
                Int("Oversampling", 1),
                Int("GuardBand", 16),
                Bool("RelativeIllumination", true),
                psfSize: Int("PsfSize", 32),
                pixelSizeMillimeters: Double("PixelSize", 0),
                coherenceFunction: Text("CoherenceFunction", "Uniform") switch
                {
                    "Gaussian" => SpatialCoherenceFunction.Gaussian,
                    "Sinc" => SpatialCoherenceFunction.Sinc,
                    "Uniform" => SpatialCoherenceFunction.Uniform,
                    _ => throw new ArgumentException("Unknown spatial coherence function.")
                },
                alphaMillimeters: Double("Alpha", .001),
                fileSizeMillimeters: Double("FileSize", 0),
                normalizeImagePeak: Bool("NormalizeImagePeak", false),
                coherenceMethod: Text("CoherenceMethod", "ExactSourcePairs") switch
                {
                    "ExactSourcePairs" => SpatialCoherenceMethod.ExactSourcePairs,
                    "FiniteCorrelationWindow" => SpatialCoherenceMethod.FiniteCorrelationWindow,
                    "FourierModes" => SpatialCoherenceMethod.FourierModes,
                    _ => throw new ArgumentException("Unknown spatial coherence method.")
                },
                coherenceFraction: Double("CoherenceFraction", .98),
                coherenceSampling: LeadingInt("CoherenceSampling", 64),
                psfEnergyFraction: Double("PsfEnergyFraction", 0),
                wavelengthsMicrometers: ImageSimulationWavelengths(primaryDefault: true)),
            "Extended Diffraction Image Analysis" => new ExtendedDiffractionImageAnalysis(
                CurrentOptic,
                ParseImageSourcePattern(Text("SourceImage", "分辨率靶标")),
                Int("ImageSize", 64),
                LeadingInt("PupilSampling", 16),
                Int("FieldGrid", 5),
                Double("FieldHeight", 0),
                Int("Oversampling", 1),
                Int("GuardBand", 16),
                Bool("RelativeIllumination", true),
                Text("AberrationMode", "Diffraction")),
            "Image Simulation" => new ImageSimulationAnalysis(CurrentOptic, new ImageSimulationConfig
            {
                SourcePattern = Text("SourceImage", "彩色测试卡") switch
                {
                    "分辨率靶标" => ImageSimulationSourcePattern.ResolutionTarget,
                    "畸变网格" => ImageSimulationSourcePattern.DistortionGrid,
                    "西门子星" => ImageSimulationSourcePattern.SiemensStar,
                    _ => ImageSimulationSourcePattern.ColorChart
                },
                MatchSourcePeakForDisplay = true,
                SourceFile = imageSimulationSourceFile ?? string.Empty,
                SourceImage = imageSimulationSourceFile is null
                    ? null
                    : LoadImageSimulationSource(imageSimulationSourceFile, previewReduction),
                PreviewReduction = previewReduction,
                PsfSize = LeadingInt("PsfSize", 32),
                NumRays = LeadingInt("NumRays", 32),
                Components = Int("EigenPsfComponents", 3),
                DistortionGridSize = Int("DistortionGridSize", 9),
                DistortionPolynomialDegree = Int("DistortionPolynomialDegree", 5),
                PsfGridRows = LeadingInt("PsfGridRows", 3),
                PsfGridColumns = LeadingInt("PsfGridColumns", 3),
                Padding = LeadingInt("GuardBand", 0),
                SourceMode = imageSimulationSourceFile is null
                    ? "Built-in"
                    : "External bitmap",
                FieldHeight = Double("FieldHeight", 0),
                Oversampling = LeadingInt("Oversampling", 1),
                SourceFlip = Text("SourceFlip", "无"),
                SourceRotationDegrees = LeadingInt("SourceRotation", 0),
                ImageFlip = Text("ImageFlip", "无"),
                UseRelativeIllumination = Bool("RelativeIllumination", true),
                AberrationMode = Text("AberrationMode", "几何的") switch
                {
                    "无" => "None",
                    "衍射" => "Diffraction",
                    _ => "Geometric"
                },
                Reference = Text("Reference", "主光线") == "质心" ? "centroid" : "chief",
                DisplayAs = Text("DisplayAs", "仿真图"),
                FieldCenterX = ImageSimulationFieldCenter().X,
                FieldCenterY = ImageSimulationFieldCenter().Y,
                ImageWidth = Int("ImageWidth", 64),
                ImageHeight = Int("ImageHeight", 48),
                OutputWidth = (Int("DetectorXPixels", 0) + previewReduction - 1) / previewReduction,
                OutputHeight = (Int("DetectorYPixels", 0) + previewReduction - 1) / previewReduction,
                PixelSizeMillimeters = CurrentOptic.ImageSpaceAfocal ? 0 : Double("PixelSize", 0) * previewReduction,
                PixelSizeDirectionCosines = CurrentOptic.ImageSpaceAfocal ? Double("PixelSize", 0) * previewReduction : 0,
                WavelengthsMicrometers = ImageSimulationWavelengths(),
                ResolveCoating = reference => ReadImageCoating(reference, ImageSimulationWavelengths()),
                UsePolarization = Bool("UsePolarization", false),
                ApplyFixedApertures = Bool("ApplyFixedApertures", true),
                CompressFrame = Bool("CompressFrame", false),
                OutputFile = Text("OutputFile", string.Empty)
            }),
            "Polarization Ray Trace" or "Polarization Pupil Map" or "Polarization Transmission"
                or "Polarization Phase Aberration" or "Transmission Fan" => new PolarizationAnalysis(CurrentOptic,
                    Enum.GetValues<PolarizationAnalysisKind>().Single(k => PolarizationAnalysis.Key(k) == name),
                    new(FieldNumber: Int("FieldNumber", name == "Polarization Transmission" ? 0 : 1),
                        WavelengthNumber: Int("WavelengthNumber", name == "Polarization Transmission" ? 0
                            : Math.Max(1, CurrentOptic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1)),
                        SurfaceIndex: Int("SurfaceIndex", CurrentOptic.SurfaceGroup.Items.Count - 1),
                        GridSize: Int("GridSize", 17), FanPoints: Int("FanPoints", 65), Px: Double("Px", 0), Py: Double("Py", 0),
                        UseRayAiming: Bool("UseRayAiming", true),
                        Input: Bool("UseSystemPolarization", true) ? CurrentOptic.Polarization
                            : new OpticalSystemDesign.Core.Rays.SystemPolarization(Bool("Unpolarized", CurrentOptic.Polarization.Unpolarized),
                                Double("Jx", CurrentOptic.Polarization.Jx), Double("Jy", CurrentOptic.Polarization.Jy),
                                Double("XPhase", CurrentOptic.Polarization.XPhaseDegrees), Double("YPhase", CurrentOptic.Polarization.YPhaseDegrees),
                                CurrentOptic.Polarization.ReferenceAxis),
                        PupilDisplay: Text("DisplayAs", "偏振椭圆") switch
                        {
                            "透过率" => PolarizationPupilDisplay.Transmission,
                            "椭圆方位" => PolarizationPupilDisplay.Orientation,
                            _ => PolarizationPupilDisplay.Ellipses
                        })),
            _ when Enum.GetValues<SurfaceAnalysisKind>().Any(k => SurfaceAnalysis.Key(k) == name) => new SurfaceAnalysis(CurrentOptic,
                Enum.GetValues<SurfaceAnalysisKind>().Single(k => SurfaceAnalysis.Key(k) == name),
                new(SurfaceIndex: Int("SurfaceIndex", 1), Sampling: Int("Sampling", 33),
                    Orientation: Text("Orientation", "子午") switch { "弧矢" => 1, "X" => 2, "Y" => 3, "模值" => 4, _ => 0 },
                    AngleDegrees: Double("Angle", 0), Remove: Text("Remove", "无") == "无" ? 0 : 1,
                    WavelengthNumber: Int("WavelengthNumber", 1),
                    Display: Text("DisplayAs", "伪彩色") switch
                    {
                        "灰度" => SurfaceMapDisplay.Gray,
                        "反相灰度" => SurfaceMapDisplay.InverseGray,
                        "等高线" => SurfaceMapDisplay.Contour,
                        "表面" => SurfaceMapDisplay.Surface,
                        _ => SurfaceMapDisplay.FalseColor
                    },
                    OffAxisCoordinates: Bool("OffAxisCoordinates", false))),
            "Jones Pupil" => new JonesPupilAnalysis(CurrentOptic, Int("GridSize", 65)),
            ParaxialGaussianBeamAnalysis.Key => new ParaxialGaussianBeamAnalysis(CurrentOptic, new(
                WavelengthNumber: Int("WavelengthNumber", 1), EmbeddedWaist: Double("EmbeddedWaist", .05),
                SurfaceOneToWaist: Double("SurfaceOneToWaist", 0), MSquared: Double("MSquared", 1),
                UseX: Text("Axis", "Y") == "X", SelectedSurface: Int("SurfaceIndex", 1))),
            FiberCouplingAnalysis.Key => new FiberCouplingAnalysis(CurrentOptic, new(
                Sampling: Int("Sampling", 32), WavelengthNumber: Int("WavelengthNumber", 1), FieldNumber: Int("FieldNumber", 1),
                IgnoreSource: Bool("IgnoreSource", true), SourceNumericalAperture: Double("SourceNA", .1),
                ReceiverNumericalAperture: Double("ReceiverNA", .1), Huygens: Bool("Huygens", false)),
                importedOptionsUnresolved: FiberCouplingImportPolicy.HasUnresolvedOptions(settings)),
            GrinProfileAnalysis.Key => new GrinProfileAnalysis(CurrentOptic, new(
                SurfaceIndex: Int("SurfaceIndex", 1), WavelengthNumber: Int("WavelengthNumber", 1),
                Axis: Enum.TryParse<GrinProfileAxis>(Text("Axis", "Y"), out var grinAxis) ? grinAxis : (GrinProfileAxis)(-1),
                MinimumCoordinate: Double("MinimumCoordinate", 0), MaximumCoordinate: Double("MaximumCoordinate", 1),
                FixedX: Double("FixedX", 0), FixedY: Double("FixedY", 0), FixedZ: Double("FixedZ", 0),
                MinimumIndex: Double("MinimumIndex", 0), MaximumIndex: Double("MaximumIndex", 0), Samples: Int("Samples", 201))),
            SurfaceCoatingAnalysis.Spectrum or SurfaceCoatingAnalysis.Transmission or SurfaceCoatingAnalysis.Reflection
                or SurfaceCoatingAnalysis.Phase => new SurfaceCoatingAnalysis(CurrentOptic, name, new(
                    Int("SurfaceIndex", 1), Int("WavelengthNumber", 0), Double("MinimumAngle", 0), Double("MaximumAngle", 90),
                    Double("IncidenceAngle", 0), Double("MinimumWavelengthNm", 400), Double("MaximumWavelengthNm", 700),
                    Int("Samples", 361), Double("FixedWavelengthNm", 0)), string.IsNullOrWhiteSpace(Text("CoatingFile", "")) ? null :
                    (lo, hi) => CoatingDesign.Engine.DesignService.ReadSurfaceResponse(Text("CoatingFile", ""), lo, hi)),
            "Prescription Report" => new PrescriptionReportAnalysis(CurrentOptic),
            "System Data Report" => new SystemDataReportAnalysis(CurrentOptic),
            "Classified Data Report" => new ClassifiedDataReportAnalysis(CurrentOptic),
            _ => CurrentOptic.Analyses.Create(name)
        };
    }

    internal string? AnalysisDocumentPath { get; set; }

    private SurfaceCoatingResponse ReadImageCoating(string reference, IReadOnlyList<double> wavelengths)
    {
        if (reference != Path.GetFileName(reference) || reference.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new AnalysisDataUnavailableException("Image Simulation", $"无效的膜系名称 {reference}。");
        var name = reference + ".coating.json";
        var directory = Path.GetDirectoryName(AnalysisDocumentPath);
        var local = directory is null ? null : Path.Combine(directory, "Coatings", name);
        var file = File.Exists(local) ? local! : Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential", "Coatings", name);
        if (!File.Exists(file))
            throw new AnalysisDataUnavailableException("Image Simulation", $"找不到膜系 {reference}。请将 {name} 放入工程旁的 Coatings 文件夹。");
        return CoatingDesign.Engine.DesignService.ReadImageSurfaceResponse(file,
            1000 * wavelengths.Min(), 1000 * wavelengths.Max());
    }

    private static ImageSimulationSourcePattern ParseImageSourcePattern(string value)
    {
        return value switch
        {
            "彩色测试卡" => ImageSimulationSourcePattern.ColorChart,
            "畸变网格" => ImageSimulationSourcePattern.DistortionGrid,
            "西门子星" => ImageSimulationSourcePattern.SiemensStar,
            _ => ImageSimulationSourcePattern.ResolutionTarget
        };
    }

    private static RgbImage LoadImageSimulationSource(string path, int reduction = 1)
    {
        if (!Path.GetExtension(path).Equals(".ima", StringComparison.OrdinalIgnoreCase))
            return ImageFileLoader.LoadRgb(path, reduction);
        var image = LoadExtendedSourceImage(path)!;
        AnalysisResourceLimits.ValidateImageDimensions(image.Width, image.Height, "IMA source image");
        var intensity = new double[1, (image.Height + reduction - 1) / reduction, (image.Width + reduction - 1) / reduction];
        var peak = Math.Max(1, image.Values.Max());
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var count = Math.Min(reduction, image.Height - y / reduction * reduction)
                    * Math.Min(reduction, image.Width - x / reduction * reduction);
                intensity[0, y / reduction, x / reduction] += image.Value(y, x) / (peak * count);
            }
        return new RgbImage(intensity);
    }

    private static ExtendedSourceImage? LoadExtendedSourceImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The extended-source IMA file does not exist.", fullPath);
        }

        if (!Path.GetExtension(fullPath).Equals(".ima", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Extended Source Encircled Energy requires a text .IMA file.");
        }

        return ExtendedSourceImage.ParseZemaxTextIma(BoundedFile.ReadAllText(
            fullPath,
            BoundedFile.MaximumImageDataBytes,
            "Extended-source IMA image"));
    }
}
