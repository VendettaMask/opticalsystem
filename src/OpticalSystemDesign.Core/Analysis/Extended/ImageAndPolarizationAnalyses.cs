using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class ImageSimulationAnalysis : BaseAnalysis
{
    private readonly ImageSimulationConfig _config;

    public ImageSimulationAnalysis(Optic optic, ImageSimulationConfig? config = null) : base(optic)
    {
        _config = config ?? new ImageSimulationConfig();
    }

    public override string Name => "Image Simulation";

    public override AnalysisData GenerateData()
    {
        RgbImage ResolveSource() => _config.SourceImage ?? ImageSimulationEngine.CreateSourceImage(
            _config.SourcePattern, _config.ImageWidth, _config.ImageHeight);

        if (_config.DisplayAs is "Source" or "源位图")
        {
            // The source preview uses only the configured raster operations.
            // Validate their sizes before allocating a built-in chart.
            var dimensions = AnalysisResourceLimits.ResolveImageSimulationDimensions(
                _config.SourceImage?.Width ?? _config.ImageWidth, _config.SourceImage?.Height ?? _config.ImageHeight, _config);
            var bitmap = ResolveSource();
            var oriented = ImageSimulationEngine.TransformImage(bitmap.Values, _config.SourceFlip, _config.SourceRotationDegrees);
            var padded = ImageSimulationEngine.ZeroPad(ImageSimulationEngine.NearestNeighborOversample(oriented, _config.Oversampling), _config.Padding);
            var image = new RgbImage(ImageSimulationEngine.ResizeRgb(padded, dimensions.OutputHeight, dimensions.OutputWidth));
            var sourceSeries = RasterSeries(image);
            var title = _config.PreviewReduction > 1 ? $"Source Bitmap (1/{_config.PreviewReduction})" : "Source Bitmap";
            var sourceValues = new Dictionary<string, object>
            {
                ["SourceMode"] = _config.SourceMode,
                ["SourceFile"] = _config.SourceFile,
                ["DisplayAs"] = _config.DisplayAs,
                ["PreviewReduction"] = _config.PreviewReduction,
                ["SourceFlip"] = _config.SourceFlip,
                ["SourceRotationDegrees"] = _config.SourceRotationDegrees,
                ["Oversampling"] = _config.Oversampling,
                ["GuardBand"] = _config.Padding,
                ["OutputShape"] = $"(1, {image.Channels}, {image.Height}, {image.Width})"
            };
            if (_config.SourceImage is null)
            {
                sourceValues["SourcePattern"] = _config.SourcePattern.ToString();
                sourceValues["AberrationMode"] = _config.AberrationMode;
                sourceValues["RequestedAberrationMode"] = _config.AberrationMode;
            }
            return new AnalysisData(Name, sourceValues, sourceSeries, [sourceSeries],
                PlotPanes: [RasterPane(title, sourceSeries, image)], PlotPaneColumns: 1);
        }
        if (_config.DisplayAs is "PSF Grid" or "PSF 网格")
        {
            try
            {
                var grid = ImageSimulationEngine.RenderPsfGrid(Optic, _config);
                var series = RasterSeries(grid);
                return new AnalysisData(Name, new Dictionary<string, object>
                {
                    ["PsfGridShape"] = $"({_config.PsfGridRows}, {_config.PsfGridColumns})",
                    ["PreviewReduction"] = _config.PreviewReduction,
                    ["OutputShape"] = $"(1, {grid.Channels}, {grid.Height}, {grid.Width})",
                    ["PsfSize"] = _config.PsfSize
                }, series, [series], PlotPanes: [RasterPane(_config.PreviewReduction > 1
                    ? $"PSF Grid (1/{_config.PreviewReduction})" : "PSF Grid", series, grid)], PlotPaneColumns: 1);
            }
            catch (AnalysisDataUnavailableException exception) { return UnavailableSimulation(Name, exception); }
        }
        var oversampling = Math.Clamp(_config.Oversampling, 1, 16);
        var source = ResolveSource();
        ImageSimulationResult result;
        try { result = ImageSimulationEngine.Simulate(Optic, source, _config); }
        catch (AnalysisDataUnavailableException exception)
        {
            return UnavailableSimulation(Name, exception);
        }
        // Materialize only the requested plot. Each full-resolution series owns
        // one typed analysis point per detector pixel.
        static AnalysisPlotPane MakePane(string title, RgbImage image) => RasterPane(title, RasterSeries(image), image);
        var preview = _config.PreviewReduction > 1 ? $" (1/{_config.PreviewReduction})" : string.Empty;
        var panes = _config.DisplayAs switch
        {
            "Simulated" or "仿真图" or "模拟图" => new[]
            {
                MakePane("Simulated Image" + preview, result.Simulated)
            },
            _ => new[]
            {
                MakePane("Original Image [0]", result.Source),
                MakePane("Simulated Image [0]", result.Simulated)
            }
        };
        var selectedSeries = panes[0].Series[0];
        var values = new Dictionary<string, object>
        {
            ["Pipeline"] = result.CoherentImaging is null
                ? result.EffectiveAberrationMode == "None"
                    ? "Geometric distortion + lateral color (no aberration blur)"
                    : $"EigenPSF spatially variable convolution ({result.EffectiveAberrationMode}) + geometric distortion + lateral color"
                : CoherentImagingDiagnostics.Pipeline,
            ["ZemaxImageSimulationSettings"] =
                "Source bitmap, orientation, field, wavelength, grid convolution, detector, display, and output settings",
            ["SourceMode"] = _config.SourceMode,
            ["PreviewReduction"] = _config.PreviewReduction,
            ["SourcePattern"] = _config.SourcePattern.ToString(),
            ["SourceFile"] = _config.SourceFile,
            ["FieldHeight"] = _config.FieldHeight,
            ["Oversampling"] = oversampling,
            ["GuardBand"] = _config.Padding,
            ["SourceFlip"] = _config.SourceFlip,
            ["SourceRotationDegrees"] = _config.SourceRotationDegrees,
            ["ImageFlip"] = _config.ImageFlip,
            ["RelativeIllumination"] = _config.UseRelativeIllumination,
            ["AberrationMode"] = result.EffectiveAberrationMode,
            ["RequestedAberrationMode"] = _config.AberrationMode,
            ["Reference"] = _config.Reference,
            ["DisplayAs"] = _config.DisplayAs,
            ["FieldCenter"] = $"({_config.FieldCenterX:0.####}, {_config.FieldCenterY:0.####})",
            [Optic.ImageSpaceAfocal ? "DetectorPixelPitchDirectionCosines" : "PixelSizeMillimeters"] = Optic.ImageSpaceAfocal ? result.DetectorPixelPitch : _config.PixelSizeMillimeters,
            ["DetectorXPixels"] = _config.OutputWidth,
            ["DetectorYPixels"] = _config.OutputHeight,
            ["UsePolarization"] = _config.UsePolarization,
            ["ApplyFixedApertures"] = _config.ApplyFixedApertures,
            ["CompressFrame"] = _config.CompressFrame,
            ["OutputFile"] = _config.OutputFile,
            ["OutputShape"] = $"(1, {result.Simulated.Channels}, {result.Simulated.Height}, {result.Simulated.Width})",
            ["EffectiveAberrationMode"] = result.EffectiveAberrationMode,
            ["GeometricFallbackCount"] = result.GeometricFallbackCount,
            ["PsfIntensityCorrectionCount"] = result.PsfIntensityCorrectionCount,
            ["MaximumPsfNegativeMass"] = result.MaximumPsfNegativeMass,
            ["WavelengthsMicrometers"] = string.Join(", ", _config.WavelengthsMicrometers.Select(value => value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))),
            ["PsfGridShape"] = $"({_config.PsfGridRows}, {_config.PsfGridColumns})",
            ["PsfSize"] = _config.PsfSize,
            ["NumRays"] = _config.NumRays,
            ["EigenPsfComponents"] = _config.Components,
            ["DistortionGridSize"] = _config.DistortionGridSize,
            ["DistortionPolynomialDegree"] = _config.DistortionPolynomialDegree,
            ["MeanAbsoluteChange"] = result.MeanAbsoluteChange,
            ["MaximumOutputValue"] = result.MaximumValue
        };
        if (Optic.ImageSpaceAfocal)
        {
            values["DetectorProjection"] = "Rectilinear in the local image frame";
            if (result.EffectiveAberrationMode.Contains("Geometric", StringComparison.OrdinalIgnoreCase))
                values["GeometricPupilSamplesPerAxis"] = 2 * _config.NumRays;
        }
        result.CoherentImaging?.AddValues(values);
        return new AnalysisData(Name, values, selectedSeries, new[] { selectedSeries }, PlotPanes: panes, PlotPaneColumns: panes.Length);
    }

    internal static AnalysisData UnavailableSimulation(string name, AnalysisDataUnavailableException exception)
    {
        var remedy = exception.AnalysisName == "Relative Illumination"
            ? "; reduce the image field height or disable relative illumination to omit irradiance weighting"
            : string.Empty;
        return AnalysisData.Unavailable(name, $"{exception.AnalysisName}: {exception.Reason}{remedy}");
    }

    private static AnalysisSeries RasterSeries(RgbImage image)
    {
        var points = new List<AnalysisPoint>(image.Width * image.Height);
        for (var row = 0; row < image.Height; row++)
        {
            for (var column = 0; column < image.Width; column++)
            {
                points.Add(new AnalysisPoint(
                    column,
                    image.Height - 1 - row,
                    Red: image.Values[0, row, column],
                    Green: image.Values[Math.Min(1, image.Channels - 1), row, column],
                    Blue: image.Values[Math.Min(2, image.Channels - 1), row, column]));
            }
        }

        return new AnalysisSeries("", "", points, AnalysisSeriesKind.Raster);
    }

    private static AnalysisPlotPane RasterPane(string title, AnalysisSeries series, RgbImage image)
    {
        return new AnalysisPlotPane(title, new[] { series }, new AnalysisPlotOptions(
            Title: title,
            EqualAspect: true,
            XMinimum: -0.5,
            XMaximum: image.Width - 0.5,
            YMinimum: -0.5,
            YMaximum: image.Height - 0.5,
            GridOpacity: 0,
            HideAxes: true));
    }
}
public sealed class JonesPupilAnalysis : BaseAnalysis
{
    private readonly int _gridSize;

    public JonesPupilAnalysis(Optic optic, int gridSize = 65) : base(optic)
    {
        _gridSize = Math.Max(3, gridSize);
    }

    public override string Name => "Jones Pupil";

    public override AnalysisData GenerateData()
    {
        var wavelength = Optic.Wavelengths.FirstOrDefault(item => item.IsPrimary)
            ?? Optic.Wavelengths.FirstOrDefault();
        if (wavelength is null)
        {
            return AnalysisData.Unavailable(Name, "No wavelengths");
        }

        var result = JonesPupilEngine.Generate(Optic, (0, 0), wavelength, _gridSize, useFresnelCoatings: true, aimAtStop: Optic.RayAimingEnabled, includeBulkAbsorption: true);
        var elements = new (string Name, Func<JonesPupilSample, System.Numerics.Complex> Select)[]
        {
            ("Jxx", sample => sample.Jxx),
            ("Jxy", sample => sample.Jxy),
            ("Jyx", sample => sample.Jyx),
            ("Jyy", sample => sample.Jyy)
        };
        var panes = new List<AnalysisPlotPane>(8);
        foreach (var component in new[] { "Re", "Im" })
        {
            foreach (var element in elements)
            {
                var series = new AnalysisSeries(
                    "Px",
                    "Py",
                    result.Samples.Select(sample => new AnalysisPoint(
                        sample.Px,
                        sample.Py,
                        Value: sample.IsValid
                            ? (component == "Re" ? element.Select(sample).Real : element.Select(sample).Imaginary)
                            : double.NaN)).ToArray(),
                    AnalysisSeriesKind.Heatmap,
                    ValueLabel: $"{component}({element.Name})",
                    XQuantity: AnalysisAxisQuantity.PupilCoordinate,
                    XUnit: AnalysisAxisUnit.Dimensionless,
                    YQuantity: AnalysisAxisQuantity.PupilCoordinate,
                    YUnit: AnalysisAxisUnit.Dimensionless,
                    ValueQuantity: AnalysisAxisQuantity.Coefficient,
                    ValueUnit: AnalysisAxisUnit.Dimensionless);
                panes.Add(new AnalysisPlotPane(
                    $"{component}({element.Name})",
                    new[] { series },
                    new AnalysisPlotOptions(
                        Title: $"{component}({element.Name})",
                        EqualAspect: true,
                        XMinimum: -1,
                        XMaximum: 1,
                        YMinimum: -1,
                        YMaximum: 1,
                        HideTopAndRightAxes: true,
                        GridOpacity: 0)));
            }
        }

        return new AnalysisData(Name, new Dictionary<string, object>
        {
            ["Field"] = "(0, 0)",
            ["WavelengthMicrometers"] = wavelength.Micrometers,
            ["GridSize"] = _gridSize,
            ["ValidRayCount"] = result.Samples.Count(sample => sample.IsValid),
            ["CoatingMode"] = "Fresnel",
            ["IncludesBulkAbsorption"] = true,
            ["InputPolarizationBasis"] = "X axis reference: v=normalize(k cross X), u=v cross k",
            ["ImagePlaneYInputMagnitudes"] = result.Samples.Select(sample => new[]
            {
                sample.Px, sample.Py,
                sample.IsValid ? sample.ImageExForY.Magnitude : double.NaN,
                sample.IsValid ? sample.ImageEyForY.Magnitude : double.NaN
            }).ToArray(),
            ["Layout"] = "2 rows (real, imaginary) x 4 columns (Jxx, Jxy, Jyx, Jyy)"
        }, PlotPanes: panes, PlotPaneColumns: 4);
    }
}
