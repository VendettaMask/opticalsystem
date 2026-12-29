using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OpticalSystemDesign.App.Services.Updates;

internal sealed record OtaInstallation(string Root, string Version, string Active, string Executable);
internal sealed record OtaHandoffTicket(string Envelope, string Nonce, int ParentId, long ParentStartUtcTicks, DateTime CreatedUtc,
    string? InstallationRoot = null, string? ActiveRelease = null);

internal sealed class OtaApplicationBusyException() : IOException("Please save and close other application windows first.");

// Runs a verified copy of the product runtime from the owned update cache.
// The helper is started ONLY from a successfully closed main window, never on save cancellation.
internal static class WindowsOtaHandoff
{
    // The running editor holds the product mutex itself. Never release it to probe
    // for peers. This check is advisory; the helper still enforces both gates.
    internal static bool HasOtherApplication(string? executable)
    {
        if (!OperatingSystem.IsWindows() || executable is null ||
            !string.Equals(Path.GetFileName(executable), OtaHelperRuntime.ExecutableName, StringComparison.OrdinalIgnoreCase))
            return false;

        using var current = Process.GetCurrentProcess();
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
        try
        {
            foreach (var process in processes)
            {
                if (process.Id == current.Id) continue;
                try
                {
                    if (process.MainModule?.FileName is { } path &&
                        IsBlockingApplication(path, executable, process.SessionId == current.SessionId))
                        return true;
                }
                // A process may exit while being inspected, or be inaccessible.
                catch (Exception error) when (IsExpectedFailure(error) || error is KeyNotFoundException) { }
            }
            return false;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static bool IsBlockingApplication(string path, string executable, bool sameSession)
    {
        if (SamePath(path, executable)) return true; // The installation file gate spans sessions.
        if (!sameSession) return false;
        var directory = Path.GetDirectoryName(path)!;
        // The copied helper has the same EXE name but never enters the application lifetime.
        if (Path.GetFileName(directory).Equals("helper", StringComparison.OrdinalIgnoreCase) &&
            Path.GetDirectoryName(directory) is { } operation &&
            Guid.TryParseExact(Path.GetFileName(operation), "N", out _) &&
            SamePath(Path.GetDirectoryName(operation)!, OtaDownloader.CacheRoot)) return false;
        return WindowsInstallationLifetime.ReadProductId(directory) == WindowsInstallationLifetime.ProductId;
    }

    internal static async Task<bool> ConfirmShutdownAsync(Func<Task<bool>> confirmDocuments, Func<bool>? hasOtherApplication = null)
    {
        hasOtherApplication ??= () => HasOtherApplication(Environment.ProcessPath);
        if (hasOtherApplication()) throw new OtaApplicationBusyException();
        var confirmation = confirmDocuments();
        if (confirmation.IsCompleted) return await confirmation;
        if (!await confirmation) return false;
        // Saving or waiting for the user's choice may have taken a long time.
        if (hasOtherApplication()) throw new OtaApplicationBusyException();
        return true;
    }

    internal static string? UnavailableReason()
    {
        if (!OperatingSystem.IsWindows() || ProductReleaseSource.CurrentRuntime is null)
            return "在线更新仅支持已安装的 Windows 版本。";
        try { _ = ReadCurrentInstallation(); return null; }
        catch (Exception exception) when (IsExpectedFailure(exception))
        { return "开发版、便携版或安装身份不完整，请使用完整安装包。"; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static OtaInstallation ReadCurrentInstallation()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidDataException("Missing executable identity.");
        var directory = Path.GetDirectoryName(executable)!;
        if (WindowsInstallationLifetime.ReadProductId(directory) != WindowsInstallationLifetime.ProductId)
            throw new InvalidDataException("Not the production installation.");
        var root = WindowsInstallationGate.InstallationRoot(directory) ?? throw new InvalidDataException("Not installed.");
        var installed = ReadInstallation(root);
        if (!SamePath(executable, installed.Executable) || installed.Version != ProductVersionInfo.Current)
            throw new InvalidDataException("The running executable is not the active installed version.");
        return installed;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static OtaInstallation ReadInstallation(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        WindowsInstallationRecovery.CheckPath(root);
        using var uninstall = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + WindowsInstallationLifetime.ProductId + "_is1");
        if (uninstall?.GetValue("InstallLocation") is not string location || !SamePath(root, location))
            throw new InvalidDataException("Installed directory is not registered to this user.");
        var statePath = Path.Combine(root, "release-state.ini");
        WindowsInstallationRecovery.CheckPath(statePath);
        var state = WindowsInstallationRecovery.ReadIni(statePath);
        if (state.GetValueOrDefault("Release/ProductAppId") != WindowsInstallationLifetime.ProductId ||
            state.GetValueOrDefault("Release/Version") is not { } version || !ReleaseVersion.TryParse(version, out _) ||
            uninstall.GetValue("DisplayVersion") is not string registered || registered != version ||
            state.GetValueOrDefault("Release/Active") is not { } active ||
            !Regex.IsMatch(active, "^" + Regex.Escape(version) + @"-win-(?:x64|arm64)-[0-9a-f]{12}$", RegexOptions.CultureInvariant))
            throw new InvalidDataException("Inconsistent installation identity.");
        var executable = Path.Combine(root, "versions", active, "OpticalSystemDesign.App.exe");
        WindowsInstallationRecovery.CheckPath(executable);
        if (!File.Exists(executable)) throw new InvalidDataException("Missing installed executable.");
        return new(root, version, active, executable);
    }

    internal static void StartAfterClose(PreparedOtaUpdate prepared)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var installed = ReadCurrentInstallation();
        var verified = OtaManifest.Verify(prepared.Update.Envelope);
        if (verified is null || verified.Payload.Runtime != ProductReleaseSource.CurrentRuntime ||
            !OtaManifest.IsNewer(verified.Payload, ProductVersionInfo.Current, ProductVersionInfo.OtaBuildSequence)) throw new InvalidDataException("Untrusted update.");
        ValidateCacheDirectory(prepared.Directory);
        var helperPath = OtaHelperRuntime.Stage(Path.GetDirectoryName(installed.Executable)!, prepared.Directory);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var parent = Process.GetCurrentProcess();
        var ticket = new OtaHandoffTicket(verified.Envelope, nonce, parent.Id, parent.StartTime.ToUniversalTime().Ticks, DateTime.UtcNow,
            installed.Root, installed.Active);
        var ticketPath = Path.Combine(prepared.Directory, "handoff.json");
        using (var stream = new FileStream(ticketPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(stream, ticket); stream.Flush(true); }
        var start = new ProcessStartInfo(helperPath)
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(helperPath)! };
        start.ArgumentList.Add("--apply-update"); start.ArgumentList.Add(ticketPath); start.ArgumentList.Add(nonce);
        using var helper = Process.Start(start) ?? throw new IOException("Cannot start the update helper.");
        prepared.HandedOff = true;
    }

    internal static int Run(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return 75;
        try { UiLocalization.Apply(AppSettings.Load().Language); }
        catch (Exception exception) when (IsExpectedFailure(exception)) { }
        try { RunAsync(args).GetAwaiter().GetResult(); return 0; }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            // This process has no GUI loop. Use an ordinary Windows error, never kill a process.
            var logPath = TryWriteFailureLog(args, exception);
            WindowsInstallationLifetime.ShowBlockedStartup(FailureMessage(exception, logPath));
            return 75;
        }
    }

    internal static string FailureMessage(Exception exception, string? logPath) =>
        UiLocalization.Text(exception is OtaApplicationBusyException
            ? "安装尚未开始。请按需保存修改，关闭所有 Optical System Design 窗口（含开发版），再打开安装版检查更新。"
            : "在线更新未完成，请重新打开软件或手动安装；工程和设置不会被删除。") +
        (logPath is null ? "" : "\n" + UiLocalization.Text("诊断日志：") + logPath);

    private static string? TryWriteFailureLog(string[] args, Exception exception)
    {
        try
        {
            if (args.Length != 3) return null;
            var directory = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
            ValidateCacheDirectory(directory);
            var path = Path.Combine(directory, "handoff-error.log");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.WriteLine(exception.ToString());
            return path;
        }
        catch (Exception failure) when (IsExpectedFailure(failure)) { return null; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task RunAsync(string[] args)
    {
        if (args.Length != 3 || args[0] != "--apply-update" || !Regex.IsMatch(args[2], "^[0-9A-F]{64}$", RegexOptions.CultureInvariant))
            throw new InvalidDataException("Invalid update handoff arguments.");
        var ticketPath = Path.GetFullPath(args[1]);
        var directory = Path.GetDirectoryName(ticketPath)!;
        ValidateCacheDirectory(directory);
        OtaHelperRuntime.ValidateLocation(directory, Environment.ProcessPath!);
        if (Path.GetFileName(ticketPath) != "handoff.json" || new FileInfo(ticketPath).Length > 32768)
            throw new InvalidDataException("Invalid update ticket.");
        WindowsInstallationRecovery.CheckPath(ticketPath);
        OtaHandoffTicket ticket;
        using (var stream = File.OpenRead(ticketPath))
            ticket = JsonSerializer.Deserialize<OtaHandoffTicket>(stream) ?? throw new InvalidDataException("Missing update ticket.");
        var update = ValidateTicket(ticket, args[2], DateTime.UtcNow, ProductReleaseSource.CurrentRuntime, ProductVersionInfo.Current,
            installedBuildSequence: ProductVersionInfo.OtaBuildSequence);
        var installed = ReadHandoffInstallation(ticket);
        // Verify a still-existing parent belongs to this exact executable, not a recycled PID.
        Process? parent = null;
        try { parent = Process.GetProcessById(ticket.ParentId); }
        catch (ArgumentException) { } // Parent can finish before the helper gets scheduled.
        if (parent is not null)
        {
            using (parent)
            {
                try
                {
                    if (!parent.HasExited)
                    {
                        if (parent.StartTime.ToUniversalTime().Ticks != ticket.ParentStartUtcTicks ||
                            !SamePath(parent.MainModule?.FileName ?? "", installed.Executable))
                            throw new InvalidDataException("Update parent identity mismatch.");
                        using var wait = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                        await parent.WaitForExitAsync(wait.Token).ConfigureAwait(false);
                    }
                }
                // Normal shutdown may finish between probing the PID and reading its module.
                // Ignore that race only once exit is confirmed; other identity errors fail closed.
                catch (InvalidOperationException) when (parent.HasExited) { }
                catch (System.ComponentModel.Win32Exception) when (parent.HasExited) { }
            }
        }
        // Recheck installation/version after waiting. Another maintenance operation may have won.
        var current = ReadHandoffInstallation(ticket);
        if (current != installed || !OtaManifest.IsNewer(update.Payload, current.Version, ProductVersionInfo.OtaBuildSequence))
            throw new InvalidDataException("Installation changed during update handoff.");
        CheckInstallationIdle(installed.Root, WindowsInstallationLifetime.ProductId);
        await WaitForExecutableReleaseAsync(installed.Executable).ConfigureAwait(false);
        using var prepared = new PreparedOtaUpdate(directory, update);
        var installerPath = prepared.InstallerPath;
        WindowsInstallationRecovery.CheckPath(installerPath);
        // Deny writes/deletes from the final hash check until Setup exits.
        using var installerLock = new FileStream(installerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (installerLock.Length != update.Payload.Size || installerLock.ReadByte() != 'M' || installerLock.ReadByte() != 'Z')
            throw new InvalidDataException("Installer identity rejected.");
        installerLock.Position = 0;
        if (Convert.ToHexString(await SHA256.HashDataAsync(installerLock).ConfigureAwait(false)).ToLowerInvariant() != update.Payload.Sha256)
            throw new InvalidDataException("Installer hash rejected.");
        var setup = new ProcessStartInfo(installerPath) { UseShellExecute = true };
        foreach (var argument in SetupArguments(directory)) setup.ArgumentList.Add(argument);
        using var process = Process.Start(setup) ?? throw new IOException("Cannot start the verified installer.");
        await process.WaitForExitAsync().ConfigureAwait(false); // No forced timeout/kill during installation.
        if (process.ExitCode != 0)
        {
            // Only the existing validated journal recovery may restore an interrupted transaction.
            _ = WindowsInstallationRecovery.RecoverPending(Path.GetDirectoryName(installed.Executable)!, WindowsInstallationLifetime.ProductId);
            throw new IOException("Setup did not complete (exit " + process.ExitCode + "). Log: " + Path.Combine(directory, "setup.log"));
        }
        // An installer bootstrapper can return before its final maintenance
        // handles disappear. Do not race the new application's startup gate.
        await WaitForMaintenanceReleaseAsync(installed.Root, WindowsInstallationLifetime.ProductId).ConfigureAwait(false);
        var activated = ReadInstallation(installed.Root);
        if (activated.Version != update.Payload.Version || activated.Active != update.Payload.ReleaseId)
            throw new InvalidDataException("Setup did not activate the signed release identity.");
        using var restarted = Process.Start(new ProcessStartInfo(activated.Executable)
        { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(activated.Executable)! })
            ?? throw new IOException("Installed successfully; please start the application from its shortcut.");
        // Dispose installer lock before deleting our downloaded copy; keep setup.log for diagnosis.
        installerLock.Dispose();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static OtaInstallation ReadHandoffInstallation(OtaHandoffTicket ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket.InstallationRoot) || string.IsNullOrWhiteSpace(ticket.ActiveRelease))
            throw new InvalidDataException("Missing original installation identity.");
        var installed = ReadInstallation(ticket.InstallationRoot);
        if (installed.Active != ticket.ActiveRelease || installed.Version != ProductVersionInfo.Current ||
            WindowsInstallationLifetime.ReadProductId(Path.GetDirectoryName(installed.Executable)!) != WindowsInstallationLifetime.ProductId)
            throw new InvalidDataException("Original installation changed during handoff.");
        return installed;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void CheckInstallationIdle(string root, string productId)
    {
        if (Mutex.TryOpenExisting(WindowsInstallationLifetime.MutexName(productId), out var other))
        { other.Dispose(); throw new OtaApplicationBusyException(); }
        using var gate = WindowsInstallationGate.Maintenance(root);
    }

    internal static async Task WaitForExecutableReleaseAsync(string executable, TimeSpan? timeout = null)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            try { using var probe = new FileStream(executable, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return; }
            catch (IOException) when (timer.Elapsed < (timeout ?? TimeSpan.FromSeconds(5)))
            { await Task.Delay(50).ConfigureAwait(false); }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static async Task WaitForMaintenanceReleaseAsync(string root, string productId, TimeSpan? timeout = null)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (Mutex.TryOpenExisting(WindowsInstallationLifetime.MutexName(productId) + "-Setup", out var marker))
                { marker.Dispose(); throw new IOException("Installer maintenance has not finished."); }
                using var probe = WindowsInstallationGate.Maintenance(root);
                return;
            }
            catch (IOException) when (timer.Elapsed < (timeout ?? TimeSpan.FromSeconds(5)))
            { await Task.Delay(50).ConfigureAwait(false); }
        }
    }

    internal static string[] SetupArguments(string directory) =>
        ["/SILENT", "/SP-", "/NORESTART", "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS", "/LOG=" + Path.Combine(directory, "setup.log")];

    internal static SignedOtaUpdate ValidateTicket(OtaHandoffTicket ticket, string nonce, DateTime now,
        string? runtime, string installedVersion, string? publicKey = null, long installedBuildSequence = 0)
    {
        var update = OtaManifest.Verify(ticket.Envelope ?? "", publicKey) ?? throw new InvalidDataException("Update signature rejected.");
        if (!Regex.IsMatch(nonce, "^[0-9A-F]{64}$", RegexOptions.CultureInvariant) || ticket.Nonce != nonce ||
            ticket.ParentId <= 0 || ticket.ParentStartUtcTicks <= 0 || ticket.CreatedUtc.Kind != DateTimeKind.Utc ||
            ticket.CreatedUtc > now || now - ticket.CreatedUtc > TimeSpan.FromMinutes(10) ||
            update.Payload.Runtime != runtime || !OtaManifest.IsNewer(update.Payload, installedVersion, installedBuildSequence))
            throw new InvalidDataException("Expired or incompatible update ticket.");
        return update;
    }

    internal static void ValidateCacheDirectory(string directory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!Guid.TryParseExact(Path.GetFileName(full), "N", out _) || !SamePath(Path.GetDirectoryName(full)!, OtaDownloader.CacheRoot))
            throw new InvalidDataException("Update files are outside the owned cache directory.");
        if (OperatingSystem.IsWindows()) WindowsInstallationRecovery.CheckPath(full);
    }

    private static bool SamePath(string first, string second) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static bool IsExpectedFailure(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
        or ArgumentException or System.ComponentModel.Win32Exception or System.Security.SecurityException or CryptographicException or JsonException or OperationCanceledException;
}
