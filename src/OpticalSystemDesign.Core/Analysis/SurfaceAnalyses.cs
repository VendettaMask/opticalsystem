using System.Globalization;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public enum SurfaceAnalysisKind
{
    SagTable, Sag, Curvature, Slope, SagCrossSection, CurvatureCrossSection, SlopeCrossSection,
    Phase, PhaseSlope, PhaseCrossSection, PhaseSlopeCrossSection
}

public enum SurfaceMapDisplay { FalseColor, Gray, Contour, Surface, InverseGray }

public sealed record SurfaceAnalysisSettings(int SurfaceIndex = 1, int Sampling = 33,
    int Orientation = 0, double AngleDegrees = 0, int Remove = 0, int WavelengthNumber = 1,
    SurfaceMapDisplay Display = SurfaceMapDisplay.FalseColor, bool OffAxisCoordinates = false);

/// <summary>Local surface data, independent of field/ray tracing. All values use the shared profile/phase evaluators.</summary>
public sealed class SurfaceAnalysis(Optic optic, SurfaceAnalysisKind kind, SurfaceAnalysisSettings? settings = null) : BaseAnalysis(optic)
{
    private readonly SurfaceAnalysisSettings _settings = settings ?? new();
    public static string Key(SurfaceAnalysisKind value) => value switch
    {
        SurfaceAnalysisKind.SagTable => "Surface Sag Table",
        SurfaceAnalysisKind.Sag => "Surface Sag",
        SurfaceAnalysisKind.Curvature => "Surface Curvature",
        SurfaceAnalysisKind.Slope => "Surface Slope",
        SurfaceAnalysisKind.SagCrossSection => "Surface Sag Cross Section",
        SurfaceAnalysisKind.CurvatureCrossSection => "Surface Curvature Cross Section",
        SurfaceAnalysisKind.SlopeCrossSection => "Surface Slope Cross Section",
        SurfaceAnalysisKind.Phase => "Surface Phase",
        SurfaceAnalysisKind.PhaseSlope => "Surface Phase Slope",
        SurfaceAnalysisKind.PhaseCrossSection => "Surface Phase Cross Section",
        SurfaceAnalysisKind.PhaseSlopeCrossSection => "Surface Phase Slope Cross Section",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
    public override string Name => Key(kind);
    public static bool IsPhase(SurfaceAnalysisKind value) => value is SurfaceAnalysisKind.Phase or SurfaceAnalysisKind.PhaseSlope
        or SurfaceAnalysisKind.PhaseCrossSection or SurfaceAnalysisKind.PhaseSlopeCrossSection;
    public static bool IsSection(SurfaceAnalysisKind value) => value is SurfaceAnalysisKind.SagCrossSection
        or SurfaceAnalysisKind.CurvatureCrossSection or SurfaceAnalysisKind.SlopeCrossSection
        or SurfaceAnalysisKind.PhaseCrossSection or SurfaceAnalysisKind.PhaseSlopeCrossSection;
    public static bool IsSlope(SurfaceAnalysisKind value) => value is SurfaceAnalysisKind.Slope or SurfaceAnalysisKind.SlopeCrossSection
        or SurfaceAnalysisKind.PhaseSlope or SurfaceAnalysisKind.PhaseSlopeCrossSection;

    public override AnalysisData GenerateData()
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        var s = _settings;
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(s.Display) || s.SurfaceIndex < 1 || s.SurfaceIndex >= Optic.SurfaceGroup.Items.Count)
            return AnalysisData.Unavailable(Name, "请选择有效的光学表面。");
        if (s.Sampling < 3 || s.Sampling > (IsPhase(kind) ? 513 : 257) || !double.IsFinite(s.AngleDegrees) || s.Remove is < 0 or > 1
            || s.Orientation < 0 || s.Orientation > (IsSlope(kind) ? 4 : 3))
            return AnalysisData.Unavailable(Name, "请检查表面采样、方向、截面角度和移除设置。");
        var surface = Optic.SurfaceGroup.Items[s.SurfaceIndex];
        if (surface.InteractionModel is CoordinateReferenceInteractionModel)
            return AnalysisData.Unavailable(Name, "坐标参考面没有可分析的光学表面。");
        try { return Evaluate(surface); }
        catch (Exception error) when (error is NotSupportedException or ArgumentException or InvalidOperationException)
        { return AnalysisData.Unavailable(Name, error.Message); }
    }

    private AnalysisData Evaluate(OpticalSurface surface)
    {
        OpticCapabilityPreflight.EnsureSurfaceSupported(surface, OpticCapabilityOperation.Analysis);
        var s = _settings;
        IPhysicalAperture aperture;
        if (surface.PhysicalAperture is { } physical) aperture = physical;
        else if (surface.SemiDiameter > 0)
            aperture = new CircularAperture(surface.SemiDiameter) { Radius = surface.SemiDiameter };
        else if (surface.Geometry is GridSagGeometry dataGrid)
        {
            // An inactive configuration may not yet have a ray-derived clear
            // radius. The grid still has an exact, finite data domain. Never
            // turn zero into the aperture constructor's 0.001 mm default.
            var halfWidth = (dataGrid.Columns - 1) * dataGrid.SpacingX / 2;
            var halfHeight = (dataGrid.Rows - 1) * dataGrid.SpacingY / 2;
            aperture = new RectangularAperture(halfWidth, halfHeight, dataGrid.DecenterX, dataGrid.DecenterY)
            { HalfWidth = halfWidth, HalfHeight = halfHeight };
        }
        else throw new InvalidOperationException("表面孔径没有有限非零范围。");
        var (cx, cy, rx, ry) = SurfaceMetricSampling.Bounds(aperture);
        if (new[] { cx, cy, rx, ry, cx - rx, cx + rx, cy - ry, cy + ry }.Any(v => !double.IsFinite(v)) || Math.Min(rx, ry) <= 0)
            throw new InvalidOperationException("表面孔径没有有限非零范围。");
        var ox = s.OffAxisCoordinates ? cx : 0;
        var oy = s.OffAxisCoordinates ? cy : 0;
        var section = IsSection(kind) || kind == SurfaceAnalysisKind.SagTable;
        var angle = (kind == SurfaceAnalysisKind.SagTable ? 90 : s.AngleDegrees) * Math.PI / 180;
        var dx = Math.Abs(Math.Cos(angle)) < 1e-14 ? 0 : Math.Cos(angle);
        var dy = Math.Abs(Math.Sin(angle)) < 1e-14 ? 0 : Math.Sin(angle);
        // Project the complete aperture box on the selected line. Clipping below retains holes and off-axis apertures.
        var low = double.NegativeInfinity; var high = double.PositiveInfinity;
        if (section)
        {
            Clip(cx - rx, cx + rx, ox, dx); Clip(cy - ry, cy + ry, oy, dy);
            if (kind == SurfaceAnalysisKind.SagTable) low = Math.Max(0, low);
            if (!double.IsFinite(low) || !double.IsFinite(high) || low >= high)
                throw new InvalidOperationException("所选截面没有穿过表面孔径，请调整角度或启用离轴坐标。");
        }
        void Clip(double min, double max, double origin, double direction)
        {
            if (direction == 0) { if (origin < min || origin > max) { low = 1; high = 0; } return; }
            var a = (min - origin) / direction; var b = (max - origin) / direction;
            low = Math.Max(low, Math.Min(a, b)); high = Math.Min(high, Math.Max(a, b));
        }
        var coordinates = new List<(double X, double Y)>();
        var positions = new List<(double X, double Y, bool Valid)>();
        var rowsCount = section ? 1 : s.Sampling;
        ComputationProgress.Report(ComputationStage.Computing, 0, rowsCount);
        for (var iy = 0; iy < rowsCount; iy++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var ix = 0; ix < s.Sampling; ix++)
            {
                var t = low + (high - low) * ix / (s.Sampling - 1);
                var x = section ? ox + t * dx : cx + rx * (2.0 * ix / (s.Sampling - 1) - 1);
                var y = section ? oy + t * dy : cy + ry * (2.0 * iy / (s.Sampling - 1) - 1);
                var position = new OpticalSystemDesign.Core.Backend.Vector3D(x, y, 0);
                // A grid sag only defines data within its actual rectangular
                // support. Keep missing samples blank; do not evaluate a NaN
                // sag, invent a continuation or invalidate the complete map.
                var valid = aperture.Contains(position)
                    && (surface.Geometry is not GridSagGeometry grid || grid.ContainsGridPoint(position));
                positions.Add((x, y, valid));
                if (valid) coordinates.Add((x, y));
            }
        }
        if (coordinates.Count == 0) throw new InvalidOperationException("表面孔径内没有可用采样点。");
        var phase = IsPhase(kind); var slope = IsSlope(kind);
        var curvature = kind is SurfaceAnalysisKind.Curvature or SurfaceAnalysisKind.CurvatureCrossSection;
        var wavelength = Optic.Wavelengths.ElementAtOrDefault(s.WavelengthNumber - 1)?.Nanometers ?? 0;
        if (phase && (!double.IsFinite(wavelength) || wavelength <= 0)) throw new ArgumentException("请选择有效的相位分析波长。");
        ComputationProgress.Report(ComputationStage.Computing, 0, coordinates.Count);
        var done = 0;
        var values = phase
            ? surface.InteractionModel is PhaseInteractionModel or DiffractivePhaseInteractionModel or RuledGratingInteractionModel
                ? SurfacePhaseMetrics.AtPoints(surface, slope ? SurfacePhaseQuantity.Slope : SurfacePhaseQuantity.Phase,
                    wavelength, coordinates, s.Remove, s.Orientation)
                : ZeroPhase(surface, coordinates.Count)
            : coordinates.Select(p =>
            {
                var value = SurfaceProfileMetrics.AtPoint(surface,
                slope ? SurfaceProfileQuantity.Slope : curvature ? SurfaceProfileQuantity.Curvature : SurfaceProfileQuantity.Sag,
                p.X, p.Y, s.Remove, s.Orientation);
                if (++done % 32 == 0 || done == coordinates.Count)
                    ComputationProgress.Report(ComputationStage.Computing, done, coordinates.Count);
                return value;
            }).ToArray();
        var quantity = phase ? slope ? AnalysisAxisQuantity.PhaseSlope : AnalysisAxisQuantity.SurfacePhase
            : slope ? AnalysisAxisQuantity.SurfaceSlope : curvature ? AnalysisAxisQuantity.SurfaceCurvature : AnalysisAxisQuantity.SurfaceSag;
        var unit = phase ? slope ? AnalysisAxisUnit.WavesPerMillimeter : AnalysisAxisUnit.Wave
            : slope ? AnalysisAxisUnit.Dimensionless : curvature ? AnalysisAxisUnit.InverseMillimeter : AnalysisAxisUnit.Millimeter;
        var label = phase ? slope ? "相位斜率" : "相位" : slope ? "表面斜率" : curvature ? "曲率" : "矢高";
        var points = new List<AnalysisPoint>(); var rows = new List<IReadOnlyList<string>>(); var k = 0;
        for (var i = 0; i < positions.Count; i++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var p = positions[i]; var value = p.Valid ? values[k++] : double.NaN;
            var t = low + (high - low) * (i % s.Sampling) / (s.Sampling - 1);
            points.Add(section ? new(t, value) : new(p.X - ox, p.Y - oy, Value: value));
            if (p.Valid) rows.Add([N(p.X), N(p.Y), N(value)]);
        }
        var metadata = new Dictionary<string, object>
        {
            ["SurfaceIndex"] = s.SurfaceIndex,
            ["Sampling"] = s.Sampling,
            ["ValidSampleCount"] = values.Count,
            ["Minimum"] = values.Min(),
            ["Maximum"] = values.Max(),
            ["OffAxisCoordinates"] = s.OffAxisCoordinates,
            ["CoordinateOriginX"] = ox,
            ["CoordinateOriginY"] = oy,
            ["Remove"] = s.Remove,
            ["Orientation"] = s.Orientation,
            ["AngleDegrees"] = s.AngleDegrees
        };
        if (phase) metadata["WavelengthNanometers"] = wavelength;
        var series = new AnalysisSeries(section ? "截面位置" : "X", section ? label : "Y", points,
            section ? AnalysisSeriesKind.Line : AnalysisSeriesKind.Heatmap,
            ValueLabel: label, ColorMap: s.Display switch
            {
                SurfaceMapDisplay.Gray => AnalysisColorMap.Gray,
                SurfaceMapDisplay.InverseGray => AnalysisColorMap.InverseGray,
                _ => AnalysisColorMap.Viridis
            },
            XQuantity: AnalysisAxisQuantity.Coordinate, XUnit: AnalysisAxisUnit.Millimeter,
            YQuantity: section ? quantity : AnalysisAxisQuantity.Coordinate, YUnit: section ? unit : AnalysisAxisUnit.Millimeter,
            ValueQuantity: section ? AnalysisAxisQuantity.Unspecified : quantity, ValueUnit: section ? AnalysisAxisUnit.Unspecified : unit);
        var valueHeader = label + (unit switch
        {
            AnalysisAxisUnit.Millimeter => " (mm)",
            AnalysisAxisUnit.InverseMillimeter => " (mm⁻¹)",
            AnalysisAxisUnit.Wave => " (waves)",
            AnalysisAxisUnit.WavesPerMillimeter => " (waves/mm)",
            _ => ""
        });
        return new(Name, metadata, Series: series, PlotOptions: new(Title: label, EqualAspect: !section, GridOpacity: section ? 1 : 0),
            Table: new(["X (mm)", "Y (mm)", valueHeader], rows))
        { SurfaceDisplay = section ? null : s.Display };
    }

    private static IReadOnlyList<double> ZeroPhase(OpticalSurface surface, int count)
    {
        // Ordinary refraction/reflection has no additional phase profile. Unsupported interactions must not become zero maps.
        if (surface.InteractionModel is not (RefractiveReflectiveInteractionModel or BirefringentInteractionModel))
            throw new NotSupportedException("该表面的附加相位模型尚未接入表面分析。");
        return new double[count];
    }
    private static string N(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
