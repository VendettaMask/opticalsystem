using System.Globalization;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    internal void NotifyMeritContextChanged() => OpticChanged?.Invoke(this, EventArgs.Empty);

    internal GeometricImageMeritSettings CaptureGeometricImageSettings(IReadOnlyDictionary<string, string> settings)
    {
        string Text(string key, string fallback) => settings.GetValueOrDefault(key, fallback);
        int Int(string key, int fallback) => int.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)).Split(' ')[0], CultureInfo.InvariantCulture);
        double Double(string key, double fallback) => double.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        if (Text("AberrationMode", "Geometric") != "Geometric")
            throw new NotSupportedException("IMAE requires the physical geometric trace mode.");
        var path = Text("SourceFile", "");
        var image = string.IsNullOrWhiteSpace(path)
            ? ImageSimulationEngine.CreateSourceImage(ParseImageSourcePattern(Text("SourceImage", "分辨率靶标")), Int("ImageSize", 64), Int("ImageSize", 64))
            : LoadImageSimulationSource(path);
        var pixels = new double[image.Height * image.Width];
        for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++)
            pixels[y * image.Width + x] = Enumerable.Range(0, image.Channels).Average(channel => image[channel, y, x]);
        var result = new GeometricImageMeritSettings(new ExtendedSourceImage(image.Width, image.Height, pixels),
            Double("FieldHeight", 0), Int("RaysX1000", 50), Int("FieldNumber", 1), Int("WavelengthNumber", 0), Int("SurfaceNumber", 0));
        result.Validate(); return result;
    }

    internal FoucaultMeritSettings CaptureFoucaultSettings(IReadOnlyDictionary<string, string> settings)
    {
        string Text(string key, string fallback) => settings.GetValueOrDefault(key, fallback);
        int Int(string key, int fallback) => int.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)).Split(' ')[0], CultureInfo.InvariantCulture);
        double Double(string key, double fallback) => double.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var sampling = Int("Sampling", 32);
        var result = new FoucaultMeritSettings(sampling, Int("WavelengthNumber", 0), Int("FieldNumber", 1),
            Text("KnifeEdge", "水平线上") switch
            {
                "水平线上" => FoucaultKnifeEdge.HorizontalAbove, "水平线下" => FoucaultKnifeEdge.HorizontalBelow,
                "垂直线左" => FoucaultKnifeEdge.VerticalLeft, "垂直线右" => FoucaultKnifeEdge.VerticalRight,
                _ => throw new ArgumentException("Unknown knife direction.")
            }, Double("YPositionMicrometers", 0), bool.Parse(Text("UsePolarization", "false")),
            Text("FoucaultPropagation", "焦面 FFT 再成像") switch
            {
                "焦面 FFT 再成像" => FoucaultPropagationMode.FocalFourierReimage,
                "物理平面标量角谱" => FoucaultPropagationMode.SpatialAngularSpectrum,
                "物理平面矢量角谱" => FoucaultPropagationMode.VectorAngularSpectrum,
                _ => throw new ArgumentException("Unknown Foucault propagation mode.")
            }, Double("KnifeDistanceMillimeters", 0), Double("ObservationDistanceMillimeters", 0),
            Double("ObservationHalfWidthMillimeters", 0), LoadFoucaultReference(Text("ReferenceFile", ""), sampling));
        result.Validate();
        return result;
    }

    private static FoucaultReference? LoadFoucaultReference(string path, int sampling)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var image = ImageFileLoader.LoadRgb(path);
        if (image.Width != sampling || image.Height != sampling)
            throw new ArgumentException("参考图像素尺寸必须与傅科采样一致，不自动配准或缩放。");
        var values = new double[sampling * sampling];
        for (var row = 0; row < sampling; row++)
            for (var column = 0; column < sampling; column++)
            {
                var value = image.Values[0, row, column];
                for (var channel = 1; channel < image.Channels; channel++)
                    if (Math.Abs(image.Values[channel, row, column] - value) > 1e-12)
                        throw new ArgumentException("傅科参考图必须是灰度图像。");
                values[row * sampling + column] = value;
            }
        return new FoucaultReference(sampling, values);
    }

    internal ExtendedSourceEnergySettings CaptureExtendedEnergySettings(IReadOnlyDictionary<string, string> settings)
    {
        string Text(string key, string fallback) => settings.GetValueOrDefault(key, fallback);
        int Int(string key, int fallback) => int.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)).Split(' ')[0], CultureInfo.InvariantCulture);
        double Double(string key, double fallback) => double.Parse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var path = Text("SourceFile", "");
        var result = new ExtendedSourceEnergySettings(Double("FieldSize", 0), Int("SourceSampling", 5), Int("NumRays", 5000),
            Int("FieldNumber", 1), Text("Reference", "centroid"), Double("MaximumDistanceMicrometers", 0),
            LoadExtendedSourceImage(path), string.IsNullOrWhiteSpace(path) ? "uniform square" : Path.GetFileName(path));
        result.Validate();
        return result;
    }
}
