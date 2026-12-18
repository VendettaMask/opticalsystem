using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.App.Laboratories;

// Section drafting colours only. No changes to the optical materials or ray colours.
internal static class SectionPartColors
{
    internal sealed record Paint(ImmutableSolidColorBrush Fill, ImmutableSolidColorBrush Ink);
    internal sealed record Swatch(Paint Light, Paint Dark)
    {
        internal Paint For(bool dark) => dark ? Dark : Light;
    }

    private static Swatch Pair(string fill, string ink, string darkFill, string darkInk)
    {
        static Paint Make(string a, string b) => new(new(Color.Parse(a)), new(Color.Parse(b)));
        return new(Make(fill, ink), Make(darkFill, darkInk));
    }

    private static readonly IReadOnlyDictionary<PartKind, Swatch> Palette = new Dictionary<PartKind, Swatch>
    {
        [PartKind.Barrel] = Pair("#CAD7E4", "#405B77", "#394E65", "#B9D2EB"),
        [PartKind.Spacer] = Pair("#FFD18A", "#924D0C", "#865125", "#FFCA7F"),
        [PartKind.Retainer] = Pair("#80D5CB", "#006A63", "#16695F", "#78E9D6"),
        [PartKind.RearRetainer] = Pair("#ACD58C", "#3D691F", "#406832", "#B4EB89"),
        [PartKind.Sleeve] = Pair("#CBB7EF", "#6940A0", "#5A4588", "#D7B8FF"),
        [PartKind.StopRetainer] = Pair("#92C5FA", "#2057A4", "#265686", "#99C9FF"),
        [PartKind.Hood] = Pair("#B5BDDD", "#484F88", "#3F456F", "#BBBFFF"),
        [PartKind.Baffle] = Pair("#EEACA3", "#953F3A", "#823D3B", "#FFB8AE"),
        [PartKind.Diaphragm] = Pair("#C4518D", "#AD2268", "#EB75B3", "#FF8FC9"),
        [PartKind.GapBaffle] = Pair("#C56430", "#953B15", "#E58950", "#FFB683"),
        [PartKind.Iris] = Pair("#D04466", "#AC214A", "#F17295", "#FF97B0")
    };

    // Alternate neighbouring spacers within the same warm colour family.
    private static readonly Swatch AlternateSpacer = Pair("#F5E08B", "#795D05", "#786521", "#F8E38B");
    internal static Swatch Resolve(PartKind kind, int occurrence = 0) =>
        kind == PartKind.Spacer && occurrence % 2 != 0 ? AlternateSpacer : Palette[kind];

    internal static Dictionary<int, Swatch> Assign(IReadOnlyList<HousingPart> parts)
    {
        var colors = new Dictionary<int, Swatch>();
        int spacer = 0;
        foreach (var piece in parts.OrderBy(p => p.Z0))
            colors.Add(piece.Number, Resolve(piece.Kind, piece.Kind == PartKind.Spacer ? spacer++ : 0));
        return colors;
    }
}
