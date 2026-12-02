using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public enum OpticSceneConfigurationArrangement { Overlay, Rows }

public sealed partial class OpticSceneControl
{
    private OpticSceneConfigurationArrangement _configurationArrangement;
    private Scene3Dto? _configurationRowsSource;
    private IReadOnlyList<(int Number, Scene3Dto Scene)> _configurationRows = [];
    private ScenePoint3Dto[][] _configurationRowPoints = [];
    private ScenePoint3Dto _configurationOffset = new(0, 0, 0);

    public ScenePoint3Dto ConfigurationOffsetMillimeters
    {
        get => _configurationOffset;
        set
        {
            if (!double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_configurationOffset == value) return;
            _configurationOffset = value;
            FitView();
        }
    }

    internal ScenePoint3Dto ConfigurationDisplayOffset(int configurationNumber) => new(
        (configurationNumber - 1) * _configurationOffset.X,
        (configurationNumber - 1) * _configurationOffset.Y,
        (configurationNumber - 1) * _configurationOffset.Z);

    internal SequentialProjectionFit? ConfigurationOffsetFit(Scene3Dto source)
    {
        var rows = ConfigurationRows(source);
        var points = rows.SelectMany((row, index) =>
        {
            var offset = ConfigurationDisplayOffset(row.Number);
            return _configurationRowPoints[index].Select(p => new ScenePoint3Dto(
                p.X + offset.X, p.Y + offset.Y, p.Z + offset.Z));
        });
        return SequentialFit(source, Math.Max(1, Bounds.Width - 68), Math.Max(1, Bounds.Height - 68), points);
    }

    private bool DrawConfigurationOffsets(DrawingContext context, Scene3Dto source)
    {
        if (ConfigurationArrangement != OpticSceneConfigurationArrangement.Overlay
            || _configurationOffset == new ScenePoint3Dto(0, 0, 0)
            || VisualStyle != OpticSceneVisualStyle.OpticalLayout || FitObjectBounds
            || Scene?.Configuration?.IncludesAll != true || ConfigurationOffsetFit(source) is not { } fit) return false;
        foreach (var row in ConfigurationRows(source))
            Draw3DConfiguration(context, row.Scene, fit, 0, 0, false, ConfigurationDisplayOffset(row.Number));
        DrawOrientationGizmo(context);
        if (ShowScaleBar) DrawScaleBar(context, fit.Scale * _viewport.Zoom);
        return true;
    }

    public OpticSceneConfigurationArrangement ConfigurationArrangement
    {
        get => _configurationArrangement;
        set
        {
            if (_configurationArrangement == value) return;
            _configurationArrangement = value;
            FitView();
        }
    }

    internal IReadOnlyList<(int Number, Scene3Dto Scene)> ConfigurationRows(Scene3Dto source)
    {
        if (ReferenceEquals(source, _configurationRowsSource)) return _configurationRows;
        var numbers = source.Surfaces.Select(s => s.ConfigurationNumber)
            .Concat(source.LensElements.Select(e => e.ConfigurationNumber))
            .Concat(source.Rays.Select(r => r.ConfigurationNumber)).Distinct().Order().ToArray();
        // Slice by typed identity only. The original global points and directed
        // ray segments are retained; row displacement is applied after projection.
        _configurationRows = numbers.Select(number => (number, source with
        {
            Surfaces = source.Surfaces.Where(s => s.ConfigurationNumber == number).ToArray(),
            LensElements = source.LensElements.Where(e => e.ConfigurationNumber == number).ToArray(),
            Rays = source.Rays.Where(r => r.ConfigurationNumber == number).ToArray()
        })).ToArray();
        _configurationRowPoints = _configurationRows.Select(row => row.Scene.Surfaces
            .SelectMany(s => s.Rim.Concat(s.MeridianX).Concat(s.MeridianY).Concat(s.Faces.SelectMany(f => f.Points)))
            .Concat(row.Scene.LensElements.SelectMany(e => e.FrontRim.Concat(e.BackRim)
                .Concat(e.FrontFaces.Concat(e.BackFaces).SelectMany(f => f.Points))))
            .Concat(row.Scene.Rays.SelectMany(r => r.Segments.SelectMany(s => new[] { s.Start, s.End })))
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z)).ToArray()).ToArray();
        _configurationRowsSource = source;
        return _configurationRows;
    }

    internal (SequentialProjectionFit Fit, double Height, IReadOnlyList<double> LeftOffsets)? ConfigurationRowLayout(Scene3Dto source)
    {
        var count = ConfigurationRows(source).Count;
        if (count < 2) return null;
        var rowHeight = Math.Max(1, (Bounds.Height - 72) / count);
        var fit = SequentialFit(source, Math.Max(1, Bounds.Width - 92), Math.Max(1, rowHeight - 24));
        if (fit is null) return null;
        var lefts = _configurationRowPoints.Select(points => points.Select(p => ProjectDirectionToView(new(
                p.X - fit.Center.X, (p.Y - fit.Center.Y) * VerticalStretch, p.Z - fit.Center.Z)).X)
            .DefaultIfEmpty(0).Min()).ToArray();
        // Align each retained optical outline/path at the common left edge.
        // This offset is in drawing pixels; source coordinates stay untouched.
        var left = lefts.Min();
        return (fit, rowHeight, lefts.Select(x => (left - x) * fit.Scale).ToArray());
    }

    private bool DrawConfigurationRows(DrawingContext context, Scene3Dto source)
    {
        if (ConfigurationArrangement != OpticSceneConfigurationArrangement.Rows
            || VisualStyle != OpticSceneVisualStyle.OpticalLayout || FitObjectBounds
            || Scene?.Configuration?.IncludesAll != true
            || ConfigurationRowLayout(source) is not { } layout) return false;
        var rows = ConfigurationRows(source);
        for (var index = 0; index < rows.Count; index++)
        {
            var offset = (index - (rows.Count - 1) / 2.0) * layout.Height - 12;
            Draw3DConfiguration(context, rows[index].Scene, layout.Fit, layout.LeftOffsets[index], offset, false);
            var caption = new FormattedText(UiLocalization.Format("结构 {0}", rows[index].Number),
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), DisplayTypography.Scale(11),
                ThemeDrawingSurface.Material(this)?.Ink ?? ThemePen(ThemeResourceBindings.SceneAxis, AxisPen).Brush!);
            var position = _viewport.Apply(new Point(12, Bounds.Height / 2 + offset - layout.Height / 2), Bounds.Size);
            context.DrawText(caption, position);
        }
        DrawOrientationGizmo(context);
        if (ShowScaleBar) DrawScaleBar(context, layout.Fit.Scale * _viewport.Zoom);
        return true;
    }
}
