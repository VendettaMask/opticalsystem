using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace OpticalSystemDesign.App.Controls;

internal sealed class SceneMeshDrawOperation(SceneMesh mesh, SceneMeshFrame frame) : ICustomDrawOperation
{
    public Rect Bounds => new(frame.Size);
    public bool HitTest(Point p) => Bounds.Contains(p);
    public bool Equals(ICustomDrawOperation? other) => other is SceneMeshDrawOperation op
        && ReferenceEquals(mesh, op.Mesh) && frame == op.Frame;
    internal SceneMesh Mesh => mesh;
    internal SceneMeshFrame Frame => frame;
    public void Dispose() { } // CPU snapshot; native objects belong to the graphics-context cache.

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is { } feature)
        {
            using var lease = feature.Lease();
            if (SceneMeshGpuRenderer.TryDraw(lease, mesh, frame)) return;
            DrawSoftware(lease.SkCanvas, (float)lease.CurrentOpacity);
            return;
        }
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(frame.Size.Width)),
            Math.Max(1, (int)Math.Ceiling(frame.Size.Height))));
        DrawSoftware(surface.Canvas, 1);
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        using var bitmap = new Avalonia.Media.Imaging.Bitmap(stream);
        context.DrawBitmap(bitmap, Bounds);
    }

    private void DrawSoftware(SKCanvas canvas, float opacity)
    {
        // Software devices retain a correct painter fallback. Hardware frames never
        // enter this projection/sorting path. No optical sampling is reduced.
        var indices = mesh.Opaque.Concat(mesh.Transparent).ToArray();
        var triangles = Enumerable.Range(0, indices.Length / 3).OrderByDescending(t =>
            Vector3.Transform(mesh.Vertices[indices[t * 3]].Position, frame.Transform).Z
            + Vector3.Transform(mesh.Vertices[indices[t * 3 + 1]].Position, frame.Transform).Z
            + Vector3.Transform(mesh.Vertices[indices[t * 3 + 2]].Position, frame.Transform).Z);
        var projected = mesh.Vertices.Select(v => SceneMeshMath.Project(v.Position, frame)).ToArray();
        foreach (var t in triangles)
        {
            var vertex = mesh.Vertices[indices[t * 3]];
            var color = Shade(vertex, frame);
            using var path = new SKPath();
            var a = projected[indices[t * 3]]; var b = projected[indices[t * 3 + 1]]; var c = projected[indices[t * 3 + 2]];
            path.MoveTo((float)a.X, (float)a.Y); path.LineTo((float)b.X, (float)b.Y); path.LineTo((float)c.X, (float)c.Y); path.Close();
            // Shared internal triangle edges must not blend the rear surface through
            // an otherwise opaque face. Boundary outlines carry their own AA.
            using var paint = new SKPaint { Color = new SKColor(color.R, color.G, color.B, (byte)(color.A * opacity)), IsAntialias = false };
            canvas.DrawPath(path, paint);
        }
        foreach (var line in mesh.Lines)
        {
            var color = ToColor(line.Color);
            using var pen = new SKPaint
            {
                Color = new SKColor(color.R, color.G, color.B, (byte)(color.A * opacity)),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = line.Width
            };
            using var dash = line.Dashed ? SKPathEffect.CreateDash([3f, 3f], 0) : null;
            pen.PathEffect = dash;
            void Line(Point a, Point b) => canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, pen);
            var a = SceneMeshMath.Project(line.Start, frame); var b = SceneMeshMath.Project(line.End, frame);
            Line(a, b);
            if (line.Arrow)
            {
                var delta = new Avalonia.Vector(b.X - a.X, b.Y - a.Y); var length = delta.Length;
                if (length < 8) continue;
                var unit = delta / length; var normal = new Avalonia.Vector(-unit.Y, unit.X);
                var tip = a + delta * 0.58; var tail = tip - unit * 8;
                Line(tip, tail + normal * 4); Line(tip, tail - normal * 4);
            }
        }
    }

    internal static Color Shade(SceneMeshVertex v, SceneMeshFrame frame)
    {
        if (v.Material.X <= 0) return ToColor(v.Color);
        var facing = Math.Abs(Vector3.Dot(v.Normal, frame.ViewDirection));
        var sample = DielectricGlassMaterial.Sample(v.Material.X, facing,
            Math.Abs(Vector3.Dot(v.Normal, Vector3.Normalize(new(-0.38f, -0.64f, 0.67f)))),
            Math.Abs(Vector3.Dot(v.Normal, Vector3.Normalize(new(0.72f, -0.12f, -0.68f)))), v.Material.Y, v.Material.Z > 0);
        var c = new Vector3(sample.Color.R, sample.Color.G, sample.Color.B) / 255;
        var alpha = sample.Color.A / 255f;
        if (frame.Transparent)
        {
            var h = Math.Clamp(sample.Reflectance * 1.8 + facing * 0.14, 0, 0.42);
            var side = v.Material.Z > 0; var shade = side ? 0.72 : 0.9;
            c = new((float)((55 + h * 120) * shade / 255), (float)((126 + h * 105) * shade / 255),
                (float)((190 + h * 65) * shade / 255));
            alpha = (float)((side ? 116 + h * 90 : 54 + h * 110) / 255);
        }
        if (v.Color.X >= 0) c = c * 0.25f + new Vector3(v.Color.X, v.Color.Y, v.Color.Z) * 0.75f;
        return ToColor(new(c, v.Material.W > 0 ? v.Color.W : alpha * v.Color.W));
    }
    private static Color ToColor(Vector4 c) => Color.FromArgb(Byte(c.W), Byte(c.X), Byte(c.Y), Byte(c.Z));
    private static byte Byte(float v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
}
