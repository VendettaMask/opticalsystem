using System.Globalization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public enum GrinProfileAxis { X, Y, Z }

/// <summary>Coordinates are millimeters in the selected GRIN entrance surface's local frame.</summary>
public sealed record GrinProfileSettings(int SurfaceIndex = 1, int WavelengthNumber = 1,
    GrinProfileAxis Axis = GrinProfileAxis.Y, double MinimumCoordinate = 0, double MaximumCoordinate = 1,
    double FixedX = 0, double FixedY = 0, double FixedZ = 0, double MinimumIndex = 0, double MaximumIndex = 0,
    int Samples = 201);

/// <summary>Samples the actual immutable spatial material; no rays or homogeneous-index substitute.</summary>
public sealed class GrinProfileAnalysis(Optic optic, GrinProfileSettings? settings = null) : BaseAnalysis(optic)
{
    public const string Key = "GRIN Profile";
    public override string Name => Key;

    public override AnalysisData GenerateData()
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        var s = settings ?? new();
        if (s.SurfaceIndex < 1 || s.SurfaceIndex >= Optic.SurfaceGroup.Items.Count - 1
            || Optic.SurfaceGroup.Items[s.SurfaceIndex].InteractionModel is Interactions.CoordinateReferenceInteractionModel
            || Optic.SurfaceGroup.Items[s.SurfaceIndex].MaterialAfter is not GradientIndexMaterial material)
            return AnalysisData.Unavailable(Name, "请选择梯度折射率材料的入口表面。");
        var wave = Optic.Wavelengths.ElementAtOrDefault(s.WavelengthNumber - 1);
        if (s.WavelengthNumber < 1 || wave is null || !double.IsFinite(wave.Nanometers) || wave.Nanometers <= 0)
            return AnalysisData.Unavailable(Name, "请选择有效的波长编号。");
        if (!Enum.IsDefined(s.Axis) || s.Samples is < 2 or > 10001
            || new[] { s.MinimumCoordinate, s.MaximumCoordinate, s.FixedX, s.FixedY, s.FixedZ, s.MinimumIndex, s.MaximumIndex }.Any(v => !double.IsFinite(v))
            || s.MinimumCoordinate >= s.MaximumCoordinate || !double.IsFinite(s.MaximumCoordinate - s.MinimumCoordinate)
            || s.MinimumIndex < 0 || s.MaximumIndex < 0 || (s.MinimumIndex > 0 && s.MaximumIndex > 0 && s.MinimumIndex >= s.MaximumIndex))
            return AnalysisData.Unavailable(Name, "请检查扫描范围、固定坐标、折射率范围和采样点数。");
        try
        {
            var points = new List<AnalysisPoint>(s.Samples);
            var rows = new List<IReadOnlyList<string>>(s.Samples);
            ComputationProgress.Report(ComputationStage.Computing, 0, s.Samples);
            for (var i = 0; i < s.Samples; i++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var t = i == s.Samples - 1 ? s.MaximumCoordinate
                    : s.MinimumCoordinate + (s.MaximumCoordinate - s.MinimumCoordinate) * ((double)i / (s.Samples - 1));
                var p = new Vector3D(s.Axis == GrinProfileAxis.X ? t : s.FixedX,
                    s.Axis == GrinProfileAxis.Y ? t : s.FixedY, s.Axis == GrinProfileAxis.Z ? t : s.FixedZ);
                // A GGD position query has an explicit interpolant distinct from
                // the continuous volume field used for its gradient. Reuse the
                // already validated material query, without altering transport.
                var index = material.Profile is GridGradientIndexProfile grid
                    ? grid.InterfaceRefractiveIndex(p, wave.Nanometers) : material.RefractiveIndex(p, wave.Nanometers);
                if (!double.IsFinite(index) || index <= 0) throw new SpatialIndexDomainException("材料在所选截面没有有限正折射率。");
                points.Add(new(t, index)); rows.Add([N(p.X), N(p.Y), N(p.Z), N(index)]);
                ComputationProgress.Report(ComputationStage.Computing, i + 1, s.Samples);
            }
            var fixedCoordinates = string.Join(", ", new[] { (GrinProfileAxis.X, s.FixedX), (GrinProfileAxis.Y, s.FixedY), (GrinProfileAxis.Z, s.FixedZ) }
                .Where(v => v.Item1 != s.Axis).Select(v => $"{v.Item1} = {N(v.Item2)} mm"));
            var metadata = new Dictionary<string, object>
            {
                ["SurfaceIndex"] = s.SurfaceIndex,
                ["WavelengthNumber"] = s.WavelengthNumber,
                ["WavelengthNanometers"] = wave.Nanometers,
                ["Axis"] = s.Axis.ToString(),
                ["Samples"] = s.Samples,
                ["FixedCoordinates"] = fixedCoordinates,
                ["Material"] = material.Name,
                ["Minimum"] = points.Min(p => p.Y),
                ["Maximum"] = points.Max(p => p.Y)
            };
            var series = new AnalysisSeries(s.Axis.ToString(), "折射率", points,
                XQuantity: AnalysisAxisQuantity.Coordinate, XUnit: AnalysisAxisUnit.Millimeter,
                YQuantity: AnalysisAxisQuantity.RefractiveIndex, YUnit: AnalysisAxisUnit.Dimensionless);
            return new(Name, metadata, Series: series,
                PlotOptions: new(Title: fixedCoordinates, XMinimum: s.MinimumCoordinate, XMaximum: s.MaximumCoordinate,
                    YMinimum: s.MinimumIndex == 0 ? null : s.MinimumIndex, YMaximum: s.MaximumIndex == 0 ? null : s.MaximumIndex),
                Table: new(["X (mm)", "Y (mm)", "Z (mm)", "折射率"], rows));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        { return AnalysisData.Unavailable(Name, error.Message); }
    }

    private static string N(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
