using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class RelativeIlluminationAnalysis : BaseAnalysis
{
    private readonly int _rayDensity;
    private readonly int _fieldDensity;
    private readonly int _wavelengthNumber;
    private readonly string _scanDirection;
    private readonly bool _removeVignettingFactors;
    private readonly bool _usePolarization;
    private readonly bool _includeScalarTransmission;
    private readonly IlluminationSamplingKind _sampling;

    public RelativeIlluminationAnalysis(
        Optic optic,
        int rayDensity = 10,
        int fieldDensity = 21,
        int wavelengthNumber = 0,
        string scanDirection = "+y",
        bool removeVignettingFactors = true,
        bool usePolarization = false,
        bool includeScalarTransmission = true,
        IlluminationSamplingKind sampling = IlluminationSamplingKind.AdaptivePupil) : base(optic)
    {
        _rayDensity = Math.Clamp(rayDensity, 5, 128);
        _fieldDensity = Math.Clamp(fieldDensity, 2, 201);
        ArgumentOutOfRangeException.ThrowIfNegative(wavelengthNumber);
        _wavelengthNumber = wavelengthNumber;
        _scanDirection = AnalysisTrace.NormalizeScanDirection(scanDirection);
        _removeVignettingFactors = removeVignettingFactors;
        _usePolarization = usePolarization;
        if (usePolarization && !includeScalarTransmission)
            throw new ArgumentException("Polarized illumination requires scalar transmission.");
        _includeScalarTransmission = includeScalarTransmission;
        if (!Enum.IsDefined(sampling)) throw new ArgumentOutOfRangeException(nameof(sampling));
        _sampling = sampling;
    }

    public override string Name => "Relative Illumination";

    public override AnalysisData GenerateData()
    {
        if (IlluminationMetrics.RelativeIlluminationNotApplicableReason(Optic) is { } reason)
            return new AnalysisData(Name, new Dictionary<string, object>
            {
                ["Status"] = reason,
                ["ImageSpaceAfocal"] = Optic.ImageSpaceAfocal
            }, Outcome: AnalysisOutcome.NotApplicable, OutcomeReason: reason);

        if (Optic.SurfaceGroup.Items.Count == 0 || Optic.Wavelengths.Count == 0)
        {
            return Status("No optical data");
        }

        var workingOptic = AnalysisTrace.PrepareVignettingFactors(Optic, _removeVignettingFactors);

        var maximumField = FieldCoordinates.MaximumRadius(workingOptic.Fields);
        var plotMaximum = maximumField;
        // At a directional jump the on-axis value does not describe its
        // one-sided angular limit. The finite-cosine graph samples a 1 µdeg
        // interval. Keep the actual field extent and axis normalization separate.
        if (maximumField == 0 && _sampling == IlluminationSamplingKind.FiniteImageCosine
            && workingOptic.Fields.All(f => PupilVignetting.FromField(f) == PupilVignetting.Identity)
            && FinitePencilPupil.Measure(workingOptic) is not null)
        {
            plotMaximum = 1e-6;
            workingOptic = workingOptic.CreateMeritEvaluationCopy();
            var (x, y) = AnalysisTrace.ScanField(_scanDirection, plotMaximum);
            workingOptic.Fields.Add(new FieldPoint { X = x, Y = y });
        }
        var wavelength = SelectWavelength(workingOptic);
        var rawIllumination = new double[_fieldDensity];
        var effectiveFNumbers = new double[_fieldDensity];
        var validRays = new int[_fieldDensity];
        var sampledNodes = new int[_fieldDensity];
        var foldedCells = new int[_fieldDensity];
        var fields = Enumerable.Range(0, _fieldDensity)
            .Select(index => AnalysisTrace.ScanField(_scanDirection, index / (_fieldDensity - 1.0))).ToArray();
        IReadOnlyList<IlluminationMetricResult> results;
        if (plotMaximum == 0)
        {
            try
            {
                var one = IlluminationMetrics.Evaluate(workingOptic, (0, 0), wavelength.Micrometers, _rayDensity,
                    usePolarization: _usePolarization, sampling: _sampling, includeScalarTransmission: _includeScalarTransmission);
                results = Enumerable.Repeat(one, _fieldDensity).ToArray();
            }
            catch (AnalysisDataUnavailableException error) when (error.Data[IlluminationMetrics.NonInjectiveMappingKey] is true)
            {
                return IdenticalFieldDomain(workingOptic, wavelength, error);
            }
        }
        else results = IlluminationMetrics.EvaluateFields(workingOptic, fields, wavelength.Micrometers, _rayDensity, _usePolarization,
            _sampling, includeScalarTransmission: _includeScalarTransmission);

        for (var index = 0; index < _fieldDensity; index++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var result = results[index];
            rawIllumination[index] = result.ProjectedCosineArea;
            validRays[index] = result.ValidRays;
            sampledNodes[index] = result.SampledPupilNodes;
            // Folded mappings are rejected by the shared integral.
            foldedCells[index] = 0;
            effectiveFNumbers[index] = result.EffectiveFNumber;
        }

        var maximumIllumination = rawIllumination.DefaultIfEmpty(0).Max();
        if (maximumIllumination <= 0) return Status("No transmitted pupil area");
        var points = Enumerable.Range(0, _fieldDensity)
            .Select(index => new AnalysisPoint(
                AnalysisTrace.ScanFieldValue(
                    _scanDirection,
                    plotMaximum * index / (_fieldDensity - 1.0)),
                maximumIllumination > 0 ? rawIllumination[index] / maximumIllumination : 0))
            .ToArray();
        var fieldAxisLabel = ScanFieldAxisLabel(workingOptic, _scanDirection);
        var fieldUnit = workingOptic.FieldDefinition == FieldDefinitionKind.Angle ? "deg" : "mm";
        var series = new AnalysisSeries(
            fieldAxisLabel,
            "Relative Illumination",
            points,
            Name: $"{wavelength.Micrometers:0.0000} µm",
            XQuantity: AnalysisTrace.FieldAxisQuantity(workingOptic),
            XUnit: AnalysisTrace.FieldAxisUnit(workingOptic),
            YQuantity: AnalysisAxisQuantity.Irradiance,
            YUnit: AnalysisAxisUnit.Dimensionless);

        var values = new Dictionary<string, object>
        {
            [AnalysisTrace.MaximumFieldValueKey(workingOptic)] = maximumField,
            ["FieldUnit"] = fieldUnit,
            ["RayDensity"] = _rayDensity,
            ["IlluminationSampling"] = _sampling.ToString(),
            ["EffectiveRayDensity"] = _sampling == IlluminationSamplingKind.FiniteImageCosine ? Math.Min(_rayDensity, 100) : _rayDensity,
            ["FieldDensity"] = _fieldDensity,
            ["WavelengthNumber"] = WavelengthNumber(workingOptic, wavelength),
            ["WavelengthMicrometers"] = wavelength.Micrometers,
            ["ScanDirection"] = _scanDirection,
            ["RemoveVignettingFactors"] = _removeVignettingFactors,
            ["UsePolarization"] = _usePolarization,
            ["IncludesScalarTransmission"] = _includeScalarTransmission,
            ["PolarizationModel"] = _usePolarization ? "Unpolarized power Jones chain; transparent incident media, scalar and coherent multilayer coatings"
                : _includeScalarTransmission ? "Scalar ray power" : "Geometric transmission; apodization and physical apertures retained",
            ["RawProjectedCosineArea"] = rawIllumination,
            ["RelativeIllumination"] = points.Select(point => point.Y).ToArray(),
            ["EffectiveFNumbers"] = effectiveFNumbers,
            ["ValidRayCounts"] = validRays,
            ["SampledPupilNodeCounts"] = sampledNodes,
            ["FoldedCellCounts"] = foldedCells,
            ["MaximumProjectedCosineArea"] = maximumIllumination,
            ["PupilIntegration"] = _sampling switch
            {
                IlluminationSamplingKind.FiniteImageCosine => "Finite image-point-referenced cosine grid with pupil-edge quadrature weights",
                IlluminationSamplingKind.UniformImageCosine => "Uniform image-cosine cell-center quadrature",
                _ => _includeScalarTransmission ? "Adaptive full-pupil power quadrature" : "Adaptive full-pupil geometric quadrature"
            }
        };
        if (plotMaximum != maximumField)
        {
            values["PlotMaximumFieldDegrees"] = plotMaximum;
            values["Normalization"] = "OneSidedAngularProbePeak";
            if (rawIllumination[0] > 0)
                values["PhysicalAxisRelativeIllumination"] = IlluminationMetrics.RelativeToAxis(Optic, (0, 0),
                    wavelength.Micrometers, _rayDensity, _usePolarization, _sampling, _includeScalarTransmission);
        }
        return new AnalysisData(Name, values, series, new[] { series }, new AnalysisPlotOptions(
            Title: $"Relative Illumination, λ = {wavelength.Micrometers:0.0000} µm",
            XMinimum: points.Min(point => point.X),
            XMaximum: points.Max(point => point.X),
            YMinimum: 0,
            YMaximum: 1.05,
            ShowLegend: false,
            DottedGrid: true,
            GridOpacity: 0.35));
    }

    private AnalysisData IdenticalFieldDomain(Optic optic, Wavelength wavelength, AnalysisDataUnavailableException error)
    {
        var support = IlluminationMetrics.InspectIncidentPupilSupport(optic, wavelength.Micrometers, _rayDensity,
            _usePolarization, _includeScalarTransmission, _sampling != IlluminationSamplingKind.FiniteImageCosine || optic.RayAimingEnabled);
        if (!support.PositiveAngularArea) return Status("A positive transmitting angular pupil could not be established");
        // All requested physical fields are exactly identical. Their common
        // positive irradiance cancels in peak normalization. This does not
        // evaluate the non-injective absolute pupil map or an effective F/#.
        var points = Enumerable.Range(0, _fieldDensity).Select(_ => new AnalysisPoint(0, 1)).ToArray();
        var series = new AnalysisSeries(ScanFieldAxisLabel(optic, _scanDirection), "Relative Illumination", points,
            Name: $"{wavelength.Micrometers:0.0000} µm", XQuantity: AnalysisTrace.FieldAxisQuantity(optic),
            XUnit: AnalysisTrace.FieldAxisUnit(optic), YQuantity: AnalysisAxisQuantity.Irradiance, YUnit: AnalysisAxisUnit.Dimensionless);
        return new AnalysisData(Name, new Dictionary<string, object>
        {
            [AnalysisTrace.MaximumFieldValueKey(optic)] = 0d,
            ["Normalization"] = "IdenticalPhysicalFieldDomain",
            ["RawIntegralAvailable"] = false,
            ["RawIntegralUnavailableReason"] = error.Reason,
            ["IlluminationSampling"] = _sampling.ToString(),
            ["RayDensity"] = _rayDensity,
            ["FieldDensity"] = _fieldDensity,
            ["WavelengthNumber"] = WavelengthNumber(optic, wavelength),
            ["WavelengthMicrometers"] = wavelength.Micrometers,
            ["RemoveVignettingFactors"] = _removeVignettingFactors,
            ["UsePolarization"] = _usePolarization,
            ["IncludesScalarTransmission"] = _includeScalarTransmission,
            ["RelativeIllumination"] = Enumerable.Repeat(1d, _fieldDensity).ToArray(),
            ["ValidRayCounts"] = Enumerable.Repeat(support.ValidRays, _fieldDensity).ToArray(),
            ["SampledPupilNodeCounts"] = Enumerable.Repeat(support.SampledNodes, _fieldDensity).ToArray()
        }, series, [series], new AnalysisPlotOptions(Title: $"Relative Illumination, λ = {wavelength.Micrometers:0.0000} µm",
            XMinimum: 0, XMaximum: 0, YMinimum: 0, YMaximum: 1.05, ShowLegend: false, DottedGrid: true, GridOpacity: .35));
    }

    private static string ScanFieldAxisLabel(Optic optic, string scanDirection)
    {
        var axis = scanDirection.EndsWith('x') ? "X" : "Y";
        return optic.FieldDefinition switch
        {
            FieldDefinitionKind.ObjectHeight => $"{axis} Object Height (mm)",
            FieldDefinitionKind.ParaxialImageHeight => $"{axis} Paraxial Image Height (mm)",
            FieldDefinitionKind.RealImageHeight => $"{axis} Real Image Height (mm)",
            _ => $"{axis} Field Angle (deg)"
        };
    }

    internal static double ProjectedCosineArea(
        Optic optic,
        (double Hx, double Hy) normalizedField,
        double wavelengthMicrometers,
        int rayDensity)
    {
        return IlluminationMetrics.Evaluate(optic, normalizedField, wavelengthMicrometers, rayDensity).ProjectedCosineArea;
    }

    private Wavelength SelectWavelength(Optic optic)
    {
        if (_wavelengthNumber > 0)
        {
            if (_wavelengthNumber > optic.Wavelengths.Count)
                throw new AnalysisDataUnavailableException(Name, "the wavelength number is outside the optical system");
            return optic.Wavelengths[_wavelengthNumber - 1];
        }

        return optic.Wavelengths.FirstOrDefault(item => item.IsPrimary) ?? optic.Wavelengths[0];
    }

    private static int WavelengthNumber(Optic optic, Wavelength wavelength)
    {
        for (var index = 0; index < optic.Wavelengths.Count; index++)
        {
            if (ReferenceEquals(optic.Wavelengths[index], wavelength))
            {
                return index + 1;
            }
        }

        return 1;
    }

    private AnalysisData Status(string message) => AnalysisData.Unavailable(Name, message);
}
