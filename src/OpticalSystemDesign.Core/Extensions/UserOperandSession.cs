using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.Extensions;

/// <summary>Client API for an explicitly bound native external merit program.
/// The application starts the program and provides a private, per-evaluation pipe session.</summary>
public sealed class UserOperandSession : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private UserOperandSession(NamedPipeClientStream pipe, double[] arguments)
    { _pipe = pipe; Arguments = Array.AsReadOnly(arguments); }
    public const int ResultCount = 1001;
    public IReadOnlyList<double> Arguments { get; }

    public static async Task<UserOperandSession> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var name = Environment.GetEnvironmentVariable(UserOperandProtocol.PipeEnvironment);
        var token = Environment.GetEnvironmentVariable(UserOperandProtocol.TokenEnvironment);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Start this program through a bound UDOC operand to establish its private session.");
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await UserOperandProtocol.SendAsync(pipe, new { method = "hello", args = new { version = 1, token } }, cancellationToken).ConfigureAwait(false);
            using var response = await UserOperandProtocol.ReadAsync(pipe, cancellationToken).ConfigureAwait(false);
            var value = Response(response);
            var arguments = value.GetProperty("arguments").Deserialize<double[]>(UserOperandProtocol.Json) ?? throw new InvalidDataException("Missing operand arguments.");
            if (arguments.Length != 4 || arguments.Any(number => !double.IsFinite(number)) || value.GetProperty("resultCount").GetInt32() != ResultCount)
                throw new InvalidDataException("Unsupported user operand session.");
            return new(pipe, arguments);
        }
        catch { await pipe.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public Task<OpticSnapshot> GetSystemAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<OpticSnapshot>("system", new { }, cancellationToken);
    public Task<double> EvaluateAsync(MeritOperandDefinition operand, CancellationToken cancellationToken = default) =>
        RequestAsync<double>("evaluate", operand, cancellationToken);
    public Task<bool> SetSurfaceRadiusAsync(int surface, double radiusMillimeters, CancellationToken cancellationToken = default) =>
        RequestAsync<bool>("radius", new { surface, value = radiusMillimeters }, cancellationToken);
    public Task<bool> SetSurfaceThicknessAsync(int surface, double thicknessMillimeters, CancellationToken cancellationToken = default) =>
        RequestAsync<bool>("thickness", new { surface, value = thicknessMillimeters }, cancellationToken);
    public Task<bool> PublishResultsAsync(IReadOnlyDictionary<int, double> results, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (results.Count is < 1 or > ResultCount || results.Any(pair => pair.Key is < 0 or >= ResultCount || !double.IsFinite(pair.Value)))
            throw new ArgumentException("Result indices must be 0..1000 with finite values.");
        return RequestAsync<bool>("results", results, cancellationToken);
    }
    public Task<bool> PublishResultsAsync(IReadOnlyList<double> results, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(results);
        return PublishResultsAsync(results.Select((value, index) => (value, index)).ToDictionary(pair => pair.index, pair => pair.value), cancellationToken);
    }
    private async Task<T> RequestAsync<T>(string method, object args, CancellationToken cancellationToken)
    {
        await _requests.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await UserOperandProtocol.SendAsync(_pipe, new { method, args }, cancellationToken).ConfigureAwait(false);
            using var response = await UserOperandProtocol.ReadAsync(_pipe, cancellationToken).ConfigureAwait(false);
            return Response(response).Deserialize<T>(UserOperandProtocol.Json) ?? throw new InvalidDataException("Missing API response value.");
        }
        finally { _requests.Release(); }
    }
    private static JsonElement Response(JsonDocument response)
    {
        var root = response.RootElement;
        if (!root.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(root.GetProperty("error").GetString() ?? "User operand request failed.");
        return root.GetProperty("value");
    }
    public async ValueTask DisposeAsync() { await _pipe.DisposeAsync().ConfigureAwait(false); _requests.Dispose(); }
}

/// <summary>Version 1 framing shared by the native client SDK and the application host.</summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class UserOperandProtocol
{
    public const string PipeEnvironment = "OPTICAL_SYSTEM_DESIGN_OPERAND_PIPE";
    public const string TokenEnvironment = "OPTICAL_SYSTEM_DESIGN_OPERAND_TOKEN";
    public const int MaximumMessageBytes = 8 * 1024 * 1024;
    public static JsonSerializerOptions Json { get; } = Options();
    private static JsonSerializerOptions Options()
    {
        var options = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, MaxDepth = 128 };
        options.MakeReadOnly(populateMissingResolver: true); return options;
    }
    public static async ValueTask SendAsync<T>(Stream stream, T message, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        if (bytes.Length > MaximumMessageBytes) throw new InvalidDataException("User operand message exceeds the byte limit.");
        var length = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        await stream.WriteAsync(length, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
    public static async ValueTask<JsonDocument> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 2 or > MaximumMessageBytes) throw new InvalidDataException("Invalid user operand message length.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
    }
}
