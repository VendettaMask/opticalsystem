using System.Runtime.InteropServices;

namespace OpticalSystemDesign.Core.Analysis;

// A synchronous, arm64-only bridge to the system frameworks. Signatures match the
// Objective-C method ABI (notably MTLSize, NSUInteger and NSError **). No native
// helper, Xcode toolchain, or third-party runtime is needed on the user's Mac.
internal static class MetalNative
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    internal static extern nint MTLCreateSystemDefaultDevice();
    [DllImport(ObjC)] private static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(ObjC)] internal static extern nint objc_getClass(string name);
    [DllImport(ObjC, EntryPoint = "sel_registerName")] internal static extern nint Sel(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern nint Get(nint obj, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern nint Get(nint obj, nint selector, nint arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern void Send(nint obj, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern void Send(nint obj, nint selector, nint arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint StringFromUtf8(nint obj, nint selector,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern nint Compile(nint obj, nint selector,
        nint source, nint options, out nint error);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern nint Pipeline(nint obj, nint selector,
        nint function, out nint error);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Allocate(nint obj, nint selector,
        nuint length, nuint options);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Bind(nint obj, nint selector,
        nint buffer, nuint offset, nuint index);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetBytes(nint obj, nint selector,
        in Parameters data, nuint length, nuint index);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetMemory(nint obj, nint selector,
        nuint length, nuint index);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Dispatch(nint obj, nint selector,
        Size groups, Size threads);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Size(nuint X, nuint Y, nuint Z);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Parameters(int Width, int Height, int KernelWidth = 0, int KernelHeight = 0,
        int Anchor = 0, int Components = 0, int First = 0, int Count = 0);

    internal static nint String(string text) => StringFromUtf8(objc_getClass("NSString"), Sel("stringWithUTF8String:"), text);
    internal static string Text(nint obj) => Marshal.PtrToStringUTF8(Get(obj, Sel("UTF8String"))) ?? "Unknown";
    internal static nint Required(nint obj, string operation, nint error = 0) => obj != 0 ? obj
        : throw new MetalException(error == 0 ? operation : operation + ": " + Text(Get(error, Sel("localizedDescription"))));

    internal sealed class MetalException(string message) : Exception(message);
    internal readonly ref struct Pool() : IDisposable
    {
        private readonly nint _pool = objc_autoreleasePoolPush();
        public void Dispose() => objc_autoreleasePoolPop(_pool);
    }

    // Only retained results of create/new are wrapped. All other objects live
    // inside a thread-local pool through waitUntilCompleted and CPU readback.
    internal class Owned(nint handle) : IDisposable
    {
        internal nint Handle { get; } = handle;
        public void Dispose() => Send(Handle, Sel("release"));
    }

    internal sealed class Buffer<T> : Owned where T : unmanaged
    {
        private readonly int _count;
        internal unsafe Buffer(nint device, int count) : base(Allocate(device, Sel("newBufferWithLength:options:"),
            checked((nuint)Math.Max(count, 1) * (nuint)sizeof(T)), 0)) // MTLResourceStorageModeShared
        {
            if (Handle == 0) throw new OutOfMemoryException("Metal shared buffer allocation failed.");
            _count = count;
        }

        // The caller holds the buffer through a using scope and never accesses
        // its memory while a command is in flight.
        internal unsafe Span<T> Values => new((void*)Required(Get(Handle, Sel("contents")), "Buffer contents"), _count);
    }

    internal static void Run(nint queue, nint pipeline, Parameters parameters, int groups, int threads,
        int sharedBytes, params ReadOnlySpan<nint> buffers)
    {
        using var pool = new Pool();
        var command = StartCommand(queue);
        Encode(command, pipeline, parameters, groups, threads, sharedBytes, buffers);
        Complete(command);
    }

    // A command and its encoders must live inside the caller's autorelease pool.
    internal static nint StartCommand(nint queue) => Required(Get(queue, Sel("commandBuffer")), "Command buffer");

    internal static void Encode(nint command, nint pipeline, Parameters parameters, int groups, int threads,
        int sharedBytes, params ReadOnlySpan<nint> buffers) =>
        EncodeGrid(command, pipeline, parameters, groups, 1, threads, sharedBytes, buffers);

    internal static void EncodeGrid(nint command, nint pipeline, Parameters parameters, int groups, int bands,
        int threads, int sharedBytes, params ReadOnlySpan<nint> buffers)
    {
        var encoder = Required(Get(command, Sel("computeCommandEncoder")), "Compute encoder");
        Send(encoder, Sel("setComputePipelineState:"), pipeline);
        for (int i = 0; i < buffers.Length; i++)
            Bind(encoder, Sel("setBuffer:offset:atIndex:"), buffers[i], 0, (nuint)i);
        SetBytes(encoder, Sel("setBytes:length:atIndex:"), in parameters,
            (nuint)Marshal.SizeOf<Parameters>(), (nuint)buffers.Length);
        if (sharedBytes != 0)
            SetMemory(encoder, Sel("setThreadgroupMemoryLength:atIndex:"), (nuint)sharedBytes, 0);
        Dispatch(encoder, Sel("dispatchThreadgroups:threadsPerThreadgroup:"),
            new((nuint)groups, (nuint)bands, 1), new((nuint)threads, 1, 1));
        Send(encoder, Sel("endEncoding"));
    }

    internal static void Complete(nint command)
    {
        Send(command, Sel("commit"));
        Send(command, Sel("waitUntilCompleted"));
        if (Get(command, Sel("status")) != 4) // MTLCommandBufferStatusCompleted
            throw new MetalException(Text(Get(Get(command, Sel("error")), Sel("localizedDescription"))));
    }
}
