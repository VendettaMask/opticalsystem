using System.Text.Json;
using OpticalSystemDesign.InitialStructure.Contracts;

namespace OpticalSystemDesign.InitialStructure.Engine;

/// <summary>Exact, evidence-bound aliases for known v1 platform-dependent protocol encodings.</summary>
internal static class HistoricalTopologyProtocols
{
    // This is an identity codec, not a sampling source for optical evaluation.
    // Old v1 hashes serialized libm-dependent nodes. Retain the exact Windows
    // Core Gaussian(10,32)/rim(32) encoding so every target/constraint/field is
    // still checked, independently of the platform restoring the checkpoint.
    private static readonly JsonDocument WindowsSampling = ReadWindowsSampling();

    private static JsonDocument ReadWindowsSampling()
    {
        using var stream = typeof(HistoricalTopologyProtocols).Assembly.GetManifestResourceStream(
            "OpticalSystemDesign.InitialStructure.Engine.Assets.legacy-protocol-sampling-windows.json")
            ?? throw new InvalidDataException("Historical protocol metadata is missing.");
        return JsonDocument.Parse(stream);
    }

    internal static string WindowsLegacyFingerprint(CompiledTopology source, TopologyTargets targets) => ContentFingerprint.Compute(new
    {
        Identity = "autonomous-physical-validation-v1",
        targets,
        StructuralConstraints = source.Constraints,
        fields = TopologyEvaluationPlan.Fields(source, 21),
        pupils = WindowsSampling.RootElement.GetProperty("pupils"),
        checks = WindowsSampling.RootElement.GetProperty("checks"),
        ProfileRadialSamples = 64,
        Backend = "CPU",
        Reference = "common-polychromatic-centroid",
        DistortionReference = "primary-chief/current-image-paraxial",
        IncludeSurfaceTransmission = false
    });

    // Binding is the complete v2 descriptor (targets, constraints, fields, all sampling and reference settings).
    // Neither arbitrary v1 hashes nor approximate settings are accepted. Never rewrites stored assessments.
    // Evidence: validation/rechecks/2026-10-28/initial-structure-acceptance/README.md.
    internal const string ThreeToTwoProtocol = "233c8a3914f4510f55c201c0acb91b521f2cbb02bd28cd6c3f15df95c728feee";
    internal static bool Matches(string portable, string legacy) => portable == ThreeToTwoProtocol
        && legacy is "7fc8e0607c4f59d029dfe5693362e2672c54a39ddddf9b284863852c5a92e964"
            or "8aa5e4e99da9c1ae72ce1609da55d28b05896c2c1c42a35a5f7242cb826245f4";
}
