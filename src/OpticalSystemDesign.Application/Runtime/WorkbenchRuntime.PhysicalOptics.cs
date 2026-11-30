using System.Globalization;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    internal PhysicalOpticsSettings CapturePhysicalOpticsSettings(IReadOnlyDictionary<string, string> settings)
    {
        string Text(string key, string fallback) => settings.GetValueOrDefault(key, fallback);
        int Int(string key, int fallback) => int.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)).Split(' ')[0], CultureInfo.InvariantCulture);
        double Double(string key, double fallback) => double.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var saved = CurrentOptic.MeritAnalysisContext?.PhysicalOptics ?? new();
        GaussianFieldMode Mode(string prefix, GaussianFieldMode fallback) => new(
            Double(prefix + "RadiusX", fallback.RadiusXMillimeters), Double(prefix + "RadiusY", fallback.RadiusYMillimeters),
            Double(prefix + "CenterX", fallback.CenterXMillimeters), Double(prefix + "CenterY", fallback.CenterYMillimeters),
            Double(prefix + "CurvatureX", fallback.CurvatureXMillimeters), Double(prefix + "CurvatureY", fallback.CurvatureYMillimeters));
        var component = Text("Component", saved.Component.ToString()) switch
        { "X" => ScalarBeamComponent.X, "Y" => ScalarBeamComponent.Y, _ => throw new ArgumentException("Unknown coherent component.") };
        var result = new PhysicalOpticsSettings(Int("StartSurfaceNumber", saved.StartSurfaceNumber), Int("EndSurfaceNumber", saved.EndSurfaceNumber),
            Int("WavelengthNumber", saved.WavelengthNumber), Int("FieldNumber", saved.FieldNumber), Int("Sampling", saved.Sampling),
            Double("HalfWidthMillimeters", saved.HalfWidthMillimeters), Double("SourcePowerWatts", saved.SourcePowerWatts),
            Mode("Source", saved.SourceMode), bool.Parse(Text("UseReceiver", (saved.Receiver is not null).ToString()))
                ? Mode("Receiver", saved.Receiver ?? new()) : null, component);
        result.Validate(); return result;
    }

    private IReadOnlyList<AnalysisParameterDescriptor> PhysicalOpticsParameters()
    {
        var saved = CurrentOptic.MeritAnalysisContext?.PhysicalOptics ?? new();
        string Number(double number) => number.ToString("R", CultureInfo.InvariantCulture);
        var rows = new List<AnalysisParameterDescriptor>
        {
            IntParameter("StartSurfaceNumber", "起始面", Number(saved.StartSurfaceNumber), 1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 1)),
            IntParameter("EndSurfaceNumber", "终止面（0 像面）", Number(saved.EndSurfaceNumber), 0, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 1)),
            IntParameter("WavelengthNumber", "波长", Number(saved.WavelengthNumber), 1, Math.Max(1, CurrentOptic.Wavelengths.Count)),
            IntParameter("FieldNumber", "视场", Number(saved.FieldNumber), 1, Math.Max(1, CurrentOptic.Fields.Count)),
            ChoiceParameter("Sampling", "采样", Number(saved.Sampling), new[] { "32", "64", "128", "256", "512", "1024" }),
            DoubleParameter("HalfWidthMillimeters", "计算半宽 (mm)", Number(saved.HalfWidthMillimeters), 1e-6, 1e6, .1),
            DoubleParameter("SourcePowerWatts", "源功率 (W)", Number(saved.SourcePowerWatts), 1e-12, 1e12, .1),
            ChoiceParameter("Component", "相干场分量", saved.Component.ToString(), new[] { "X", "Y" }),
            BoolParameter("UseReceiver", "启用高斯接收模式", (saved.Receiver is not null).ToString().ToLowerInvariant())
        };
        AddMode("Source", saved.SourceMode, new[] { "源半径 X (mm)", "源半径 Y (mm)", "源中心 X (mm)", "源中心 Y (mm)", "源曲率半径 X（0 平面，mm）", "源曲率半径 Y（0 平面，mm）" });
        AddMode("Receiver", saved.Receiver ?? new(), new[] { "接收半径 X (mm)", "接收半径 Y (mm)", "接收中心 X (mm)", "接收中心 Y (mm)", "接收曲率半径 X（0 平面，mm）", "接收曲率半径 Y（0 平面，mm）" });
        return rows;

        void AddMode(string prefix, GaussianFieldMode mode, string[] labels)
        {
            var keys = new[] { "RadiusX", "RadiusY", "CenterX", "CenterY", "CurvatureX", "CurvatureY" };
            var values = new[] { mode.RadiusXMillimeters, mode.RadiusYMillimeters, mode.CenterXMillimeters, mode.CenterYMillimeters,
                mode.CurvatureXMillimeters, mode.CurvatureYMillimeters };
            for (var i = 0; i < keys.Length; i++)
                rows.Add(DoubleParameter(prefix + keys[i], labels[i], Number(values[i]), i < 2 ? 1e-6 : -1e9, 1e9, .01));
        }
    }
}
