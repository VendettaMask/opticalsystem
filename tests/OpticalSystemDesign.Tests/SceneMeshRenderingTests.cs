using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.Skia;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SceneMeshRenderingTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [Fact]
    public void ConcaveFaceRetainsItsNotchAndBothWindingsHaveEqualArea()
    {
        Vector3[] points = [new(0, 0, 0), new(3, 0, 0), new(3, 1, 0), new(1, 1, 0), new(1, 3, 0), new(0, 3, 0)];
        foreach (var p in new[] { points, points.Reverse().ToArray() })
        {
            var indices = SceneMeshMath.Triangulate(p);
            Assert.Equal(12, indices.Length);
            var area = Enumerable.Range(0, indices.Length / 3).Sum(i => Vector3.Cross(
                p[indices[i * 3 + 1]] - p[indices[i * 3]], p[indices[i * 3 + 2]] - p[indices[i * 3]]).Length() / 2);
            Assert.Equal(5, area, 5);
        }
    }

    [Fact]
    public void EscapeTailDoesNotConsumeTheObjectsDepthPrecision()
    {
        var vertex = new SceneMeshVertex(new(1, 1, 1), Vector3.UnitZ, Vector4.One, default);
        var mesh = new SceneMesh(new(0, 0, 0), [vertex], [], [],
            [new(Vector3.Zero, new(1e10f, 0, 0), Vector4.One, 1, Unbounded: true)], []);
        Assert.InRange(mesh.Radius, 1, 2);
    }

    [Fact]
    public async Task OrbitReusesGeometryAndPickingIsDeferredUntilRequested()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var scene = Scene();
            var control = new OpticSceneControl { ViewMode = OpticSceneViewMode.ThreeDimensional, FitObjectBounds = true };
            control.Measure(new Size(640, 480)); control.Arrange(new Rect(0, 0, 640, 480));
            control.Scene = new(0, SceneDimension.ThreeDimensional, null, scene, null!);
            var mesh = control.RetainedMesh(scene);
            using var bitmap = new RenderTargetBitmap(new PixelSize(640, 480));
            void Draw() { using var dc = bitmap.CreateDrawingContext(); control.Render(dc); }
            Draw();
            var yaw = typeof(OpticSceneControl).GetField("_yaw", BindingFlags.Instance | BindingFlags.NonPublic)!;
            for (var i = 0; i < 20; i++) { yaw.SetValue(control, i * 0.05); Draw(); Assert.Same(mesh, control.RetainedMesh(scene)); }
            Assert.Empty((System.Collections.IEnumerable)typeof(OpticSceneControl).GetField("_objectPickFaces", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(control)!);
            Assert.NotNull(control.ObjectPickingBounds);
            Assert.NotNull(control.ObjectPickPoint(7));
            control.RenderMode = OpticSceneRenderMode.Solid;
            Assert.NotSame(mesh, control.RetainedMesh(scene));
            var next = scene with { Surfaces = scene.Surfaces.Select(s => s with { SurfaceColor = "#112233" }).ToArray() };
            Assert.NotSame(control.RetainedMesh(scene), control.RetainedMesh(next));
            control.Scene = null;
            Assert.Null(control.PickObjectAt(new Point(320, 240)));
        }, CancellationToken.None);
    }

    [SceneGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeGpuDepthTransparencyAndRetainedUploads(bool angle)
    {
        if (!OperatingSystem.IsWindows()) return;
        // Opt-in because CI/headless hosts need not have a GPU. This path creates
        // only Avalonia's off-screen GL context, never a product window.
        if (Environment.GetEnvironmentVariable("OPTICAL_SCENE_GPU_CHECK") != "1") return;
        using var context = NativeContext(angle);
        using var current = context.MakeCurrent();
        using var gl = GRGlInterface.Create(context.GlInterface.GetProcAddress);
        using var gr = GRContext.CreateGl(gl);
        Assert.NotNull(gr);
        log.WriteLine($"{context.GlInterface.Vendor}; {context.GlInterface.Renderer}; {context.GlInterface.Version}");
        using var surface = SKSurface.Create(gr, true, new SKImageInfo(256, 256))!;
        var lease = new Lease(context, gr, surface);
        var frame = new SceneMeshFrame(Matrix4x4.Identity, Vector3.UnitZ, new Size(256, 256), false);
        SceneMesh Mesh(bool reverse, float frontAlpha)
        {
            var vertices = new[] {
                new SceneMeshVertex(new(-.8f,-.8f,-.3f),Vector3.UnitZ,new(1,0,0,frontAlpha),default),
                new SceneMeshVertex(new(.8f,-.8f,-.3f),Vector3.UnitZ,new(1,0,0,frontAlpha),default),
                new SceneMeshVertex(new(0,.8f,-.3f),Vector3.UnitZ,new(1,0,0,frontAlpha),default),
                new SceneMeshVertex(new(-.8f,-.8f,.3f),Vector3.UnitZ,new(0,0,1,1),default),
                new SceneMeshVertex(new(.8f,-.8f,.3f),Vector3.UnitZ,new(0,0,1,1),default),
                new SceneMeshVertex(new(0,.8f,.3f),Vector3.UnitZ,new(0,0,1,1),default) };
            return new(new(0, 0, 0), vertices, frontAlpha == 1 ? (reverse ? [3, 4, 5, 0, 1, 2] : [0, 1, 2, 3, 4, 5]) : [3, 4, 5],
                frontAlpha == 1 ? [] : [0, 1, 2], [], []);
        }
        SKColor Paint(SceneMesh mesh, SceneMeshFrame f, SKSurface? output = null)
        {
            var target = output ?? surface;
            target.Canvas.Clear(SKColors.Transparent);
            Assert.True(SceneMeshGpuRenderer.TryDraw(output is null ? lease : new Lease(context, gr, output), mesh, f), "Native GL renderer fell back.");
            using var image = target.Snapshot(); using var pixels = SKBitmap.FromImage(image);
            return pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);
        }
        var red = Paint(Mesh(false, 1), frame);
        Assert.True(red.Red > 240 && red.Blue < 10, $"Depth result: {red}");
        Assert.Equal(red, Paint(Mesh(true, 1), frame));
        var mixed = Paint(Mesh(false, .5f), frame);
        Assert.InRange(mixed.Red, (byte)110, (byte)145); Assert.InRange(mixed.Blue, (byte)110, (byte)145);
        var retained = Mesh(false, 1);
        Paint(retained, frame);
        var uploads = SceneMeshGpuRenderer.UploadsFor(context);
        for (var i = 0; i < 20; i++) Paint(retained, frame with { Transform = Matrix4x4.CreateRotationZ(i * .01f) });
        Assert.Equal(uploads, SceneMeshGpuRenderer.UploadsFor(context));
        log.WriteLine("20 camera changes reused the uploaded native buffers.");
        var translucent = Mesh(false, .5f);
        var both = translucent.Vertices.Select(v => v with { Color = v.Color with { W = .5f } }).ToArray();
        var forward = new SceneMesh(new(0, 0, 0), both, [], [0, 1, 2, 3, 4, 5], [], []);
        var backward = new SceneMesh(new(0, 0, 0), both, [], [3, 4, 5, 0, 1, 2], [], []);
        Assert.Equal(Paint(forward, frame), Paint(backward, frame));
        var rearRay = new SceneMeshLine(new(-.8f, 0, .8f), new(.8f, 0, .8f), new(0, 0, 1, 1), 4);
        var body = Mesh(false, 1);
        Assert.Equal(red, Paint(new(body.Origin, body.Vertices, body.Opaque, [], [rearRay], []), frame));
        var overlayRay = Paint(new(body.Origin, body.Vertices, body.Opaque, [], [rearRay with { Overlay = true }], []), frame);
        Assert.True(overlayRay.Blue > 240 && overlayRay.Red < 10);

        var dense = DenseScene(100);
        var packed = dense.Surfaces.SelectMany(s => s.Faces).SelectMany(f => f.Points).Select(p =>
            new SceneMeshVertex(new((float)(p.X / 50 - 1), (float)(p.Y / 50 - 1), 0), Vector3.UnitZ, new(.2f, .6f, .9f, 1), default)).ToArray();
        var denseMesh = new SceneMesh(new(0, 0, 0), packed, Enumerable.Range(0, packed.Length).Select(i => (uint)i).ToArray(), [],
            Enumerable.Range(0, 800).Select(i => new SceneMeshLine(new(-.8f, (i % 100) / 60f - .8f, .1f),
                new(.8f, (i % 100) / 60f - .8f, -.1f), new(1, 0, 0, .3f), 1.25f, Overlay: true)).ToArray(), []);
        using var largeSurface = SKSurface.Create(gr, true, new SKImageInfo(1024, 768))!;
        var largeFrame = frame with { Size = new Size(1024, 768) };
        Paint(denseMesh, largeFrame, largeSurface);
        uploads = SceneMeshGpuRenderer.UploadsFor(context);
        var timings = new List<double>();
        for (var i = -2; i < 12; i++)
        {
            var start = Stopwatch.GetTimestamp();
            Paint(denseMesh, largeFrame with { Transform = Matrix4x4.CreateRotationY(i * .02f) }, largeSurface);
            if (i >= 0) timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        Assert.Equal(uploads, SceneMeshGpuRenderer.UploadsFor(context));
        log.WriteLine($"Native 1024x768: 20,000 triangles + 800 lines; median={timings.Order().ElementAt(6):F3} ms/frame including synchronous full-image readback; repeated uploads=0.");
        var getError = Marshal.GetDelegateForFunctionPointer<GetError>(context.GlInterface.GetProcAddress("glGetError"));
        Assert.Equal(0, getError());
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int GetError();
    private static IGlContext NativeContext(bool angle)
    {
        var assembly = Assembly.Load("Avalonia.Win32");
        if (angle)
        {
            var factory = assembly.GetType("Avalonia.Win32.OpenGl.Angle.AngleWin32PlatformGraphicsFactory", true)!;
            var create = factory.GetMethod("TryCreate")!;
            var options = Activator.CreateInstance(create.GetParameters()[0].ParameterType);
            var graphics = (Avalonia.Platform.IPlatformGraphics)create.Invoke(null, [options])!;
            Assert.NotNull(graphics);
            return (IGlContext)graphics.CreateContext();
        }
        var display = Activator.CreateInstance(assembly.GetType("Avalonia.Win32.OpenGl.WglDisplay", true)!, true)!;
        return (IGlContext)display.GetType().GetMethod("CreateContext")!.Invoke(display,
            [new[] { new GlVersion(GlProfileType.OpenGL, 3, 2) }, null])!;
    }

    [SceneGpuFact]
    public async Task NativeLensMeshesRenderAllModesWithoutChangingSourceOrCamera()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("OPTICAL_SCENE_GPU_CHECK") != "1") return;
        var snapshots = new List<(string Name, SceneMesh Mesh, SceneMeshFrame Frame)>();
        using (var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App)))
            await ui.Dispatch(async () =>
            {
                var root = ProductDependencyArchitectureTests.RepositoryRoot();
                foreach (var file in new[] { ConfigurationMatrixAnalysisTests.ZoomPath(), Path.Combine(root,
                    "src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Binocular_System.ZMX") })
                {
                    using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(file);
                    var scene = await app.Visualization.BuildSceneAsync(new VisualizationRequestDto(SceneDimension.ThreeDimensional, RayCount: 3));
                    var revision = app.Events.Revision;
                    var control = new OpticSceneControl
                    {
                        Scene = scene,
                        ViewMode = OpticSceneViewMode.ThreeDimensional,
                        VisualStyle = OpticSceneVisualStyle.SolidModel,
                        ShowRays = true
                    };
                    control.Measure(new Size(800, 600)); control.Arrange(new Rect(0, 0, 800, 600));
                    foreach (var mode in Enum.GetValues<OpticSceneRenderMode>())
                    {
                        control.RenderMode = mode; control.CutawayEnabled = mode == OpticSceneRenderMode.Transparent;
                        var group = new DrawingGroup(); using (var dc = group.Open()) control.Render(dc);
                        var frames = (List<(SceneMesh Mesh, SceneMeshFrame Frame)>)typeof(OpticSceneControl)
                            .GetField("_meshPickingFrames", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(control)!;
                        var item = Assert.Single(frames);
                        snapshots.Add(($"{Path.GetFileNameWithoutExtension(file)}-{mode}", item.Mesh, item.Frame));
                    }
                    Assert.Equal(revision, app.Events.Revision); Assert.Same(scene, control.Scene);
                }
            }, CancellationToken.None);
        using var context = NativeContext(true); using var current = context.MakeCurrent();
        using var gl = GRGlInterface.Create(context.GlInterface.GetProcAddress); using var gr = GRContext.CreateGl(gl);
        using var surface = SKSurface.Create(gr, true, new SKImageInfo(800, 600))!;
        foreach (var (name, mesh, frame) in snapshots)
        {
            surface.Canvas.Clear(SKColors.Transparent);
            Assert.True(SceneMeshGpuRenderer.TryDraw(new Lease(context, gr, surface), mesh, frame));
            using var image = surface.Snapshot(); using var pixels = SKBitmap.FromImage(image);
            var visible = 0;
            for (var y = 0; y < pixels.Height; y++) for (var x = 0; x < pixels.Width; x++)
                if (pixels.GetPixel(x, y).Alpha > 10) visible++;
            Assert.True(visible > 500, $"Empty native lens drawing: {name}");
            log.WriteLine($"{name}: triangles={(mesh.Opaque.Length + mesh.Transparent.Length) / 3}; lines={mesh.Lines.Length}; visible pixels={visible}");
            if (Environment.GetEnvironmentVariable("OPTICAL_SCENE_NATIVE_CAPTURE") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100); using var stream = File.Create(Path.Combine(directory, name + ".png")); data.SaveTo(stream);
            }
        }
    }
    private sealed class Lease(IGlContext context, GRContext gr, SKSurface surface) : ISkiaSharpApiLease
    {
        public SKCanvas SkCanvas => surface.Canvas;
        public GRContext GrContext => gr;
        public SKSurface SkSurface => surface;
        public double CurrentOpacity => 1;
        public ISkiaSharpPlatformGraphicsApiLease TryLeasePlatformGraphicsApi() { gr.Flush(); return new Api(context, gr); }
        public void Dispose() { }
        private sealed class Api(IGlContext context, GRContext gr) : ISkiaSharpPlatformGraphicsApiLease
        {
            public Avalonia.Platform.IPlatformGraphicsContext Context => context;
            public void Dispose() => gr.ResetContext();
        }
    }
    private sealed class SceneGpuFactAttribute : FactAttribute
    {
        public SceneGpuFactAttribute()
        {
            if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("OPTICAL_SCENE_GPU_CHECK") != "1")
                Skip = "Set OPTICAL_SCENE_GPU_CHECK=1 on a Windows graphics host for off-screen native GPU validation.";
        }
    }
    private sealed class SceneGpuTheoryAttribute : TheoryAttribute
    {
        public SceneGpuTheoryAttribute()
        {
            if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("OPTICAL_SCENE_GPU_CHECK") != "1")
                Skip = "Set OPTICAL_SCENE_GPU_CHECK=1 on a Windows graphics host for off-screen native GPU validation.";
        }
    }
    private static Scene3Dto Scene()
    {
        ScenePoint3Dto[] points = [new(-10, -10, 0), new(10, -10, 0), new(10, 10, 0), new(-10, 10, 0)];
        return new([new SceneSurface3Dto(7,"object",false,false,"Air",points,[],[],
            [new SceneSurfaceFace3Dto(points)],RenderRole:SceneSurfaceRenderRole.NonSequentialObject)], [], [], 10, 10, -1, 1);
    }
    private static Scene3Dto DenseScene(int count)
    {
        var faces = new List<SceneSurfaceFace3Dto>();
        for (var y = 0; y < count; y++) for (var x = 0; x < count; x++)
        {
            var a = new ScenePoint3Dto(x, y, 0); var b = new ScenePoint3Dto(x + 1, y, 0);
            var c = new ScenePoint3Dto(x + 1, y + 1, 0); var d = new ScenePoint3Dto(x, y + 1, 0);
            faces.Add(new([a, b, c])); faces.Add(new([a, c, d]));
        }
        return new([new SceneSurface3Dto(7,"dense",false,false,"Air",[],[],[],faces,
            RenderRole:SceneSurfaceRenderRole.NonSequentialObject)], [], [], count, count, -1, 1);
    }
}
