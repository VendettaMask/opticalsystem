using System.Globalization;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class PhysicalOpticsAnalysis(Optic optic, PhysicalOpticsSettings? settings = null) : BaseAnalysis(optic)
{
    public override string Name => "Physical Optics Propagation";
    public override AnalysisData GenerateData()
    {
        var result = PhysicalOpticsPropagationEngine.Compute(Optic, settings ?? new());
        var points = Enumerable.Range(0, result.Sampling).SelectMany(row => Enumerable.Range(0, result.Sampling)
            .Select(column =>
            {
                var field = result.Field(row, column); return new AnalysisPoint(result.Coordinate(column),
                result.Coordinate(row), Value: field.Magnitude * field.Magnitude);
            })).ToArray();
        var series = new AnalysisSeries("X (mm)", "Y (mm)", points, AnalysisSeriesKind.Heatmap,
            ValueLabel: "辐照度 (W/mm²)", ValueMinimum: 0,
            XQuantity: AnalysisAxisQuantity.Coordinate, XUnit: AnalysisAxisUnit.Millimeter,
            YQuantity: AnalysisAxisQuantity.Coordinate, YUnit: AnalysisAxisUnit.Millimeter,
            ValueQuantity: AnalysisAxisQuantity.Irradiance, ValueUnit: AnalysisAxisUnit.WattsPerSquareMillimeter);
        var m = result.Metrics;
        var values = new Dictionary<string, object>
        {
            ["功率 (W)"] = m.TotalPowerWatts,
            ["系统效率"] = result.SystemEfficiency,
            ["峰值辐照度 (W/mm²)"] = m.PeakIrradianceWattsPerSquareMillimeter,
            ["质心 X (mm)"] = m.CentroidXMillimeters,
            ["质心 Y (mm)"] = m.CentroidYMillimeters,
            ["二阶矩半宽 X (mm)"] = m.WidthXMillimeters,
            ["二阶矩半宽 Y (mm)"] = m.WidthYMillimeters
        };
        if (result.Settings.Receiver is not null)
        {
            values["总耦合效率"] = result.TotalCoupling;
            if (m.TotalPowerWatts > 0) values["接收效率"] = result.ReceiverEfficiency;
        }
        return new(Name, values, series, PlotOptions: new(EqualAspect: true),
            Table: new AnalysisTable(["参数", "数值"], values.Select(pair => (IReadOnlyList<string>)new[]
                { pair.Key, Convert.ToString(pair.Value, CultureInfo.InvariantCulture) ?? "" }).ToArray()),
            ReportText: "标量角谱逐面传播；当前限均匀介质、轴上平行平面、实体孔径及模式 2 理想相位透镜。二阶矩半宽为 2σ；耦合使用归一化接收模式的相干重叠积分。");
    }
}
