#requires -Version 7.0
param(
    [ValidateSet(568, 573, 574)]
    [int[]]$Wavelength = @(568, 573, 574),
    [ValidateSet(50, 60, 80, 100, 120)]
    [int[]]$Resolution = @(50, 60, 80, 100, 120),
    [switch]$Extra
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/bloch-grid-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestorePackagesWithLockFile>false</RestorePackagesWithLockFile>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../labs/MicroOptics/Nano*.cs" />
    <Compile Include="../../labs/MicroOptics/GratingDesign.cs" />
    <Compile Include="../../labs/MicroOptics/Rcwa*.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Application/Services/BoundedApplicationFile.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Core/FileIO/BoundedFile.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $work 'Probe.csproj')
@'
using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
bool extra = args[1] == "extra";
using var file = new StreamWriter(Path.Combine(args[0], extra ? "extra.csv" : "local.csv")) { AutoFlush = true };
using var pairs = extra ? null : new StreamWriter(Path.Combine(args[0], "pairs.csv")) { AutoFlush = true };
file.WriteLine((extra ? "radius_nm,nm,pol,step_nm,window_fs," : "resolution,radius_nm,nm,pol,step_nm,") +
    "initial_steps,steps,field_change,power_change,T,R,time_stable");
pairs?.WriteLine("radius_nm,nm,coarse_nm,fine_nm,p_bound,s_bound,time_stable,consistent");
foreach (int res in extra ? new[] { 0 } : args[1].Split(',').Select(int.Parse))
foreach (int nm in args.Skip(2).Select(int.Parse))
{
    int radius = nm == 568 ? 95 : 90;
    var scene = NanoScene.Example with
    {
        Structures = [NanoStructure.Pillars with { Radius = radius }],
        Solver = NanoSolver.Fdtd,
        BlochBand = new(nm, nm),
        AutoMesh = false,
        CheckMesh = res == 100,
        MeshStep = extra ? 7.5 : 1000d / res,
        TimeWindowFs = extra ? 350 : 527.03,
        IncidenceDegrees = 30,
        AzimuthDegrees = 90,
        SubpixelInterfaces = true
    };
    var point = NanoSpectrumSolver.Calculate(scene).Single();
    var pulse = point.OriginalSample();
    var review = pulse.BlochReview!;
    var f = pulse.Polarized!;
    void Write(string pol, NanoBlochWindow w, double t, double r)
    {
        string fields = $"{radius},{nm},{pol},{scene.MeshStep:R}";
        string header = extra ? $"{fields},{scene.TimeWindowFs:R}" : $"{res},{fields}";
        string row = $"{header},{review.RequestedSteps},{w.Steps}," +
            $"{w.FieldChange:R},{w.PowerChange:R},{t:R},{r:R},{w.Stable}";
        Console.WriteLine(row);
        file.WriteLine(row);
    }
    Write("p", review.P, f.PT, f.PR);
    Write("s", review.S, f.ST, f.SR);
    if (point.MeshReview is { } check)
    {
        pairs!.WriteLine($"{radius},{nm},{check.CoarseStepNm:R},{check.FineStepNm:R}," +
            $"{check.PPowerChange:R},{check.SPowerChange:R},{check.TimeStable},{check.Consistent}");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $work 'Program.cs')
$selection = if ($Extra) { 'extra' } else { $Resolution -join ',' }
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $work $selection @Wavelength
if ($LASTEXITCODE) { throw "Grid replay failed ($LASTEXITCODE)" }
Write-Output $work
