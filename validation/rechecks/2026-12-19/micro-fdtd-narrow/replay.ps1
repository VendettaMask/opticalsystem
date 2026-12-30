#requires -Version 7.0
# Replay the zero order of the two documented scenes without changing product files.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path

# Evaluate the same fitted modal series on four interleaved wavelength grids.
# The copied transform keeps the zero offset as the default for existing calls.
$transform = Join-Path $root 'labs/MicroOptics/NanoFdtd.ModalTransform.cs'
if (!(Test-Path -LiteralPath $transform)) {
    throw 'This historical replay requires commit 7491eb801. The current Meep solver no longer uses the modal transform. See README.md.'
}
$source = Get-Content -LiteralPath $transform -Raw
$signature = 'ModalTransform(Trace trace, CancellationToken token, bool shorter)'
if (!$source.Contains($signature) -or [regex]::Matches($source, 'FirstNm \+ i\)').Count -ne 2) {
    throw 'The modal transform changed. Review the frequency and half-step factors before replay.'
}
$work = Join-Path $root "artifacts/narrow-diagnostic-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
$source.Replace($signature, $signature.TrimEnd(')') + ', double offset = 0)').Replace(
    'FirstNm + i)', 'FirstNm + i + offset)') | Set-Content (Join-Path $work 'NanoFdtd.ModalTransform.cs')

@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestorePackagesWithLockFile>false</RestorePackagesWithLockFile>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../labs/MicroOptics/Nano*.cs" Exclude="../../labs/MicroOptics/NanoFdtd.ModalTransform.cs" />
    <Compile Include="../../labs/MicroOptics/RcwaMatrix*.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Application/Services/BoundedApplicationFile.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Core/FileIO/BoundedFile.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content (Join-Path $work 'Probe.csproj')

@'
using System.Globalization;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        using var output = new StreamWriter(args[0]);
        output.WriteLine("radius_nm,nm,after_p_T,after_p_R,after_p_T_short,after_p_R_short,after_s_T,after_s_R,after_s_T_short,after_s_R_short");
        foreach (int radius in new[] { 90, 95 })
        {
            var cell = new NanoUnitCell(NanoScene.Example with
            {
                Structures = [NanoStructure.Pillars with { Radius = radius }],
                AutoMesh = false, MeshStep = 20, TimeWindowFs = 200,
                IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true
            });
            var grid = Plan(cell);
            // In air the last nonzero order closes at 300 * (1 + sin(30°)) = 450 nm.
            var flux = new double[81, 8];
            Parallel.For(0, 2, pol =>
            {
                var air = new NanoFdtd(cell, grid, true, default);
                var sample = new NanoFdtd(cell, grid, false, default);
                air.Propagate(pol == 1, null, default);
                sample.Propagate(pol == 1, null, default);
                var trace = sample._traces.Single(t => t.M == 0 && t.N == 0);
                foreach (bool shorter in new[] { false, true })
                    for (int q = 0; q < 4; q++)
                    {
                        var a = air.ModalTransform(air._traces.Single(), default, shorter, q * .25);
                        var s = sample.ModalTransform(trace, default, shorter, q * .25);
                        int j = pol * 4 + (shorter ? 2 : 0);
                        for (int n = q; n < 81; n += 4)
                        {
                            int i = 560 - NanoSpectrumSolver.FirstNm + n / 4;
                            flux[n, j] = s[i].Back.Flux / a[i].Back.Flux;
                            flux[n, j + 1] = -(s[i].Front - a[i].Front).Flux / a[i].Front.Flux;
                        }
                    }
            });
            for (int n = 0; n < 81; n++)
                output.WriteLine($"{radius},{560 + n * .25}," + string.Join(",", Enumerable.Range(0, 8).Select(j => flux[n, j].ToString("R"))));
        }
    }
}
'@ | Set-Content (Join-Path $work 'Program.cs')

$csv = Join-Path $work 'dense-replay.csv'
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $csv
if ($LASTEXITCODE) { throw "Replay failed in $work" }
Write-Output $csv
