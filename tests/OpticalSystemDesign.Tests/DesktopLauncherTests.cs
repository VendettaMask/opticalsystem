using System.Diagnostics;

namespace OpticalSystemDesign.Tests;

public sealed class DesktopLauncherTests
{
    [Theory]
    [InlineData("workspace", true)]
    [InlineData("local", true)]
    [InlineData("workspace-failure", true)]
    [InlineData("missing", true)]
    [InlineData("workspace", false)]
    [InlineData("local", false)]
    public async Task WindowsLauncherRoutesStartAndVerifyWithoutFallingBack(string scenario, bool verifyOnly)
    {
        if (!OperatingSystem.IsWindows()) return;

        var repository = ProductDependencyArchitectureTests.RepositoryRoot();
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var launcher = files.Path(Path.Combine("source & files", "Run-OpticalSystemDesign.cmd"));
        var workingDirectory = Path.GetDirectoryName(launcher)!;
        Directory.CreateDirectory(workingDirectory);
        File.Copy(Path.Combine(repository, "Run-OpticalSystemDesign.cmd"), launcher);
        var localTemp = Path.Combine(workingDirectory, "artifacts", "desktop-temp", Environment.UserName);
        if (scenario == "workspace") Directory.CreateDirectory(localTemp);
        if (scenario is "workspace" or "workspace-failure")
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(workingDirectory)!, "Start-OpticalSystemDesign.ps1"),
                "param([switch]$VerifyOnly)\nif ($VerifyOnly -ne " + (verifyOnly ? "$true" : "$false") + ") { throw 'Unexpected action' }\n" +
                (scenario == "workspace" ?
                    "if ($env:TEMP -ne $env:EXPECTED_TEMP -or $env:TMP -ne $env:EXPECTED_TEMP) { throw 'Unexpected temp' }\n'SELECTED_WORKSPACE'" :
                    "[Console]::Error.WriteLine('SELECTED_WORKSPACE_FAILED'); exit 23"));
        if (scenario != "missing")
        {
            Directory.CreateDirectory(Path.Combine(workingDirectory, "scripts"));
            File.WriteAllText(Path.Combine(workingDirectory, "scripts", "local-desktop.ps1"),
                "param([string]$Action, [switch]$ShowErrors)\nif ($Action -ne '" + (verifyOnly ? "Verify" : "Start") + "') { throw 'Unexpected action' }\n'SELECTED_LOCAL'");
        }
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var start = new ProcessStartInfo(Path.Combine(systemDirectory, "cmd.exe"))
        {
            Arguments = "/d /s /c \"\"" + launcher + "\"" + (verifyOnly ? " --check" : "") + "\"",
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PATH"] = systemDirectory;
        start.Environment["EXPECTED_TEMP"] = localTemp;
        start.Environment["USERNAME"] = Environment.UserName;
        start.Environment["PSModulePath"] = files.Path("incompatible-parent-modules");
        using var process = Process.Start(start)!;
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var output = await outputTask + await errorTask;
        if (scenario == "workspace-failure")
        {
            Assert.True(process.ExitCode == 23, $"Exit {process.ExitCode}: {output}");
            Assert.Contains("SELECTED_WORKSPACE_FAILED", output);
            Assert.DoesNotContain("SELECTED_LOCAL", output);
        }
        else if (scenario == "missing")
        {
            Assert.True(process.ExitCode == 1, output);
            Assert.Contains("No verified launch entry", output);
        }
        else
        {
            Assert.True(process.ExitCode == 0, output);
            Assert.Contains(scenario == "workspace" ? "SELECTED_WORKSPACE" : "SELECTED_LOCAL", output);
            if (scenario == "workspace") Assert.DoesNotContain("SELECTED_LOCAL", output);
        }
        Assert.DoesNotContain("Unexpected action", output);
        Assert.Equal(scenario == "workspace", Directory.Exists(localTemp));
    }
}
