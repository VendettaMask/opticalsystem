using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    public IReadOnlyList<AnalysisParameterDescriptor> GetAnalysisParameters(string analysisName)
    {
        // Descriptor defaults are Workbench product presets. A value matching a
        // captured Zemax window describes that preset only, not a Zemax-wide
        // specification.
        var distributionChoices = new[] { "hexapolar", "uniform", "sobol", "random", "line_x", "line_y", "ring" };
        AnalysisParameterDescriptor FourierFieldFrequencyParameter(int slot) => DoubleParameter(
            $"Frequency{slot}", $"空间频率 {slot} ({(CurrentOptic.ImageSpaceAfocal ? "cycles/mrad" : "cycles/mm")})",
            MtfFieldFrequencyPreset(slot).ToString("G12", CultureInfo.InvariantCulture), 0, 10000,
            CurrentOptic.ImageSpaceAfocal ? 0.01 : 1);
        var mtfFrequencyUnit = CurrentOptic.ImageSpaceAfocal ? "cycles/mrad" : "cycles/mm";
        var mtfFieldUnit = CurrentOptic.FieldDefinition == FieldDefinitionKind.Angle ? "°" : "mm";
        var mtfSamplingChoices = new[] { "32", "64", "128", "256" };
        var primaryWavelengthNumber = Math.Max(
            1,
            CurrentOptic.Wavelengths.ToList().FindIndex(wavelength => wavelength.IsPrimary) + 1);
        var defaultFieldWidth = FieldCoordinates.MaximumRadius(CurrentOptic.Fields)
            .ToString("0.######", CultureInfo.InvariantCulture);
        var imageSimulationWavelengthChoices = new[] { "RGB" }
            .Concat(CurrentOptic.Wavelengths.Select((wavelength, index) =>
                $"{index + 1} - {wavelength.Micrometers:0.0000} µm"))
            .ToArray();
        var imageSimulationFieldChoices = CurrentOptic.Fields.Count == 0
            ? new[] { "1 - 轴上视场" }
            : CurrentOptic.Fields.Select((field, index) =>
                $"{index + 1} - {field.Label}").ToArray();
        var fftSamplingChoices = new[]
        {
            "32", "64", "128", "256", "512", "1024"
        };
        if (!WorkbenchAnalysisCatalog.TryGetDescriptor(analysisName, out var descriptor))
        {
            return Array.Empty<AnalysisParameterDescriptor>();
        }

        var interferogramConfigurations = descriptor.CanonicalKey == "Interferogram"
            && _multiConfiguration.Configurations.Count > 1
                ? Enumerable.Range(1, _multiConfiguration.Configurations.Count)
                    .Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()
                : Array.Empty<string>();

        return descriptor.CanonicalKey switch
        {
            "Seidel Coefficients" => new[]
            {
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray())
            },
            "Seidel Diagram" => new[]
            {
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray()),
                DoubleParameter("MaximumAberration", "最大像差范围（毫米，0=自动）", "0", 0, 1000, 0.01),
                DoubleParameter("GridInterval", "网格线间隔（毫米）", "0.01", 0.000001, 1000, 0.001)
            },
            "Single Ray Trace" => new[]
            {
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1",
                    new[] { "任意" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                DoubleParameter("Hx", "Hx", "0", -1, 1, 0.01),
                DoubleParameter("Hy", "Hy", "0", -1, 1, 0.01),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "1",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                DoubleParameter("Px", "Px", "0", -1, 1, 0.01),
                DoubleParameter("Py", "Py", "0", -1, 1, 0.01),
                BoolParameter("GlobalCoordinates", "全局坐标", "false"),
                ChoiceParameter(
                    "Type",
                    "类型",
                    "方向余弦",
                    new[] { "方向余弦", "正切角", "Ym, Um, Yc, Uc" }),
                BoolParameter("UseRayAiming", "使用系统光线瞄准", "true"),
                BoolParameter("ShowRaySegments", "显示光线段", "false")
            },
            "Non-Sequential Ray Trace" => new[]
            {
                ChoiceParameter(
                    "SourceNumber",
                    "光源对象（0=全部）",
                    "0",
                    new[] { "0" }.Concat(
                        Enumerable.Range(1, CurrentNonSequentialDocument.Objects.Count(item =>
                            item.Enabled && item.Parameters is SourceParameters))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                BoolParameter("DirectRay", "使用直接 XYZ/LMN 射线", "false"),
                DoubleParameter("X", "起点 X (mm)", "0", -1_000_000, 1_000_000, 0.1),
                DoubleParameter("Y", "起点 Y (mm)", "0", -1_000_000, 1_000_000, 0.1),
                DoubleParameter("Z", "起点 Z (mm)", "0", -1_000_000, 1_000_000, 0.1),
                DoubleParameter("L", "方向 L", "0", -1, 1, 0.01),
                DoubleParameter("M", "方向 M", "0", -1, 1, 0.01),
                DoubleParameter("N", "方向 N", "1", -1, 1, 0.01),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "1",
                    Enumerable.Range(1, Math.Max(1, CurrentNonSequentialDocument.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                DoubleParameter("PowerWatts", "直接射线功率 (W)", "1", 0.000000001, 1_000_000, 0.1),
                BoolParameter("LayoutRays", "使用布局射线数", "false"),
                BoolParameter("SplitFresnelRays", "Fresnel 分支", "true")
            },
            NonSequentialPstScanAnalysis.Key => NonSequentialPstParameters(),
            "Non-Sequential Detector Viewer" => new[]
            {
                ChoiceParameter(
                    "DetectorNumber",
                    "探测器对象",
                    "1",
                    Enumerable.Range(1, Math.Max(1, CurrentNonSequentialDocument.Objects.Count(item =>
                            item.Enabled && item.Kind == NonSequentialObjectKind.DetectorRectangle)))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter(
                    "SourceNumber",
                    "光源对象（0=全部）",
                    "0",
                    new[] { "0" }.Concat(Enumerable.Range(1, CurrentNonSequentialDocument.Objects.Count(item =>
                            item.Enabled && item.Parameters is SourceParameters))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray())
            },
            "Full Field Spot Diagram" => new[]
            {
                IntParameter("RayDensity", "光线密度", "6", 1, 32),
                ChoiceParameter("Pattern", "样式", "六边", new[] { "六边", "矩形", "随机", "Sobol", "环形" }),
                ChoiceParameter("ColorRaysBy", "颜色显示", "波长", new[] { "波长", "视场" }),
                ChoiceParameter("Reference", "参照", "主光线", new[] { "主光线", "质心" }),
                DoubleParameter("Magnification", "放大", "1", 0, 1_000_000, 0.1),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("ShowAiryDisk", "显示艾里斑", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                ChoiceParameter("DisplayScale", "显示缩放", "比例尺", new[] { "比例尺", "坐标轴" }),
                DoubleParameter("PlotScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("ScatterRays", "散射光线", "false"),
                BoolParameter("UseSymbols", "使用标注", "true")
            },
            "Matrix Spot Diagram" => new[]
            {
                IntParameter("RayDensity", "光线密度", "6", 1, 32),
                ChoiceParameter("Pattern", "样式", "六边", new[] { "六边", "矩形", "随机", "Sobol", "环形" }),
                ChoiceParameter("ColorRaysBy", "颜色显示", "波长", new[] { "波长", "视场" }),
                ChoiceParameter("Reference", "参照", "主光线", new[] { "主光线", "质心" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("DirectionCosines", "方向余弦", "false"),
                BoolParameter("ShowAiryDisk", "显示艾里斑", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                ChoiceParameter("DisplayScale", "显示缩放", "比例尺", new[] { "比例尺", "坐标轴" }),
                DoubleParameter("PlotScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("ScatterRays", "散射光线", "false"),
                BoolParameter("UseSymbols", "使用标注", "true"),
                BoolParameter("IgnoreLateralColor", "忽略垂轴色差", "false")
            },
            "Spot Diagram"
                or "Configuration Matrix Spot Diagram" => new[]
            {
                IntParameter("RayDensity", "光线密度", "6", 1, 32),
                ChoiceParameter("Pattern", "样式", "六边", new[] { "六边", "矩形", "随机", "Sobol", "环形" }),
                ChoiceParameter("ColorRaysBy", "颜色显示", "波长", new[] { "波长", "视场" }),
                ChoiceParameter("Reference", "参照", "主光线", new[] { "主光线", "质心" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("DirectionCosines", "方向余弦", "false"),
                BoolParameter("ShowAiryDisk", "显示艾里斑", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                ChoiceParameter("DisplayScale", "显示缩放", "比例尺", new[] { "比例尺", "坐标轴" }),
                DoubleParameter("PlotScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("ScatterRays", "散射光线", "false"),
                BoolParameter("UseSymbols", "使用标注", "true"),
                BoolParameter("IgnoreLateralColor", "忽略垂轴色差", "false")
            },
            "Ray Fan" => new[]
            {
                DoubleParameter("PlotScaleMicrometers", "图形缩放 (µm，0 为自动)", "0", 0, 1_000_000, 0.1),
                IntParameter("NumberOfRays", "光线数", "20", 1, 4096),
                BoolParameter("UseDashes", "使用虚线", "false"),
                BoolParameter("VignettedPupil", "渐晕光瞳", "true"),
                BoolParameter("CheckApertures", "检查孔径", "true"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "TangentialAberration",
                    "子午",
                    "Y Aberration",
                    new[] { "Y Aberration", "X Aberration" }),
                ChoiceParameter(
                    "SagittalAberration",
                    "弧矢",
                    "X Aberration",
                    new[] { "X Aberration", "Y Aberration" }),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray())
            },
            "Footprint Diagram" => new[]
            {
                IntParameter("RayDensity", "光线密度", "10", 1, 64),
                IntParameter("SurfaceNumber", "表面序号", "-1", -1, 1024),
                IntParameter("WavelengthNumber", "波长序号（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场序号（0 为全部）", "0", 0, 256),
                BoolParameter("DeleteVignetted", "删除渐晕光线", "false"),
                BoolParameter("UseSymbols", "使用符号区分", "true"),
                ChoiceParameter("ColorRaysBy", "光线着色依据", "视场", new[] { "视场", "波长" })
            },
            "Field Curvature and Distortion" => FieldCurvatureAndDistortionParameters(UsesAngularDistortionModel()),
            "Grid Distortion" => GridDistortionParameters(),
            "Field Curvature" => new[]
            {
                DoubleParameter("MaximumCurvature", "最大场曲（0=自动）", "0", 0, 1_000_000, 0.1),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长（0=所有）",
                    "0",
                    new[] { "0" }.Concat(Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter("ScanDirection", "扫描方向", "+y", new[] { "+y", "+x", "-y", "-x" }),
                DoubleParameter("ParabasalDelta", "傍轴光瞳间隔", CurrentOptic.ImageSpaceAfocal ? "0.0001" : "0.001", 1e-8, 0.1, 0.00001),
                BoolParameter("ChiefRayParabasal", "以主光线为傍轴参考", CurrentOptic.ImageSpaceAfocal ? "false" : "true"),
                BoolParameter("IgnoreVignettingFactors", "忽略渐晕因数", "true")
            },
            "Color Focus Shift" => new[]
            {
                DoubleParameter("MaximumShift", CurrentOptic.ImageSpaceAfocal ? "最大漂移 (D)" : "最大漂移 (µm)", "0", 0, 1_000_000,
                    CurrentOptic.ImageSpaceAfocal ? 0.01 : 0.1),
                DoubleParameter("PupilZone", "光瞳", "0", 0, 1, 0.01)
            },
            "Lateral Color" => new[]
            {
                DoubleParameter("GraphScale", CurrentOptic.ImageSpaceAfocal ? "图形缩放 (mrad)" : "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("AllWavelengths", "所有波长", "false"),
                BoolParameter("UseRealRays", "使用实际光线", "true"),
                BoolParameter("ShowAiryDisk", "显示艾里斑", "true")
            },
            "Axial Aberration" => new[]
            {
                DoubleParameter("GraphScale", CurrentOptic.ImageSpaceAfocal ? "图形缩放 (D)" : "图形缩放", "0", 0, 1_000_000, 0.001),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture)))
                        .ToArray()),
                BoolParameter("UseDashes", "使用虚线", "false")
            },
            "Full Field Aberration" => new[]
            {
                ChoiceParameter("FieldShape", "视场形状", "椭圆", new[] { "椭圆", "矩形" }),
                DoubleParameter("XFieldWidth", "X 视场宽度", defaultFieldWidth, 0, 1_000_000, 0.1),
                DoubleParameter("YFieldWidth", "Y 视场宽度", defaultFieldWidth, 0, 1_000_000, 0.1),
                IntParameter("MaximumTerm", "最大项", "37", 4, ZernikeFitEngine.MaximumStandardTerm),
                ChoiceParameter(
                    "Aberration",
                    "像差",
                    "离焦",
                    new[] { "离焦", "像散", "彗差", "球差", "X 倾斜", "Y 倾斜", "RMS 波前" }),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    $"1 - {CurrentOptic.Fields.FirstOrDefault()?.Label ?? "轴上视场"}",
                    CurrentOptic.Fields.Select((field, index) =>
                        $"{index + 1} - {field.Label}").ToArray()),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("XFieldSamples", "X视场采样", "11", new[] { "5", "7", "9", "11", "15", "21", "31" }),
                ChoiceParameter("YFieldSamples", "Y视场采样", "11", new[] { "5", "7", "9", "11", "15", "21", "31" }),
                ChoiceParameter("PupilSampling", "光瞳采样", "32 x 32", new[] { "16 x 16", "32 x 32", "64 x 64" }),
                ChoiceParameter("DisplayAs", "显示为", "颜色图", new[] { "图标", "颜色图" }),
                ChoiceParameter("DisplayMode", "显示", "绝对值", new[] { "绝对值", "带符号" })
            },
            "Encircled Energy" => new[]
            {
                IntParameter("NumRays", "光线数", "10000", 1, 200000),
                IntParameter("NumPoints", "曲线采样点数", "256", 2, 2048),
                ChoiceParameter("Distribution", "瞳孔采样分布", "sobol", distributionChoices),
                ChoiceParameter("WavelengthNumber", "波长", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Reference", "参照", "centroid", new[] { "chief", "centroid", "vertex" }),
                DoubleParameter("MaximumDistanceMicrometers", CurrentOptic.ImageSpaceAfocal
                    ? "最大距离 (mrad)" : "最大距离 (µm)", "0", 0, 1_000_000, 1),
                BoolParameter("MultiplyByDiffractionLimit", "乘以衍射极限", "true")
            },
            "Diffraction Encircled Energy" => new[]
            {
                ChoiceParameter("PupilSampling", "\u77b3\u9762\u91c7\u6837", "64 x 64",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512", "1024 x 1024",
                        "2048 x 2048", "4096 x 4096", "8192 x 8192", "16384 x 16384", "32768 x 32768",
                        "65536 x 65536", "131072 x 131072", "262144 x 262144" }),
                ChoiceParameter("ImageSampling", "\u50cf\u9762\u91c7\u6837", "128 x 128",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512" }),
                IntParameter("NumPoints", "\u66f2\u7ebf\u91c7\u6837\u70b9\u6570", "401", 2, 2048),
                ChoiceParameter("WavelengthNumber", "\u6ce2\u957f", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("FieldNumber", "\u89c6\u573a", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Fields.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Type", "\u7c7b\u578b", "encircled",
                    new[] { "encircled", "X only", "Y only", "ensquared" }),
                ChoiceParameter("Reference", "\u53c2\u7167", "centroid",
                    new[] { "chief", "centroid", "vertex" }),
                DoubleParameter("MaximumDistanceMicrometers", CurrentOptic.ImageSpaceAfocal
                    ? "\u6700\u5927\u8ddd\u79bb (mrad)" : "\u6700\u5927\u8ddd\u79bb (\u00b5m)",
                    "0", 0, 1_000_000, 1),
                ChoiceParameter("FourierSamplingMode", "采样策略", "按需加密", new[] { "按需加密", "固定采样", "验证原采样", "自适应精度" }),
                ChoiceParameter("FourierMaximumSampling", "验证/自适应采样上限", DefaultFourierRecoveryLimit("Diffraction Encircled Energy").ToString(CultureInfo.InvariantCulture), new[] { "512", "1024", "2048", "4096", "6144" }),
                DoubleParameter("FourierRelativeAccuracy", "验证/自适应相对RMS目标", "0.001", 0.000001, 0.01, 0.001)
            },
            "Geometric Line Edge Spread" => new[]
            {
                ChoiceParameter("PupilSampling", "\u77b3\u9762\u91c7\u6837", "32 x 32",
                    new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128" }),
                IntParameter("NumPoints", "\u66f2\u7ebf\u91c7\u6837\u70b9\u6570", "257", 33, 2049),
                ChoiceParameter("WavelengthNumber", "\u6ce2\u957f", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("FieldNumber", "\u89c6\u573a", "1",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Orientation", "\u65b9\u5411", "X", new[] { "X", "Y" }),
                ChoiceParameter("Display", "\u663e\u793a", "line and edge",
                    new[] { "line and edge", "line", "edge" }),
                DoubleParameter("MaximumRadiusMicrometers", CurrentOptic.ImageSpaceAfocal
                    ? "\u6700\u5927\u534a\u5f84 (mrad)" : "\u6700\u5927\u534a\u5f84 (\u00b5m)",
                    "0", 0, 1_000_000, 1)
            },
            "Extended Source Encircled Energy" => new[]
            {
                FileParameter("SourceFile", "源 IMA 文件"),
                DoubleParameter("FieldSize", "\u89c6\u573a\u5c3a\u5bf8", "0", 0, 1_000_000, 0.1),
                IntParameter("SourceSampling", "\u5149\u6e90\u91c7\u6837", "5", 1, 21),
                IntParameter("NumRays", "\u5149\u7ebf\u6570", "5000", 100, 2_000_000),
                IntParameter("NumPoints", "\u66f2\u7ebf\u91c7\u6837\u70b9\u6570", "256", 2, 2048),
                ChoiceParameter("WavelengthNumber", "\u6ce2\u957f", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("FieldNumber", "\u89c6\u573a", "1",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Type", "\u7c7b\u578b", "encircled",
                    new[] { "encircled", "X only", "Y only", "ensquared" }),
                ChoiceParameter("Reference", "\u53c2\u7167", "centroid",
                    new[] { "chief", "centroid", "vertex" }),
                DoubleParameter("MaximumDistanceMicrometers", CurrentOptic.ImageSpaceAfocal
                    ? "\u6700\u5927\u8ddd\u79bb (mrad)" : "\u6700\u5927\u8ddd\u79bb (\u00b5m)",
                    "0", 0, 1_000_000, 1)
            },
            "Pupil Aberration" => new[]
            {
                IntParameter("NumberOfRays", "原点每侧光线数", "20", 1, 4096)
            },
            "RMS vs Field" => new[]
            {
                IntParameter("FieldDensity", "视场间隔数", "15", 1, 200),
                ChoiceParameter("ScanDirection", "扫描方向", "+y", new[] { "+y", "-y", "+x", "-x" }),
                IntParameter("NumRings", "光瞳采样（GQ 环数 / RA 每边点数）", "6", 1, 1024),
                ChoiceParameter("Method", "计算方法", "GQ", new[] { "GQ", "RA" }),
                IntParameter("GaussianAzimuthalSamples", "GQ 角向点数", "6", 1, 72),
                ChoiceParameter("Data", "数据", "wavefront", new[] { "spot", "wavefront" }),
                ChoiceParameter("Distribution", "瞳孔采样分布", "hexapolar", distributionChoices),
                ChoiceParameter(
                    "WavelengthNumber",
                    "\u6ce2\u957f",
                    "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Reference", "\u53c2\u7167", "chief", new[] { "centroid", "chief" }),
                BoolParameter("ShowDiffractionLimit", "显示衍射极限", "false"),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("RemoveVignetting", "移除渐晕", "true")
            },
            "RMS vs Wavelength" => new[]
            {
                IntParameter("WaveDensity", "\u6ce2\u957f\u5bc6\u5ea6", "21", 2, 100),
                IntParameter("NumRings", "光瞳采样（GQ 环数 / RA 每边点数）", "6", 1, 1024),
                ChoiceParameter("Method", "计算方法", "GQ", new[] { "GQ", "RA" }),
                IntParameter("GaussianAzimuthalSamples", "GQ 角向点数", "6", 1, 72),
                ChoiceParameter("Data", "数据", "spot", new[] { "spot", "wavefront" }),
                ChoiceParameter("Distribution", "\u91c7\u6837\u65b9\u6cd5", "hexapolar", distributionChoices),
                ChoiceParameter(
                    "FieldNumber",
                    "\u89c6\u573a",
                    "0",
                    new[] { "0" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter("Reference", "\u53c2\u7167", "centroid", new[] { "centroid", "chief" }),
                BoolParameter("ShowDiffractionLimit", "显示衍射极限", "false"),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("RemoveVignetting", "移除渐晕", "true")
            },
            "RMS vs Focus" => new[]
            {
                IntParameter("FocusDensity", "\u79bb\u7126\u5bc6\u5ea6", "16", 2, 100),
                DoubleParameter("MinimumFocus", "\u6700\u5c0f\u79bb\u7126", "-0.01", -1_000_000, 1_000_000, 0.001),
                DoubleParameter("MaximumFocus", "\u6700\u5927\u79bb\u7126", "0.01", -1_000_000, 1_000_000, 0.001),
                IntParameter("NumRings", "光瞳采样（GQ 环数 / RA 每边点数）", "6", 1, 1024),
                ChoiceParameter("Method", "计算方法", "GQ", new[] { "GQ", "RA" }),
                IntParameter("GaussianAzimuthalSamples", "GQ 角向点数", "6", 1, 72),
                ChoiceParameter("Data", "数据", "wavefront", new[] { "spot", "wavefront" }),
                ChoiceParameter("Distribution", "\u91c7\u6837\u65b9\u6cd5", "hexapolar", distributionChoices),
                ChoiceParameter(
                    "WavelengthNumber",
                    "\u6ce2\u957f",
                    "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Reference", "\u53c2\u7167", "chief", new[] { "centroid", "chief" }),
                BoolParameter("ShowDiffractionLimit", "显示衍射极限", "false"),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("RemoveVignetting", "移除渐晕", "true")
            },
            "RMS Field Map" => new[]
            {
                IntParameter("XFieldSamples", "X 视场采样点数", "21", 3, 101),
                IntParameter("YFieldSamples", "Y 视场采样点数", "21", 3, 101),
                DoubleParameter("XFieldWidth", "X 视场半宽（0 为自动）", "0", 0, 1_000_000, 0.1),
                DoubleParameter("YFieldWidth", "Y 视场半宽（0 为自动）", "0", 0, 1_000_000, 0.1),
                IntParameter("NumRings", "光瞳采样（GQ 环数 / RA 每边点数）", "6", 1, 1024),
                ChoiceParameter("Method", "计算方法", "GQ", new[] { "GQ", "RA" }),
                IntParameter("GaussianAzimuthalSamples", "GQ 角向点数", "12", 1, 72),
                ChoiceParameter("Data", "数据", "wavefront", new[] { "spot", "wavefront" }),
                ChoiceParameter("Distribution", "\u91c7\u6837\u65b9\u6cd5", "hexapolar", distributionChoices),
                ChoiceParameter(
                    "WavelengthNumber",
                    "\u6ce2\u957f",
                    "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Reference", "\u53c2\u7167", "chief", new[] { "centroid", "chief" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("RemoveVignetting", "移除渐晕", "true")
            },
            "RMS Wavefront vs Field" => new[]
            {
                IntParameter("RayDensity", "光瞳采样（GQ 环数 / RA 每边点数）", "6", 1, 1024),
                IntParameter("FieldDensity", "视场密度", "15", 1, 200),
                ChoiceParameter("Method", "计算方法", "GQ", new[] { "GQ", "RA" }),
                IntParameter("GaussianAzimuthalSamples", "GQ 角向点数", "6", 1, 72),
                ChoiceParameter("Reference", "参照", "chief", new[] { "chief", "centroid" }),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长（0 为全部）",
                    "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("ScanType", "视场方向", "+y", new[] { "+y", "+x", "-y", "-x" }),
                BoolParameter("RemoveVignettingFactors", "移除渐晕因子", "true"),
                BoolParameter("UsePolarization", "使用偏振", "false")
            },
            "Zernike vs Field" => new[]
            {
                IntParameter("FieldDensity", "视场密度", "20", 2, 200),
                IntParameter("NumRings", "六角采样环数", "12", 2, 32),
                IntParameter("ZernikeTerms", "Zernike 系数项数", "8", 1, 128),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray())
            },
            "Through Focus" => new[]
            {
                IntParameter("RayDensity", "光线密度", "6", 1, 32),
                ChoiceParameter("Pattern", "样式", "六边", new[] { "六边", "矩形", "随机", "Sobol", "环形" }),
                ChoiceParameter("ColorRaysBy", "颜色显示", "波长", new[] { "波长", "视场" }),
                ChoiceParameter("Reference", "参照", "主光线", new[] { "主光线", "质心" }),
                DoubleParameter("DefocusStepMicrometers", "离焦步长（无焦像面 mD／其余 µm）", "50", 0, 1_000_000, 1),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("ShowAiryDisk", "显示艾里斑", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                ChoiceParameter("DisplayScale", "显示缩放", "比例尺", new[] { "比例尺", "坐标轴" }),
                DoubleParameter("PlotScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("ScatterRays", "散射光线", "false"),
                BoolParameter("UseSymbols", "使用标注", "true")
            },
            "Fourier Through Focus MTF" => new[]
            {
                ChoiceParameter("Sampling", "采样", "64", fftSamplingChoices),
                DoubleParameter("DeltaFocus", CurrentOptic.ImageSpaceAfocal ? "离焦范围 (±D)" : "离焦范围 (±mm)", "0.1", 0, 10, 0.01),
                DoubleParameter("Frequency", $"频率 ({mtfFrequencyUnit})", CurrentOptic.ImageSpaceAfocal
                    ? MtfScanFrequencyPreset(0).ToString("G12", CultureInfo.InvariantCulture) : "0", 0, 10000, CurrentOptic.ImageSpaceAfocal ? 0.01 : 1),
                IntParameter("NumberOfSteps", "步长数", "5", 1, 101),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256),
                ChoiceParameter("Type", "类型", "调制", new[] { "调制", "实部", "虚部", "相位", "方波" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("UseDashes", "使用虚线", "false")
            },
            "Huygens Through Focus MTF" => new[]
            {
                BoolParameter("UseCheckedFocusedPupil", "校验轴对称瞳孔积分", "false"),
                ChoiceParameter("PupilSampling", "瞳面采样", "64", new[] { "32", "64", "128", "256", "512" }),
                ChoiceParameter("ImageSampling", "图像采样", "32", new[] { "32", "64", "128", "256", "512" }),
                DoubleParameter("ImageDeltaMicrometers", CurrentOptic.ImageSpaceAfocal ? "图像间隔 (mrad，0 为自动)" : "图像间隔 (µm，0 为自动)", "0", 0, 1000, 0.1),
                DoubleParameter("DeltaFocus", CurrentOptic.ImageSpaceAfocal ? "离焦范围 (±D)" : "离焦范围 (±mm)", "0.1", 0, 10, 0.01),
                DoubleParameter("SpatialFrequency", $"空间频率 ({mtfFrequencyUnit})", MtfScanFrequencyPreset(20).ToString("G12", CultureInfo.InvariantCulture), 0, 10000, CurrentOptic.ImageSpaceAfocal ? 0.01 : 1),
                IntParameter("Steps", "步长数", "5", 1, 31),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256)
            },
            "Geometric Through Focus MTF" => new[]
            {
                ChoiceParameter("Sampling", "采样", "64", new[] { "32", "64", "128", "256", "512" }),
                DoubleParameter("DeltaFocus", CurrentOptic.ImageSpaceAfocal ? "离焦范围 (±D)" : "离焦范围 (±mm)", "0.1", 0, 10, 0.01),
                DoubleParameter("SpatialFrequency", $"空间频率 ({mtfFrequencyUnit})", MtfScanFrequencyPreset(50).ToString("G12", CultureInfo.InvariantCulture), 0, 10000, CurrentOptic.ImageSpaceAfocal ? 0.01 : 1),
                IntParameter("Steps", "步长数", "5", 1, 31),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256),
                ChoiceParameter("Distribution", "几何光线采样分布", "uniform", distributionChoices),
                BoolParameter("ScaleByDiffractionLimit", "几何结果乘以衍射极限包络", "true")
            },
            "Huygens MTF vs Field" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "64", new[] { "32", "64", "128", "256", "512" }),
                FourierFieldFrequencyParameter(1),
                FourierFieldFrequencyParameter(2),
                FourierFieldFrequencyParameter(3),
                FourierFieldFrequencyParameter(4),
                FourierFieldFrequencyParameter(5),
                FourierFieldFrequencyParameter(6),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                BoolParameter("UseDashes", "使用虚线", "false"),
                BoolParameter("RemoveVignettingFactors", "移除渐晕因子", "true"),
                IntParameter("FieldDensity", "视场密度", "10", 5, 100),
                ChoiceParameter("ScanType", "扫描方向", "+y", new[] { "+y", "+x", "-y", "-x" })
            },
            "Fourier MTF vs Field" => new[]
            {
                IntParameter("PupilSampling", "瞳面采样", "32", 2, 512),
                FourierFieldFrequencyParameter(1),
                FourierFieldFrequencyParameter(2),
                FourierFieldFrequencyParameter(3),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                FourierFieldFrequencyParameter(4),
                FourierFieldFrequencyParameter(5),
                FourierFieldFrequencyParameter(6)
            },
            "Geometric MTF vs Field" when CurrentOptic.ImageSpaceAfocal => new[]
            {
                FourierFieldFrequencyParameter(1), FourierFieldFrequencyParameter(2), FourierFieldFrequencyParameter(3),
                FourierFieldFrequencyParameter(4), FourierFieldFrequencyParameter(5), FourierFieldFrequencyParameter(6),
                IntParameter("PupilSampling", "瞳面/光线采样数", "32", 2, 512),
                IntParameter("FieldDensity", "视场密度", "21", 5, 100),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                ChoiceParameter("Distribution", "几何光线采样分布", "uniform", distributionChoices),
                BoolParameter("ScaleByDiffractionLimit", "几何结果乘以衍射极限包络", "true")
            },
            "Geometric MTF vs Field" => new[]
            {
                DoubleParameter("SpatialFrequency", $"空间频率 ({mtfFrequencyUnit})", "20", 0, 10000, 1),
                IntParameter("PupilSampling", "瞳面/光线采样数", "32", 2, 512),
                IntParameter("ImageSize", "计算网格尺寸", "64", 4, 2048),
                DoubleParameter("PixelPitchMillimeters", CurrentOptic.ImageSpaceAfocal ? "惠更斯像素间距 (mrad)" : "惠更斯像素间距 (mm)", "0.005", 1e-6, 10, 0.001),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                ChoiceParameter("Distribution", "几何光线采样分布", "uniform", distributionChoices),
                BoolParameter("ScaleByDiffractionLimit", "几何结果乘以衍射极限包络", "true")
            },
            "FFT Surface MTF" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "64", mtfSamplingChoices),
                IntParameter("FieldNumber", "视场", "1", 1, Math.Max(1, CurrentOptic.Fields.Count)),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, CurrentOptic.Wavelengths.Count),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                ChoiceParameter("ShowAs", "显示为", "表面", new[] { "表面", "等高线", "灰度", "伪彩色" }),
                ChoiceParameter("Type", "数据类型", "Modulation", new[] { "Modulation", "Real", "Imaginary" }),
                ChoiceParameter("Rotation", "旋转 (°)", "0", new[] { "0", "90", "180", "270" }),
                DoubleParameter("DisplayScale", "垂直缩放", "1", 0.1, 10, 0.1)
            },
            "Huygens Surface MTF" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "32", mtfSamplingChoices),
                ChoiceParameter("ImageSampling", "图像采样", "32", mtfSamplingChoices),
                DoubleParameter("ImageDeltaMicrometers",
                    CurrentOptic.ImageSpaceAfocal ? "图像间隔 (mrad，0 为自动)" : "图像间隔 (µm，0 为自动)", "0", 0, 1000, 0.1),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                IntParameter("FieldNumber", "视场", "1", 1, Math.Max(1, CurrentOptic.Fields.Count)),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, CurrentOptic.Wavelengths.Count),
                ChoiceParameter("ShowAs", "显示为", "伪彩色", new[] { "灰度", "伪彩色" })
            },
            "FFT MTF Map" or "Geometric MTF Map" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "32", mtfSamplingChoices),
                DoubleParameter("SpatialFrequency", $"空间频率 ({mtfFrequencyUnit})", "20", 0, 10000, 1),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, CurrentOptic.Wavelengths.Count),
                IntParameter("ReferenceFieldNumber", "参考视场（0 为原点）", "0", 0, CurrentOptic.Fields.Count),
                ChoiceParameter("Data", "MTF 数据", "Average", CanonicalAnalysisName(analysisName) == "FFT MTF Map"
                    ? new[] { "Tangential", "Sagittal", "Average", "Min", "Max" } : new[] { "Tangential", "Sagittal", "Average" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                DoubleParameter("XFieldWidth", $"X 视场全宽 ({mtfFieldUnit}，0 为自动)", "0", 0, 1000000, 1),
                DoubleParameter("YFieldWidth", $"Y 视场全高 ({mtfFieldUnit}，0 为自动)", "0", 0, 1000000, 1),
                IntParameter("XFieldSamples", "X 视场采样点数", "9", 2, 101),
                IntParameter("YFieldSamples", "Y 视场采样点数", "9", 2, 101),
                ChoiceParameter("ShowAs", "显示为", "伪彩色", new[] { "灰度", "伪彩色" }),
                BoolParameter("RemoveVignettingFactors", "移除渐晕因子", "true"),
                BoolParameter("FixedColorScale", "色标固定为 0–1", "false")
            },
            "Telecentricity" => new[]
            {
                ChoiceParameter("WavelengthNumber", "波长（0 为全部）", "0",
                    Enumerable.Range(0, CurrentOptic.Wavelengths.Count + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray())
            },
            "Angle vs Image Height" => new[]
            {
                IntParameter("FieldDensity", "视场密度", "20", 2, 200),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    Math.Max(
                            1,
                            CurrentOptic.Wavelengths
                                .Select((wavelength, index) => (wavelength, index))
                                .FirstOrDefault(item => item.wavelength.IsPrimary)
                                .index + 1)
                        .ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray())
            },
            "Angle vs Image Height - Through Pupil" => new[]
            {
                IntParameter("SurfaceIndex", "测量表面序号", "-1", -128, 128),
                ChoiceParameter("Axis", "测量轴", "Y", new[] { "Y", "X" }),
                IntParameter("NumPoints", "采样点数", "128", 2, 1024)
            },
            "Angle vs Image Height - Through Field" => new[]
            {
                IntParameter("SurfaceIndex", "测量表面序号", "-1", -128, 128),
                ChoiceParameter("Axis", "测量轴", "Y", new[] { "Y", "X" })
            },
            "Cardinal Points Data" => new[]
            {
                ChoiceParameter(
                    "ReferenceSurfaceNumber",
                    "参考面",
                    (CurrentOptic.SurfaceGroup.Items.LastOrDefault()?.Number ?? 0)
                        .ToString(CultureInfo.InvariantCulture),
                    CurrentOptic.SurfaceGroup.Items
                        .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray())
            },
            "Vignetting Diagram" => new[]
            {
                IntParameter("RayDensity", "光线密度", "10", 5, 128),
                IntParameter("FieldDensity", "视场密度", "21", 2, 201)
            },
            "Relative Illumination" => new[]
            {
                IntParameter("RayDensity", "光线密度", "10", 5, 128),
                IntParameter("FieldDensity", "视场密度", "21", 2, 201),
                IntParameter("WavelengthNumber", "波长序号（0=主波长）", "0", 0, 128),
                ChoiceParameter(
                    "ScanDirection",
                    "扫描方向",
                    "+y",
                    new[] { "+y", "+x", "-y", "-x" }),
                BoolParameter("RemoveVignettingFactors", "移除渐晕因子", "true"),
                BoolParameter("UsePolarization", "偏振损耗（透明介质）", "false")
            },
            "Incoherent Irradiance" => new[]
            {
                IntParameter("NumRays", "光线数", "5", 1, 100000),
                IntParameter("ResolutionX", "X 分辨率", "128", 1, 1024),
                IntParameter("ResolutionY", "Y 分辨率", "128", 1, 1024),
                IntParameter("DetectorSurfaceIndex", "探测器表面序号", "-1", -128, 128),
                BoolParameter("UseSurfaceSamplingWindow", "无物理孔径时按表面半口径采样", "true"),
                ChoiceParameter("Distribution", "瞳孔采样分布", "random", distributionChoices),
                BoolParameter("Normalized", "归一化显示", "true")
            },
            "Radiant Intensity" => new[]
            {
                IntParameter("AngularBinsX", "X 角度分箱", "101", 1, 1024),
                IntParameter("AngularBinsY", "Y 角度分箱", "101", 1, 1024),
                IntParameter("NumRays", "光线数", "2048", 1, 200000),
                IntParameter("ReferenceSurfaceIndex", "参考表面序号", "-1", -128, 128),
                ChoiceParameter("Distribution", "瞳孔采样分布", "random", distributionChoices),
                BoolParameter("UseAbsoluteUnits", "使用绝对单位", "true")
            },
            "PSF" => new[]
            {
                ChoiceParameter("FourierSamplingMode", "采样策略", "按需加密", new[] { "按需加密", "固定采样", "验证原采样", "自适应精度" }),
                ChoiceParameter("FourierMaximumSampling", "验证/自适应采样上限", DefaultFourierRecoveryLimit("PSF").ToString(CultureInfo.InvariantCulture), new[] { "128", "256", "512", "1024", "2048", "4096", "8192" }),
                DoubleParameter("FourierRelativeAccuracy", "验证/自适应相对RMS目标", "0.001", 0.000001, 0.01, 0.001),
                ChoiceParameter(
                    "Sampling",
                    "采样",
                    "64 x 64",
                    new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512", "1024 x 1024", "2048 x 2048" }),
                ChoiceParameter(
                    "Display",
                    "显示",
                    "128 x 128",
                    new[] { "64 x 64", "128 x 128", "256 x 256", "512 x 512" }),
                ChoiceParameter("Rotation", "旋转", "0", new[] { "0", "90", "180", "270" }),
                DoubleParameter(
                    "ImageDeltaMicrometers",
                    "像面间距（0 自动，负数不拉伸）",
                    "0",
                    -1_000_000,
                    1_000_000,
                    0.1),
                BoolParameter("UsePolarization", "偏振加权（标量近似，Experimental）", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        CurrentOptic.Wavelengths.Select((wavelength, index) =>
                            $"{index + 1} - {wavelength.Micrometers:0.0000} µm"))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                ChoiceParameter("Type", "类型", "线性", new[] { "线性", "对数" }),
                ChoiceParameter(
                    "DisplayAs",
                    "显示为",
                    "伪彩色",
                    new[] { "伪彩色", "等高线", "表面" }),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                BoolParameter("Normalized", "归一化", "false")
            },
            "FFT PSF Cross Section" => new[]
            {
                ChoiceParameter("FourierSamplingMode", "采样策略", "按需加密", new[] { "按需加密", "固定采样", "验证原采样", "自适应精度" }),
                ChoiceParameter("FourierMaximumSampling", "验证/自适应采样上限", DefaultFourierRecoveryLimit("FFT PSF Cross Section").ToString(CultureInfo.InvariantCulture), new[] { "128", "256", "512", "1024", "2048", "4096" }),
                DoubleParameter("FourierRelativeAccuracy", "验证/自适应相对RMS目标", "0.001", 0.000001, 0.01, 0.001),
                ChoiceParameter(
                    "Sampling",
                    "采样",
                    "64 x 64",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512", "1024 x 1024",
                        "2048 x 2048", "4096 x 4096", "8192 x 8192", "16384 x 16384" }),
                ChoiceParameter("Row", "行", "中心", new[] { "中心" }),
                DoubleParameter("GraphScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("UsePolarization", "偏振加权（标量近似，Experimental）", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        CurrentOptic.Wavelengths.Select((wavelength, index) =>
                            $"{index + 1} - {wavelength.Micrometers:0.0000} µm"))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                ChoiceParameter(
                    "Type",
                    "类型",
                    "X-线性",
                    new[] { "X-线性", "Y-线性", "X-对数", "Y-对数" }),
                BoolParameter("Normalized", "归一化", "false")
            },
            "FFT Line Edge Spread" => new[]
            {
                ChoiceParameter(
                    "Sampling",
                    "采样",
                    "64 x 64",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                ChoiceParameter("Spread", "扩散", "线", new[] { "线", "边缘" }),
                DoubleParameter("GraphScaleMicrometers", "图形缩放", "0", 0, 1_000_000, 0.1),
                BoolParameter("UsePolarization", "偏振加权（标量近似，Experimental）", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        CurrentOptic.Wavelengths.Select((wavelength, index) =>
                            $"{index + 1} - {wavelength.Micrometers:0.0000} µm"))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                ChoiceParameter(
                    "Type",
                    "类型",
                    "X-线性",
                    new[] { "X-线性", "Y-线性", "X-对数", "Y-对数" }),
                BoolParameter("UseCoherentPsf", "使用相干 PSF", "false")
            },
            "MTF" => new[]
            {
                ChoiceParameter("Sampling", "采样", "64", fftSamplingChoices.Concat(new[] { "1024", "2048" }).Distinct().ToArray()),
                DoubleParameter("MaximumFrequency", $"最大频率 ({mtfFrequencyUnit}，0 为默认)", "0", 0, 10000, 10),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256),
                IntParameter("SurfaceNumber", "表面（0 为像面）", "0", 0, 1024),
                ChoiceParameter("Type", "类型", "调制", new[] { "调制", "实部", "虚部", "相位", "方波" }),
                BoolParameter("ShowDiffractionLimit", "显示衍射极限", "false"),
                BoolParameter("UsePolarization", "偏振加权（标量近似，Experimental）", "false"),
                BoolParameter("UseDashes", "使用虚线", "false")
            },
            "Huygens PSF" => new[]
            {
                ChoiceParameter("AfocalIntegration", "无焦瞳孔积分（标量）", "原生有限单元",
                    CurrentOptic.ImageSpaceAfocal ? new[] { "原生有限单元", "高阶圆瞳积分", "收敛校验圆瞳积分" } : new[] { "原生有限单元" }),
                BoolParameter("UseCheckedFocusedPupil", "校验轴对称瞳孔积分", "false"),
                ChoiceParameter(
                    "PupilSampling",
                    "光瞳采样",
                    "32 x 32",
                    CurrentOptic.ImageSpaceAfocal ? new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128" }
                        : new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512",
                            "1024 x 1024", "2048 x 2048", "4096 x 4096" }),
                ChoiceParameter(
                    "ImageSampling",
                    "像面采样",
                    "32 x 32",
                    new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128" }),
                DoubleParameter(
                    "ImageDeltaMicrometers",
                    CurrentOptic.ImageSpaceAfocal ? "像面采样间距 (mrad，0 为自动)" : "像面采样间距 (µm，0 为自动)",
                    "0",
                    0,
                    1_000_000,
                    0.1),
                ChoiceParameter("Rotation", "旋转", "0", new[] { "0", "90", "180", "270" }),
                BoolParameter("UsePolarization", "使用偏振（按系统输入，受限）", "false"),
                BoolParameter("UseCentroid", "使用质心", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        CurrentOptic.Wavelengths.Select((wavelength, index) =>
                            $"{index + 1} - {wavelength.Micrometers:0.0000} µm"))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                ChoiceParameter("Type", "类型", "线性", new[] { "线性", "对数" }),
                ChoiceParameter(
                    "DisplayAs",
                    "显示为",
                    "伪彩色",
                    new[] { "伪彩色", "等高线", "表面" }),
                BoolParameter("Normalized", "归一化", "false")
            },
            "Huygens PSF Cross Section" => new[]
            {
                ChoiceParameter("AfocalIntegration", "无焦瞳孔积分（标量）", "原生有限单元",
                    CurrentOptic.ImageSpaceAfocal ? new[] { "原生有限单元", "高阶圆瞳积分", "收敛校验圆瞳积分" } : new[] { "原生有限单元" }),
                BoolParameter("UseCheckedFocusedPupil", "校验轴对称瞳孔积分", "false"),
                ChoiceParameter("PupilSampling", "光瞳采样", "32",
                    CurrentOptic.ImageSpaceAfocal ? new[] { "16", "32", "64", "128" }
                        : new[] { "16", "32", "64", "128", "256", "512", "1024", "2048", "4096" }),
                ChoiceParameter("ImageSampling", "像面采样", "32", new[] { "16", "32", "64", "128" }),
                DoubleParameter("ImageDeltaMicrometers", CurrentOptic.ImageSpaceAfocal ? "像面采样间距 (mrad，0 为自动)" : "像面采样间距 (µm，0 为自动)", "0", 0, 1000, 0.1),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场", "1", 1, 256),
                ChoiceParameter("ProfileType", "截面", "X", new[] { "X", "Y", "Both" }),
                BoolParameter("UsePolarization", "使用偏振（按系统输入，受限）", "false"),
                BoolParameter("UseCentroid", "使用质心", "false")
            },
            "Huygens MTF" => new[]
            {
                ChoiceParameter("AfocalIntegration", "无焦瞳孔积分（标量）", "原生有限单元",
                    CurrentOptic.ImageSpaceAfocal ? new[] { "原生有限单元", "高阶圆瞳积分", "收敛校验圆瞳积分" } : new[] { "原生有限单元" }),
                ChoiceParameter("PupilSampling", "瞳面采样", "32", new[] { "32", "64", "128", "256", "512" }),
                ChoiceParameter("ImageSampling", "图像采样", "32", new[] { "32", "64", "128", "256", "512" }),
                DoubleParameter("ImageDeltaMicrometers", CurrentOptic.ImageSpaceAfocal ? "图像间隔 (mrad，0 为自动)" : "图像间隔 (µm，0 为自动)", "0", 0, 1000, 0.1),
                DoubleParameter("MaximumFrequency", $"最大频率 ({mtfFrequencyUnit}，0=自动)", "0", 0, 10000, 10),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256)
            },
            "Geometric MTF" => new[]
            {
                IntParameter("NumRays", "光线数", "32", 2, 10000),
                IntParameter("PlotPointCount", "曲线采样点数", "128", 2, 2048),
                ChoiceParameter("Distribution", "瞳孔采样分布", "uniform", distributionChoices),
                DoubleParameter("MaximumFrequency", "最大频率（0=截止）", "0", 0, 10000, 10),
                IntParameter("WavelengthNumber", "波长（0 为全部）", "0", 0, 256),
                IntParameter("FieldNumber", "视场（0 为全部）", "0", 0, 256),
                BoolParameter("ScaleByDiffractionLimit", "乘以衍射极限包络", "true")
            },
            "Sampled MTF" => new[]
            {
                IntParameter("PupilSampling", "瞳面采样数", "32", 8, 512),
                IntParameter("ZernikeTerms", "Zernike 拟合项数", "37", 1, 128),
                IntParameter("PlotPointCount", "曲线采样点数", "128", 2, 2048),
                DoubleParameter("MaximumFrequency", "最大频率（0=截止）", "0", 0, 10000, 10)
            },
            "Contrast Loss Map" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "97", new[] { "13", "17", "25", "33", "49", "65", "81", "97" }),
                DoubleParameter("Frequency", CurrentOptic.ImageSpaceAfocal
                    ? "空间频率 (cycles/mrad，0=5%截止)" : "空间频率 (cycles/mm，0=5%截止)", "0", 0, 10000, 1),
                BoolParameter("Normalize", "归一化", "false"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                BoolParameter("ShowOPD", "显示 OPD", "false")
            },
            "Optical Path Difference" => new[]
            {
                DoubleParameter("GraphScale", "图形缩放", "0", 0, 1_000_000, 0.1),
                IntParameter("NumberOfRays", "光线数", "20", 1, 4096),
                BoolParameter("UseDashes", "使用虚线", "false"),
                BoolParameter("VignettedPupil", "渐晕光瞳", "true"),
                BoolParameter("CheckApertures", "检查孔径", "true"),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "所有",
                    new[] { "所有" }.Concat(
                        Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                            .Select(index => index.ToString(CultureInfo.InvariantCulture))).ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray())
            },
            "Wavefront Map" or "Wavefront" => new[]
            {
                ChoiceParameter(
                    "Sampling",
                    "采样",
                    "64 x 64",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                ChoiceParameter("Rotation", "旋转", "0", new[] { "0", "90", "180", "270" }),
                DoubleParameter("DisplayScale", "缩放", "1", 0.01, 1_000, 0.1),
                ChoiceParameter("Apodization", "偏振", "无", new[] { "无", "高斯" }),
                BoolParameter("ReferenceChiefRay", "参考主光线", "false"),
                BoolParameter("ReferenceToPrimary", "参考主波长", "false"),
                BoolParameter("UseExitPupilShape", "使用出瞳形状", "true"),
                ChoiceParameter("ExitPupilGeometry", "出瞳模型", "F 数近似", new[] { "F 数近似", "三维光阑像" }),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                ChoiceParameter(
                    "SurfaceNumber",
                    "表面",
                    "像面",
                    new[] { "像面" }.Concat(
                        CurrentOptic.SurfaceGroup.Items
                            .Where(surface => surface.Number > 0)
                            .Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()),
                ChoiceParameter("DisplayAs", "显示为", "表面", new[] { "表面", "等高线", "二维热力图" }),
                BoolParameter("RemoveTilt", "除去倾斜", "false"),
                DoubleParameter("PupilSx", "Sx", "0", -10, 10, 0.01),
                DoubleParameter("PupilSy", "Sy", "0", -10, 10, 0.01),
                DoubleParameter("PupilSr", "Sr", "1", 0.000001, 10, 0.01)
            },
            "Physical Optics Propagation" => PhysicalOpticsParameters(),
            "Foucault Analysis" => new[]
            {
                ChoiceParameter("FoucaultPropagation", "传播方式", "焦面 FFT 再成像",
                    new[] { "焦面 FFT 再成像", "物理平面标量角谱", "物理平面矢量角谱" }),
                DoubleParameter("KnifeDistanceMillimeters", "参考面至刀口：mm", "0", 0, 1_000_000, 1),
                DoubleParameter("ObservationDistanceMillimeters", "刀口至观察面：mm", "0", 0, 1_000_000, 1),
                DoubleParameter("ObservationHalfWidthMillimeters", "观察半宽：mm（0 自动）", "0", 0, 1_000_000, 0.1),
                ChoiceParameter(
                    "Sampling",
                    "采样",
                    "32 x 32",
                    new[] { "16 x 16", "32 x 32", "64 x 64", "128 x 128" }),
                ChoiceParameter("Type", "类型", "线性", new[] { "线性", "对数" }),
                ChoiceParameter("DisplayAs", "显示为", "灰度", new[] { "灰度", "伪彩色" }),
                ChoiceParameter(
                    "KnifeEdge",
                    "刀口",
                    "水平线上",
                    new[] { "水平线上", "水平线下", "垂直线左", "垂直线右" }),
                FileParameter("ReferenceFile", "参考阴影图"),
                ChoiceParameter("DataSource", "数据", "计算的", new[] { "计算的", "参考图", "差异" }),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray()),
                DoubleParameter("YPositionMicrometers", CurrentOptic.ImageSpaceAfocal
                    ? "刀口位置：mrad（FFT）/µm（物理平面）" : "刀口位置：µm", "0", -1_000_000, 1_000_000, 0.1),
                BoolParameter("UsePolarization", "使用偏振", "false")
            },
            "Interferogram" => new[]
            {
                ChoiceParameter("Sampling", "瞳面采样", "64 x 64", new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512" }),
                ChoiceParameter("SurfaceNumber", "分析面", "-1 - 像面", new[] { "-1 - 像面" }.Concat(CurrentOptic.SurfaceGroup.Items.Skip(1).SkipLast(1).Select(surface => surface.Number.ToString(CultureInfo.InvariantCulture))).ToArray()),
                DoubleParameter("ScaleFactor", "条纹数/波长", "1", 0.001, 1000, 0.1),
                ChoiceParameter("ShowAs", "显示为", "灰度", new[] { "灰度", "伪彩色", "等高线" }),
                ChoiceParameter("WavelengthNumber", "波长", primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture), Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count)).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("FieldNumber", "视场", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count)).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()),
                DoubleParameter("XTilt", "X 倾斜（条纹）", "0", -1000, 1000, 0.1),
                DoubleParameter("YTilt", "Y 倾斜（条纹）", "0", -1000, 1000, 0.1),
                ChoiceParameter("Beam1", "光束 1", "-1 - 当前结构", new[] { "-1 - 当前结构", "0 - 参考光束" }.Concat(interferogramConfigurations).ToArray()),
                ChoiceParameter("Beam2", "光束 2", "0 - 参考光束", new[] { "0 - 参考光束", "-1 - 当前结构" }.Concat(interferogramConfigurations).ToArray()),
                BoolParameter("RefBeamToVertex", "参考光束到顶点（倍率须为 1）", "false"),
                BoolParameter("UseExitPupilShape", "使用出瞳形状", "true"),
                BoolParameter("ConsiderPathLengthDifference", "考虑光程差", "false"),
                new AnalysisParameterDescriptor("ContourFormat", "等高线格式（间隔或空格分隔值）", AnalysisParameterKind.Text, ""),
                DoubleParameter("PupilSx", "子孔径 Sx", "0", -1, 1, 0.01),
                DoubleParameter("PupilSy", "子孔径 Sy", "0", -1, 1, 0.01),
                DoubleParameter("PupilSr", "子孔径 Sr", "1", 0.000001, 1, 0.01)
            },
            "Centroid Sphere Wavefront" or "Best Fit Sphere Wavefront" => new[]
            {
                IntParameter("NumRings", "六角采样环数", "8", 2, 32),
                IntParameter("MapSize", "波前图尺寸", "65", 17, 257),
                DoubleParameter("RobustTrimStandardDeviations", "鲁棒裁剪 sigma", "3", 0, 10, 0.5),
                ChoiceParameter("WavelengthNumber", "波长", "0",
                    Enumerable.Range(0, Math.Max(1, CurrentOptic.Wavelengths.Count) + 1)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("FieldNumber", "视场", "1",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray())
            },
            "Zernike Fringe" => new[]
            {
                ChoiceParameter(
                    "PupilSampling",
                    "\u77b3\u9762\u91c7\u6837",
                    "32 x 32",
                    new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                IntParameter("ZernikeTerms", "Zernike \u62df\u5408\u9879\u6570", "37", 1, 128),
                ChoiceParameter(
                    "WavelengthNumber",
                    "\u6ce2\u957f",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "\u89c6\u573a",
                    "1 - \u8f74\u4e0a\u89c6\u573a",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - \u8f74\u4e0a\u89c6\u573a"
                            : $"{index} - \u89c6\u573a {index}")
                        .ToArray())
            },
            "Zernike Standard" => new[]
            {
                ChoiceParameter("PupilSampling", "瞳面采样", "32 x 32", new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                IntParameter("ZernikeTerms", "Zernike 拟合项数", "37", 1, 128),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray())
            },
            "Zernike Annular" => new[]
            {
                ChoiceParameter("PupilSampling", "瞳面采样", "32 x 32", new[] { "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                IntParameter("ZernikeTerms", "Zernike 拟合项数", "37", 1, 128),
                DoubleParameter("ObscurationRatio", "遮光", "0.5", 0, 0.95, 0.01),
                ChoiceParameter(
                    "WavelengthNumber",
                    "波长",
                    primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .ToArray()),
                ChoiceParameter(
                    "FieldNumber",
                    "视场",
                    "1 - 轴上视场",
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count))
                        .Select(index => index == 1
                            ? "1 - 轴上视场"
                            : $"{index} - 视场 {index}")
                        .ToArray())
            },
            "Zernike" => new[]
            {
                IntParameter("NumRings", "六角采样环数", "15", 1, 32),
                IntParameter("ZernikeTerms", "Zernike 拟合项数", "37", 1, 128),
                IntParameter("MapSize", "波前图尺寸", "65", 17, 257)
            },
            "Geometric Image Analysis" => new[]
            {
                ChoiceParameter("DisplayAs", "显示方式", "GrayScale", new[] { "GrayScale", "FalseColor", "SpotDiagram" }),
                IntParameter("DetectorPixels", "探测器像素数（0 旧模式）", "100", 0, 1024),
                DoubleParameter("DetectorWidthMm", "探测器宽度 (mm，0 自动)", "0", 0, 1_000_000, 0.001),
                IntParameter("RaysX1000", "探测光线数（千条）", "50", 1, 5000),
                IntParameter("FieldNumber", "视场（探测模式）", "1", 1, Math.Max(1, CurrentOptic.Fields.Count)),
                IntParameter("WavelengthNumber", "波长（探测模式，0 全部）", "0", 0, CurrentOptic.Wavelengths.Count),
                IntParameter("SurfaceNumber", "表面（探测模式，0 像面）", "0", 0, CurrentOptic.SurfaceGroup.Items.Count - 1),
                FileParameter("SourceFile", "导入文件"),
                ChoiceParameter("SourceImage", "输入图像", "分辨率靶标",
                    new[] { "彩色测试卡", "分辨率靶标", "畸变网格", "西门子星" }),
                ChoiceParameter("ImageSize", "图像尺寸", "64",
                    new[] { "32", "64", "128", "256" }),
                IntParameter("NumRays", "每点光线数", "8", 2, 128),
                DoubleParameter("FieldHeight", CurrentOptic.FieldDefinition == FieldDefinitionKind.Angle ? "光源全宽 (°)" : "光源全宽 (mm)", "1", 0, 1_000_000, 0.1),
                ChoiceParameter("SourceDistribution", "光源分布", "Uniform", new[] { "Uniform", "Lambertian" }),
                DoubleParameter("RotationDegrees", "光源旋转 (°)", "0", -36000, 36000, 1),
                BoolParameter("OddParity", "上下翻转光源", "false"),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                DoubleParameter("NA", "数值孔径截止（0 关闭）", "0", 0, 100, .01),
                DoubleParameter("TotalWatts", "光源总功率 (W)", "1", .000000001, 1e12, .1),
                ChoiceParameter("Reference", "坐标参考", "ChiefRay", new[] { "ChiefRay", "SurfaceVertex", "PrimaryChiefRay", "Centroid" }),
                BoolParameter("PixelInterpolation", "像素间能量插值", "false"),
                BoolParameter("RemoveVignettingFactors", "移除渐晕因子", "false"),
                BoolParameter("DeleteVignetted", "删除渐晕光线", "true"),
                BoolParameter("ScatterRays", "统计散射光线", "false"),
                IntParameter("Oversampling", "过采样", "1", 1, 16),
                IntParameter("GuardBand", "保护带", "4", 0, 512),
                BoolParameter("RelativeIllumination", "相对照度", "true"),
                ChoiceParameter("AberrationMode", "像差模式", "Geometric",
                    new[] { "Geometric", "None" })
            },
            "Geometric Bitmap Image Analysis" => new[]
            {
                FileParameter("SourceFile", "导入文件"),
                ChoiceParameter("ImageSize", "图像尺寸", "64",
                    new[] { "32", "64", "128", "256" }),
                IntParameter("RaysPerPixel", "每像素光线数", "8", 2, 128),
                DoubleParameter("FieldHeight", "视场高度", "0", 0, 1_000_000, 0.1),
                IntParameter("Oversampling", "过采样", "1", 1, 16),
                IntParameter("GuardBand", "保护带", "4", 0, 512),
                BoolParameter("RelativeIllumination", "相对照度", "true"),
                ChoiceParameter("AberrationMode", "像差模式", "Geometric",
                    new[] { "Geometric", "None" })
            },
            "Light Source Analysis" => new[]
            {
                ChoiceParameter("Resolution", "采样分辨率", "65",
                    new[] { "33", "65", "129", "257" }),
                IntParameter("NumRays", "光线数", "2048", 32, 200000)
            },
            "Partially Coherent Image Analysis" => new[]
            {
                ChoiceParameter("WavelengthNumber", "波长", primaryWavelengthNumber.ToString(CultureInfo.InvariantCulture),
                    Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count)).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("ImageSize", "图像尺寸", "64",
                    new[] { "32", "64", "128", "256" }),
                ChoiceParameter("PupilSampling", "瞳面采样", "16 x 16",
                    new[] { "8 x 8", "16 x 16", "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512" }),
                ChoiceParameter("CoherenceFunction", "空间相干函数", "Uniform", new[] { "Uniform", "Gaussian", "Sinc" }),
                ChoiceParameter("CoherenceMethod", "空间相干求解方式", "ExactSourcePairs",
                    new[] { "ExactSourcePairs", "FiniteCorrelationWindow", "FourierModes" }),
                DoubleParameter("CoherenceFraction", "傅里叶模态保留比例", "0.98", 0.01, 0.98, 0.01),
                DoubleParameter("PsfEnergyFraction", "PSF 能量比例（0 手动尺寸）", "0", 0, 0.98, 0.01),
                ChoiceParameter("CoherenceSampling", "相干函数采样", "64 x 64",
                    new[] { "0（随 PSF 尺寸）", "2 x 2", "4 x 4", "8 x 8", "16 x 16", "32 x 32", "64 x 64", "128 x 128", "256 x 256", "512 x 512" }),
                DoubleParameter("Coherence", "常数模型互相干度 γ", "0.5", 0, 1, 0.05),
                DoubleParameter("Alpha", "Gaussian/Sinc 尺度 α (mm)", "0.001", 0.000000001, 1_000_000, 0.001),
                DoubleParameter("FileSize", "像面源图全宽 mm（0 自动）", "0", 0, 1_000_000, 0.001),
                BoolParameter("NormalizeImagePeak", "图像峰值归一化", "false"),
                ChoiceParameter("PsfSize", "复响应核尺寸", "32", new[] { "16", "32", "64", "128", "256" }),
                DoubleParameter("PixelSize", "像素间距 mm（0 自动）", "0", 0, 1_000_000, 0.001),
                DoubleParameter("FieldHeight", "视场高度", "0", 0, 1_000_000, 0.1),
                IntParameter("Oversampling", "过采样", "1", 1, 16),
                IntParameter("GuardBand", "保护带", "16", 0, 512),
                BoolParameter("RelativeIllumination", "相对照度", "true")
            },
            "Extended Diffraction Image Analysis" => new[]
            {
                ChoiceParameter("SourceImage", "输入图像", "分辨率靶标",
                    new[] { "彩色测试卡", "分辨率靶标", "畸变网格", "西门子星" }),
                ChoiceParameter("ImageSize", "图像尺寸", "64",
                    new[] { "32", "64", "128", "256" }),
                ChoiceParameter("PupilSampling", "瞳面采样", "16 x 16",
                    new[] { "8 x 8", "16 x 16", "32 x 32", "64 x 64", "128 x 128" }),
                ChoiceParameter("FieldGrid", "视场 PSF 网格", "5",
                    new[] { "3", "5", "7", "9" }),
                DoubleParameter("FieldHeight", "视场高度", "0", 0, 1_000_000, 0.1),
                IntParameter("Oversampling", "过采样", "1", 1, 16),
                IntParameter("GuardBand", "保护带", "16", 0, 512),
                BoolParameter("RelativeIllumination", "相对照度", "true"),
                ChoiceParameter("AberrationMode", "像差模式", "Diffraction",
                    new[] { "Diffraction", "Geometric", "None" })
            },
            "Image Simulation" => new[]
            {
                ChoiceParameter(
                    "SourceImage",
                    "输入图像",
                    "彩色测试卡",
                    new[] { "彩色测试卡", "分辨率靶标", "畸变网格", "西门子星" }),
                ChoiceParameter("SourceMode", "源类型", "内置图像", new[] { "内置图像", "外部位图" }),
                FileParameter("SourceFile", "导入文件"),
                ChoiceParameter("PreviewReduction", "预览降采样倍数", "1", new[] { "1", "2", "4", "8" }),
                IntParameter("ImageWidth", "图像宽度", "64", 2, 2048),
                IntParameter("ImageHeight", "图像高度", "48", 2, 2048),
                DoubleParameter("FieldHeight", "视场高度", defaultFieldWidth, 0, 1_000_000, 0.1),
                ChoiceParameter("Oversampling", "过采样", "无", new[] { "无", "2 x", "4 x", "8 x", "16 x" }),
                ChoiceParameter("SourceFlip", "翻转位图", "无", new[] { "无", "水平", "垂直", "水平和垂直" }),
                ChoiceParameter("GuardBand", "安全宽度", "无", new[] { "无", "4", "8", "16", "32", "64" }),
                ChoiceParameter("SourceRotation", "旋转位图", "无", new[] { "无", "90°", "180°", "270°" }),
                ChoiceParameter("WavelengthNumber", "波长", "RGB", imageSimulationWavelengthChoices),
                ChoiceParameter("FieldNumber", "视场", imageSimulationFieldChoices[0], imageSimulationFieldChoices),
                ChoiceParameter("NumRays", "光瞳采样", "32 x 32",
                    new[] { "8 x 8", "16 x 16", "32 x 32", "64 x 64", "128 x 128" }),
                ChoiceParameter("PsfSize", "像面采样", "32 x 32",
                    new[] { "8 x 8", "16 x 16", "32 x 32", "64 x 64", "128 x 128", "256 x 256" }),
                ChoiceParameter("PsfGridColumns", "PSF-X点数", "3", new[] { "1", "3", "5", "7", "9", "11", "13", "15" }),
                ChoiceParameter("PsfGridRows", "PSF-Y点数", "3", new[] { "1", "3", "5", "7", "9", "11", "13", "15" }),
                BoolParameter("UsePolarization", "使用偏振", "false"),
                ChoiceParameter("AberrationMode", "像差", "几何的", new[] { "衍射", "几何的", "无" }),
                BoolParameter("ApplyFixedApertures", "应用固定孔径", "true"),
                BoolParameter("RelativeIllumination", "使用相对照度", "true"),
                ChoiceParameter("DisplayAs", "显示为", "仿真图", new[] { "仿真图", "源位图", "PSF 网格" }),
                ChoiceParameter("Reference", "参考", "主光线", new[] { "主光线", "质心" }),
                ChoiceParameter("ImageFlip", "翻转图像", "无", new[] { "无", "水平", "垂直", "水平和垂直" }),
                DoubleParameter("PixelSize", CurrentOptic.ImageSpaceAfocal ? "像素大小（方向余弦）" : "像素大小", "0", 0, 1_000_000, 0.001),
                IntParameter("DetectorXPixels", "X 像素", "0", 0, AnalysisResourceLimits.MaximumImageDimension),
                IntParameter("DetectorYPixels", "Y 像素", "0", 0, AnalysisResourceLimits.MaximumImageDimension),
                BoolParameter("CompressFrame", "压缩框架", "false"),
                FileParameter("OutputFile", "输出文件"),
                IntParameter("DistortionGridSize", "畸变采样网格", "9", 3, 33),
                IntParameter("DistortionPolynomialDegree", "畸变拟合阶数", "5", 1, 9)
            },
            "Polarization Ray Trace" or "Polarization Pupil Map" or "Polarization Transmission"
                or "Polarization Phase Aberration" or "Transmission Fan" => PolarizationParameters(descriptor.CanonicalKey),
            _ when Enum.GetValues<SurfaceAnalysisKind>().Any(k => SurfaceAnalysis.Key(k) == descriptor.CanonicalKey)
                => SurfaceParameters(Enum.GetValues<SurfaceAnalysisKind>().Single(k => SurfaceAnalysis.Key(k) == descriptor.CanonicalKey)),
            "Jones Pupil" => new[] { IntParameter("GridSize", "网格尺寸", "65", 3, 257) },
            ParaxialGaussianBeamAnalysis.Key => new[]
            {
                ChoiceParameter("WavelengthNumber", "波长", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count)).Select(n => n.ToString()).ToArray()),
                ChoiceParameter("SurfaceIndex", "表面", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 1)).Select(n => n.ToString()).ToArray()),
                ChoiceParameter("Axis", "方向", "Y", new[] { "Y", "X" }),
                DoubleParameter("EmbeddedWaist", "输入嵌入模束腰半径 (mm)", ".05", 1e-12, 1e9, .001),
                DoubleParameter("SurfaceOneToWaist", "面 1 到束腰 (mm)", "0", -1e9, 1e9, .01),
                DoubleParameter("MSquared", "M² 因子", "1", 1, 1e9, .1)
            },
            FiberCouplingAnalysis.Key => new[]
            {
                ChoiceParameter("WavelengthNumber", "波长", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count)).Select(n => n.ToString()).ToArray()),
                ChoiceParameter("FieldNumber", "视场", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.Fields.Count)).Select(n => n.ToString()).ToArray()),
                ChoiceParameter("Sampling", "瞳孔采样", "32", new[] { "32", "64", "128", "256", "512" }),
                BoolParameter("IgnoreSource", "忽略源光纤", "true"),
                DoubleParameter("SourceNA", "源光纤数值孔径", ".1", 1e-9, 1, .01),
                DoubleParameter("ReceiverNA", "接收光纤数值孔径", ".1", 1e-9, 1, .01),
                BoolParameter("Huygens", "使用惠更斯积分", "false")
            },
            GrinProfileAnalysis.Key => new[]
            {
                ChoiceParameter("SurfaceIndex", "表面", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 2))
                    .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("WavelengthNumber", "波长", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.Wavelengths.Count))
                    .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ChoiceParameter("Axis", "扫描方向", "Y", new[] { "X", "Y", "Z" }),
                DoubleParameter("MinimumCoordinate", "扫描起点 (mm)", "0", -1e9, 1e9, .01),
                DoubleParameter("MaximumCoordinate", "扫描终点 (mm)", "1", -1e9, 1e9, .01),
                DoubleParameter("FixedX", "非扫描轴 X 固定值 (mm)", "0", -1e9, 1e9, .01),
                DoubleParameter("FixedY", "非扫描轴 Y 固定值 (mm)", "0", -1e9, 1e9, .01),
                DoubleParameter("FixedZ", "非扫描轴 Z 固定值 (mm)", "0", -1e9, 1e9, .01),
                DoubleParameter("MinimumIndex", "最小折射率（0 为自动）", "0", 0, 1e6, .001),
                DoubleParameter("MaximumIndex", "最大折射率（0 为自动）", "0", 0, 1e6, .001),
                IntParameter("Samples", "截面采样点数", "201", 2, 10001)
            },
            SurfaceCoatingAnalysis.Spectrum or SurfaceCoatingAnalysis.Transmission or SurfaceCoatingAnalysis.Reflection
                or SurfaceCoatingAnalysis.Phase => SurfaceCoatingParameters(descriptor.CanonicalKey),
            _ => Array.Empty<AnalysisParameterDescriptor>()
        };
    }

    private IReadOnlyList<AnalysisParameterDescriptor> NonSequentialPstParameters()
    {
        var detectors = CurrentNonSequentialDocument.Objects.Select((o, i) => (Object: o, Number: i + 1))
            .Where(p => NonSequentialPstScan.IsEligibleDetector(p.Object))
            .Select(p => p.Number.ToString(CultureInfo.InvariantCulture)).ToArray();
        return new[]
        {
            ChoiceParameter("DetectorNumber", "探测器实际对象编号", detectors.FirstOrDefault() ?? "0", detectors),
            DoubleParameter("EntranceX", "入口全局 X (mm)", "0", -1e6, 1e6, 1),
            DoubleParameter("EntranceY", "入口全局 Y (mm)", "0", -1e6, 1e6, 1),
            DoubleParameter("EntranceZ", "入口全局 Z (mm)", "0", -1e6, 1e6, 1),
            DoubleParameter("EntranceRadius", "入口 XY 圆半径 (mm)", "5", 0.000001, 1e6, 1),
            DoubleParameter("ThetaStart", "起始 θ（从 +Z，°）", "0", 0, 89.999, 1),
            DoubleParameter("ThetaEnd", "终止 θ（从 +Z，°）", "60", 0, 89.999, 1),
            DoubleParameter("ThetaStep", "θ 步长 (°)", "10", 0.000001, 90, 1),
            DoubleParameter("PhiStart", "起始 φ（+X 朝 +Y，°）", "0", -360, 360, 1),
            IntParameter("AzimuthCount", "均匀方位数", "1", 1, 360),
            DoubleParameter("Irradiance", "光束法向辐照度 (W/m²)", "1", 1e-12, 1e12, 1),
            IntParameter("Rays", "每方向射线数 N", "10000", 1, 1000000),
            DoubleParameter("Cutoff", "相对强度截止值", CurrentNonSequentialDocument.TraceSettings.MinimumRelativeIntensity
                .ToString("G17", CultureInfo.InvariantCulture), 0, .999999, 1e-9),
            IntParameter("Seed", "随机种子", CurrentNonSequentialDocument.TraceSettings.RandomSeed
                .ToString(CultureInfo.InvariantCulture), int.MinValue, int.MaxValue),
            BoolParameter("RefinePeak", "局部加密峰值 θ/φ", "true"),
            BoolParameter("CheckStability", "复核峰值方向采样", "true"),
            new AnalysisParameterDescriptor("PathFilter", "路径筛选（空=全部到达功率）", AnalysisParameterKind.Text, "")
        };
    }

    private IReadOnlyList<AnalysisParameterDescriptor> SurfaceParameters(SurfaceAnalysisKind kind)
    {
        var phase = SurfaceAnalysis.IsPhase(kind);
        var section = SurfaceAnalysis.IsSection(kind);
        var result = new List<AnalysisParameterDescriptor>
        {
            ChoiceParameter("SurfaceIndex", "表面", "1", Enumerable.Range(1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 1))
                .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()),
            ChoiceParameter("Sampling", section || kind == SurfaceAnalysisKind.SagTable ? "截面采样点数" : "网格尺寸",
                "33", phase ? new[] { "33", "65", "129", "257", "513" } : new[] { "33", "65", "129", "257" }),
            BoolParameter("OffAxisCoordinates", "离轴坐标", "false"),
            ChoiceParameter("Remove", "移除", "无", phase ? new[] { "无", "顶点相位" } : new[] { "无", "基准球面" })
        };
        if (SurfaceAnalysis.IsSlope(kind) || kind is SurfaceAnalysisKind.Curvature or SurfaceAnalysisKind.CurvatureCrossSection)
            result.Add(ChoiceParameter("Orientation", "方向", "子午", SurfaceAnalysis.IsSlope(kind)
                ? new[] { "子午", "弧矢", "X", "Y", "模值" } : new[] { "子午", "弧矢", "X", "Y" }));
        if (phase) result.Add(ChoiceParameter("WavelengthNumber", "波长", "1", Enumerable.Range(1, CurrentOptic.Wavelengths.Count)
            .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()));
        if (section) result.Add(DoubleParameter("Angle", "截面角度 (°)", "0", -360, 360, 1));
        else if (kind != SurfaceAnalysisKind.SagTable)
            result.Add(ChoiceParameter("DisplayAs", "显示为", "伪彩色", new[] { "伪彩色", "灰度", "反相灰度", "等高线", "表面" }));
        return result;
    }

    private IReadOnlyList<AnalysisParameterDescriptor> SurfaceCoatingParameters(string key)
    {
        var result = new List<AnalysisParameterDescriptor>
        {
            IntParameter("SurfaceIndex", "表面", "1", 1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 2)),
            FileParameter("CoatingFile", "镀膜实验室设计文件"),
            IntParameter("Samples", "采样点数", "361", 2, 10001)
        };
        if (key == SurfaceCoatingAnalysis.Spectrum)
        {
            result.Add(DoubleParameter("MinimumWavelengthNm", "起始波长 (nm)", "400", .001, 1e8, 1));
            result.Add(DoubleParameter("MaximumWavelengthNm", "终止波长 (nm)", "700", .001, 1e8, 1));
            result.Add(DoubleParameter("IncidenceAngle", "入射角 (°)", "0", 0, 89.999999, 1));
        }
        else
        {
            var primary = Math.Max(1, CurrentOptic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1);
            result.Add(IntParameter("WavelengthNumber", "波长序号", primary.ToString(CultureInfo.InvariantCulture), 1, Math.Max(1, CurrentOptic.Wavelengths.Count)));
            result.Add(DoubleParameter("FixedWavelengthNm", "分析波长 (nm，0=系统)", "0", 0, 1e8, 1));
            result.Add(DoubleParameter("MinimumAngle", "起始入射角 (°)", "0", 0, 90, 1));
            result.Add(DoubleParameter("MaximumAngle", "终止入射角 (°)", "90", 0, 90, 1));
        }
        return result;
    }

    private IReadOnlyList<AnalysisParameterDescriptor> PolarizationParameters(string key)
    {
        var all = key == "Polarization Transmission";
        var primary = Math.Max(1, CurrentOptic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1);
        string[] Choices(int count) => (all ? new[] { "0" } : Array.Empty<string>())
            .Concat(Enumerable.Range(1, count).Select(n => n.ToString(CultureInfo.InvariantCulture))).ToArray();
        string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        var p = CurrentOptic.Polarization;
        var result = new List<AnalysisParameterDescriptor>
        {
            ChoiceParameter("FieldNumber", all ? "视场（0=全部）" : "视场", all ? "0" : "1", Choices(Math.Max(1, CurrentOptic.Fields.Count))),
            ChoiceParameter("WavelengthNumber", all ? "波长（0=全部）" : "波长", all ? "0" : primary.ToString(CultureInfo.InvariantCulture), Choices(CurrentOptic.Wavelengths.Count)),
            ChoiceParameter("SurfaceIndex", "表面", (CurrentOptic.SurfaceGroup.Items.Count - 1).ToString(CultureInfo.InvariantCulture),
                Enumerable.Range(1, Math.Max(1, CurrentOptic.SurfaceGroup.Items.Count - 1)).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()),
            BoolParameter("UseRayAiming", "使用系统光线瞄准", "true"),
            BoolParameter("UseSystemPolarization", "使用系统偏振", "true"),
            DoubleParameter("Jx", "Jx", N(p.Jx), 0, 1e6, .1), DoubleParameter("Jy", "Jy", N(p.Jy), 0, 1e6, .1),
            DoubleParameter("XPhase", "X 相位 (°)", N(p.XPhaseDegrees), -36000, 36000, 1),
            DoubleParameter("YPhase", "Y 相位 (°)", N(p.YPhaseDegrees), -36000, 36000, 1)
        };
        if (key is "Polarization Transmission" or "Transmission Fan")
            result.Add(BoolParameter("Unpolarized", "非偏振", p.Unpolarized ? "true" : "false"));
        if (key == "Polarization Ray Trace")
        { result.Add(DoubleParameter("Px", "Px", "0", -1, 1, .01)); result.Add(DoubleParameter("Py", "Py", "0", -1, 1, .01)); }
        else if (key is "Transmission Fan" or "Polarization Phase Aberration")
            result.Add(IntParameter("FanPoints", "光瞳截面采样点数", "65", 3, 513));
        else result.Add(IntParameter("GridSize", "网格尺寸", "17", 3, 129));
        if (key == "Polarization Pupil Map")
            result.Add(ChoiceParameter("DisplayAs", "显示为", "偏振椭圆", new[] { "偏振椭圆", "透过率", "椭圆方位" }));
        return result;
    }
}
