using System.Globalization;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class FftPsfCrossSectionAnalysis : BaseAnalysis
{
    private readonly int _sampling;
    private readonly int? _gridSize;
    private readonly string _row;
    private readonly double _graphScaleMicrometers;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _type;
    private readonly bool _usePolarization;
    private readonly bool _normalize;

    public FftPsfCrossSectionAnalysis(
        Optic optic,
        int sampling = 64,
        int? gridSize = null,
        string row = "中心",
        double graphScaleMicrometers = 0,
        int wavelengthNumber = 0,
        int fieldNumber = 1,
        string type = "X-线性",
        bool usePolarization = false,
        bool normalize = false)
        : base(optic)
    {
        _sampling = Math.Max(2, sampling);
        _gridSize = gridSize;
        _row = row;
        _graphScaleMicrometers = Math.Max(0, graphScaleMicrometers);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(1, fieldNumber);
        _type = type;
        _usePolarization = usePolarization;
        _normalize = normalize;
    }

    public override string Name => "FFT PSF Cross Section";

    internal bool SupportsDensePhysicalPupil => !Optic.ImageSpaceAfocal && !_usePolarization && !_normalize
        && (_row == "中心" || _row.Equals("Center", StringComparison.OrdinalIgnoreCase))
        && (_type.StartsWith("X", StringComparison.OrdinalIgnoreCase) || _type.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
        && !_type.Contains("对数", StringComparison.Ordinal) && !_type.Contains("log", StringComparison.OrdinalIgnoreCase);

    internal AnalysisData GenerateDensePhysicalPupil() => GenerateBoundedProfiles(densePhysicalPupil: true);

    internal bool SupportsStreamedPhysicalPupil => SupportsDensePhysicalPupil && !Optic.RayAimingEnabled
        && Optic.Wavelengths.Count > 0
        && (_wavelengthNumber != 0 || Optic.Wavelengths.Count == 1);

    internal AnalysisData GenerateStreamedPhysicalPupil(AnalysisData domain, long maximumTraceNodes)
    {
        if (domain.PlotSeries.Count != 1 || domain.PlotSeries[0].XUnit != AnalysisAxisUnit.Micrometer)
            throw new AnalysisDataUnavailableException(Name, "streamed Fourier axes require one finite image-height profile");
        var template = domain.PlotSeries[0];
        var wavelengths = Optic.Wavelengths;
        var wave = wavelengths[Math.Clamp(_wavelengthNumber - 1, 0, wavelengths.Count - 1)];
        var fields = SpotAnalysisEngine.DefinedFields(Optic);
        var field = fields.Count == 0 ? (0d, 0d) : fields[Math.Clamp(_fieldNumber - 1, 0, fields.Count - 1)];
        var (values, strehl, fNumber, idealPeak, phase, diagnostics) = DiffractionEngine.ComputeStreamedFocalFftAxis(
            Optic, field, wave, _sampling, template.Points.Select(point => point.X).ToArray(),
            _type.StartsWith("X", StringComparison.OrdinalIgnoreCase), maximumTraceNodes);
        phase.EnforceForCurrentRequest(Name);
        var series = template with { Points = template.Points.Select((point, index) => point with { Y = values[index] }).ToArray() };
        var metadata = new Dictionary<string, object>
        {
            ["Method"] = "FFT",
            ["PupilSampling"] = _sampling,
            ["WorkingFNumber"] = fNumber,
            ["UnaberratedPeakRatio"] = idealPeak,
            ["StrehlRatio"] = strehl,
            ["AxisFourierReadout"] = true,
            ["StreamedFourierPupil"] = diagnostics,
            ["WavelengthNumber"] = _wavelengthNumber,
            ["FieldNumber"] = _fieldNumber,
            ["UsePolarization"] = false,
            ["Normalized"] = false,
            ["UseRayAiming"] = false,
            ["Row"] = _row,
            ["ProfileType"] = _type,
            ["GraphScaleMicrometers"] = _graphScaleMicrometers,
            ["ProfileIdealPeak"] = 1d
        };
        return domain with { Values = metadata, Series = null, SeriesList = [series] };
    }

    public override AnalysisData GenerateData()
    {
        // Retain the coincident-plane profile calibration, which has its own
        // numeric reference. A separated plane train has no focal image scale.
        if (FocalImageDomain.IsCollimatedPlaneTrain(Optic) && !FocalImageDomain.IsCollimatedPlaneAtImage(Optic))
            return FocalImageDomain.NotApplicable(Name, "Focal FFT PSF cross section has no finite image-height scale for parallel image rays.",
                FocalImageDomain.CollimatedPlaneTrain);
        if (!_usePolarization && (_wavelengthNumber != 0 || Optic.Wavelengths.Count == 1))
        {
            var waves = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
            var fields = SpotAnalysisEngine.DefinedFields(Optic);
            var field = fields.Count == 0 ? (0d, 0d) : fields[Math.Clamp(_fieldNumber - 1, 0, fields.Count - 1)];
            if (waves.Length == 1 && FocalImageDomain.CheckFftImageDomain(Name, Optic, field, waves[0],
                    requireSagittalScale: _type.StartsWith("X", StringComparison.OrdinalIgnoreCase)) is { } outsideDomain)
                return outsideDomain;
        }
        if ((_gridSize ?? 2 * _sampling) > AnalysisResourceLimits.MaximumFftGridSize)
            return GenerateBoundedProfiles();
        var source = new PsfAnalysis(
            Optic,
            _sampling,
            _gridSize ?? (_sampling * 2),
            _wavelengthNumber,
            _fieldNumber,
            imageDeltaMicrometers: 0,
            // The profile owns the dB conversion. Preserve linear irradiance
            // through center extraction, ideal-peak scaling and interpolation.
            type: "linear",
            displayAs: "截面",
            usePolarization: _usePolarization,
            normalize: _normalize, zemaxCompatible: true).GenerateIntermediateGrid();
        if (source.Outcome != AnalysisOutcome.Success) return source with { Name = Name };
        var idealPeak = 1d;
        if (!_normalize)
        {
            var ideal = new PsfAnalysis(Optic, _sampling, _gridSize ?? (_sampling * 2),
                _wavelengthNumber, _fieldNumber, type: "linear", displayAs: "heatmap",
                usePolarization: _usePolarization, zemaxCompatible: true, ignoreOpd: true).GenerateIntermediateGrid();
            if (ideal.Outcome != AnalysisOutcome.Success) return ideal with { Name = Name };
            idealPeak = ideal.PlotSeries.SelectMany(series => series.Points)
                .Where(point => point.Value.HasValue).Select(point => point.Value!.Value).Max();
        }
        return PsfProfilePresentation.CreateCrossSectionData(
            Name,
            _usePolarization
                ? "Polarization-weighted scalar FFT PSF 截面（Experimental）"
                : "PSF截面图",
            source,
            _type,
            _row,
            _graphScaleMicrometers,
            interpolateFftProfile: true, idealPeak: idealPeak);
    }

    private AnalysisData GenerateBoundedProfiles(bool densePhysicalPupil = false)
    {
        if (_usePolarization || _normalize || (_row != "中心" && !_row.Equals("Center", StringComparison.OrdinalIgnoreCase)))
            throw new AnalysisDataUnavailableException(Name,
                "large Fourier cross sections currently require scalar, central, non-peak-normalized sampling");
        if (Optic.Wavelengths.Count == 0) return AnalysisData.Unavailable(Name, "No wavelengths");
        var waves = _wavelengthNumber == 0 ? Optic.Wavelengths.ToArray()
            : new[] { Optic.Wavelengths[Math.Clamp(_wavelengthNumber - 1, 0, Optic.Wavelengths.Count - 1)] };
        var fields = SpotAnalysisEngine.DefinedFields(Optic);
        var field = fields.Count == 0 ? (0d, 0d) : fields[Math.Clamp(_fieldNumber - 1, 0, fields.Count - 1)];
        var reference = waves.FirstOrDefault(w => w.IsPrimary) ?? waves[0];
        var ordered = waves.OrderBy(w => w.Nanometers).ToArray();
        var transform = densePhysicalPupil ? DiffractionEngine.DensePupilPaddingFactor * _sampling : _gridSize ?? 2 * _sampling;
        if (2L * transform * waves.Length > AnalysisResourceLimits.MaximumAggregateGridCells)
            throw new ArgumentOutOfRangeException(nameof(_sampling), "Spectral Fourier axes exceed the aggregate readout budget.");
        var results = new List<(Domain.Wavelength Wave, FftAxisProfiles Profile)>();
        var pitch = 0d;
        foreach (var wave in ordered)
        {
            var profile = DiffractionEngine.ComputeFftAxisProfiles(Optic, field, wave, _sampling, transform, reference,
                pitch, densePhysicalPupil: densePhysicalPupil);
            if (pitch == 0) pitch = profile.Spacing;
            results.Add((wave, profile));
        }
        var weighted = waves.Any(w => w.Weight > 0);
        var totalReference = results.Sum(r => (weighted ? r.Wave.Weight : 1) * r.Profile.UnaberratedPeakRatio);
        var center = (transform - 1) / 2;
        var horizontal = Points(false); var vertical = Points(true);
        var unit = results[0].Profile.Unit;
        var source = new AnalysisData(Name, new Dictionary<string, object>
        {
            ["Method"] = "FFT",
            ["PupilSampling"] = _sampling,
            ["GridSize"] = transform,
            ["StoredPupilSize"] = results.Select(r => r.Profile.StoredPupilSize).ToArray(),
            ["WorkingFNumber"] = results.Average(r => r.Profile.WorkingFNumber),
            ["UnaberratedPeakRatio"] = totalReference / results.Sum(r => weighted ? r.Wave.Weight : 1),
            ["AxisFourierReadout"] = true,
            ["StrehlRatio"] = horizontal[center].Y,
            ["PeakStrehlRatio"] = "Not evaluated outside the requested axes",
            ["WavelengthNumber"] = _wavelengthNumber,
            ["FieldNumber"] = _fieldNumber,
            ["UsePolarization"] = false,
            ["Normalized"] = false,
            ["UseRayAiming"] = results.Select(r => r.Profile.UseRayAiming).ToArray(),
            ["StopAimingFallbackUsed"] = results.Any(r => r.Profile.StopAimingFallbackUsed),
            ["ImageSpaceAfocal"] = Optic.ImageSpaceAfocal,
            ["ImageDeltaMicrometers"] = Optic.ImageSpaceAfocal ? 0 : pitch,
            ["ImageDeltaMilliradians"] = Optic.ImageSpaceAfocal ? pitch : 0
        });
        return PsfProfilePresentation.CreateCrossSectionDataFromProfiles(Name, "PSF截面图", source,
            horizontal, vertical, unit, _type, _row, _graphScaleMicrometers, true);

        AnalysisPoint[] Points(bool y) => Enumerable.Range(0, transform).Select(i => new AnalysisPoint(
            (i - center) * pitch,
            results.Sum(r => (weighted ? r.Wave.Weight : 1) * r.Profile.UnaberratedPeakRatio
                * (y ? r.Profile.Vertical[i] : r.Profile.Horizontal[i])) / totalReference)).ToArray();
    }
}

public sealed class FftLineEdgeSpreadAnalysis : BaseAnalysis
{
    private readonly int _sampling;
    private readonly int? _gridSize;
    private readonly string _spread;
    private readonly double _graphScaleMicrometers;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _type;
    private readonly bool _usePolarization;
    private readonly bool _useCoherentPsf;

    public FftLineEdgeSpreadAnalysis(
        Optic optic,
        int sampling = 64,
        int? gridSize = null,
        string spread = "线",
        double graphScaleMicrometers = 0,
        int wavelengthNumber = 0,
        int fieldNumber = 1,
        string type = "X-线性",
        bool usePolarization = false,
        bool useCoherentPsf = false)
        : base(optic)
    {
        _sampling = Math.Max(2, sampling);
        _gridSize = gridSize;
        _spread = spread;
        _graphScaleMicrometers = Math.Max(0, graphScaleMicrometers);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(1, fieldNumber);
        _type = type;
        _usePolarization = usePolarization;
        _useCoherentPsf = useCoherentPsf;
    }

    public override string Name => "FFT Line Edge Spread";

    public override AnalysisData GenerateData()
    {
        var source = new PsfAnalysis(
            Optic,
            _sampling,
            _gridSize ?? (_sampling * 2),
            _wavelengthNumber,
            _fieldNumber,
            imageDeltaMicrometers: 0,
            type: "线性",
            displayAs: "截面",
            usePolarization: _usePolarization,
            normalize: false, zemaxCompatible: true).GenerateIntermediateGrid();
        return PsfProfilePresentation.CreateLineEdgeSpreadData(
            Name,
            source,
            _spread,
            _graphScaleMicrometers,
            _type,
            _useCoherentPsf,
            interpolateFftProfile: true);
    }
}

public sealed class HuygensPsfCrossSectionAnalysis : BaseAnalysis
{
    private readonly int _numRays;
    private readonly int _imageSize;
    private readonly double _pixelPitchMillimeters;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _profileType;
    private readonly bool _usePolarization;
    private readonly bool _useCentroid;

    public HuygensPsfCrossSectionAnalysis(
        Optic optic,
        int numRays = 9,
        int imageSize = 32,
        double pixelPitchMillimeters = 0.005,
        int wavelengthNumber = -1,
        int fieldNumber = 0,
        string profileType = "Both",
        bool usePolarization = false,
        bool useCentroid = false)
        : base(optic)
    {
        _numRays = Math.Max(2, numRays);
        _imageSize = Math.Max(1, imageSize);
        _pixelPitchMillimeters = Math.Max(0, pixelPitchMillimeters);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(1, fieldNumber);
        _profileType = profileType;
        _usePolarization = usePolarization;
        _useCentroid = useCentroid;
    }

    public override string Name => "Huygens PSF Cross Section";

    public AfocalHuygensIntegration AfocalIntegration { get; init; } = AfocalHuygensIntegration.NativeFiniteCell;
    public bool UseCheckedFocusedPupil { get; init; }

    public override AnalysisData GenerateData()
    {
        var source = new HuygensPsfAnalysis(
            Optic,
            _numRays,
            _imageSize,
            _pixelPitchMillimeters,
            wavelengthNumber: _wavelengthNumber,
            fieldNumber: _fieldNumber,
            type: "线性",
            displayAs: "截面",
            usePolarization: _usePolarization,
            normalize: false,
            useCentroid: _useCentroid)
        { AfocalIntegration = AfocalIntegration, UseCheckedFocusedPupil = UseCheckedFocusedPupil }.GenerateData();
        if (source.Outcome == AnalysisOutcome.Success)
            source = AddCrossSectionMetadata(source);
        var extentKey = Optic.ImageSpaceAfocal ? "ImageExtentMilliradians" : "ImageExtentMicrometers";
        var graphScaleMicrometers = source.Values.TryGetValue(extentKey, out var extent)
            ? Convert.ToDouble(extent) / 2
            : 0;
        return PsfProfilePresentation.CreateCrossSectionData(
            Name,
            _usePolarization ? (source.PlotOptions?.Title ?? "惠更斯 PSF") + " 截面图" : "惠更斯 PSF 截面图",
            source,
            _profileType,
            graphScaleMicrometers: graphScaleMicrometers);
    }

    private AnalysisData AddCrossSectionMetadata(AnalysisData source)
    {
        var values = source.Values.ToDictionary();
        var field = Optic.Fields.Count == 0 ? null : Optic.Fields[Math.Clamp(_fieldNumber - 1, 0, Optic.Fields.Count - 1)];
        values["PsfFieldX"] = field?.X ?? 0.0;
        values["PsfFieldY"] = field?.Y ?? 0.0;
        values["PsfFieldUnit"] = Optic.FieldDefinition == FieldDefinitionKind.Angle ? "°" : "mm";

        var wavelength = Optic.Wavelengths.First(wave => wave.Nanometers == (double)values["ReferenceWavelengthNanometers"]);
        if (_wavelengthNumber > 0 || Optic.Wavelengths.Count == 1)
            values["WavelengthRange"] = wavelength.Micrometers.ToString("F4", CultureInfo.InvariantCulture) + " µm";

        var normalizedField = (Hx: (double)values["FieldHx"], Hy: (double)values["FieldHy"]);
        var image = Optic.SurfaceGroup.Items[^1];
        var center = (X: double.NaN, Y: double.NaN);
        try
        {
            if (Optic.ImageSpaceAfocal)
            {
                var chief = AnalysisTrace.FinalSample(Optic, normalizedField.Hx, normalizedField.Hy, 0, 0, wavelength.Micrometers);
                var angles = ImageSpaceAnalysisSupport.DirectionAnglesMilliradians(image, chief.Direction);
                center = (angles.X + (double)values["GeometricCenterOffsetXMilliradians"],
                    angles.Y + (double)values["GeometricCenterOffsetYMilliradians"]);
            }
            else
            {
                var frame = DiffractionEngine.CreateHuygensImageFrame(Optic, normalizedField, wavelength, Optic.RayAimingEnabled);
                var position = image.CoordinateSystem.ToLocalPoint(frame.Center
                    + frame.TangentX * ((double)values["GeometricCenterOffsetXMicrometers"] / 1000)
                    + frame.TangentY * ((double)values["GeometricCenterOffsetYMicrometers"] / 1000));
                center = (position.X, position.Y);
            }
        }
        catch (InvalidOperationException error) when (!SequentialTraceBudgetExceededException.IsBudgetException(error))
        {
            // A PSF with an unavailable geometric reference can still publish its sampled profile.
        }
        values["PsfImageCenterX"] = center.X;
        values["PsfImageCenterY"] = center.Y;
        values["PsfImageCenterUnit"] = Optic.ImageSpaceAfocal ? "mrad" : "mm";
        return source with { Values = values };
    }
}

internal static class PsfProfilePresentation
{
    public static AnalysisData CreateCrossSectionData(
        string name,
        string title,
        AnalysisData source,
        string profileType = "Both",
        string row = "中心",
        double graphScaleMicrometers = 0,
        bool interpolateFftProfile = false,
        double idealPeak = 1)
    {
        if (!TryReadHeatmap(source, out var heatmap))
        {
            return Empty(name, source);
        }

        var horizontal = CenterProfile(heatmap.Points, horizontal: true);
        var vertical = CenterProfile(heatmap.Points, horizontal: false);
        return CreateCrossSectionDataFromProfiles(name, title, source, horizontal, vertical,
            heatmap.XUnit, profileType, row, graphScaleMicrometers, interpolateFftProfile, idealPeak);
    }

    internal static AnalysisData CreateCrossSectionDataFromProfiles(string name, string title, AnalysisData source,
        IReadOnlyList<AnalysisPoint> horizontal, IReadOnlyList<AnalysisPoint> vertical, AnalysisAxisUnit unit,
        string profileType = "Both", string row = "中心", double graphScaleMicrometers = 0,
        bool interpolateFftProfile = false, double idealPeak = 1)
    {
        if (!(idealPeak > 0) || !double.IsFinite(idealPeak))
            throw new AnalysisDataUnavailableException(name, "no finite same-pupil unaberrated peak");
        horizontal = horizontal.Select(point => point with { Y = point.Y / idealPeak }).ToArray();
        vertical = vertical.Select(point => point with { Y = point.Y / idealPeak }).ToArray();
        if (interpolateFftProfile)
        {
            horizontal = InterpolateFftProfile(horizontal, graphScaleMicrometers);
            vertical = InterpolateFftProfile(vertical, graphScaleMicrometers);
        }
        var logarithmic = profileType.Contains("对数", StringComparison.Ordinal)
            || profileType.Contains("log", StringComparison.OrdinalIgnoreCase);
        var series = profileType.StartsWith("X", StringComparison.OrdinalIgnoreCase)
            ? new[]
            {
                CreateProfileSeries(
                    horizontal,
                    "X 截面",
                    0,
                    AnalysisLineStyle.Solid,
                    normalize: false,
                    logarithmic,
                    independentAxisIsX: true)
            }
            : profileType.StartsWith("Y", StringComparison.OrdinalIgnoreCase)
                ? new[]
                {
                    CreateProfileSeries(
                        vertical,
                        "Y 截面",
                        0,
                        AnalysisLineStyle.Solid,
                        normalize: false,
                        logarithmic,
                        independentAxisIsX: false)
                }
                : new[]
                {
                    CreateProfileSeries(
                        horizontal,
                        "X 截面",
                        0,
                        AnalysisLineStyle.Solid,
                        normalize: true,
                        logarithmic: false,
                        independentAxisIsX: true),
                    CreateProfileSeries(
                        vertical,
                        "Y 截面",
                        1,
                        AnalysisLineStyle.Dashed,
                        normalize: true,
                        logarithmic: false,
                        independentAxisIsX: false)
                };
        series = series.Select(item => item with
        {
            XQuantity = unit == AnalysisAxisUnit.Milliradian ? AnalysisAxisQuantity.IncidentAngle : AnalysisAxisQuantity.ImageHeight,
            XUnit = unit,
            XAxisLabel = unit == AnalysisAxisUnit.Milliradian
                ? $"{(item.Name.StartsWith("Y", StringComparison.Ordinal) ? "Y" : "X")}-位置 mrad"
                : item.XAxisLabel
        }).ToArray();
        var values = CopyValues(source, ("Display", "Cross Section")).ToDictionary(
            item => item.Key,
            item => item.Value);
        values["Row"] = row;
        values["ProfileIdealPeak"] = idealPeak;
        if (values.TryGetValue("StrehlRatio", out var strehl))
            values["StrehlRatio"] = Convert.ToDouble(strehl) / idealPeak;
        values["GraphScaleMicrometers"] = unit == AnalysisAxisUnit.Milliradian ? 0 : graphScaleMicrometers;
        values["GraphScaleMilliradians"] = unit == AnalysisAxisUnit.Milliradian ? graphScaleMicrometers : 0;
        values["ProfileType"] = profileType;
        if (interpolateFftProfile && values.ContainsKey("Type")) values["Type"] = profileType;
        double? xMinimum = graphScaleMicrometers > 0 ? -graphScaleMicrometers : null;
        double? xMaximum = graphScaleMicrometers > 0 ? graphScaleMicrometers : null;
        return new AnalysisData(
            name,
            values,
            series[0],
            series,
            new AnalysisPlotOptions(
                Title: title,
                ShowVerticalZeroLine: false,
                XMinimum: xMinimum,
                XMaximum: xMaximum,
                YMinimum: logarithmic ? null : 0,
                YMaximum: logarithmic ? null : 1,
                ShowLegend: series.Length > 1,
                GridOpacity: 0.3,
                LegendBelow: series.Length > 1));
    }

    private static IReadOnlyList<AnalysisPoint> TransformProfile(
        IReadOnlyList<AnalysisPoint> points,
        bool normalize,
        bool logarithmic)
    {
        var transformed = normalize ? Normalize(points) : points;
        if (!logarithmic)
        {
            return transformed;
        }

        return transformed
            .Select(point => new AnalysisPoint(
                point.X,
                10 * Math.Log10(Math.Max(1e-12, point.Y))))
            .ToArray();
    }

    public static AnalysisData CreateLineEdgeSpreadData(
        string name,
        AnalysisData source,
        string spread = "线",
        double graphScaleMicrometers = 0,
        string profileType = "X-线性",
        bool useCoherentPsf = false,
        bool interpolateFftProfile = false)
    {
        if (!TryReadHeatmap(source, out var heatmap))
        {
            return Empty(name, source);
        }

        var lineRunsAlongX = profileType.StartsWith("X", StringComparison.OrdinalIgnoreCase);
        var logarithmic = profileType.Contains("对数", StringComparison.Ordinal)
            || profileType.Contains("log", StringComparison.OrdinalIgnoreCase);
        var lineProfile = LineSpreadProfile(
            heatmap.Points,
            independentAxisIsX: !lineRunsAlongX,
            useCoherentPsf);
        if (interpolateFftProfile) lineProfile = InterpolateFftProfile(lineProfile);
        var linePoints = Normalize(lineProfile);
        var total = linePoints.Sum(point => Math.Max(0, point.Y));
        var cumulative = 0.0;
        var edgePoints = linePoints.Select(point =>
        {
            cumulative += Math.Max(0, point.Y);
            return new AnalysisPoint(point.X, total > 0 ? cumulative / total : 0);
        }).ToArray();
        var edgeSpread = spread.Contains("边缘", StringComparison.Ordinal);
        var selected = edgeSpread ? edgePoints : linePoints;
        if (logarithmic)
        {
            selected = selected
                .Select(point => new AnalysisPoint(
                    point.X,
                    10 * Math.Log10(Math.Max(1e-12, point.Y))))
                .ToArray();
        }

        var functionName = edgeSpread ? "边缘扩散函数" : "线扩散函数";
        var series = new AnalysisSeries(
            $"{(lineRunsAlongX ? "Y" : "X")}-位置 {(heatmap.XUnit == AnalysisAxisUnit.Milliradian ? "mrad" : "µm")}",
            logarithmic ? "相对辐射照度 (dB)" : "相对辐射照度",
            selected,
            Name: functionName,
            ColorIndex: 0,
            LineWidth: 1.8,
            XQuantity: heatmap.XQuantity,
            XUnit: heatmap.XUnit,
            YQuantity: AnalysisAxisQuantity.Irradiance,
            YUnit: logarithmic ? AnalysisAxisUnit.Decibel : AnalysisAxisUnit.Dimensionless);
        var values = CopyValues(source, ("Display", functionName)).ToDictionary(
            item => item.Key,
            item => item.Value);
        values["Spread"] = spread;
        values["GraphScaleMicrometers"] = heatmap.XUnit == AnalysisAxisUnit.Milliradian ? 0 : graphScaleMicrometers;
        values["GraphScaleMilliradians"] = heatmap.XUnit == AnalysisAxisUnit.Milliradian ? graphScaleMicrometers : 0;
        values["ProfileType"] = profileType;
        values["UseCoherentPsf"] = useCoherentPsf;
        double? xMinimum = graphScaleMicrometers > 0 ? -graphScaleMicrometers : null;
        double? xMaximum = graphScaleMicrometers > 0 ? graphScaleMicrometers : null;
        return new AnalysisData(
            name,
            values,
            series,
            new[] { series },
            new AnalysisPlotOptions(
                Title: $"FFT {functionName}",
                XMinimum: xMinimum,
                XMaximum: xMaximum,
                YMinimum: logarithmic ? null : 0,
                YMaximum: logarithmic ? null : 1,
                ShowLegend: false,
                GridOpacity: 0.3,
                LegendBelow: false));
    }

    private static bool TryReadHeatmap(AnalysisData source, out AnalysisSeries heatmap)
    {
        heatmap = source.PlotSeries.FirstOrDefault(series => series.Kind == AnalysisSeriesKind.Heatmap)
            ?? new AnalysisSeries("", "", Array.Empty<AnalysisPoint>());
        return heatmap.Kind == AnalysisSeriesKind.Heatmap && heatmap.Points.Count > 0;
    }

    private static IReadOnlyList<AnalysisPoint> InterpolateFftProfile(IReadOnlyList<AnalysisPoint> points, double graphScale = 0)
    {
        if (points.Count < 3) return points;
        // The heatmap stores (-N/2+1)..N/2. Native FFT profiles use the N
        // independent knots -N/2..(N/2-1), then hold the last knot through the
        // positive plot boundary. Including both Nyquist endpoints changes the
        // right spline boundary and incorrectly wraps the displayed profile.
        var spacing = points[1].X - points[0].X;
        var x = new[] { points[0].X - spacing }.Concat(points.SkipLast(1).Select(p => p.X)).ToArray();
        var y = new[] { points[^1].Y }.Concat(points.SkipLast(1).Select(p => p.Y)).ToArray();
        var count = Math.Max(201, 2 * points.Count + 1);
        var minimum = graphScale > 0 ? -graphScale : x[0];
        var maximum = graphScale > 0 ? graphScale : points[^1].X;
        if (minimum < x[0] - Math.Abs(spacing) * 1e-10 || maximum > points[^1].X + Math.Abs(spacing) * 1e-10)
            throw new AnalysisDataUnavailableException("FFT PSF Cross Section", "the requested physical range exceeds the independent Fourier interval; increase pupil sampling")
            { CanRetryAtHigherSampling = true };
        var coordinates = Enumerable.Range(0, count).Select(i => minimum + (maximum - minimum) * i / (count - 1.0)).ToArray();
        var values = MtfThroughFocusAnalysis.CubicSplineInterpolate(x, y, coordinates.Select(v => Math.Min(v, x[^1])).ToArray());
        return coordinates.Select((v, i) => new AnalysisPoint(v, Math.Max(0, values[i]))).ToArray();
    }

    private static IReadOnlyList<AnalysisPoint> CenterProfile(
        IReadOnlyList<AnalysisPoint> points,
        bool horizontal)
    {
        var centerCoordinate = points
            .Select(point => horizontal ? point.Y : point.X)
            .Distinct()
            .OrderBy(Math.Abs)
            .First();
        var scale = Math.Max(1, Math.Abs(centerCoordinate));
        var tolerance = scale * 1e-9;
        return points
            .Where(point => Math.Abs((horizontal ? point.Y : point.X) - centerCoordinate) <= tolerance)
            .OrderBy(point => horizontal ? point.X : point.Y)
            .Select(point => new AnalysisPoint(
                horizontal ? point.X : point.Y,
                Math.Max(0, point.Value ?? 0)))
            .ToArray();
    }

    private static IReadOnlyList<AnalysisPoint> LineSpreadProfile(
        IReadOnlyList<AnalysisPoint> points,
        bool independentAxisIsX,
        bool useCoherentPsf)
    {
        return points
            .GroupBy(point => independentAxisIsX ? point.X : point.Y)
            .OrderBy(group => group.Key)
            .Select(group => new AnalysisPoint(
                group.Key,
                useCoherentPsf
                    ? Math.Pow(group.Sum(point => Math.Sqrt(Math.Max(0, point.Value ?? 0))), 2)
                    : group.Sum(point => Math.Max(0, point.Value ?? 0))))
            .ToArray();
    }

    private static AnalysisSeries CreateProfileSeries(
        IReadOnlyList<AnalysisPoint> points,
        string name,
        int colorIndex,
        AnalysisLineStyle lineStyle,
        bool normalize,
        bool logarithmic,
        bool independentAxisIsX)
    {
        var axisLabel = independentAxisIsX ? "X-位置 µm" : "Y-位置 µm";
        return new AnalysisSeries(
            axisLabel,
            logarithmic ? "相对辐射照度 (dB)" : "相对辐射照度",
            TransformProfile(points, normalize, logarithmic),
            Name: name,
            LineStyle: lineStyle,
            ColorIndex: colorIndex,
            LineWidth: 1.8,
            XQuantity: AnalysisAxisQuantity.ImageHeight,
            XUnit: AnalysisAxisUnit.Micrometer,
            YQuantity: AnalysisAxisQuantity.Irradiance,
            YUnit: logarithmic ? AnalysisAxisUnit.Decibel : AnalysisAxisUnit.Dimensionless);
    }

    private static IReadOnlyList<AnalysisPoint> Normalize(IReadOnlyList<AnalysisPoint> points)
    {
        var maximum = points.Count == 0 ? 0 : points.Max(point => point.Y);
        return points
            .Select(point => new AnalysisPoint(point.X, maximum > 0 ? point.Y / maximum : 0))
            .ToArray();
    }

    private static IReadOnlyDictionary<string, object> CopyValues(
        AnalysisData source,
        (string Key, object Value) extra)
    {
        var values = source.Values.ToDictionary(item => item.Key, item => item.Value);
        values[extra.Key] = extra.Value;
        return values;
    }

    private static AnalysisData Empty(string name, AnalysisData source)
    {
        return new AnalysisData(
            name,
            source.Values.Count > 0
                ? source.Values
                : new Dictionary<string, object> { ["Status"] = "No PSF data" },
            Outcome: source.Outcome == AnalysisOutcome.Success ? AnalysisOutcome.Unavailable : source.Outcome,
            OutcomeReason: source.OutcomeReason ?? "No PSF data");
    }
}
