using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Extensions;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Runtime;

public sealed record UserOperandProgramBinding(int Number, string ExecutablePath, string Sha256, IReadOnlyList<string>? Arguments = null)
{
    public static UserOperandProgramBinding Create(int number, string path, IReadOnlyList<string>? arguments = null)
    {
        if (number is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(number));
        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        return new(number, full, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), Array.AsReadOnly((arguments ?? []).ToArray()));
    }
    internal void ValidateIdentity()
    {
        if (Number is < 0 or > 99 || !Path.IsPathFullyQualified(ExecutablePath) || Sha256 is null || Sha256.Length != 64 || !Sha256.All(Uri.IsHexDigit)
            || Arguments?.Count > 32 || Arguments?.Any(argument => argument is null || argument.Length > 4096) == true)
            throw new ArgumentException("Invalid native user operand binding.");
        using var stream = File.OpenRead(ExecutablePath);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The bound user operand program changed. Bind its current file explicitly before running it.");
    }
}

/// <summary>Starts only an explicitly registered local program, and serves the product API against a detached candidate.</summary>
public static class UserOperandProcessHost
{
    public static async Task<IReadOnlyDictionary<int, double>> ExecuteAsync(UserOperandProgramBinding binding, Optic source,
        IReadOnlyList<double> arguments, int timeoutMilliseconds = 50_000, CancellationToken cancellationToken = default)
    {
        if (arguments.Count != 4 || arguments.Any(argument => !double.IsFinite(argument))) throw new ArgumentException("UDOC requires four finite arguments.");
        if (timeoutMilliseconds == 0) timeoutMilliseconds = 50_000;
        if (timeoutMilliseconds is < 1 or > 600_000) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
        binding.ValidateIdentity(); cancellationToken.ThrowIfCancellationRequested();
        var working = source.Clone();
        var pipeName = "OpticalSystemDesign-operand-" + Guid.NewGuid().ToString("N");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeoutMilliseconds);
        var start = new ProcessStartInfo(binding.ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(binding.ExecutablePath)!
        };
        foreach (var argument in binding.Arguments ?? []) start.ArgumentList.Add(argument);
        start.Environment[UserOperandProtocol.PipeEnvironment] = pipeName;
        start.Environment[UserOperandProtocol.TokenEnvironment] = token;
        using var process = new Process { StartInfo = start };
        var published = new Dictionary<int, double>(); var started = false; Task? server = null;
        try
        {
            started = process.Start(); if (!started) throw new InvalidOperationException("UDOC program could not start.");
            server = ServeAsync();
            var exit = process.WaitForExitAsync(deadline.Token);
            var first = await Task.WhenAny(server, exit).ConfigureAwait(false);
            if (first == server) await server.ConfigureAwait(false);
            await exit.ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException($"UDOC program exited with code {process.ExitCode}.");
            if (!server.IsCompleted) deadline.Cancel();
            try { await server.ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && process.HasExited) { }
            // The server owns the dictionary until it completes. Never race a final
            // results request against process exit or inspect partially written slots.
            if (!published.ContainsKey(0)) throw new InvalidOperationException("UDOC program exited without publishing result 0.");
            return new System.Collections.ObjectModel.ReadOnlyDictionary<int, double>(published);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new InvalidOperationException("UDOC program exceeded its configured timeout."); }
        finally
        {
            deadline.Cancel();
            if (started && !process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException) { }
            }
            pipe.Dispose();
            if (server is not null) { try { await server.ConfigureAwait(false); } catch (Exception exception) when (exception is IOException or OperationCanceledException or InvalidOperationException or JsonException or ArgumentException or NotSupportedException or KeyNotFoundException) { } }
        }

        async Task ServeAsync()
        {
            await pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
            using (var hello = await UserOperandProtocol.ReadAsync(pipe, deadline.Token).ConfigureAwait(false))
            {
                var root = hello.RootElement; var input = root.GetProperty("args");
                if (root.GetProperty("method").GetString() != "hello" || input.GetProperty("version").GetInt32() != 1
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(input.GetProperty("token").GetString() ?? ""), Encoding.UTF8.GetBytes(token)))
                    throw new InvalidOperationException("UDOC private session authentication failed.");
                await UserOperandProtocol.SendAsync(pipe, new { ok = true, value = new { arguments, resultCount = UserOperandSession.ResultCount } }, deadline.Token).ConfigureAwait(false);
            }
            var queries = 0;
            for (var requestCount = 0; requestCount < 1024; requestCount++)
            {
                JsonDocument request;
                try { request = await UserOperandProtocol.ReadAsync(pipe, deadline.Token).ConfigureAwait(false); }
                catch (EndOfStreamException) { return; }
                using (request)
                {
                    var root = request.RootElement; var method = root.GetProperty("method").GetString(); var input = root.GetProperty("args");
                    object value;
                    using var computation = ComputationCancellation.Push(deadline.Token);
                    switch (method)
                    {
                        case "system": value = working.ToSnapshot(); break;
                        case "evaluate":
                            {
                                if (++queries > 128) throw new InvalidOperationException("UDOC exceeded its optical-query budget.");
                                var row = input.Deserialize<MeritOperandDefinition>(UserOperandProtocol.Json) ?? throw new InvalidDataException("Missing operand.");
                                var code = MeritFunctionCatalog.CanonicalType(row.Type);
                                if (code is "UDOC" or "ZPLM" or "CMFV" or "TOLR" || MeritFunctionCatalog.IsSystemStateOperand(code))
                                    throw new NotSupportedException("Recursive or ordered state-control queries are not available in this native user operand session.");
                                var result = MeritFunctionCatalog.Evaluate(working, row);
                                if (!string.IsNullOrEmpty(result.Error) || !double.IsFinite(result.Value)) throw new InvalidOperationException(result.Error ?? "The optical query produced a nonfinite result.");
                                value = result.Value; break;
                            }
                        case "radius":
                        case "thickness":
                            {
                                var number = input.GetProperty("surface").GetInt32();
                                var item = working.SurfaceGroup.Items.SingleOrDefault(surface => surface.Number == number)
                                    ?? throw new ArgumentOutOfRangeException(nameof(number));
                                var amount = input.GetProperty("value").Deserialize<double>(UserOperandProtocol.Json);
                                if (double.IsNaN(amount) || method == "thickness" && !double.IsFinite(amount)) throw new ArgumentException("Invalid surface value.");
                                working.InvalidateRayTraceCache();
                                if (method == "radius") item.Radius = amount; else item.Thickness = amount;
                                working.SurfaceGroup.Renumber(); value = true; break;
                            }
                        case "results":
                            {
                                var values = input.Deserialize<Dictionary<int, double>>(UserOperandProtocol.Json) ?? throw new InvalidDataException("Missing result array.");
                                if (values.Count is < 1 or > 1001 || values.Any(pair => pair.Key is < 0 or > 1000 || !double.IsFinite(pair.Value))) throw new ArgumentException("Invalid UDOC result array.");
                                foreach (var pair in values) published[pair.Key] = pair.Value;
                                value = true; break;
                            }
                        default: throw new NotSupportedException("Unknown native user operand API request.");
                    }
                    await UserOperandProtocol.SendAsync(pipe, new { ok = true, value }, deadline.Token).ConfigureAwait(false);
                }
            }
            throw new InvalidOperationException("UDOC exceeded its request budget.");
        }
    }
}
