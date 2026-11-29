#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('optical-build-encoding-' + [Guid]::NewGuid().ToString('N'))
$originalPath = $env:PATH
$originalFailure = $env:OPTICAL_ENCODING_FAILURE
$originalConsole = [Console]::OutputEncoding
$originalOutput = $OutputEncoding
$originalLocation = (Get-Location).Path
$checks = New-Object 'Collections.Generic.List[string]'
function Check([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw "Failed: $Name" }
    $checks.Add($Name)
}
try {
    $null = New-Item -ItemType Directory -Path $scratch
    $fixture = Join-Path $scratch 'dotnet.exe'
    Add-Type -OutputAssembly $fixture -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.Text;
public static class NativeBuildFixture {
    public static int Main(string[] args) {
        var text = "\u6b63\u5728\u786e\u5b9a\u8981\u8fd8\u539f\u7684\u9879\u76ee\u2026";
        var bytes = new UTF8Encoding(false).GetBytes(text + "\r\n");
        Console.OpenStandardOutput().Write(bytes, 0, bytes.Length);
        return args.Length > 0 && args[0] == Environment.GetEnvironmentVariable("OPTICAL_ENCODING_FAILURE") ? 23 : 0;
    }
}
'@
    $expected = -join (0x6b63,0x5728,0x786e,0x5b9a,0x8981,0x8fd8,0x539f,0x7684,0x9879,0x76ee,0x2026 | ForEach-Object { [char]$_ })
    # Execute the production function without executing the launcher's outer actions.
    $scriptPath = Join-Path $PSScriptRoot '../local-desktop.ps1'
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$errors)
    Check ($errors.Count -eq 0) 'Production launcher parses'
    $function = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Build-LocalDesktop' }, $true)
    . ([scriptblock]::Create($function.Extent.Text))
    function git { $global:LASTEXITCODE = 0; 'encoding-fixture-commit' }
    function Assert-LocalDesktopSamples($p) { [pscustomobject]@{ Samples = 95; Windows = 464 } }
    function Get-LocalDesktopInputs($p) { [pscustomobject]@{ Sha256 = 'unchanged' } }
    function Get-LocalDesktopPayload($p) { @() }
    $paths = [pscustomobject]@{
        Root = $scratch; Output = $scratch
        Executable = (Join-Path $scratch 'fixture-app.exe')
        Receipt = (Join-Path $scratch 'build.json'); Pending = (Join-Path $scratch 'build.pending')
    }
    Copy-Item -LiteralPath $fixture -Destination $paths.Executable
    Copy-Item -LiteralPath $fixture -Destination (Join-Path $scratch 'OpticalSystemDesign.App.dll')
    $env:PATH = $scratch + [IO.Path]::PathSeparator + $originalPath
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936)
    $OutputEncoding = [Text.Encoding]::ASCII
    $env:OPTICAL_ENCODING_FAILURE = ''
    $raw = & dotnet build
    Check ($raw -ne $expected) 'CP936 control reproduces UTF-8 mojibake'
    foreach ($failure in @('', 'restore', 'build')) {
        $env:OPTICAL_ENCODING_FAILURE = $failure
        Remove-Item -LiteralPath $paths.Receipt -ErrorAction SilentlyContinue
        $lines = New-Object 'Collections.Generic.List[string]'
        $errorMessage = $null
        try { Build-LocalDesktop ([pscustomobject]@{ Sha256 = 'unchanged' }) $true | ForEach-Object { $lines.Add("$_") } }
        catch { $errorMessage = $_.Exception.Message }
        $label = if ($failure) { $failure + ' failure' } else { 'success' }
        Check ($lines.Count -gt 0 -and @($lines | Where-Object { $_ -ne $expected }).Count -eq 0) ($label + ': native Chinese output is intact')
        Check ([Console]::OutputEncoding.CodePage -eq 936 -and $OutputEncoding.CodePage -eq 20127) ($label + ': caller encodings restored')
        Check ((Get-Location).Path -eq $originalLocation) ($label + ': caller directory restored')
        if ($failure) {
            Check ($errorMessage -match 'failed \(23\)') ($label + ': native exit code preserved')
            Check ((Test-Path -LiteralPath $paths.Pending) -and -not (Test-Path -LiteralPath $paths.Receipt)) ($label + ': pending marker retained without successful receipt')
        }
        else {
            Check ($null -eq $errorMessage -and $lines.Count -eq 2) 'Success: restore and build both execute'
            Check ((Test-Path -LiteralPath $paths.Receipt) -and -not (Test-Path -LiteralPath $paths.Pending)) 'Success: receipt committed and pending marker cleared'
        }
    }
    [pscustomobject]@{ PowerShell = $PSVersionTable.PSVersion.ToString(); Passed = $checks.Count; Checks = @($checks) } | ConvertTo-Json -Depth 3
}
finally {
    [Console]::OutputEncoding = $originalConsole
    $OutputEncoding = $originalOutput
    $env:PATH = $originalPath
    $env:OPTICAL_ENCODING_FAILURE = $originalFailure
    Set-Location -LiteralPath $originalLocation
    $absolute = [IO.Path]::GetFullPath($scratch)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $absolute.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or (Split-Path $absolute -Leaf) -notlike 'optical-build-encoding-*') {
        throw 'Refusing cleanup outside the exact temporary fixture.'
    }
    if (Test-Path -LiteralPath $absolute) { Remove-Item -LiteralPath $absolute -Recurse -Force }
}
