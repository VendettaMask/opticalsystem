using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Controls;

// Fixed illustration for comparing themes. No document, analysis or ray-tracing state is involved.
internal sealed class ThemeOpticalPreview : Control
{
    private ThemePalette? _palette;

    internal void ShowPalette(ThemePalette palette)
    {
        _palette = palette;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_palette is not { } scene || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var scale = Math.Min(Bounds.Width / 700, Bounds.Height / 212);
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation((Bounds.Width - 680 * scale) / 2, Bounds.Height / 2));
        var edge = new Pen(new SolidColorBrush(scene.SceneLensEdge), 1.6);
        var glass = new SolidColorBrush(scene.SceneLensFill);
        var stop = new Pen(new SolidColorBrush(scene.SceneApertureStop), 2.3);
        var target = new Pen(new SolidColorBrush(scene.SceneTarget), 2);
        var axis = new Pen(new SolidColorBrush(scene.SceneAxis), 1, new DashStyle(new double[] { 8, 4 }, 0));
        context.DrawLine(axis, new Point(16, 0), new Point(661, 0));
        Lens(157, 86, 7, 28, 16);
        Lens(252, 49, 19, -14, -13);
        Lens(407, 65, 6, 21, 12);
        Lens(462, 69, 7, 7, 12);
        foreach (var sign in new[] { -1, 1 })
        {
            context.DrawLine(stop, new Point(313, sign * 26), new Point(313, sign * 58));
            context.DrawLine(stop, new Point(307, sign * 26), new Point(319, sign * 26));
        }
        context.DrawLine(target, new Point(638, -55), new Point(638, 55));

        // Three paraxial field bundles, using the layout's actual ray colours.
        for (int field = -1; field <= 1; field++)
        {
            var pen = new Pen(new SolidColorBrush(OpticSceneControl.ConfigurationColor(field + 2)), Math.Max(1.3, 0.95 / scale));
            for (int pupil = -2; pupil <= 2; pupil++)
            {
                var slope = field * 0.126;
                var y = pupil * 18.5 - slope * 321.68;
                var from = new Point(32, y - slope * (157 - 32));
                Refract(157, 230);
                Refract(252, -109);
                Refract(407, 220);
                Refract(462, 537.81);
                context.DrawLine(pen, from, new Point(638, from.Y + slope * (638 - from.X)));

                void Refract(double x, double focalLength)
                {
                    var to = new Point(x, from.Y + slope * (x - from.X));
                    context.DrawLine(pen, from, to);
                    slope -= to.Y / focalLength;
                    from = to;
                }
            }
        }

        void Lens(double x, double height, double rim, double frontSag, double rearSag)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(x - rim, -height), true);
                path.QuadraticBezierTo(new Point(x - rim - 2 * frontSag, 0), new Point(x - rim, height));
                path.LineTo(new Point(x + rim, height));
                path.QuadraticBezierTo(new Point(x + rim + 2 * rearSag, 0), new Point(x + rim, -height));
                path.EndFigure(true);
            }
            context.DrawGeometry(glass, edge, geometry);
        }
    }
}
