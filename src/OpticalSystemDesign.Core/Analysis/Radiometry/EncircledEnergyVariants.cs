using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public enum DiffractionEnergyIntegrationConvention
{
    FftCumulative,
    PsfPixelArea
}

public sealed class DiffractionEncircledEnergyAnalysis : BaseAnalysis
{
    private readonly int _pupilSampling;
    private readonly int _imageSampling;
    private readonly int _numPoints;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _type;
    private readonly string _reference;
    private readonly double _maximumDistanceMicrometers;
    private readonly DiffractionEnergyIntegrationConvention _integrationConvention;

    public DiffractionEncircledEnergyAnalysis(
        Optic optic,
        int pupilSampling = 64,
        int imageSampling = 128,
        int numPoints = 256,
        int wavelengthNumber = 0,
        int fieldNumber = 0,
        string type = "encircled",
        string reference = "centroid",
        double maximumDistanceMicrometers = 0,
        DiffractionEnergyIntegrationConvention integrationConvention = DiffractionEnergyIntegrationConvention.FftCumulative) : base(optic)
    {
        if (!Enum.IsDefined(integrationConvention)) throw new ArgumentOutOfRangeException(nameof(integrationConvention));
        _integrationConvention = integrationConvention;
        if (pupilSampling > DiffractionEngine.MaximumBoundedFourierTransformSize / 2
            || pupilSampling > AnalysisResourceLimits.MaximumFftGridSize / 2
                && (integrationConvention != DiffractionEnergyIntegrationConvention.FftCumulative
                    || (pupilSampling & (pupilSampling - 1)) != 0))
            throw new ArgumentOutOfRangeException(nameof(pupilSampling), "Energy sampling exceeds the shared FFT grid budget.");
        if (imageSampling > AnalysisResourceLimits.MaximumFftGridSize)
            throw new ArgumentOutOfRangeException(nameof(imageSampling), "Energy sampling exceeds the shared FFT grid budget.");
        _pupilSampling = Math.Max(pupilSampling, 8);
        _imageSampling = Math.Max(imageSampling, 16);
        _numPoints = Math.Clamp(numPoints, 2, 2048);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(0, fieldNumber);
        _type = type;
        _reference = reference;
        _maximumDistanceMicrometers = Math.Max(0, maximumDistanceMicrometers);
    }

    public override string Name => "Diffraction Encircled Energy";

    internal long NominalPupilSourceCount => Math.Max(1, AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber).Length)
        * (Math.Max(1, _fieldNumber > 0 ? 1 : SpotAnalysisEngine.DefinedFields(Optic).Count) + (IsRadialEncircledEnergy(_type) ? 1L : 0));

    internal bool SupportsDensePhysicalPupil => Optic.ImageSpaceAfocal && UseFftCumulativeGrid
        && !_type.StartsWith("X", StringComparison.OrdinalIgnoreCase) && !_type.StartsWith("Y", StringComparison.OrdinalIgnoreCase)
        && (_reference.Equals("chief", StringComparison.OrdinalIgnoreCase) || _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase));

    internal AnalysisData GenerateDensePhysicalPupil(AnalysisData domain)
    {
        if (!SupportsDensePhysicalPupil || domain.Values.GetValueOrDefault("MaximumDistanceMilliradians") is not double maximum
            || !(maximum > 0) || !double.IsFinite(maximum))
            return AnalysisData.Unavailable(Name, "Dense angular energy requires a fixed complete angular interval and a scalar radial/square pupil.");
        var fixedDomain = new DiffractionEncircledEnergyAnalysis(Optic, _pupilSampling, _imageSampling, _numPoints,
            _wavelengthNumber, _fieldNumber, _type, _reference, maximum, _integrationConvention);
        var wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        var fields = SpotAnalysisEngine.DefinedFields(Optic);
        var data = fixedDomain.GenerateEnergyData((field, ideal) => DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(
            Optic, fields[field], wavelengths, _pupilSampling, _reference, _type, maximum, ideal,
            densePhysicalPupil: true), _pupilSampling);
        return data with
        {
            Values = new Dictionary<string, object>(data.Values)
            {
                ["Method"] = "Dense physical angular FFT cumulative integration",
                ["DensePhysicalAngularPupil"] = true,
                ["PhysicalPupilSampling"] = _pupilSampling,
                ["PhysicalPupilSamplingConvention"] = "Fixed projected pupil support; distinct from expanded native nominal sampling"
            }
        };
    }

    internal bool SupportsStreamedPhysicalPupil => UseFftCumulativeGrid && !Optic.ImageSpaceAfocal && !Optic.RayAimingEnabled
        && _fieldNumber > 0 && (_wavelengthNumber > 0 || Optic.Wavelengths.Count == 1)
        && _maximumDistanceMicrometers > 0 && double.IsFinite(_maximumDistanceMicrometers) && _numPoints >= 3
        && IsRadialEncircledEnergy(_type)
        && (_reference.Equals("chief", StringComparison.OrdinalIgnoreCase) || _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase));

    internal bool UsesSagittalCentroidSymmetry
    {
        get
        {
            var fields = SpotAnalysisEngine.DefinedFields(Optic);
            return fields.Count > 0 && _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase)
                && DiffractionEngine.HasSagittalEnergySymmetry(Optic, fields[Math.Clamp(_fieldNumber - 1, 0, fields.Count - 1)]);
        }
    }

    internal AnalysisData GenerateStreamedPhysicalPupil(int sampling, long maximumTraceNodes)
    {
        var fields = SpotAnalysisEngine.DefinedFields(Optic);
        var wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        if (!SupportsStreamedPhysicalPupil || fields.Count == 0 || wavelengths.Length != 1)
            return AnalysisData.Unavailable(Name, "Streamed energy requires one scalar focal field and wavelength, a chief or centroid reference, and a positive radius.");
        var field = fields[Math.Clamp(_fieldNumber - 1, 0, fields.Count - 1)];
        var energy = DiffractionEngine.ComputeStreamedFocalFftEnergy(Optic, field, wavelengths[0], sampling,
            _maximumDistanceMicrometers, _numPoints, _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase), maximumTraceNodes);
        energy.Phase.EnforceForCurrentRequest(Name);
        var data = energy.Actual is null ? AnalysisData.Unavailable(Name, "Streamed Fourier pupil phase remains unresolved.")
            : GenerateEnergyData((_, ideal) => ideal ? energy.Ideal : energy.Actual, sampling);
        var values = new Dictionary<string, object>(data.Values)
        {
            ["StreamedFourierPupil"] = energy.Diagnostics,
            ["FourierEnergyCentroidXMicrometers"] = energy.Center.X,
            ["FourierEnergyCentroidYMicrometers"] = energy.Center.Y
        };
        if (energy.UsedSagittalSymmetry) values["FourierEnergyCentroidUsedSagittalSymmetry"] = true;
        return data with { Values = values };
    }

    public override AnalysisData GenerateData() => GenerateEnergyData(CreatePixelGrid);

    // Refinement must measure the same radii, even when the initial request used
    // an automatic maximum. Re-running automatic range selection can shrink the
    // domain and make a partial interval look like a converged result.
    internal AnalysisData GenerateOnFixedDomain(AnalysisData domain)
    {
        var key = Optic.ImageSpaceAfocal ? "MaximumDistanceMilliradians" : "MaximumDistanceMicrometers";
        if (domain.Values.GetValueOrDefault(key) is not double maximum || !double.IsFinite(maximum) || maximum <= 0)
            throw new InvalidOperationException("The original diffraction energy interval is unavailable.");
        return new DiffractionEncircledEnergyAnalysis(Optic, _pupilSampling, _imageSampling, _numPoints,
            _wavelengthNumber, _fieldNumber, _type, _reference, maximum, _integrationConvention).GenerateData();
    }

    private AnalysisData GenerateEnergyData(Func<int, bool, IEnergyImageGrid?> createGrid, int? physicalSampling = null)
    {
        if (FocalImageDomain.IsCollimatedPlaneTrain(Optic))
            return FocalImageDomain.NotApplicable(Name, "Focal FFT energy requires a finite image diffraction scale.",
                FocalImageDomain.CollimatedPlaneTrain);
        var allFields = SpotAnalysisEngine.DefinedFields(Optic);
        if (allFields.Count == 0)
        {
            return EnergyCurveSupport.Empty(Name);
        }

        var fieldIndices = _fieldNumber <= 0
            ? Enumerable.Range(0, allFields.Count).ToArray()
            : new[] { Math.Clamp(_fieldNumber - 1, 0, allFields.Count - 1) };
        if (fieldIndices.Length == 1 && (_wavelengthNumber != 0 || Optic.Wavelengths.Count == 1))
        {
            var waves = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
            if (waves.Length == 1 && FocalImageDomain.CheckFftImageDomain(Name, Optic, allFields[fieldIndices[0]], waves[0]) is { } outsideDomain)
                return outsideDomain;
        }
        if (_pupilSampling > AnalysisResourceLimits.MaximumFftGridSize / 2
            && (long)(fieldIndices.Length + 4) * _pupilSampling > AnalysisResourceLimits.MaximumAggregateGridCells)
            throw new ArgumentOutOfRangeException(nameof(_pupilSampling), "Cumulative spectral/field knots exceed the aggregate grid budget");
        var curves = new List<DiffractionEnergyCurve>(fieldIndices.Length);
        foreach (var fieldIndex in fieldIndices)
        {
            var pixelGrid = createGrid(fieldIndex, false);
            if (pixelGrid is null)
            {
                continue;
            }

            var automaticMaximum = _maximumDistanceMicrometers > 0 ? _maximumDistanceMicrometers
                : PsfPixelEnergyGrid.DefaultMaximumDistance(pixelGrid.RadiusContaining(0.99));
            curves.Add(new DiffractionEnergyCurve(
                fieldIndex,
                allFields[fieldIndex],
                pixelGrid,
                automaticMaximum));
        }

        if (curves.Count == 0)
        {
            return EnergyCurveSupport.Empty(Name);
        }

        var radial = IsRadialEncircledEnergy(_type);
        var idealGrid = radial
            ? createGrid(curves[0].FieldIndex, true)
            : null;
        var automaticDistance = _maximumDistanceMicrometers > 0 ? _maximumDistanceMicrometers : idealGrid is null
            ? curves.Max(curve => curve.AutomaticMaximumDistance)
            : PsfPixelEnergyGrid.DefaultMaximumDistance(idealGrid.RadiusContaining(0.99));
        var maximumDistance = _maximumDistanceMicrometers > 0
            ? _maximumDistanceMicrometers
            : automaticDistance;
        var series = new List<AnalysisSeries>(curves.Count + 1);
        if (idealGrid is not null)
        {
            var ideal = BuildCurve(idealGrid, maximumDistance, physicalSampling.HasValue);
            series.Add(new AnalysisSeries(
                RadiusAxisLabel(),
                "\u5708\u5165\u80fd\u91cf\u5206\u6570",
                ideal,
                Name: "\u884d\u5c04\u6781\u9650",
                ColorIndex: 10,
                LineWidth: 1.25,
                XQuantity: AnalysisAxisQuantity.Radius,
                XUnit: Optic.ImageSpaceAfocal ? AnalysisAxisUnit.Milliradian : AnalysisAxisUnit.Micrometer,
                YQuantity: AnalysisAxisQuantity.EnergyFraction,
                YUnit: AnalysisAxisUnit.Dimensionless));
        }

        foreach (var curve in curves)
        {
            var points = BuildCurve(curve.PixelGrid, maximumDistance, physicalSampling.HasValue);
            series.Add(new AnalysisSeries(
                RadiusAxisLabel(),
                "\u5708\u5165\u80fd\u91cf\u5206\u6570",
                points,
                Name: MtfPresentation.FieldName(curve.FieldIndex + 1),
                ColorIndex: curve.FieldIndex,
                LineWidth: 1.25,
                XQuantity: AnalysisAxisQuantity.Radius,
                XUnit: Optic.ImageSpaceAfocal ? AnalysisAxisUnit.Milliradian : AnalysisAxisUnit.Micrometer,
                YQuantity: AnalysisAxisQuantity.EnergyFraction,
                YUnit: AnalysisAxisUnit.Dimensionless));
        }

        return new AnalysisData(
            Name,
            new Dictionary<string, object>
            {
                ["Method"] = physicalSampling.HasValue ? "Streamed physical FFT cumulative integration"
                    : UseFftCumulativeGrid ? "FFT cumulative distance-bin integration" : "FFT PSF pixel-area integration",
                ["PupilSampling"] = physicalSampling ?? _pupilSampling,
                ["ImageSampling"] = _imageSampling,
                ["EffectiveImageSampling"] = physicalSampling.HasValue
                    ? curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().First().WindowSize
                    : UseFftCumulativeGrid ? 2 * _pupilSampling : _imageSampling,
                ["BoundedFourierSampling"] = curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().Select(g => g.FourierSampling).ToArray(),
                ["BoundedImagePitch"] = curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().Select(g => g.ImagePitch).ToArray(),
                ["DistanceBinWidth"] = curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().Select(g => g.BinWidth).ToArray(),
                ["StoredFourierPupilWidths"] = curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().Select(g => g.StoredPupilWidths).ToArray(),
                ["IlluminatedFourierPupilNodes"] = curves.Select(c => c.PixelGrid).OfType<IBoundedFftEnergyImageGrid>().Select(g => g.IlluminatedPupilNodes).ToArray(),
                ["CumulativeKnotCount"] = UseFftCumulativeGrid && !physicalSampling.HasValue ? _pupilSampling : _numPoints,
                ["WavelengthNumber"] = _wavelengthNumber,
                ["FieldNumber"] = _fieldNumber,
                ["FieldCount"] = curves.Count,
                ["Reference"] = _reference,
                ["Type"] = _type,
                ["MaximumDistanceMicrometers"] = Optic.ImageSpaceAfocal ? 0 : maximumDistance,
                ["MaximumDistanceMilliradians"] = Optic.ImageSpaceAfocal ? maximumDistance : 0,
                ["DiffractionLimit"] = IsRadialEncircledEnergy(_type)
            },
            series.FirstOrDefault(),
            series,
            new AnalysisPlotOptions(
                Title: "FFT \u884d\u5c04\u5708\u5165\u80fd\u91cf",
                XMinimum: 0,
                XMaximum: maximumDistance,
                YMinimum: 0,
                YMaximum: 1,
                ShowLegend: true,
                HideTopAndRightAxes: true,
                GridOpacity: 0.25,
                LegendBelow: true));
    }

    private string RadiusAxisLabel()
    {
        if (_type.StartsWith("X", StringComparison.OrdinalIgnoreCase))
        {
            return "X \u65b9\u5411\u8ddd\u79bb";
        }

        if (_type.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
        {
            return "Y \u65b9\u5411\u8ddd\u79bb";
        }

        if (_type.Contains("square", StringComparison.OrdinalIgnoreCase))
        {
            return _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase)
                ? "\u534a\u8fb9\u957f\uff08\u4ece\u8d28\u5fc3\u8d77\uff09" : "\u534a\u8fb9\u957f";
        }

        return _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase)
            ? "\u534a\u5f84\uff08\u4ece\u8d28\u5fc3\u8d77\uff09"
            : "\u534a\u5f84";
    }

    private static bool IsRadialEncircledEnergy(string type)
    {
        return !type.StartsWith("X", StringComparison.OrdinalIgnoreCase)
            && !type.StartsWith("Y", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("square", StringComparison.OrdinalIgnoreCase);
    }

    private bool UseFftCumulativeGrid => _integrationConvention == DiffractionEnergyIntegrationConvention.FftCumulative
        && _pupilSampling >= 32
        && (_pupilSampling & (_pupilSampling - 1)) == 0;

    private IEnergyImageGrid? CreatePixelGrid(int fieldIndex, bool ignoreOpd)
    {
        if (UseFftCumulativeGrid) return CreateFftCumulativeGrid(fieldIndex, ignoreOpd);
        var source = new PsfAnalysis(
            Optic,
            _pupilSampling,
            _imageSampling,
            _wavelengthNumber,
            fieldIndex + 1,
            type: "linear",
            displayAs: "heatmap",
            zemaxCompatible: true,
            ignoreOpd: ignoreOpd).GenerateIntermediateGrid();
        var heatmap = source.PlotSeries.FirstOrDefault(
            series => series.Kind == AnalysisSeriesKind.Heatmap);
        if (heatmap is null || heatmap.Points.Count == 0)
        {
            return null;
        }

        var samples = SelectFftWindowSamples(heatmap.Points, _pupilSampling, _imageSampling);
        if (samples.Length == 0 || samples.All(sample => sample.Weight == 0))
        {
            return null;
        }

        var center = string.Equals(_reference, "centroid", StringComparison.OrdinalIgnoreCase)
            ? EnergyCurveSupport.Centroid(samples)
            : (X: 0.0, Y: 0.0);
        if (string.Equals(_reference, "vertex", StringComparison.OrdinalIgnoreCase))
        {
            var wavelengths = _wavelengthNumber > 0
                ? new[] { Optic.Wavelengths[Math.Clamp(_wavelengthNumber - 1, 0, Optic.Wavelengths.Count - 1)] }
                : Optic.Wavelengths.ToArray();
            var referenceIndex = Array.FindIndex(wavelengths, wave => wave.IsPrimary);
            if (referenceIndex < 0) referenceIndex = 0;
            var waveNumber = Optic.Wavelengths.ToList().IndexOf(wavelengths[referenceIndex]) + 1;
            var aiming = ((bool[])source.Values["UseRayAiming"])[referenceIndex];
            var field = SpotAnalysisEngine.DefinedFields(Optic)[fieldIndex];
            // RayBundleMetrics returns image-local coordinates, independent of
            // rigid world translations. FFT heatmap coordinates are chief-relative.
            var chief = RayBundleMetrics.Trace(Optic, Optic.SurfaceGroup.Items[^1].Number,
                waveNumber, field.Hx, field.Hy, [new PupilSample(0, 0, 1)],
                requireUnvignetted: true, includeSurfaceTransmission: false, aimAtStop: aiming)[0];
            var coordinate = Optic.ImageSpaceAfocal
                ? ImageSpaceAnalysisSupport.DirectionAnglesMilliradians(Optic.SurfaceGroup.Items[^1], chief.Direction)
                : (X: chief.Position.X * 1000, Y: chief.Position.Y * 1000);
            center = (-coordinate.X, -coordinate.Y);
        }
        return new PsfPixelEnergyGrid(samples, center, _type);
    }

    private IEnergyImageGrid? CreateFftCumulativeGrid(int fieldIndex, bool ignoreOpd)
    {
        IReadOnlyList<Wavelength> wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        if (wavelengths.Count == 0) return null;
        var field = SpotAnalysisEngine.DefinedFields(Optic)[fieldIndex];
        if (_pupilSampling > AnalysisResourceLimits.MaximumFftGridSize / 2)
        {
            if (wavelengths.Count != 1 || Optic.ImageSpaceAfocal)
                return DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(Optic, field, wavelengths, _pupilSampling,
                    _reference, _type, _maximumDistanceMicrometers, ignoreOpd);
            return DiffractionEngine.ComputeBoundedCumulativeEnergyKnots(Optic, field, wavelengths[0], _pupilSampling,
                _reference, _type, _maximumDistanceMicrometers, ignoreOpd);
        }
        var reference = Optic.Wavelengths.FirstOrDefault(w => w.IsPrimary) ?? Optic.Wavelengths[0];
        var size = 2 * _pupilSampling;
        var results = DiffractionEngine.ComputeFftCumulativeEnergySpectrum(
            Optic, field, wavelengths, _pupilSampling, ignoreOpd);
        foreach (var item in results) item.Result.PupilPhaseSampling?.EnforceForCurrentRequest(Name);
        var pitch = results[0].Result.SampleSpacingMicrometers;
        var weightScale = wavelengths.Max(w => w.Weight);
        // FFT PSF display values use the monochromatic ideal peak. Convert
        // those values to a common spectral irradiance before integration.
        var waveScale = wavelengths.Min(w => w.Micrometers);
        var weights = wavelengths.Select(w => (weightScale > 0 ? Math.Max(0, w.Weight) / weightScale : 1)
            * Math.Pow(waveScale / w.Micrometers, 2)).ToArray();
        var totalWeight = weights.Sum();
        var samples = new EnergySample[checked(size * size)];
        for (var row = 0; row < size; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var sourceRow = (row + 1) % size;
            for (var column = 0; column < size; column++)
            {
                var sourceColumn = (column + 1) % size;
                var power = 0d;
                // Preserve spectral addition order without per-pixel LINQ
                // enumerators, indexed selectors and captured closures.
                for (var waveIndex = 0; waveIndex < results.Length; waveIndex++)
                    power += weights[waveIndex] * results[waveIndex].Result.Values[sourceRow, sourceColumn];
                samples[row * size + column] = new EnergySample((column - size / 2d + 1) * pitch,
                    (row - size / 2d + 1) * pitch, power / totalWeight);
            }
        }
        if (samples.All(s => s.Weight == 0)) return null;
        var center = _reference.Equals("centroid", StringComparison.OrdinalIgnoreCase)
            ? EnergyCurveSupport.Centroid(samples) : (X: 0d, Y: 0d);
        if (_reference.Equals("vertex", StringComparison.OrdinalIgnoreCase))
        {
            var index = Array.FindIndex(results, r => r.Wavelength == reference);
            var waveNumber = Optic.Wavelengths.ToList().IndexOf(reference) + 1;
            var chief = RayBundleMetrics.Trace(Optic, Optic.SurfaceGroup.Items[^1].Number,
                waveNumber, field.Hx, field.Hy, [new PupilSample(0, 0, 1)],
                requireUnvignetted: true, includeSurfaceTransmission: false,
                aimAtStop: results[Math.Max(0, index)].Result.UseRayAiming)[0];
            var coordinate = Optic.ImageSpaceAfocal
                ? ImageSpaceAnalysisSupport.DirectionAnglesMilliradians(Optic.SurfaceGroup.Items[^1], chief.Direction)
                : (X: chief.Position.X * 1000, Y: chief.Position.Y * 1000);
            center = (-coordinate.X, -coordinate.Y);
        }
        return new FftCumulativeEnergyGrid(samples, center, _type);
    }

    private IReadOnlyList<AnalysisPoint> BuildCurve(
        IEnergyImageGrid pixelGrid,
        double maximumDistance, bool directPhysicalKnots)
    {
        if (UseFftCumulativeGrid && !directPhysicalKnots)
        {
            var axis = Enumerable.Range(0, _pupilSampling).Select(i => maximumDistance * i / (_pupilSampling - 1d)).ToArray();
            var energy = axis.Select(pixelGrid.Fraction).ToArray();
            // The native plot anchors the origin and its first interval using
            // the dimensional small-region limit (area or one-dimensional slit).
            energy[0] = 0;
            energy[1] = energy[2] / (_type.StartsWith("X", StringComparison.OrdinalIgnoreCase)
                || _type.StartsWith("Y", StringComparison.OrdinalIgnoreCase) ? 2 : 4);
            var x = Enumerable.Range(0, _numPoints).Select(i => maximumDistance * i / (_numPoints - 1d)).ToArray();
            var values = MtfThroughFocusAnalysis.CubicSplineInterpolate(axis, energy, x);
            var previous = 0d;
            return x.Select((r, i) => new AnalysisPoint(r, previous = Math.Clamp(Math.Max(previous, values[i]), 0, 1))).ToArray();
        }
        return Enumerable.Range(0, _numPoints)
            .Select(index =>
            {
                var distance = maximumDistance * index / (_numPoints - 1.0);
                return new AnalysisPoint(distance, pixelGrid.Fraction(distance));
            })
            .ToArray();
    }

    private static IReadOnlyList<AnalysisPoint> CentralFftWindow(
        IReadOnlyList<AnalysisPoint> points,
        int pupilSampling,
        int imageSampling)
    {
        var xCoordinates = points.Select(point => point.X).Distinct().Order().ToArray();
        var yCoordinates = points.Select(point => point.Y).Distinct().Order().ToArray();
        var xCount = Math.Min(Math.Min(pupilSampling, imageSampling), xCoordinates.Length);
        var yCount = Math.Min(Math.Min(pupilSampling, imageSampling), yCoordinates.Length);
        var xStart = (xCoordinates.Length - xCount) / 2;
        var yStart = (yCoordinates.Length - yCount) / 2;
        var xSelected = xCoordinates.Skip(xStart).Take(xCount).ToHashSet();
        var ySelected = yCoordinates.Skip(yStart).Take(yCount).ToHashSet();
        return points
            .Where(point => xSelected.Contains(point.X) && ySelected.Contains(point.Y))
            .ToArray();
    }

    internal static EnergySample[] SelectFftWindowSamples(
        IReadOnlyList<AnalysisPoint> points, int pupilSampling, int imageSampling)
    {
        var window = CentralFftWindow(points, pupilSampling, imageSampling);
        if (window.Any(point => point.Value is not { } value || !double.IsFinite(value) || value < 0))
            throw new InvalidOperationException("FFT PSF 像素必须具有有限非负强度，不能通过丢弃无效像素生成能量曲线。");
        // A black pixel contributes no energy, but still defines the physical
        // pitch. Filter weights only after PsfPixelEnergyGrid has measured it.
        return window.Select(point => new EnergySample(point.X, point.Y, point.Value!.Value)).ToArray();
    }

    internal static double IdealAiryEncircledEnergy(
        double radiusMicrometers,
        double wavelengthMicrometers,
        double fNumber)
    {
        if (radiusMicrometers <= 0 || wavelengthMicrometers <= 0 || fNumber <= 0)
        {
            return 0;
        }

        var argument = Math.PI * radiusMicrometers / (wavelengthMicrometers * fNumber);
        var j0 = BesselJ0(argument);
        var j1 = BesselJ1(argument);
        return Math.Clamp(1 - (j0 * j0) - (j1 * j1), 0, 1);
    }

    private static double BesselJ0(double value)
    {
        var x = Math.Abs(value);
        if (x < 8)
        {
            var y = x * x;
            var numerator = 57568490574.0 + (y * (-13362590354.0
                + (y * (651619640.7 + (y * (-11214424.18
                + (y * (77392.33017 + (y * -184.9052456)))))))));
            var denominator = 57568490411.0 + (y * (1029532985.0
                + (y * (9494680.718 + (y * (59272.64853
                + (y * (267.8532712 + y))))))));
            return numerator / denominator;
        }

        var z = 8 / x;
        var yLarge = z * z;
        var phase = x - 0.785398164;
        var first = 1 + (yLarge * (-0.001098628627
            + (yLarge * (0.00002734510407
            + (yLarge * (-0.000002073370639
            + (yLarge * 0.0000002093887211)))))));
        var second = -0.01562499995 + (yLarge * (0.0001430488765
            + (yLarge * (-0.000006911147651
            + (yLarge * (0.0000007621095161
            - (yLarge * 0.0000000934945152)))))));
        return Math.Sqrt(0.636619772 / x)
            * ((Math.Cos(phase) * first) - (z * Math.Sin(phase) * second));
    }

    private static double BesselJ1(double value)
    {
        var x = Math.Abs(value);
        double result;
        if (x < 8)
        {
            var y = x * x;
            var numerator = x * (72362614232.0 + (y * (-7895059235.0
                + (y * (242396853.1 + (y * (-2972611.439
                + (y * (15704.48260 + (y * -30.16036606))))))))));
            var denominator = 144725228442.0 + (y * (2300535178.0
                + (y * (18583304.74 + (y * (99447.43394
                + (y * (376.9991397 + y))))))));
            result = numerator / denominator;
        }
        else
        {
            var z = 8 / x;
            var yLarge = z * z;
            var phase = x - 2.356194491;
            var first = 1 + (yLarge * (0.00183105
                + (yLarge * (-0.00003516396496
                + (yLarge * (0.000002457520174
                + (yLarge * -0.000000240337019)))))));
            var second = 0.04687499995 + (yLarge * (-0.0002002690873
                + (yLarge * (0.000008449199096
                + (yLarge * (-0.00000088228987
                + (yLarge * 0.000000105787412)))))));
            result = Math.Sqrt(0.636619772 / x)
                * ((Math.Cos(phase) * first) - (z * Math.Sin(phase) * second));
        }

        return value < 0 ? -result : result;
    }

    private sealed record DiffractionEnergyCurve(
        int FieldIndex,
        (double Hx, double Hy) Field,
        IEnergyImageGrid PixelGrid,
        double AutomaticMaximumDistance);
}

internal sealed class PsfPixelEnergyGrid : IEnergyImageGrid
{
    private readonly Pixel[] _pixels;
    private readonly string _type;
    private readonly double _totalWeight;
    private readonly double _maximumRadius;

    public PsfPixelEnergyGrid(
        IReadOnlyList<EnergySample> samples,
        (double X, double Y) center,
        string type)
    {
        var pitchX = GridPitch(samples.Select(sample => sample.X));
        var pitchY = GridPitch(samples.Select(sample => sample.Y));
        var halfX = pitchX / 2;
        var halfY = pitchY / 2;
        _type = type;
        _pixels = samples
            .Where(sample => sample.Weight > 0 && double.IsFinite(sample.Weight))
            .Select(sample => new Pixel(
                sample.X - center.X - halfX,
                sample.X - center.X + halfX,
                sample.Y - center.Y - halfY,
                sample.Y - center.Y + halfY,
                sample.Weight))
            .ToArray();
        _totalWeight = _pixels.Sum(pixel => pixel.Weight);
        _maximumRadius = _pixels.Length == 0
            ? 0
            : _pixels.Max(pixel => MaximumDistance(pixel, type));
    }

    public double Fraction(double distance)
    {
        if (distance <= 0 || _totalWeight <= 0)
        {
            return 0;
        }

        if (distance >= _maximumRadius)
        {
            return 1;
        }

        var enclosed = 0.0;
        foreach (var pixel in _pixels)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            enclosed += pixel.Weight * AreaFraction(pixel, distance, _type);
        }

        return Math.Clamp(enclosed / _totalWeight, 0, 1);
    }

    public double RadiusContaining(double fraction)
    {
        if (_maximumRadius <= 0 || _totalWeight <= 0)
        {
            return 0;
        }

        var target = Math.Clamp(fraction, 0, 1);
        var lower = 0.0;
        var upper = _maximumRadius;
        for (var iteration = 0; iteration < 48; iteration++)
        {
            var middle = (lower + upper) / 2;
            if (Fraction(middle) < target)
            {
                lower = middle;
            }
            else
            {
                upper = middle;
            }
        }

        return upper;
    }

    public static double DefaultMaximumDistance(double requiredDistance)
    {
        if (!double.IsFinite(requiredDistance) || requiredDistance <= 0)
        {
            return 1e-9;
        }

        var exponent = Math.Floor(Math.Log10(requiredDistance));
        var scale = Math.Pow(10, exponent);
        var normalized = requiredDistance / scale;
        var nice = normalized <= 1 + 1e-12
            ? 1
            : normalized <= 2 + 1e-12
                ? 2
                : normalized <= 5 + 1e-12
                    ? 5
                    : 10;
        return nice * scale;
    }

    private static double AreaFraction(Pixel pixel, double distance, string type)
    {
        if (type.StartsWith("X", StringComparison.OrdinalIgnoreCase))
        {
            return Overlap(pixel.XMinimum, pixel.XMaximum, -distance, distance)
                / (pixel.XMaximum - pixel.XMinimum);
        }

        if (type.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
        {
            return Overlap(pixel.YMinimum, pixel.YMaximum, -distance, distance)
                / (pixel.YMaximum - pixel.YMinimum);
        }

        if (type.Contains("square", StringComparison.OrdinalIgnoreCase))
        {
            var xFraction = Overlap(pixel.XMinimum, pixel.XMaximum, -distance, distance)
                / (pixel.XMaximum - pixel.XMinimum);
            var yFraction = Overlap(pixel.YMinimum, pixel.YMaximum, -distance, distance)
                / (pixel.YMaximum - pixel.YMinimum);
            return xFraction * yFraction;
        }

        var minimum = MinimumRadialDistance(pixel);
        if (minimum >= distance)
        {
            return 0;
        }

        var maximum = MaximumRadialDistance(pixel);
        if (maximum <= distance)
        {
            return 1;
        }

        return CircleRectangleAreaFraction(pixel, distance);
    }

    private static double CircleRectangleAreaFraction(Pixel pixel, double radius)
    {
        // Normalize before integration so r² never overflows. Split where the
        // circle crosses either horizontal pixel boundary; each interval then
        // has an exact constant +/- sqrt(1-x²) vertical-overlap expression.
        var left = Math.Max(-1, pixel.XMinimum / radius);
        var right = Math.Min(1, pixel.XMaximum / radius);
        if (right <= left) return 0;
        var bottom = Math.Max(-1, pixel.YMinimum / radius);
        var top = Math.Min(1, pixel.YMaximum / radius);
        if (top <= bottom) return 0;
        var cuts = new List<double> { left, right };
        foreach (var y in new[] { bottom, top })
        {
            var x = Math.Sqrt(Math.Max(0, (1 - y) * (1 + y)));
            if (-x > left && -x < right) cuts.Add(-x);
            if (x > left && x < right) cuts.Add(x);
        }
        cuts.Sort(); var area = 0.0;
        for (var i = 1; i < cuts.Count; i++)
        {
            var a = cuts[i - 1]; var b = cuts[i]; var middle = (a + b) / 2;
            var height = Math.Sqrt(Math.Max(0, (1 - middle) * (1 + middle)));
            if (Math.Min(top, height) <= Math.Max(bottom, -height)) continue;
            var upperArc = height < top; var lowerArc = -height > bottom;
            var constant = (upperArc ? 0 : top) - (lowerArc ? 0 : bottom);
            area += constant * (b - a) + ((upperArc ? 1 : 0) + (lowerArc ? 1 : 0)) * CirclePrimitiveDifference(a, b);
        }
        var pixelArea = ((pixel.XMaximum - pixel.XMinimum) / radius) * ((pixel.YMaximum - pixel.YMinimum) / radius);
        return Math.Clamp(area / pixelArea, 0, 1);
    }

    private static double CirclePrimitiveDifference(double a, double b)
    {
        var first = Math.Asin(a); var second = Math.Asin(b); var delta = second - first;
        // Integral of sqrt(1-x²). Avoid subtracting nearly equal primitives,
        // and avoid delta - sin(delta) cancellation near a circle endpoint.
        var d2 = delta * delta;
        var deltaMinusSine = Math.Abs(delta) < .01
            ? delta * d2 * (1.0 / 6 - d2 / 120 + d2 * d2 / 5040)
            : delta - Math.Sin(delta);
        var cosine = Math.Cos((first + second) / 2);
        return .5 * deltaMinusSine + cosine * cosine * Math.Sin(delta);
    }

    private static double Overlap(double firstMinimum, double firstMaximum, double secondMinimum, double secondMaximum)
    {
        return Math.Max(0, Math.Min(firstMaximum, secondMaximum) - Math.Max(firstMinimum, secondMinimum));
    }

    private static double MinimumRadialDistance(Pixel pixel)
    {
        var x = pixel.XMinimum > 0
            ? pixel.XMinimum
            : pixel.XMaximum < 0 ? -pixel.XMaximum : 0;
        var y = pixel.YMinimum > 0
            ? pixel.YMinimum
            : pixel.YMaximum < 0 ? -pixel.YMaximum : 0;
        return double.Hypot(x, y);
    }

    private static double MaximumRadialDistance(Pixel pixel)
    {
        var x = Math.Max(Math.Abs(pixel.XMinimum), Math.Abs(pixel.XMaximum));
        var y = Math.Max(Math.Abs(pixel.YMinimum), Math.Abs(pixel.YMaximum));
        return double.Hypot(x, y);
    }

    private static double MaximumDistance(Pixel pixel, string type)
    {
        if (type.StartsWith("X", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Max(Math.Abs(pixel.XMinimum), Math.Abs(pixel.XMaximum));
        }

        if (type.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Max(Math.Abs(pixel.YMinimum), Math.Abs(pixel.YMaximum));
        }

        if (type.Contains("square", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Max(
                Math.Max(Math.Abs(pixel.XMinimum), Math.Abs(pixel.XMaximum)),
                Math.Max(Math.Abs(pixel.YMinimum), Math.Abs(pixel.YMaximum)));
        }

        return MaximumRadialDistance(pixel);
    }

    private static double GridPitch(IEnumerable<double> coordinates)
    {
        var sorted = coordinates.Distinct().Order().ToArray();
        var minimum = Enumerable.Range(1, sorted.Length - 1)
            .Select(index => sorted[index] - sorted[index - 1])
            .Where(delta => delta > 1e-12 && double.IsFinite(delta))
            .DefaultIfEmpty(1)
            .Min();
        return minimum;
    }

    private sealed record Pixel(
        double XMinimum,
        double XMaximum,
        double YMinimum,
        double YMaximum,
        double Weight);
}

public sealed class GeometricLineEdgeSpreadAnalysis : BaseAnalysis
{
    private readonly int _pupilSampling;
    private readonly int _numPoints;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _orientation;
    private readonly string _display;
    private readonly double _maximumRadiusMicrometers;

    public GeometricLineEdgeSpreadAnalysis(
        Optic optic,
        int pupilSampling = 32,
        int numPoints = 257,
        int wavelengthNumber = 0,
        int fieldNumber = 1,
        string orientation = "X",
        string display = "line and edge",
        double maximumRadiusMicrometers = 0) : base(optic)
    {
        _pupilSampling = Math.Clamp(pupilSampling, 3, 256);
        _numPoints = Math.Clamp(numPoints, 33, 2049);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(1, fieldNumber);
        _orientation = orientation;
        _display = display;
        _maximumRadiusMicrometers = Math.Max(0, maximumRadiusMicrometers);
    }

    public override string Name => "Geometric Line Edge Spread";

    public override AnalysisData GenerateData()
    {
        IReadOnlyList<Wavelength> wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        var field = EnergyCurveSupport.SelectedField(Optic, _fieldNumber);
        if (wavelengths.Count == 0)
        {
            return EnergyCurveSupport.Empty(Name);
        }

        var result = SpotAnalysisEngine.Generate(
            Optic,
            new[] { field },
            wavelengths,
            _pupilSampling,
            "uniform-intervals",
            reference: "chief", aimAtStop: Optic.RayAimingEnabled, includeSurfaceTransmission: false);
        var angular = Optic.ImageSpaceAfocal;
        var coordinateScale = angular ? 1 : 1000;
        var coordinateUnit = angular ? "mrad" : "µm";
        var useXLine = _orientation.StartsWith("X", StringComparison.OrdinalIgnoreCase);
        var samples = result.Fields
            .SelectMany(item => item.Wavelengths)
            .SelectMany(wavelength => wavelength.Rays.Select(ray => (
                Coordinate: coordinateScale * (useXLine ? ray.Y : ray.X),
                Weight: ray.Intensity * EnergyCurveSupport.WavelengthWeight(wavelength.Wavelength))))
            .Where(sample => double.IsFinite(sample.Coordinate) && sample.Weight > 0)
            .ToArray();
        var automaticRadius = samples.Select(sample => Math.Abs(sample.Coordinate))
            .DefaultIfEmpty(1)
            .Max() * 1.05;
        var radius = _maximumRadiusMicrometers > 0
            ? _maximumRadiusMicrometers
            : Math.Max(1e-9, automaticRadius);
        var histogram = new double[_numPoints];
        var step = 2 * radius / (_numPoints - 1.0);
        var binWidth = 2 * radius / _numPoints;
        foreach (var sample in samples)
        {
            var index = (int)Math.Floor(sample.Coordinate / binWidth + (_numPoints - 1) / 2d + 0.5);
            if (index >= 0 && index < histogram.Length)
            {
                histogram[index] += sample.Weight;
            }
        }

        var peak = histogram.DefaultIfEmpty(0).Max();
        var total = histogram.Sum();
        var cumulative = 0.0;
        var linePoints = new AnalysisPoint[_numPoints];
        var edgePoints = new AnalysisPoint[_numPoints];
        for (var index = 0; index < _numPoints; index++)
        {
            var coordinate = -radius + (step * index);
            cumulative += histogram[index];
            linePoints[index] = new AnalysisPoint(
                coordinate,
                peak > 0 ? histogram[index] / peak : 0);
            edgePoints[index] = new AnalysisPoint(
                coordinate,
                total > 0 ? (cumulative - histogram[index] / 2) / total : 0);
        }

        var series = new List<AnalysisSeries>();
        if (!_display.Equals("edge", StringComparison.OrdinalIgnoreCase))
        {
            series.Add(new AnalysisSeries(
                $"{(useXLine ? "Y" : "X")} Position ({coordinateUnit})",
                "Relative Intensity",
                linePoints,
                Name: "Line Spread",
                ColorIndex: 0,
                XQuantity: angular ? AnalysisAxisQuantity.Angle : AnalysisAxisQuantity.ImageHeight,
                XUnit: angular ? AnalysisAxisUnit.Milliradian : AnalysisAxisUnit.Micrometer,
                YQuantity: AnalysisAxisQuantity.Irradiance,
                YUnit: AnalysisAxisUnit.Dimensionless));
        }

        if (!_display.Equals("line", StringComparison.OrdinalIgnoreCase))
        {
            series.Add(new AnalysisSeries(
                $"{(useXLine ? "Y" : "X")} Position ({coordinateUnit})",
                "Relative Response",
                edgePoints,
                Name: "Edge Spread",
                LineStyle: AnalysisLineStyle.Dashed,
                ColorIndex: 1,
                XQuantity: angular ? AnalysisAxisQuantity.Angle : AnalysisAxisQuantity.ImageHeight,
                XUnit: angular ? AnalysisAxisUnit.Milliradian : AnalysisAxisUnit.Micrometer,
                YQuantity: AnalysisAxisQuantity.Irradiance,
                YUnit: AnalysisAxisUnit.Dimensionless));
        }

        return new AnalysisData(
            Name,
            new Dictionary<string, object>
            {
                ["Method"] = "Geometric ray histogram",
                ["PupilSampling"] = _pupilSampling,
                ["WavelengthNumber"] = _wavelengthNumber,
                ["FieldNumber"] = _fieldNumber,
                ["Orientation"] = _orientation,
                ["Display"] = _display,
                [angular ? "MaximumRadiusMilliradians" : "MaximumRadiusMicrometers"] = radius,
                [angular ? "HistogramBinWidthMilliradians" : "HistogramBinWidthMicrometers"] = binWidth,
                [angular ? "DisplayCoordinateStepMilliradians" : "DisplayCoordinateStepMicrometers"] = step,
                ["ImageSpaceAfocal"] = angular,
                ["CoordinateUnit"] = coordinateUnit,
                ["PupilGridConvention"] = "N intervals, N+1 axis nodes, inclusive disk boundary",
                ["EdgeIntegration"] = "Cumulative histogram through the center of each bin",
                ["RayCount"] = result.RayCount,
                ["VignettedRayCount"] = result.VignettedRayCount
            },
            series.FirstOrDefault(),
            series,
            new AnalysisPlotOptions(
                Title: "Geometric Line/Edge Spread",
                XMinimum: -radius,
                XMaximum: radius,
                YMinimum: 0,
                YMaximum: 1,
                ShowLegend: series.Count > 1,
                HideTopAndRightAxes: true,
                LegendBelow: series.Count > 1));
    }
}

public sealed partial class ExtendedSourceEncircledEnergyAnalysis : BaseAnalysis
{
    public bool ZemaxCompatibleOutput { get; init; }
    private readonly double _fieldSize;
    private readonly int _sourceSampling;
    private readonly int _numRays;
    private readonly int _numPoints;
    private readonly int _wavelengthNumber;
    private readonly int _fieldNumber;
    private readonly string _type;
    private readonly string _reference;
    private readonly double _maximumDistanceMicrometers;
    private readonly ExtendedSourceImage? _sourceImage;
    private readonly string _sourceName;

    public ExtendedSourceEncircledEnergyAnalysis(
        Optic optic,
        double fieldSize = 0,
        int sourceSampling = 5,
        int numRays = 5000,
        int numPoints = 256,
        int wavelengthNumber = 0,
        int fieldNumber = 1,
        string type = "encircled",
        string reference = "centroid",
        double maximumDistanceMicrometers = 0,
        ExtendedSourceImage? sourceImage = null,
        string sourceName = "uniform square") : base(optic)
    {
        _fieldSize = Math.Max(0, fieldSize);
        _sourceSampling = Math.Clamp(sourceSampling, 1, 21);
        _numRays = Math.Clamp(numRays, 100, 2_000_000);
        _numPoints = Math.Clamp(numPoints, 2, 2048);
        _wavelengthNumber = Math.Max(0, wavelengthNumber);
        _fieldNumber = Math.Max(1, fieldNumber);
        _type = type;
        _reference = reference;
        _maximumDistanceMicrometers = Math.Max(0, maximumDistanceMicrometers);
        _sourceImage = sourceImage;
        _sourceName = sourceName;
    }

    public override string Name => "Extended Source Encircled Energy";

    /// <summary>Uses the same emitting areas and ray transport as the analysis, without plot-bin interpolation.</summary>
    public GeometricEnergyDistribution GenerateMetricDistribution(EnergyRegion region)
    {
        if (Optic.ImageSpaceAfocal)
            throw new NotSupportedException("Extended-source merit distances currently require focal image space.");
        if (!Enum.IsDefined(region) || _fieldNumber > Optic.Fields.Count || _wavelengthNumber > Optic.Wavelengths.Count)
            throw new ArgumentOutOfRangeException(nameof(region), "Invalid extended-source field, wavelength or region.");
        IReadOnlyList<Wavelength> wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        if (wavelengths.Count == 0) throw new InvalidOperationException("No wavelengths for extended-source energy.");
        var size = _fieldSize > 0 ? _fieldSize : Math.Max(1e-9, FieldCoordinates.MaximumRadius(Optic.Fields)) * .1;
        var result = TraceSourceCells(CreateSourceCells(size), wavelengths);
        var center = EnergyCurveSupport.ReferencePoint(Optic,
            EnergyCurveSupport.SelectedField(Optic, _fieldNumber), wavelengths, result.Samples, _reference);
        return new GeometricEnergyDistribution(result.Samples.Select(sample =>
            new WeightedEnergyPoint(sample.X, sample.Y, sample.Weight)).ToArray(), center, region, []);
    }

    public override AnalysisData GenerateData()
    {
        IReadOnlyList<Wavelength> wavelengths = AnalysisTrace.SelectWavelengths(Optic, _wavelengthNumber);
        if (wavelengths.Count == 0)
        {
            return EnergyCurveSupport.Empty(Name);
        }

        var centerField = EnergyCurveSupport.SelectedField(Optic, _fieldNumber);
        var maximumField = FieldCoordinates.MaximumRadius(Optic.Fields);
        var fieldSize = _fieldSize > 0 ? _fieldSize : Math.Max(1e-9, maximumField) * 0.1;
        var sourceCells = CreateSourceCells(fieldSize);
        if (sourceCells.Length == 0)
        {
            return EnergyCurveSupport.Empty(Name);
        }
        var result = TraceSourceCells(sourceCells, wavelengths);
        var samples = result.Samples;
        var angular = Optic.ImageSpaceAfocal;
        var center = EnergyCurveSupport.ReferencePoint(
            Optic,
            centerField,
            wavelengths,
            samples,
            _reference);
        return EnergyCurveSupport.CreateCurve(
            Name,
            samples,
            center,
            _type,
            _maximumDistanceMicrometers,
            _numPoints,
            new Dictionary<string, object>
            {
                ["Method"] = _sourceImage is null
                    ? "Extended uniform square source"
                    : "Zemax IMA weighted-pixel source",
                ["Source"] = _sourceName,
                ["FieldSize"] = fieldSize,
                ["SourceSampling"] = _sourceSampling,
                ["ActiveSourcePointCount"] = result.SourcePointCount,
                ["ActiveSourceCellCount"] = sourceCells.Length,
                ["ActiveSourcePixelCount"] = _sourceImage?.Values.Count(value =>
                    double.IsFinite(value) && value > 0) ?? 1,
                ["SourceIntegration"] = "Stratified emitting-area and independent pupil samples",
                ["FieldSizeUnit"] = Optic.FieldDefinition == FieldDefinitionKind.Angle ? "deg" : "mm",
                ["ImageSpaceAfocal"] = angular,
                ["DistanceUnit"] = angular ? "mrad" : "µm",
                ["UseRayAiming"] = Optic.RayAimingEnabled,
                ["RequestedRayCount"] = _numRays,
                ["RayCount"] = result.RayCount,
                ["VignettedRayCount"] = result.VignettedRayCount,
                ["WavelengthNumber"] = _wavelengthNumber,
                ["FieldNumber"] = _fieldNumber,
                ["Reference"] = _reference,
                [angular ? "ReferenceXMilliradians" : "ReferenceXMicrometers"] = center.X,
                [angular ? "ReferenceYMilliradians" : "ReferenceYMicrometers"] = center.Y
            }, zemaxExtendedPlot: ZemaxCompatibleOutput, angularCoordinates: angular);
    }

    private SourceCell[] CreateSourceCells(double fieldSize)
    {
        var imageWidth = _sourceImage?.Width ?? 1;
        var imageHeight = _sourceImage?.Height ?? 1;
        var activePixels = _sourceImage?.Values.Count(value => value > 0) ?? 1;
        var cellCount = (long)activePixels * _sourceSampling * _sourceSampling;
        if (cellCount > AnalysisResourceLimits.MaximumAggregateGridCells)
            throw new AnalysisDataUnavailableException(Name, "extended-source area subdivision exceeds the analysis cell limit");
        var cells = new List<SourceCell>((int)cellCount);
        for (var row = 0; row < imageHeight; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < imageWidth; column++)
            {
                var weight = _sourceImage?.Value(row, column) ?? 1;
                if (!double.IsFinite(weight) || weight <= 0)
                {
                    continue;
                }

                // Each stratum retains its emitting area. Rays vary continuously
                // inside it instead of repeatedly tracing its center or corners.
                for (var subRow = 0; subRow < _sourceSampling; subRow++)
                {
                    for (var subColumn = 0; subColumn < _sourceSampling; subColumn++)
                    {
                        var pixelX = column + ((subColumn + 0.5) / _sourceSampling);
                        var pixelY = row + ((subRow + 0.5) / _sourceSampling);
                        var x = (pixelX / imageWidth) - 0.5;
                        var y = 0.5 - (pixelY / imageHeight);
                        cells.Add(new SourceCell(x * fieldSize, y * fieldSize,
                            fieldSize / (imageWidth * _sourceSampling),
                            fieldSize / (imageHeight * _sourceSampling), weight));
                    }
                }
            }
        }

        return cells.ToArray();
    }
}

internal sealed record EnergySample(double X, double Y, double Weight);

internal static class EnergyCurveSupport
{
    public static AnalysisData Empty(string name)
    {
        return AnalysisData.Unavailable(name, "No energy data");
    }

    public static (double Hx, double Hy) SelectedField(Optic optic, int fieldNumber)
    {
        var fields = SpotAnalysisEngine.DefinedFields(optic);
        return fields.Count == 0
            ? (0, 0)
            : fields[Math.Clamp(fieldNumber - 1, 0, fields.Count - 1)];
    }

    public static double WavelengthWeight(Wavelength wavelength)
    {
        return double.IsFinite(wavelength.Weight) ? Math.Max(0, wavelength.Weight) : 0;
    }

    public static (double X, double Y) Centroid(IReadOnlyList<EnergySample> samples)
    {
        var total = samples.Sum(sample => sample.Weight);
        return total <= 0
            ? (0, 0)
            : (
                samples.Sum(sample => sample.X * sample.Weight) / total,
                samples.Sum(sample => sample.Y * sample.Weight) / total);
    }

    public static (double X, double Y) ReferencePoint(
        Optic optic,
        (double Hx, double Hy) field,
        IReadOnlyList<Wavelength> wavelengths,
        IReadOnlyList<EnergySample> samples,
        string reference)
    {
        if (string.Equals(reference, "vertex", StringComparison.OrdinalIgnoreCase))
        {
            return (0, 0);
        }

        if (!string.Equals(reference, "chief", StringComparison.OrdinalIgnoreCase))
        {
            return Centroid(samples);
        }

        return ChiefReferencePoint(optic, field, wavelengths, samples, requireReferenceRay: false);
    }

    public static (double X, double Y) NativeAfocalReferencePoint(Optic optic,
        (double Hx, double Hy) field, IReadOnlyList<Wavelength> wavelengths, IReadOnlyList<EnergySample> samples)
        => ChiefReferencePoint(optic, field, wavelengths, samples, requireReferenceRay: true);

    private static (double X, double Y) ChiefReferencePoint(Optic optic,
        (double Hx, double Hy) field, IReadOnlyList<Wavelength> wavelengths, IReadOnlyList<EnergySample> samples,
        bool requireReferenceRay)
    {
        var primary = wavelengths.FirstOrDefault(wavelength => wavelength.IsPrimary)
            ?? wavelengths.First();
        var chief = SpotAnalysisEngine.Generate(
            optic,
            new[] { field },
            new[] { primary },
            1,
            "uniform",
            reference: "absolute",
            aimAtStop: optic.RayAimingEnabled,
            includeSurfaceTransmission: false);
        var ray = chief.Fields.FirstOrDefault()?.Wavelengths.FirstOrDefault()?.Rays.FirstOrDefault();
        if (ray is null && requireReferenceRay)
            throw new AnalysisDataUnavailableException("Encircled Energy", "native angular reference ray is unavailable; a physical centroid cannot substitute for its direction");
        var scale = optic.ImageSpaceAfocal ? 1 : 1000;
        return ray is null ? Centroid(samples) : (ray.X * scale, ray.Y * scale);
    }

    public static AnalysisData CreateCurve(
        string name,
        IReadOnlyList<EnergySample> samples,
        (double X, double Y) center,
        string type,
        double requestedMaximumDistance,
        int numPoints,
        IReadOnlyDictionary<string, object> values,
        bool zemaxExtendedPlot = false,
        bool angularCoordinates = false)
    {
        if (samples.Count == 0)
        {
            return Empty(name);
        }

        var weightedDistances = samples
            .Select(sample => (
                Distance: Distance(sample.X - center.X, sample.Y - center.Y, type),
                sample.Weight))
            .Where(sample => double.IsFinite(sample.Distance) && sample.Weight > 0)
            .OrderBy(sample => sample.Distance)
            .ToArray();
        if (weightedDistances.Length == 0)
        {
            return Empty(name);
        }

        var maximumDistance = requestedMaximumDistance > 0
            ? requestedMaximumDistance
            : Math.Max(1e-9, weightedDistances[^1].Distance * 1.05);
        var cumulative = new double[weightedDistances.Length];
        var total = 0.0;
        for (var index = 0; index < weightedDistances.Length; index++)
        {
            total += weightedDistances[index].Weight;
            cumulative[index] = total;
        }

        var knotCount = zemaxExtendedPlot ? 100 : numPoints;
        IReadOnlyList<AnalysisPoint> points = Enumerable.Range(0, knotCount)
            .Select(index =>
            {
                var distance = maximumDistance * index / (knotCount - 1.0);
                // The captured 2026 R1 extended-source histogram displays each cumulative
                // knot at the next bin boundary. Independent 5/10/20 µm captures verify
                // this one-bin convention; it does not move or rescale the traced rays.
                var evaluationRadius = zemaxExtendedPlot
                    ? maximumDistance * (index - 1) / (knotCount - 1.0)
                    : distance;
                var insertion = UpperBound(weightedDistances, evaluationRadius);
                var energy = insertion == 0 || total <= 0
                    ? 0
                    : cumulative[insertion - 1] / total;
                return new AnalysisPoint(distance, energy);
            })
            .ToArray();
        if (zemaxExtendedPlot) points = EnergyPlotSampling.Geometric(points);
        var resultValues = values.ToDictionary(item => item.Key, item => item.Value);
        resultValues["Type"] = type;
        resultValues[angularCoordinates ? "MaximumDistanceMilliradians" : "MaximumDistanceMicrometers"] = maximumDistance;
        resultValues["TotalWeight"] = total;
        resultValues["SampleCount"] = weightedDistances.Length;
        resultValues["ZemaxCompatibleOutput"] = zemaxExtendedPlot;
        resultValues["CumulativeKnotCount"] = knotCount;
        resultValues["PlotPointCount"] = points.Count;
        resultValues[angularCoordinates ? "CumulativeKnotEvaluationOffsetMilliradians" : "CumulativeKnotEvaluationOffsetMicrometers"] = zemaxExtendedPlot ? -maximumDistance / (knotCount - 1) : 0;
        var series = new AnalysisSeries(
            angularCoordinates ? "Distance (mrad)" : "Distance (\u00B5m)",
            "Fraction of Energy",
            points,
            Name: type,
            ColorIndex: 0,
            XQuantity: angularCoordinates ? AnalysisAxisQuantity.Angle : AnalysisAxisQuantity.Radius,
            XUnit: angularCoordinates ? AnalysisAxisUnit.Milliradian : AnalysisAxisUnit.Micrometer,
            YQuantity: AnalysisAxisQuantity.EnergyFraction,
            YUnit: AnalysisAxisUnit.Dimensionless);
        return new AnalysisData(
            name,
            resultValues,
            series,
            new[] { series },
            new AnalysisPlotOptions(
                Title: name,
                XMinimum: 0,
                XMaximum: maximumDistance,
                YMinimum: 0,
                YMaximum: 1,
                HideTopAndRightAxes: true,
                GridOpacity: 0.25));
    }

    private static double Distance(double x, double y, string type)
    {
        if (type.StartsWith("X", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Abs(x);
        }

        if (type.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Abs(y);
        }

        return type.Contains("square", StringComparison.OrdinalIgnoreCase)
            ? Math.Max(Math.Abs(x), Math.Abs(y))
            : Math.Sqrt((x * x) + (y * y));
    }

    private static int UpperBound(
        IReadOnlyList<(double Distance, double Weight)> samples,
        double distance)
    {
        var lower = 0;
        var upper = samples.Count;
        while (lower < upper)
        {
            var middle = lower + ((upper - lower) / 2);
            if (samples[middle].Distance <= distance)
            {
                lower = middle + 1;
            }
            else
            {
                upper = middle;
            }
        }

        return lower;
    }
}
