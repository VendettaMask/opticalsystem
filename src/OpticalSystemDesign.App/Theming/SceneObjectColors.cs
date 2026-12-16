using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace OpticalSystemDesign.App.Theming;

// Navigation only. These colours do not encode optical wavelength or material.
internal static class SceneObjectColors
{
    internal const string Source = "NscSourceIconBrush";
    internal const string Lens = "NscLensIconBrush";
    internal const string Structure = "NscStructureIconBrush";
    internal const string Detector = "NscDetectorIconBrush";
    internal const string Surface = "NscSurfaceIconBrush";
    internal const string Reference = "NscReferenceIconBrush";

    internal static void AddResources(IResourceDictionary resources, bool dark)
    {
        ImmutableSolidColorBrush Brush(string day, string night) => new(Color.Parse(dark ? night : day));
        resources[Source] = Brush("#BD5906", "#FFBC54");
        resources[Lens] = Brush("#1765CB", "#70BCFF");
        resources[Structure] = Brush("#655497", "#C2ACFA");
        resources[Detector] = Brush("#008367", "#58DDB6");
        resources[Surface] = Brush("#A43E73", "#FF98BF");
        resources[Reference] = Brush("#526982", "#AEC0D3");
    }
}
