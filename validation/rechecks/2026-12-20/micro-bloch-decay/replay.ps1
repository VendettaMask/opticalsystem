#requires -Version 7.0
param(
    [ValidateSet(568, 573, 574)]
    [int[]]$Wavelength = @(568, 573, 574),
    [ValidateRange(100, 3000)]
    [double]$WindowFs = 527.03,
    [switch]$Fixed
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/bloch-decay-$([guid]::NewGuid().ToString('N'))"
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
using var file = new StreamWriter(args[0]) { AutoFlush = true };
file.WriteLine("radius_nm,nm,polarization,initial_steps,actual_steps,total_fs,initial_T,initial_R,T,R,field_change,power_change,stable");
foreach (int nm in args.Skip(3).Select(int.Parse))
{
    int radius = nm == 568 ? 95 : 90;
    var scene = NanoScene.Example with
    {
        Structures = [NanoStructure.Pillars with { Radius = radius }],
        Solver = NanoSolver.Fdtd,
        BlochBand = new(nm, nm, AutoExtend: !bool.Parse(args[1])),
        AutoMesh = false,
        MeshStep = 10,
        TimeWindowFs = double.Parse(args[2]),
        IncidenceDegrees = 30,
        AzimuthDegrees = 90,
        SubpixelInterfaces = true
    };
    var pulse = NanoSpectrumSolver.Calculate(scene).Single().OriginalSample();
    var review = pulse.BlochReview!;
    var f = pulse.Polarized!;
    void Write(string pol, NanoBlochWindow w, double t, double r)
    {
        string row = $"{radius},{nm},{pol},{review.RequestedSteps},{w.Steps},{w.DurationFs:R}," +
            $"{w.InitialT:R},{w.InitialR:R},{t:R},{r:R},{w.FieldChange:R},{w.PowerChange:R},{w.Stable}";
        Console.WriteLine(row);
        file.WriteLine(row);
    }
    Write("p", review.P, f.PT, f.PR);
    Write("s", review.S, f.ST, f.SR);
}
'@ | Set-Content -LiteralPath (Join-Path $work 'Program.cs')
$output = Join-Path $work 'bloch.csv'
$duration = $WindowFs.ToString([Globalization.CultureInfo]::InvariantCulture)
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $output $Fixed.ToString() $duration @Wavelength
if ($LASTEXITCODE) { throw "Bloch replay failed ($LASTEXITCODE)" }
Write-Output $output
