namespace OpticalSystemDesign.Application.Services;

/// <summary>Preserve unread native inputs as unavailable, never run a partial substitute.</summary>
public static class GeometricImageImportPolicy
{
    public const string UnsupportedSettingsKey = "_ImportedGeometricImageSettingsUnsupported";
    public const string Message = "此示例的几何图像分析参数尚未完整读取，请新建该分析并重新设置参数。";
    public static void Validate(string analysisName, IReadOnlyDictionary<string, string>? settings)
    {
        if (WorkbenchAnalysisCatalog.CanonicalKey(analysisName) == "Geometric Image Analysis"
            && settings?.GetValueOrDefault(UnsupportedSettingsKey) == "true")
            throw new NotSupportedException(Message);
    }
}
