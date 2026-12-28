using OpticalSystemDesign.App.Laboratories.InitialStructure;
using OpticalSystemDesign.App.Services.Updates;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Services;

internal static class ExampleDirectories
{
    public static string Sequential => Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential");
    public static string NonSequential => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential");
    public static string CameraImaging => Path.Combine(AppContext.BaseDirectory, "Examples", "CameraImaging");
}

internal sealed record FolderLocation(string Key, string Group, string Label, string DirectoryPath, bool Optional = false)
{
    internal static IReadOnlyList<FolderLocation> Collect(IWorkbenchApplication app, string layoutFile,
        NonSequentialSourceLibrary? sourceLibrary = null)
    {
        var rows = new List<FolderLocation>();
        void Add(string key, string group, string label, string? directory, bool optional = false)
        {
            if (!string.IsNullOrWhiteSpace(directory))
                rows.Add(new(key, group, label, Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), optional));
        }
        static string? Parent(string? file) => string.IsNullOrWhiteSpace(file) ? null : Path.GetDirectoryName(Path.GetFullPath(file));

        const string resources = "工程与光学资源", sources = "光源库", examples = "示例工程", system = "程序与用户数据";
        Add("project", resources, "当前工程", Parent(app.Documents.CurrentPath));
        Add("lenses", resources, "镜头库", app.Lenses.LibraryDirectory);
        if (!string.IsNullOrWhiteSpace(app.Lenses.LibraryDirectory))
            Add("stock", resources, "库存镜头目录", Path.Combine(app.Lenses.LibraryDirectory, CommercialLensCatalogStore.DirectoryName), true);
        Add("models", resources, "本地镜头模型", app.Lenses.LocalStockModelDirectory, true);
        Add("glass", resources, "用户玻璃库", app.Materials.UserCatalogDirectory);
        Add("coatings", resources, "用户膜层库", CoatingLibrary.DefaultDirectory, true);
        Add("ray-databases", resources, "光线数据库", OpticalUserDirectories.RayDatabases);

        var library = sourceLibrary ?? NonSequentialSourceLibrary.Default();
        Add("sources", sources, "光源库根目录", library.Root);
        Add("rays", sources, "光线文件", library.Folder(NonSequentialSourceLibrary.Kind.Rays));
        Add("spectra", sources, "光谱文件", library.Folder(NonSequentialSourceLibrary.Kind.Spectrum));
        Add("ies", sources, "IES 配光", library.Folder(NonSequentialSourceLibrary.Kind.Photometry));

        Add("sequential", examples, "顺序示例", ExampleDirectories.Sequential, true);
        Add("nonsequential", examples, "非序列示例", ExampleDirectories.NonSequential, true);
        Add("camera", examples, "相机成像示例", ExampleDirectories.CameraImaging, true);
        Add("flat-start", "初始结构设计", "平面起始设计记录", new LabDesktopSettings().RunDirectory, true);
        Add("autonomous", "初始结构设计", "自主设计记录", new AutonomousDesktopSettings().RunDirectory, true);

        Add("program", system, "程序目录", AppContext.BaseDirectory);
        var settings = Parent(AppSettings.SettingsPath);
        var layout = Parent(layoutFile);
        var shared = string.Equals(settings, layout, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        Add("settings", system, shared ? "设置与工作区布局" : "用户设置", settings);
        if (!shared) Add("layout", system, "工作区布局", layout);
        Add("recovery", system, "工程自动恢复", DocumentRecoveryStore.DefaultDirectory);
        Add("logs", system, "运行日志", RuntimeFileLog.DefaultDirectory, true);
        Add("updates", system, "更新缓存", OtaDownloader.CacheRoot, true);
        return rows;
    }
}
