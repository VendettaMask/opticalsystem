using System.Diagnostics;
using System.Numerics;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice : IPupilTransformDevice
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Stack<Owned> _resources = new();
    private readonly nint _device, _queue, _fft, _grid, _normalize, _gather;
    private volatile bool _failed;
    public string Name { get; }
    public string? AvailableName => _failed ? null : Name;
    internal bool Idle => !_failed && _gate.CurrentCount != 0;
    public long MaximumWorkBytes { get; }

    internal static MetalAnalysisDevice? Detect()
    {
        try
        {
            using var pool = new Pool();
            var device = new MetalAnalysisDevice();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => device.Shutdown();
            Trace.TraceInformation($"GPU ready: {device.Name}");
            return device;
        }
        catch (Exception error) when (error is not (OperationCanceledException or AccessViolationException))
        {
            Trace.TraceWarning($"Metal unavailable: {error.Message}");
            return null;
        }
    }

    private MetalAnalysisDevice()
    {
        nint Keep(nint value)
        {
            _resources.Push(new Owned(value));
            return value;
        }
        try
        {
            _device = Keep(Required(MTLCreateSystemDefaultDevice(), "No default Metal device"));
            Name = Text(Get(_device, Sel("name"))) + " (Metal)";
            MaximumWorkBytes = Math.Min(256L << 20, (long)Get(_device, Sel("maxBufferLength")));
            _queue = Keep(Required(Get(_device, Sel("newCommandQueue")), "Command queue"));
            using var options = new Owned(Required(Get(objc_getClass("MTLCompileOptions"), Sel("new")), "Compiler options"));
            // Reassociation would silently discard the low part of a compensated sum.
            if (OperatingSystem.IsMacOSVersionAtLeast(15)) Send(options.Handle, Sel("setMathMode:"), 0);
            else Send(options.Handle, Sel("setFastMathEnabled:"), 0);
            using var stream = typeof(MetalAnalysisDevice).Assembly.GetManifestResourceStream("OpticalSystemDesign.Core.Analysis.metal")!;
            using var reader = new StreamReader(stream);
            using var library = new Owned(Required(Compile(_device, Sel("newLibraryWithSource:options:error:"),
                String(reader.ReadToEnd()), options.Handle, out var error), "Shader compilation", error));
            nint Load(string name)
            {
                using var function = new Owned(Required(Get(library.Handle, Sel("newFunctionWithName:"), String(name)), name));
                var pipeline = Keep(Required(Pipeline(_device, Sel("newComputePipelineStateWithFunction:error:"),
                    function.Handle, out var reason), name, reason));
                if (Get(pipeline, Sel("maxTotalThreadsPerThreadgroup")) < 256)
                    throw new MetalException("Insufficient threadgroup size.");
                return pipeline;
            }
            _fft = Load("fftRows");
            _grid = Load("sampledGrid");
            _normalize = Load("normalizeBasis");
            _gather = Load("gatherBasis");
            SelfTest();
        }
        catch
        {
            ReleaseResources();
            throw;
        }
    }

    private void SelfTest()
    {
        // Exercise cancellation-sensitive arithmetic, both axes, and readback.
        // A plain float kernel would lose the small real part.
        var impulse = new Complex[16, 16];
        impulse[0, 0] = 1;
        impulse[4, 4] = new(1 + 1e-9, 0);
        Fourier(impulse, default);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                var expected = 1 + Complex.FromPolarCoordinates(1 + 1e-9, -Math.PI * ((x + y) % 4) / 2);
                if ((impulse[y, x] - expected).Magnitude > 1e-12) throw new MetalException("FFT self-test failed.");
            }
    }

    private void ReleaseResources()
    {
        while (_resources.TryPop(out var resource)) resource.Dispose();
    }

    private void Shutdown()
    {
        if (!_gate.Wait(0)) return;
        try { _failed = true; ReleaseResources(); }
        finally { _gate.Release(); }
    }

    // A numerical or size rejection belongs only to the current operation.
    // A failed command retires the device; cancellation must still propagate.
    private sealed class RetryOnCpu(string reason) : Exception(reason);

    public bool TryExecute(Action<IAnalysisDevice> calculate) => TryExecute(calculate, wait: true);

    internal bool TryExecute(Action<IAnalysisDevice> calculate, bool wait)
    {
        if (!_gate.Wait(wait ? Timeout.Infinite : 0, ComputationCancellation.Current)) return false;
        try { return TryOperation(calculate); }
        finally { _gate.Release(); }
    }

    // Only the owner of completed, retained buffers may use this path.
    // No encoding, queue access or mutation of device resources is allowed.
    internal bool TryReadCompleted(Action<IAnalysisDevice> read) => TryOperation(read);

    private bool TryOperation(Action<IAnalysisDevice> calculate)
    {
        try
        {
            if (_failed) return false;
            using var pool = new Pool();
            calculate(this);
            return true;
        }
        catch (Exception e) when (e is RetryOnCpu or OutOfMemoryException or MetalException)
        {
            if (e is MetalException) _failed = true;
            Trace.TraceWarning($"{Name}: {e.Message} Retrying on CPU.");
            return false;
        }
    }

    // Two nonoverlapping binary32 words. Guard the narrower exponent range
    // before casting; Metal may flush subnormals even under safe math.
    private readonly record struct Pair(float Hi, float Lo)
    {
        internal double Value => (double)Hi + Lo;
        internal static Pair Split(double x)
        {
            if (x != 0 && !(Math.Abs(x) is >= 1e-25 and <= 1e25))
                throw new RetryOnCpu("Input exceeds the compensated arithmetic range.");
            float hi = (float)x;
            return new(hi, (float)(x - hi));
        }
    }
}
