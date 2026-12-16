using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.NonSequential;

public static partial class NonSequentialSceneHasher
{
    // Scene/v3 originally predated these optional settings. Omit their original
    // defaults only from that identity, never from project files or trace keys.
    private static readonly JsonSerializerOptions DesignJson = CreateDesignOptions();

    private static JsonSerializerOptions CreateDesignOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(NonSequentialTraceSettings))
            {
                foreach (var p in info.Properties)
                    if (p.Name is nameof(NonSequentialTraceSettings.UseUnpolarizedFresnel)
                        or nameof(NonSequentialTraceSettings.ApplyBulkAbsorption)
                        or nameof(NonSequentialTraceSettings.TraceSurfaceScattering))
                        p.ShouldSerialize = static (_, value) => value is not true;
            }
            else if (info.Type == typeof(DetectorRectangleParameters))
            {
                foreach (var p in info.Properties)
                {
                    if (p.Name is nameof(DetectorRectangleParameters.AngularXMinDegrees) or nameof(DetectorRectangleParameters.AngularYMinDegrees))
                        p.ShouldSerialize = static (_, value) => value is not -90d;
                    if (p.Name is nameof(DetectorRectangleParameters.AngularXMaxDegrees) or nameof(DetectorRectangleParameters.AngularYMaxDegrees))
                        p.ShouldSerialize = static (_, value) => value is not 90d;
                }
            }
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }

    // Between the original v3 archives and separate trace keys, writers
    // included both display data and transport revisions. Verify that full
    // digest as well, without relaxing any current trace-key comparison.
    internal static string CombinedIdentity(NonSequentialDocument document, MaterialRegistry? materials) =>
        ComputeCore(document, materials, includePresentation: true, includeTransport: true);

    internal static string ArchiveIdentity(NonSequentialDocument document, MaterialRegistry? materials, string expected)
    {
        var design = Compute(document, materials);
        if (StringComparer.OrdinalIgnoreCase.Equals(design, expected)) return design;
        var combined = CombinedIdentity(document, materials);
        return StringComparer.OrdinalIgnoreCase.Equals(combined, expected) ? combined : design;
    }
}
