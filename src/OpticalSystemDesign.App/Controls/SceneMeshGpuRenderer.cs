using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using Avalonia.Skia;
using SkiaSharp;

namespace OpticalSystemDesign.App.Controls;

// Called only inside Avalonia's platform-graphics lease on the render thread.
// Skia composites the finished native texture; it never sees individual faces/rays.
internal sealed unsafe class SceneMeshGpuRenderer
{
    private const int Texture2D = 0x0DE1, Framebuffer = 0x8D40, ColorAttachment = 0x8CE0,
        DepthAttachment = 0x8D00, Renderbuffer = 0x8D41, ArrayBuffer = 0x8892, ElementBuffer = 0x8893,
        StaticDraw = 0x88E4, Float = 0x1406, UnsignedInt = 0x1405, Triangles = 4,
        DepthTest = 0x0B71, Blend = 0x0BE2;
    private static readonly ConditionalWeakTable<IGlContext, RendererSlot> Renderers = new();
    private sealed class RendererSlot(IGlContext context)
    {
        internal SceneMeshGpuRenderer? Renderer { get; } = Create(context);
        private static SceneMeshGpuRenderer? Create(IGlContext context)
        {
            try { return new(context.GlInterface); }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
            {
                Trace.TraceWarning($"3D native shaders unavailable; using software drawing. {ex.Message}");
                return null;
            }
        }
    }
    private readonly ConditionalWeakTable<SceneMesh, Buffers> _buffers = new();
    private readonly ConcurrentQueue<int[]> _released = new();
    private readonly GlInterface _gl;
    private readonly GetInteger _get;
    private readonly BlendSeparate _blend;
    private readonly BlendEquation _equation;
    private readonly ColorMask _colorMask;
    private readonly Dictionary<(int, string), int> _locations = new();
    private readonly int _meshProgram, _lineProgram, _compositeProgram, _vao;
    private readonly int[] _textures = new int[3], _targets = new int[3];
    private int _depth, _width, _height;
    private SKImage? _image;
    private GRBackendTexture? _backend;
    private bool _failed;
    internal long UploadCount { get; private set; }
    internal static long UploadsFor(IGlContext context) => Renderers.TryGetValue(context, out var slot) ? slot.Renderer?.UploadCount ?? 0 : 0;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetInteger(int name, out int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BlendSeparate(int src, int dst, int srcAlpha, int dstAlpha);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BlendEquation(int mode);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ColorMask(byte r, byte g, byte b, byte a);

    private SceneMeshGpuRenderer(GlInterface gl)
    {
        _gl = gl;
        _get = Proc<GetInteger>("glGetIntegerv"); _blend = Proc<BlendSeparate>("glBlendFuncSeparate");
        _equation = Proc<BlendEquation>("glBlendEquation");
        _colorMask = Proc<ColorMask>("glColorMask");
        var header = gl.Version?.Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase) == true
            ? "#version 300 es\nprecision highp float;\n" : "#version 150\n";
        try
        {
            _meshProgram = Program(header + MeshVertex, header + MeshFragment, ["position", "normal", "color", "material"]);
            _lineProgram = Program(header + LineVertex, header + LineFragment, ["start", "end", "corner", "color", "style"]);
            _compositeProgram = Program(header + CompositeVertex, header + CompositeFragment, []);
            _vao = gl.GenVertexArray();
        }
        catch { DeletePrograms(); throw; }
    }
    private T Proc<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(_gl.GetProcAddress(name));

    internal static bool TryDraw(ISkiaSharpApiLease lease, SceneMesh mesh, SceneMeshFrame frame)
    {
        if (lease.GrContext is null) return false;
        SceneMeshGpuRenderer? renderer = null;
        try
        {
            var m = lease.SkCanvas.TotalMatrix;
            var sx = Math.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY);
            var sy = Math.Sqrt(m.ScaleY * m.ScaleY + m.SkewX * m.SkewX);
            var width = Math.Max(1, (int)Math.Ceiling(frame.Size.Width * sx));
            var height = Math.Max(1, (int)Math.Ceiling(frame.Size.Height * sy));
            if (width > 8192 || height > 8192 || (long)width * height > 16 * 1024 * 1024) return false;
            using (var api = lease.TryLeasePlatformGraphicsApi())
            {
                if (api?.Context is not IGlContext glContext || glContext.Version.Major < 3) return false;
                renderer = Renderers.GetValue(glContext, c => new(c)).Renderer;
                if (renderer is null || renderer._failed) return false;
                renderer.Draw(lease.GrContext, mesh, frame, width, height);
            }
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Clamp(Math.Round(lease.CurrentOpacity * 255), 0, 255)) };
            lease.SkCanvas.DrawImage(renderer._image!, new SKRect(0, 0, (float)frame.Size.Width, (float)frame.Size.Height), paint);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            if (renderer is not null) renderer._failed = true;
            Trace.TraceWarning($"3D native mesh renderer unavailable; using software drawing. {ex.Message}");
            return false;
        }
    }

    private void Draw(GRContext context, SceneMesh mesh, SceneMeshFrame frame, int width, int height)
    {
        _get(0x8CA6, out var previousTarget);
        try
        {
            while (_released.TryDequeue(out var released)) foreach (var b in released) _gl.DeleteBuffer(b);
            _gl.BindVertexArray(_vao);
            _gl.ActiveTexture(0x84C0);
            EnsureTargets(context, width, height);
            var buffers = _buffers.GetValue(mesh, Upload);
            _gl.Disable(0x0C11); // scissor belongs to the later Skia composite, not this private target
            _gl.Disable(0x0B90); // stencil is owned by the compositor
            _gl.Disable(0x0B44); // input meshes and reference planes are intentionally two-sided
            _colorMask(1, 1, 1, 1); _equation(0x8006);
            _gl.Viewport(0, 0, width, height);
            _gl.BindFramebuffer(Framebuffer, _targets[0]);
            _gl.ClearColor(0, 0, 0, 0); _gl.ClearDepth(1); _gl.DepthMask(1);
            _gl.Clear(0x4000 | 0x0100); _gl.Enable(DepthTest); _gl.DepthFunc(0x0203);
            _gl.Disable(Blend);
            BindMesh(buffers, frame, 0);
            _gl.BindBuffer(ElementBuffer, buffers.Opaque);
            _gl.DrawElements(Triangles, mesh.Opaque.Length, UnsignedInt, IntPtr.Zero);
            // Solid-model rays are occluded by opaque bodies and seen through
            // the transparent display material, rather than painted over it.
            _gl.Enable(Blend); StandardBlend(); _gl.DepthMask(0);
            BindLines(buffers.Lines, frame);
            _gl.DrawArrays(Triangles, 0, (IntPtr)buffers.BeforeTransparentVertices);

            if (mesh.Transparent.Length > 0)
            {
                BindMesh(buffers, frame, 1);
                _gl.DepthMask(0); _gl.Enable(Blend); _equation(0x8006);
                _gl.BindBuffer(ElementBuffer, buffers.Transparent);
                // Weighted blended transparency: no camera-dependent triangle sort.
                // Accumulation and revealage use separate passes for GLES 3 portability.
                _gl.BindFramebuffer(Framebuffer, _targets[1]); _gl.ClearColor(0, 0, 0, 0); _gl.Clear(0x4000);
                _blend(1, 1, 1, 1); SetInt(_meshProgram, "pass", 1);
                _gl.DrawElements(Triangles, mesh.Transparent.Length, UnsignedInt, IntPtr.Zero);
                _gl.BindFramebuffer(Framebuffer, _targets[2]); _gl.ClearColor(1, 1, 1, 1); _gl.Clear(0x4000);
                _blend(0, 0x0303, 0, 0x0303); SetInt(_meshProgram, "pass", 2);
                _gl.DrawElements(Triangles, mesh.Transparent.Length, UnsignedInt, IntPtr.Zero);
                _gl.BindFramebuffer(Framebuffer, _targets[0]); _gl.Disable(DepthTest);
                StandardBlend(); _gl.UseProgram(_compositeProgram);
                _gl.ActiveTexture(0x84C0); _gl.BindTexture(Texture2D, _textures[1]); SetInt(_compositeProgram, "accumulation", 0);
                _gl.ActiveTexture(0x84C1); _gl.BindTexture(Texture2D, _textures[2]); SetInt(_compositeProgram, "revealage", 1);
                _gl.DrawArrays(Triangles, 0, (IntPtr)3);
            }
            _gl.Enable(Blend); StandardBlend(); _gl.DepthMask(0); _gl.Enable(DepthTest);
            BindLines(buffers.Lines, frame);
            _gl.DrawArrays(Triangles, buffers.BeforeTransparentVertices, (IntPtr)buffers.DepthLineVertices);
            _gl.Disable(DepthTest);
            _gl.DrawArrays(Triangles, buffers.BeforeTransparentVertices + buffers.DepthLineVertices, (IntPtr)buffers.OverlayLineVertices);
            _gl.Flush();
        }
        finally
        {
            _gl.BindFramebuffer(Framebuffer, previousTarget); _gl.BindVertexArray(0);
            _gl.BindBuffer(ArrayBuffer, 0); _gl.BindBuffer(ElementBuffer, 0);
            _gl.DepthMask(1); _gl.Disable(DepthTest); _gl.ActiveTexture(0x84C0);
        }
    }

    private void StandardBlend() => _blend(0x0302, 0x0303, 1, 0x0303);
    private void BindMesh(Buffers b, SceneMeshFrame frame, int pass)
    {
        _gl.UseProgram(_meshProgram); SetFrame(_meshProgram, frame); SetInt(_meshProgram, "pass", pass);
        SetInt(_meshProgram, "transparentMode", frame.Transparent ? 1 : 0);
        SetFloat(_meshProgram, "viewX", frame.ViewDirection.X); SetFloat(_meshProgram, "viewY", frame.ViewDirection.Y); SetFloat(_meshProgram, "viewZ", frame.ViewDirection.Z);
        _gl.BindBuffer(ArrayBuffer, b.Vertices);
        Attribute(0, 3, 14, 0); Attribute(1, 3, 14, 3); Attribute(2, 4, 14, 6); Attribute(3, 4, 14, 10);
    }
    private void BindLines(int buffer, SceneMeshFrame frame)
    {
        _gl.UseProgram(_lineProgram); SetFrame(_lineProgram, frame);
        SetFloat(_lineProgram, "logicalWidth", (float)frame.Size.Width); SetFloat(_lineProgram, "logicalHeight", (float)frame.Size.Height);
        _gl.BindBuffer(ArrayBuffer, buffer);
        Attribute(0, 3, 16, 0); Attribute(1, 3, 16, 3); Attribute(2, 2, 16, 6); Attribute(3, 4, 16, 8); Attribute(4, 4, 16, 12);
    }
    private void Attribute(int index, int count, int stride, int offset)
    {
        _gl.EnableVertexAttribArray(index); _gl.VertexAttribPointer(index, count, Float, 0, stride * sizeof(float), (IntPtr)(offset * sizeof(float)));
    }
    private void SetFrame(int program, SceneMeshFrame frame)
    {
        var matrix = frame.Transform;
        _gl.UniformMatrix4fv(Uniform(program, "camera"), 1, false, &matrix);
    }
    private int Uniform(int program, string name)
    {
        if (_locations.TryGetValue((program, name), out var location)) return location;
        return _locations[(program, name)] = _gl.GetUniformLocationString(program, name);
    }
    private void SetInt(int p, string name, int value) => _gl.Uniform1i(Uniform(p, name), value);
    private void SetFloat(int p, string name, float value) => _gl.Uniform1f(Uniform(p, name), value);
    private int Program(string vertex, string fragment, string[] attributes)
    {
        var v = _gl.CreateShader(0x8B31); var f = _gl.CreateShader(0x8B30); var program = _gl.CreateProgram();
        try
        {
            var error = _gl.CompileShaderAndGetError(v, vertex); if (!string.IsNullOrWhiteSpace(error)) throw new InvalidOperationException(error);
            error = _gl.CompileShaderAndGetError(f, fragment); if (!string.IsNullOrWhiteSpace(error)) throw new InvalidOperationException(error);
            _gl.AttachShader(program, v); _gl.AttachShader(program, f);
            for (var i = 0; i < attributes.Length; i++) _gl.BindAttribLocationString(program, i, attributes[i]);
            error = _gl.LinkProgramAndGetError(program); if (!string.IsNullOrWhiteSpace(error)) throw new InvalidOperationException(error);
            return program;
        }
        catch { _gl.DeleteProgram(program); throw; }
        finally { _gl.DeleteShader(v); _gl.DeleteShader(f); }
    }
    private void EnsureTargets(GRContext context, int width, int height)
    {
        if (width == _width && height == _height) return;
        DeleteTargets();
        try
        {
            _depth = _gl.GenRenderbuffer(); _gl.BindRenderbuffer(Renderbuffer, _depth);
            _gl.RenderbufferStorage(Renderbuffer, 0x81A6, width, height);
            for (var i = 0; i < 3; i++)
            {
                _textures[i] = _gl.GenTexture(); _gl.BindTexture(Texture2D, _textures[i]);
                _gl.TexParameteri(Texture2D, 0x2801, 0x2601); _gl.TexParameteri(Texture2D, 0x2800, 0x2601);
                _gl.TexParameteri(Texture2D, 0x2802, 0x812F); _gl.TexParameteri(Texture2D, 0x2803, 0x812F);
                _gl.TexImage2D(Texture2D, 0, i == 1 ? 0x881A : 0x8058, width, height, 0, 0x1908,
                    i == 1 ? 0x140B : 0x1401, IntPtr.Zero);
                _targets[i] = _gl.GenFramebuffer(); _gl.BindFramebuffer(Framebuffer, _targets[i]);
                _gl.FramebufferTexture2D(Framebuffer, ColorAttachment, Texture2D, _textures[i], 0);
                _gl.FramebufferRenderbuffer(Framebuffer, DepthAttachment, Renderbuffer, _depth);
                if (_gl.CheckFramebufferStatus(Framebuffer) != 0x8CD5) throw new NotSupportedException("3D depth/float render target is unavailable.");
            }
            _backend = new(width, height, false, new GRGlTextureInfo(Texture2D, (uint)_textures[0], 0x8058));
            _image = SKImage.FromTexture(context, _backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul)
                ?? throw new InvalidOperationException("Unable to wrap the native 3D target.");
            _width = width; _height = height;
        }
        catch { DeleteTargets(); throw; }
    }
    private void DeleteTargets()
    {
        _image?.Dispose(); _image = null; _backend?.Dispose(); _backend = null;
        foreach (var f in _targets) if (f != 0) _gl.DeleteFramebuffer(f);
        foreach (var t in _textures) if (t != 0) _gl.DeleteTexture(t);
        if (_depth != 0) _gl.DeleteRenderbuffer(_depth);
        Array.Clear(_targets); Array.Clear(_textures); _depth = _width = _height = 0;
    }
    private void DeletePrograms()
    {
        if (_meshProgram != 0) _gl.DeleteProgram(_meshProgram);
        if (_lineProgram != 0) _gl.DeleteProgram(_lineProgram);
        if (_compositeProgram != 0) _gl.DeleteProgram(_compositeProgram);
        if (_vao != 0) _gl.DeleteVertexArray(_vao);
    }

    private Buffers Upload(SceneMesh mesh)
    {
        var ids = new List<int>();
        try
        {
            int UploadData<T>(T[] data, int target) where T : unmanaged
            {
                var b = _gl.GenBuffer(); ids.Add(b); _gl.BindBuffer(target, b);
                fixed (T* pointer = data) _gl.BufferData(target, (IntPtr)(data.Length * sizeof(T)), (IntPtr)pointer, StaticDraw);
                return b;
            }
            var vertices = UploadData(mesh.Vertices, ArrayBuffer);
            var opaque = UploadData(mesh.Opaque, ElementBuffer); var transparent = UploadData(mesh.Transparent, ElementBuffer);
            var lineVertices = new List<float>(); var depthCount = 0; var beforeCount = 0;
            foreach (var layer in new[] { 0, 1, 2 })
            {
                foreach (var line in mesh.Lines.Where(l => (l.Overlay ? 2 : l.BehindTransparent ? 0 : 1) == layer))
                {
                    void Vertex(float x, float y, float arrow)
                    {
                        lineVertices.AddRange([line.Start.X, line.Start.Y, line.Start.Z, line.End.X, line.End.Y, line.End.Z,
                            x, y, line.Color.X, line.Color.Y, line.Color.Z, line.Color.W, line.Width, line.Dashed ? 1 : 0, arrow, 0]);
                    }
                    foreach (var (x, y) in new[] { (0f, -1f), (1f, -1f), (1f, 1f), (0f, -1f), (1f, 1f), (0f, 1f) }) Vertex(x, y, 0);
                    if (line.Arrow) foreach (var side in new[] { -1f, 1f })
                        foreach (var (x, y) in new[] { (0f, -1f), (1f, -1f), (1f, 1f), (0f, -1f), (1f, 1f), (0f, 1f) }) Vertex(x, y, side);
                }
                if (layer == 0) beforeCount = lineVertices.Count / 16;
                if (layer == 1) depthCount = lineVertices.Count / 16 - beforeCount;
            }
            var lines = UploadData(lineVertices.ToArray(), ArrayBuffer);
            UploadCount++;
            return new(_released, ids.ToArray(), vertices, opaque, transparent, lines, beforeCount, depthCount, lineVertices.Count / 16 - depthCount - beforeCount);
        }
        catch { foreach (var id in ids) _gl.DeleteBuffer(id); throw; }
    }

    private sealed class Buffers(ConcurrentQueue<int[]> released, int[] ids, int vertices, int opaque, int transparent,
        int lines, int before, int depth, int overlay)
    {
        internal int Vertices => vertices;
        internal int Opaque => opaque;
        internal int Transparent => transparent;
        internal int Lines => lines;
        internal int BeforeTransparentVertices => before;
        internal int DepthLineVertices => depth;
        internal int OverlayLineVertices => overlay;
        // Collection happens on any thread. GL deletion waits for the next current
        // lease of this same context; context destruction releases remaining objects.
        ~Buffers() => released.Enqueue(ids);
    }

    private const string MeshVertex = """
        in vec3 position; in vec3 normal; in vec4 color; in vec4 material;
        uniform mat4 camera;
        out vec3 n; out vec4 c; out vec4 m;
        void main() { gl_Position=camera*vec4(position,1.0); n=normal; c=color; m=material; }
        """;
    private const string MeshFragment = """
        in vec3 n; in vec4 c; in vec4 m;
        uniform float viewX,viewY,viewZ; uniform int pass,transparentMode;
        out vec4 outputColor;
        void main() {
            vec4 value=c;
            if(m.x>0.0) {
                vec3 normal=normalize(n); float facing=abs(dot(normal,vec3(viewX,viewY,viewZ)));
                float ior=clamp(m.x,1.0001,2.5); float r0=pow((ior-1.0)/(ior+1.0),2.0);
                float reflectance=r0+(1.0-r0)*pow(1.0-facing,5.0);
                float absorption=1.0-exp(-max(0.0,m.y)/max(0.08,facing)/180.0);
                float key=abs(dot(normal,normalize(vec3(-0.38,-0.64,0.67))));
                float rim=abs(dot(normal,normalize(vec3(0.72,-0.12,-0.68))));
                float studio=clamp(key*0.72+rim*0.55,0.0,1.0);
                float reflection=clamp(reflectance+studio*0.22,0.0,1.0);
                float body=clamp(absorption*2.4,0.0,0.58); float side=m.z*0.16;
                float alpha=clamp(0.035+reflection*0.72+body+side,0.04,m.z>0.0?0.82:0.68);
                float neutral=226.0+24.0*studio;
                vec3 rgb=clamp(vec3(neutral-body*92.0-side*95.0,neutral+body*8.0-side*24.0,neutral+body*20.0-side*6.0)/255.0,0.0,1.0);
                if(transparentMode!=0) {
                    float h=clamp(reflectance*1.8+facing*0.14,0.0,0.42);
                    alpha=(m.z>0.0?116.0+h*90.0:54.0+h*110.0)/255.0;
                    rgb=vec3(55.0+h*120.0,126.0+h*105.0,190.0+h*65.0)*(m.z>0.0?0.72:0.9)/255.0;
                }
                value=vec4(c.r<0.0?rgb:rgb*0.25+c.rgb*0.75,(m.w>0.0?1.0:alpha)*c.a);
            }
            if(pass==1) { float w=max(0.01,value.a*8.0+0.01); outputColor=vec4(value.rgb*value.a*w,value.a*w); }
            else if(pass==2) outputColor=vec4(0.0,0.0,0.0,value.a);
            else outputColor=value;
        }
        """;
    private const string LineVertex = """
        in vec3 start,end; in vec2 corner; in vec4 color,style;
        uniform mat4 camera; uniform float logicalWidth,logicalHeight;
        out vec4 c; out float distanceAlong; out float dash;
        void main() {
            vec4 a=camera*vec4(start,1.0), b=camera*vec4(end,1.0);
            vec2 dimensions=vec2(logicalWidth,logicalHeight);
            vec2 delta=(b.xy-a.xy)*dimensions*0.5;
            float lengthPixels=length(delta); vec2 unit=delta/max(lengthPixels,0.0001);
            vec2 perpendicular=vec2(-unit.y,unit.x);
            vec4 p=mix(a,b,corner.x);
            if(style.z!=0.0) {
                vec2 tip=mix(a.xy,b.xy,0.58);
                vec2 tail=tip+(-unit*8.0+perpendicular*4.0*style.z)*2.0/dimensions;
                p=mix(a,b,0.58); p.xy=mix(tip,tail,corner.x);
                vec2 arrowDirection=-unit*8.0+perpendicular*4.0*style.z;
                perpendicular=normalize(vec2(-arrowDirection.y,arrowDirection.x));
            }
            p.xy+=perpendicular*corner.y*style.x/dimensions;
            p.z-=0.00001; gl_Position=p; c=color;
            if(lengthPixels<0.001 || (style.z!=0.0 && lengthPixels<8.0)) c.a=0.0;
            distanceAlong=corner.x*lengthPixels; dash=style.y;
        }
        """;
    private const string LineFragment = """
        in vec4 c; in float distanceAlong,dash; out vec4 outputColor;
        void main() { if(dash>0.0 && mod(distanceAlong,6.0)>3.0) discard; outputColor=c; }
        """;
    private const string CompositeVertex = """
        out vec2 uv;
        void main() { vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2); uv=p; gl_Position=vec4(p*2.0-1.0,0.0,1.0); }
        """;
    private const string CompositeFragment = """
        in vec2 uv; uniform sampler2D accumulation,revealage; out vec4 outputColor;
        void main() { vec4 a=texture(accumulation,uv); float alpha=1.0-texture(revealage,uv).r;
            outputColor=vec4(a.rgb/max(a.a,0.00001),alpha); }
        """;
}
