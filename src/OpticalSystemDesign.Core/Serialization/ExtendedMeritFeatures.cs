using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;

namespace OpticalSystemDesign.Core.Serialization;

internal static class ExtendedMeritFeatures
{
    public static bool IsNativeOperand(string code) => MeritFunctionCatalog.CanonicalType(code) is "UDOC" or "FICL" or "LPTD" or "CMFV" or "OSCD";
    public static bool HasConstruction(SurfaceSnapshot? surface) => surface?.Components?.Interaction?.Children?.Values
        .Any(child => child?.Kind == "constructed_hologram") == true;
    public static bool RequiresSchema15(OpticSnapshot snapshot) => snapshot.MeritOperands?.Any(row => row is not null && !row.CompatibilityOnly && IsNativeOperand(row.Type)) == true
        || snapshot.Surfaces?.Any(HasConstruction) == true;
    public static bool RequiresFormat48(Optic optic) => optic.MeritAnalysisContext?.RequiresExtendedZplLanguage == true
        || optic.MeritFunctionOperands.Any(row => !row.CompatibilityOnly && IsNativeOperand(row.Type))
        || optic.SurfaceGroup.Items.Any(surface => surface.InteractionModel is DiffractivePhaseInteractionModel { Profile: ConstructedHologramPhaseProfile });
}
