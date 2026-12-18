using System.Globalization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed record ParaxialGaussianBeamSettings(int WavelengthNumber = 1, double EmbeddedWaist = .05,
    double SurfaceOneToWaist = 0, double MSquared = 1, bool UseX = false, int SelectedSurface = 1);

public sealed class ParaxialGaussianBeamAnalysis(Optic optic, ParaxialGaussianBeamSettings? settings = null) : BaseAnalysis(optic)
{
    public const string Key = "Paraxial Gaussian Beam Data";
    public override string Name => Key;
    public override AnalysisData GenerateData()
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        var s = settings ?? new();
        if (s.WavelengthNumber < 1 || s.WavelengthNumber > Optic.Wavelengths.Count
            || s.SelectedSurface < 1 || s.SelectedSurface >= Optic.SurfaceGroup.Items.Count)
            return AnalysisData.Unavailable(Name, "请选择有效的表面和波长编号。");
        try
        {
            var rows = new List<IReadOnlyList<string>>();
            var embeddedRows = new List<IReadOnlyList<string>>();
            var count = Optic.SurfaceGroup.Items.Count - 1;
            var wave = Optic.Wavelengths[s.WavelengthNumber - 1];
            ParaxialGaussianBeamData? selected = null;
            ComputationProgress.Report(ComputationStage.Computing, 0, count);
            for (var i = 1; i <= count; i++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var embedded = Optic.Paraxial.GaussianBeam(i, wave.Micrometers, s.EmbeddedWaist, s.SurfaceOneToWaist, 1, s.UseX);
                var actual = s.MSquared == 1 ? embedded : Optic.Paraxial.GaussianBeam(i, wave.Micrometers,
                    s.EmbeddedWaist, s.SurfaceOneToWaist, s.MSquared, s.UseX);
                rows.Add(Row(i, actual)); embeddedRows.Add(Row(i, embedded));
                if (i == s.SelectedSurface) selected = actual;
                ComputationProgress.Report(ComputationStage.Computing, i, count);
            }
            var columns = new[] { "表面", "光束半径 (mm)", "束腰半径 (mm)", "束腰到表面 (mm)", "相位曲率半径 (mm)", "半发散角 (rad)", "瑞利长度 (mm)" };
            var values = new Dictionary<string, object>
            {
                ["WavelengthNumber"] = s.WavelengthNumber,
                ["WavelengthNanometers"] = wave.Nanometers,
                ["SurfaceIndex"] = s.SelectedSurface,
                ["Axis"] = s.UseX ? "X" : "Y",
                ["M²"] = s.MSquared,
                ["输入嵌入模束腰半径 (mm)"] = s.EmbeddedWaist,
                ["面 1 到束腰 (mm)"] = s.SurfaceOneToWaist,
                ["光束半径 (mm)"] = selected!.Size,
                ["束腰半径 (mm)"] = selected.Waist,
                ["束腰到表面 (mm)"] = selected.WaistToSurface,
                ["相位曲率半径 (mm)"] = selected.PhaseRadius,
                ["半发散角 (rad)"] = selected.SemiDivergenceRadians,
                ["瑞利长度 (mm)"] = selected.RayleighRange
            };
            var table = s.MSquared == 1 ? new AnalysisTable(columns, rows) : new AnalysisTable(["光束", .. columns],
                embeddedRows.Select(r => (IReadOnlyList<string>)["嵌入基模", .. r])
                    .Concat(rows.Select(r => (IReadOnlyList<string>)["M² 缩放光束", .. r])).ToArray());
            return new(Name, values, Table: table, ReportSections: s.MSquared == 1 ? null :
                [new("嵌入基模", "", "", new(columns, embeddedRows)), new("M² 缩放光束", "", "", new(columns, rows))]);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        { return AnalysisData.Unavailable(Name, error.Message); }
    }
    private static IReadOnlyList<string> Row(int surface, ParaxialGaussianBeamData value) =>
        [surface.ToString(CultureInfo.InvariantCulture), N(value.Size), N(value.Waist), N(value.WaistToSurface),
            double.IsPositiveInfinity(value.PhaseRadius) ? "∞" : N(value.PhaseRadius), N(value.SemiDivergenceRadians), N(value.RayleighRange)];
    private static string N(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}

public sealed class FiberCouplingAnalysis(Optic optic, SingleModeFiberCouplingSettings? settings = null,
    bool importedOptionsUnresolved = false) : BaseAnalysis(optic)
{
    public const string Key = "Fiber Coupling";
    public override string Name => Key;
    public override AnalysisData GenerateData()
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        if (importedOptionsUnresolved)
            return AnalysisData.Unavailable(Name, "原保存的光纤选项尚未完成核对，未计算耦合结果。");
        var s = settings ?? new();
        try
        {
            var result = SingleModeFiberCouplingEngine.Compute(Optic, s);
            var values = new Dictionary<string, object>
            {
                ["WavelengthNumber"] = s.WavelengthNumber,
                ["WavelengthNanometers"] = Optic.Wavelengths[s.WavelengthNumber - 1].Nanometers,
                ["FieldNumber"] = s.FieldNumber,
                ["Samples"] = s.Sampling,
                ["忽略源光纤"] = s.IgnoreSource,
                ["源光纤数值孔径"] = s.SourceNumericalAperture,
                ["接收光纤数值孔径"] = s.ReceiverNumericalAperture,
                ["使用惠更斯积分"] = s.Huygens,
                ["系统效率"] = result.SystemEfficiency,
                ["接收效率"] = result.SystemEfficiency > 0 ? result.ReceiverEfficiency : "无透射功率，接收效率未定义。",
                ["总耦合效率"] = result.TotalCoupling,
                ["理论最大耦合效率"] = result.TheoreticalMaximumCoupling,
                ["重叠振幅实部"] = result.Amplitude.Real,
                ["重叠振幅虚部"] = result.Amplitude.Imaginary
            };
            IReadOnlyList<string>[] rows = [
                ["系统效率", N(result.SystemEfficiency)],
                ["接收效率", result.SystemEfficiency > 0 ? N(result.ReceiverEfficiency) : "无透射功率，接收效率未定义。"],
                ["总耦合效率", N(result.TotalCoupling)], ["理论最大耦合效率", N(result.TheoreticalMaximumCoupling)],
                ["重叠振幅实部", N(result.Amplitude.Real)], ["重叠振幅虚部", N(result.Amplitude.Imaginary)] ];
            return new(Name, values, Table: new(["指标", "值"], rows));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        { return AnalysisData.Unavailable(Name, error.Message); }
    }
    private static string N(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
