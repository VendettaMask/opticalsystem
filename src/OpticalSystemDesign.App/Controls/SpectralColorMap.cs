using Avalonia.Media;

namespace OpticalSystemDesign.App.Controls;

internal static class SpectralColorMap
{
    // Preserve the engineering colours from 380 to 780 nm. The false colours
    // outside that range are shared by rays, plots, legends and source editors.
    private static readonly SpectralStop[] DisplayStops =
    [
        new(0, Color.FromRgb(62, 12, 100)),
        new(193, Color.FromRgb(96, 26, 164)),
        new(266, Color.FromRgb(121, 54, 209)),
        new(355, Color.FromRgb(145, 57, 241)),
        new(380, Color.FromRgb(126, 54, 255)),
        new(430, Color.FromRgb(50, 82, 255)),
        new(486.1, Color.FromRgb(0, 140, 255)),
        new(510, Color.FromRgb(0, 184, 220)),
        new(546.1, Color.FromRgb(0, 184, 140)),
        new(587.6, Color.FromRgb(0, 200, 83)),
        new(610, Color.FromRgb(255, 116, 0)),
        new(656.3, Color.FromRgb(255, 52, 48)),
        new(700, Color.FromRgb(232, 0, 73)),
        new(780, Color.FromRgb(145, 0, 76)),
        new(808, Color.FromRgb(204, 38, 37)),
        new(940, Color.FromRgb(186, 59, 36)),
        new(1064, Color.FromRgb(170, 71, 39)),
        new(1550, Color.FromRgb(148, 82, 44)),
        new(3000, Color.FromRgb(133, 65, 33)),
        new(10600, Color.FromRgb(108, 50, 24)),
        new(1000000, Color.FromRgb(74, 34, 17))
    ];

    // Approximate visible hues for the prescription editor. Analysis curves retain
    // the established engineering palette above (including a green Fraunhofer d).
    private static readonly SpectralStop[] VisibleStops =
    [
        new(380, Color.FromRgb(110, 0, 150)),
        new(420, Color.FromRgb(106, 0, 255)),
        new(440, Color.FromRgb(0, 0, 255)),
        new(490, Color.FromRgb(0, 255, 255)),
        new(510, Color.FromRgb(0, 255, 0)),
        new(580, Color.FromRgb(255, 255, 0)),
        new(645, Color.FromRgb(255, 0, 0)),
        new(700, Color.FromRgb(225, 0, 0)),
        new(780, Color.FromRgb(100, 0, 0))
    ];

    internal static Color FromNanometers(double wavelengthNanometers) =>
        FromNanometers(wavelengthNanometers, DisplayStops);

    internal static Color FromVisibleNanometers(double wavelengthNanometers) =>
        FromNanometers(wavelengthNanometers,
            wavelengthNanometers >= VisibleStops[0].Nanometers && wavelengthNanometers <= VisibleStops[^1].Nanometers
                ? VisibleStops : DisplayStops);

    private static Color FromNanometers(double wavelengthNanometers, SpectralStop[] stops)
    {
        if (!double.IsFinite(wavelengthNanometers) || wavelengthNanometers <= 0)
        {
            return Color.FromRgb(126, 132, 145);
        }

        for (var index = 1; index < stops.Length; index++)
        {
            var upper = stops[index];
            if (wavelengthNanometers > upper.Nanometers)
            {
                continue;
            }

            var lower = stops[index - 1];
            var amount = (wavelengthNanometers - lower.Nanometers)
                / (upper.Nanometers - lower.Nanometers);
            return Interpolate(lower.Color, upper.Color, amount);
        }

        return stops[^1].Color;
    }

    private static Color Interpolate(Color lower, Color upper, double amount)
    {
        var clamped = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            Channel(lower.R, upper.R, clamped),
            Channel(lower.G, upper.G, clamped),
            Channel(lower.B, upper.B, clamped));
    }

    private static byte Channel(byte lower, byte upper, double amount) =>
        (byte)Math.Clamp(Math.Round(lower + ((upper - lower) * amount)), 0, 255);

    private readonly record struct SpectralStop(double Nanometers, Color Color);
}
