namespace OpticalSystemDesign.Application.Services;

public enum AnalysisRibbonCommandKind
{
    Analysis,
    ImaBimViewer,
    BitmapViewer,
    NonSequentialTraceControl,
    NonSequentialDetectorViewer,
    NonSequentialClearDetectors,
    NonSequentialRayDatabaseViewer,
    NonSequentialPathAnalysis,
    NonSequentialLayout
}

public sealed record AnalysisRibbonCommand(
    string Id,
    string Name,
    string Label,
    string IconName,
    string Group,
    AnalysisRibbonCommandKind Kind = AnalysisRibbonCommandKind.Analysis);

public sealed record AnalysisRibbonMenu(
    string Group,
    string Label,
    string IconName,
    IReadOnlyList<string> CommandIds);

public static partial class WorkbenchAnalysisCatalog
{
    public static IReadOnlyList<AnalysisRibbonCommand> RibbonCommands = new AnalysisRibbonCommand[]
    {
        new("analysis-single-ray-trace", "单光线追迹", "单光线追迹", "ray-single-trace", "光线迹点"),
        new("analysis-grin-profile", "GRIN Profile", "梯度折射率分布", "rms-field", "表面"),
        new("analysis-gaussian-beam", "Paraxial Gaussian Beam Data", "近轴高斯光束数据", "ray-single-trace", "激光与光纤"),
        new("analysis-fiber-coupling", "Fiber Coupling", "单模光纤耦合", "encircled-energy-geometric", "激光与光纤"),
        new("analysis-surface-data-report", "Prescription Report", "表面数据报告", "report-surface-data", "报告"),
        new("analysis-system-data-report", "System Data Report", "系统数据报告", "report-system-data", "报告"),
        new("analysis-classified-data-report", "Classified Data Report", "分类数据报告", "report-classified-data", "报告"),
        new("analysis-first-order", "First Order", "系统数据摘要", "report-system-summary", "报告"),
        new("analysis-ray-fan", "光线像差图", "光线像差图", "aberration-ray-fan", "像差分析"),
        new("analysis-spot", "标准点列图", "标准点列图", "spot-standard", "光线迹点"),
        new("analysis-footprint", "光迹图", "光迹图", "ray-footprint", "光线迹点"),
        new("analysis-through-focus", "离焦点列图", "离焦点列图", "spot-through-focus", "光线迹点"),
        new("analysis-full-field-spot", "全视场点列图", "全视场点列图", "spot-full-field", "光线迹点"),
        new("analysis-matrix-spot", "矩阵点列图", "矩阵点列图", "spot-field-matrix", "光线迹点"),
        new("analysis-configuration-matrix-spot", "结构矩阵点列图", "结构矩阵点列图", "spot-configuration-matrix", "光线迹点"),
        new("analysis-cardinal-points", "Cardinal Points Data", "基面数据", "report-cardinal-points", "报告"),
        new("analysis-vignetting", "渐晕图", "渐晕图", "vignetting", "光线迹点"),
        new("analysis-grid-distortion", "网格畸变", "网格畸变", "aberration-grid-distortion", "像差分析"),
        new("analysis-field-curvature", "场曲/畸变", "场曲/畸变", "aberration-field-curvature", "像差分析"),
        new("analysis-axial-aberration", "轴向像差", "轴向像差", "aberration-axial", "像差分析"),
        new("analysis-lateral-color", "垂轴色差", "垂轴色差", "aberration-lateral-color", "像差分析"),
        new("analysis-color-focus", "色焦移", "色焦移", "aberration-color-focus", "像差分析"),
        new("analysis-seidel", "赛德尔系数", "赛德尔系数", "seidel-coefficients", "像差分析"),
        new("analysis-seidel-diagram", "赛德尔图", "赛德尔图", "seidel-diagram", "像差分析"),
        new("analysis-diffraction-encircled-energy", "\u884d\u5c04", "\u884d\u5c04", "encircled-energy-huygens", "\u5708\u5165\u80fd\u91cf"),
        new("analysis-encircled-energy", "\u51e0\u4f55", "\u51e0\u4f55", "encircled-energy-geometric", "\u5708\u5165\u80fd\u91cf"),
        new("analysis-geometric-line-edge-spread", "\u51e0\u4f55\u7ebf/\u8fb9\u7f18\u6269\u6563", "\u51e0\u4f55\u7ebf/\u8fb9\u7f18\u6269\u6563", "spread-geometric", "\u5708\u5165\u80fd\u91cf"),
        new("analysis-extended-source-encircled-energy", "\u6269\u5c55\u5149\u6e90", "\u6269\u5c55\u5149\u6e90", "encircled-energy-extended", "\u5708\u5165\u80fd\u91cf"),
        new("analysis-pupil-aberration", "光瞳像差", "光瞳像差", "aberration-pupil", "像差分析"),
        new("analysis-full-field-aberration", "全视场像差", "全视场像差", "aberration-full-field", "像差分析"),
        new("analysis-rms-field", "RMS vs. 视场", "RMS vs. 视场", "rms-field", "RMS"),
        new("analysis-rms-wavelength", "RMS vs. 波长", "RMS vs. 波长", "rms-wavelength", "RMS"),
        new("analysis-rms-focus", "RMS vs. 离焦", "RMS vs. 离焦", "rms-focus", "RMS"),
        new("analysis-rms-field-map", "二维视场RMS图", "二维视场RMS图", "rms-field-map", "RMS"),
        new("analysis-angle-height", "入射角 vs. 像高", "入射角 vs. 像高", "incidence-vs-height", "光线迹点"),
        new("analysis-telecentricity", "Telecentricity", "远心度", "incidence-vs-height", "光线迹点"),
        new("analysis-psf", "FFT PSF", "FFT PSF", "psf-fourier", "点扩散函数"),
        new("analysis-psf-cross-section", "FFT PSF Cross Section", "FFT PSF截面图", "psf-fourier-section", "点扩散函数"),
        new("analysis-line-edge-spread", "FFT Line Edge Spread", "FFT 线/边缘扩散", "spread-fourier", "点扩散函数"),
        new("analysis-huygens-psf", "Huygens PSF", "惠更斯PSF", "psf-huygens", "点扩散函数"),
        new("analysis-huygens-psf-cross-section", "Huygens PSF Cross Section", "惠更斯PSF截面图", "psf-huygens-section", "点扩散函数"),
        new("analysis-mtf", "MTF", "傅里叶 MTF", "mtf-fourier-frequency", "MTF 曲线"),
        new("analysis-fourier-through-focus-mtf", "Fourier Through Focus MTF", "傅里叶离焦 MTF", "mtf-fourier-focus", "MTF 曲线"),
        new("analysis-fourier-mtf-field", "Fourier MTF vs Field", "傅里叶 MTF VS 视场", "mtf-fourier-field", "MTF 曲线"),
        new("analysis-huygens-mtf", "惠更斯 MTF", "惠更斯 MTF", "mtf-huygens-frequency", "MTF 曲线"),
        new("analysis-huygens-through-focus-mtf", "Huygens Through Focus MTF", "惠更斯离焦 MTF", "mtf-huygens-focus", "MTF 曲线"),
        new("analysis-huygens-mtf-field", "Huygens MTF vs Field", "惠更斯 MTF VS 视场", "mtf-huygens-field", "MTF 曲线"),
        new("analysis-geometric-mtf", "几何 MTF", "几何 MTF", "mtf-geometric-frequency", "MTF 曲线"),
        new("analysis-geometric-through-focus-mtf", "Geometric Through Focus MTF", "几何离焦 MTF", "mtf-geometric-focus", "MTF 曲线"),
        new("analysis-geometric-mtf-field", "Geometric MTF vs Field", "几何 MTF VS 视场", "mtf-geometric-field", "MTF 曲线"),
        new("analysis-fft-surface-mtf", "FFT Surface MTF", "三维 FFT MTF", "mtf-fourier-surface", "MTF 曲线"),
        new("analysis-fft-mtf-map", "FFT MTF Map", "二维视场 FFT MTF", "mtf-fourier-map", "MTF 曲线"),
        new("analysis-huygens-surface-mtf", "Huygens Surface MTF", "二维惠更斯 MTF", "mtf-huygens-surface", "MTF 曲线"),
        new("analysis-geometric-mtf-map", "Geometric MTF Map", "二维视场几何 MTF", "mtf-geometric-map", "MTF 曲线"),
        new("analysis-wavefront", "光程差图", "光程差图", "wavefront-opd", "波前"),
        new("analysis-wavefront-map", "波前图", "波前图", "wavefront-map", "波前"),
        new("analysis-interferogram", "干涉图", "干涉图", "wavefront-interferogram", "波前"),
        new("analysis-foucault", "傅科分析", "傅科分析", "wavefront-foucault", "波前"),
        new("analysis-physical-optics", "Physical Optics Propagation", "物理光学传播", "wavefront-map", "波前"),
        new("analysis-contrast-loss", "对比度损失图", "对比度损失图", "contrast-loss", "波前"),
        new("analysis-centroid-wavefront", "质心参考球波前", "质心球波前", "circle-dot", "波前"),
        new("analysis-best-fit-wavefront", "最佳拟合球波前", "最佳拟合波前", "focus", "波前"),
        new("analysis-zernike-fringe", "Zernike Fringe系数", "Zernike Fringe系数", "zernike-fringe", "波前"),
        new("analysis-zernike-standard", "Zernike Standard系数", "Zernike Standard系数", "zernike-standard", "波前"),
        new("analysis-zernike-annular", "Zernike Annular系数", "Zernike Annular系数", "zernike-annular", "波前"),
        new("analysis-zernike-field", "Zernike系数 vs. 视场", "Zernike系数 vs. 视场", "zernike-vs-field", "波前"),
        new("analysis-polarization-ray-trace", "Polarization Ray Trace", "偏振光线追迹", "ray-single-trace", "偏振"),
        new("analysis-polarization-pupil-map", "Polarization Pupil Map", "偏振光瞳图", "polarization-settings", "偏振"),
        new("analysis-polarization-transmission", "Polarization Transmission", "透过率计算", "material-transmission", "偏振"),
        new("analysis-polarization-phase-aberration", "Polarization Phase Aberration", "偏振相位像差", "wavefront-opd", "偏振"),
        new("analysis-transmission-fan", "Transmission Fan", "透射光瞳像差图", "aberration-pupil", "偏振"),
        new("analysis-jones-pupil", "Jones 瞳", "Jones 瞳", "scan", "偏振"),
        new("analysis-surface-sag-table", "Surface Sag Table", "矢高表", "surface-sag-table", "表面"),
        new("analysis-surface-sag", "Surface Sag", "矢高图", "surface-sag", "表面"),
        new("analysis-surface-curvature", "Surface Curvature", "曲率图", "surface-curvature", "表面"),
        new("analysis-surface-slope", "Surface Slope", "表面斜率", "surface-slope", "表面"),
        new("analysis-surface-sag-section", "Surface Sag Cross Section", "矢高截面图", "surface-sag-section", "表面"),
        new("analysis-surface-curvature-section", "Surface Curvature Cross Section", "曲率截面图", "surface-curvature-section", "表面"),
        new("analysis-surface-slope-section", "Surface Slope Cross Section", "斜率截面", "surface-slope-section", "表面"),
        new("analysis-surface-phase", "Surface Phase", "相位", "surface-phase", "表面"),
        new("analysis-surface-phase-slope", "Surface Phase Slope", "相位斜率", "surface-phase-slope", "表面"),
        new("analysis-surface-phase-section", "Surface Phase Cross Section", "相位截面图", "surface-phase-section", "表面"),
        new("analysis-surface-phase-slope-section", "Surface Phase Slope Cross Section", "相位斜率截面图", "surface-phase-slope-section", "表面"),
        new("analysis-coating-spectrum", "Transmission vs. Wavelength", "透射光谱", "coating-spectrum", "表面镀膜"),
        new("analysis-coating-transmission-angle", "Transmission vs. Angle", "透射率随入射角", "material-transmission", "表面镀膜"),
        new("analysis-coating-reflection-angle", "Reflection vs. Angle", "反射率随入射角", "coating-design", "表面镀膜"),
        new("analysis-coating-phase-angle", "Phase vs. Angle", "相位随入射角", "wavefront-opd", "表面镀膜"),
        new("analysis-image-simulation", "Image Simulation", "图像模拟", "image-simulation", "扩展图像分析"),
        new("analysis-geometric-image", "Geometric Image Analysis", "几何图像分析", "image-geometric", "扩展图像分析"),
        new("analysis-geometric-bitmap-image", "Geometric Bitmap Image Analysis", "几何位图图像分析", "image-geometric-bitmap", "扩展图像分析"),
        new("analysis-light-source", "Light Source Analysis", "光源分析", "source-analysis", "扩展图像分析"),
        new("analysis-partially-coherent-image", "Partially Coherent Image Analysis", "部分相干图像分析", "image-partial-coherence", "扩展图像分析"),
        new("analysis-extended-diffraction-image", "Extended Diffraction Image Analysis", "扩展图像分析", "image-extended-diffraction", "扩展图像分析"),
        new("analysis-relative-illumination", "Relative Illumination", "相对照度", "relative-illumination", "扩展图像分析"),
        new("analysis-incoherent-irradiance", "非相干照度", "非相干照度", "sun", "扩展图像分析"),
        new("analysis-radiant-intensity", "辐射强度", "辐射强度", "gauge", "扩展图像分析"),
        new("viewer-ima-bim", "IMA/BIM Image Viewer", "IMA和BIM图片浏览器", "viewer-ima-bim", "扩展图像分析", AnalysisRibbonCommandKind.ImaBimViewer),
        new("viewer-bitmap", "Bitmap File Viewer", "位图文件查看器", "viewer-bitmap", "扩展图像分析", AnalysisRibbonCommandKind.BitmapViewer),
        new("analysis-y-ybar", "Y-Ybar", "Y-Ybar", "y-ybar", "光线迹点"),
    };

    public static IReadOnlyList<AnalysisRibbonCommand> NonSequentialRibbonCommands = new AnalysisRibbonCommand[]
    {
        new(
            "non-sequential-trace-control",
            "Non-Sequential Trace Control",
            "追迹控制",
            "trace-control",
            "光线追迹",
            AnalysisRibbonCommandKind.NonSequentialTraceControl),
        new(
            "analysis-non-sequential-ray-trace",
            "Non-Sequential Ray Trace",
            "单光线追迹",
            "ray-single-trace",
            "光线追迹"),
        new(
            "analysis-non-sequential-detector-viewer",
            "Non-Sequential Detector Viewer",
            "探测器查看器",
            "detector-view",
            "探测器",
            AnalysisRibbonCommandKind.NonSequentialDetectorViewer),
        new(
            "non-sequential-clear-detectors",
            "Clear Non-Sequential Detectors",
            "清空探测器",
            "detector-clear",
            "探测器",
            AnalysisRibbonCommandKind.NonSequentialClearDetectors),
        new(
            "non-sequential-ray-database-viewer",
            "Non-Sequential Ray Database Viewer",
            "光线数据库查看器",
            "ray-database",
            "光线数据库",
            AnalysisRibbonCommandKind.NonSequentialRayDatabaseViewer),
        new(
            "non-sequential-path-analysis",
            "Non-Sequential Path Analysis",
            "路径分析",
            "ray-path-analysis",
            "光线数据库",
            AnalysisRibbonCommandKind.NonSequentialPathAnalysis),
        new(
            "non-sequential-3d-layout",
            "Non-Sequential 3D Layout",
            "非序列 3D 布局",
            "layout-3d",
            "布局",
            AnalysisRibbonCommandKind.NonSequentialLayout),
        new(
            "analysis-non-sequential-pst-scan",
            "Non-Sequential PST Scan",
            "PST 扫描与溯源",
            "ray-path-analysis",
            "杂散光")
    };

    public static IReadOnlyList<AnalysisRibbonCommand> AllRibbonCommands =>
        RibbonCommands.Concat(NonSequentialRibbonCommands).ToArray();

    public static string[] RibbonGroupOrder =
    {
        "光线迹点",
        "报告",
        "像差分析",
        "波前",
        "点扩散函数",
        "MTF 曲线",
        "RMS",
        "圈入能量",
        "偏振",
        "激光与光纤",
        "表面",
        "表面镀膜",
        "扩展图像分析"
    };

    public static string[] NonSequentialRibbonGroupOrder =
    {
        "光线追迹",
        "探测器",
        "光线数据库",
        "杂散光",
        "布局"
    };

    public static IReadOnlyList<AnalysisRibbonMenu> RibbonMenus = new AnalysisRibbonMenu[]
    {
        new("激光与光纤", "激光与光纤", "ray-single-trace", new[] { "analysis-gaussian-beam", "analysis-fiber-coupling" }),
        new("光线迹点", "光线迹点", "chart-scatter", new[]
        {
            "analysis-single-ray-trace",
            "-",
            "analysis-spot",
            "analysis-footprint",
            "analysis-through-focus",
            "analysis-full-field-spot",
            "analysis-matrix-spot",
            "analysis-configuration-matrix-spot",
            "-",
            "analysis-y-ybar",
            "-",
            "analysis-vignetting",
            "analysis-angle-height",
            "analysis-telecentricity"
        }),
        new("报告", "报告", "file-text", new[]
        {
            "analysis-surface-data-report",
            "analysis-system-data-report",
            "analysis-classified-data-report",
            "-",
            "analysis-first-order",
            "analysis-cardinal-points"
        }),
        new("像差分析", "像差分析", "chart-spline", new[]
        {
            "analysis-ray-fan",
            "analysis-pupil-aberration",
            "analysis-full-field-aberration",
            "-",
            "analysis-field-curvature",
            "analysis-grid-distortion",
            "analysis-axial-aberration",
            "analysis-lateral-color",
            "analysis-color-focus",
            "-",
            "analysis-seidel",
            "analysis-seidel-diagram"
        }),
        new("波前", "波前", "waves-horizontal", new[]
        {
            "analysis-wavefront",
            "analysis-wavefront-map",
            "analysis-interferogram",
            "analysis-foucault",
            "analysis-contrast-loss",
            "-",
            "analysis-zernike-fringe",
            "analysis-zernike-standard",
            "analysis-zernike-annular",
            "analysis-zernike-field"
        }),
        new("点扩散函数", "点扩散函数", "focus", new[]
        {
            "analysis-psf",
            "analysis-psf-cross-section",
            "analysis-line-edge-spread",
            "-",
            "analysis-huygens-psf",
            "analysis-huygens-psf-cross-section"
        }),
        new("MTF 曲线", "MTF 曲线", "chart-no-axes-combined", new[]
        {
            "analysis-mtf",
            "analysis-fourier-through-focus-mtf",
            "analysis-fourier-mtf-field",
            "analysis-fft-surface-mtf",
            "analysis-fft-mtf-map",
            "-",
            "analysis-huygens-mtf",
            "analysis-huygens-through-focus-mtf",
            "analysis-huygens-mtf-field",
            "analysis-huygens-surface-mtf",
            "-",
            "analysis-geometric-mtf",
            "analysis-geometric-through-focus-mtf",
            "analysis-geometric-mtf-field",
            "analysis-geometric-mtf-map"
        }),
        new("RMS", "RMS", "chart-line", new[]
        {
            "analysis-rms-field",
            "analysis-rms-wavelength",
            "analysis-rms-focus",
            "analysis-rms-field-map"
        }),
        new("圈入能量", "圈入能量", "circle-dot", new[]
        {
            "analysis-diffraction-encircled-energy",
            "analysis-encircled-energy",
            "analysis-geometric-line-edge-spread",
            "analysis-extended-source-encircled-energy"
        }),
        new("偏振", "偏振", "polarization-settings", new[]
        {
            "analysis-polarization-ray-trace", "analysis-polarization-pupil-map", "analysis-polarization-transmission",
            "analysis-polarization-phase-aberration", "analysis-transmission-fan", "-", "analysis-jones-pupil"
        }),
        new("表面", "表面", "surface-sag", new[]
        {
            "analysis-surface-sag-table",
            "-",
            "analysis-surface-sag",
            "analysis-surface-curvature",
            "analysis-surface-slope",
            "-",
            "analysis-surface-sag-section",
            "analysis-surface-curvature-section",
            "analysis-surface-slope-section",
            "-",
            "analysis-surface-phase",
            "analysis-surface-phase-slope",
            "-",
            "analysis-surface-phase-section",
            "analysis-surface-phase-slope-section",
            "-",
            "analysis-grin-profile",
        }),
        new("表面镀膜", "表面镀膜", "coating-stack", new[]
        {
            "analysis-coating-spectrum", "analysis-coating-transmission-angle",
            "analysis-coating-reflection-angle", "analysis-coating-phase-angle"
        }),
        new("扩展图像分析", "扩展图像分析", "image", new[]
        {
            "analysis-image-simulation",
            "analysis-geometric-image",
            "analysis-geometric-bitmap-image",
            "analysis-light-source",
            "analysis-partially-coherent-image",
            "analysis-extended-diffraction-image",
            "analysis-relative-illumination",
            "-",
            "viewer-ima-bim",
            "viewer-bitmap"
        })
    };

    public static IReadOnlyList<AnalysisRibbonMenu> NonSequentialRibbonMenus = new AnalysisRibbonMenu[]
    {
        new("光线追迹", "光线追迹", "trace-control", new[]
        {
            "non-sequential-trace-control",
            "analysis-non-sequential-ray-trace"
        }),
        new("探测器", "探测器", "detector-view", new[]
        {
            "analysis-non-sequential-detector-viewer",
            "non-sequential-clear-detectors"
        }),
        new("光线数据库", "光线数据库", "ray-database", new[]
        {
            "non-sequential-ray-database-viewer",
            "non-sequential-path-analysis"
        }),
        new("布局", "布局", "layout-3d", new[]
        {
            "non-sequential-3d-layout"
        }),
        new("杂散光", "杂散光", "ray-path-analysis", new[] { "analysis-non-sequential-pst-scan" })
    };
}
