#requires -Version 7.0
param([switch]$IncludePillars)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/wave-replay-$([guid]::NewGuid().ToString('N'))"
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
'@ | Set-Content (Join-Path $work 'Replay.csproj')
@'
using OpticalSystemDesign.MicroOptics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var modal = new StreamWriter(Path.Combine(args[1], "modal.csv")) { AutoFlush = true };
modal.WriteLine("case,basis,nm,p_T,p_R,s_T,s_R,s4_power_pass,max_abs_diff");
var rows = File.ReadLines(args[0]).Skip(1).Select(row => row.Split(','))
    .Where(a => a[0] is "normal" or "tilt" or "posts" && a[1] is "3" or "5");
foreach (var group in rows.GroupBy(a => (a[0], a[1])))
{
    var (name, order) = group.Key;
    var scene = NanoScene.Example with { IncidenceDegrees = name == "normal" ? 0 : 30, AzimuthDegrees = 90 };
    if (name == "posts")
        scene = scene with
        {
            Structures = [NanoStructure.Pillars with
            {
                Shape = NanoShape.Box, Material = NanoMaterial.SiliconNitride, Width = 160, Length = 160,
                PitchX = 320, PitchY = 320, Height = 360, Z = 180
            }]
        };
    var solver = new NanoRcwa(new NanoUnitCell(scene), int.Parse(order));
    double max = 0;
    foreach (var a in group)
    {
        int nm = int.Parse(a[2]);
        var f = solver.Sample(nm).Polarized!;
        double[] power = [f.PT, f.PR, f.ST, f.SR];
        double err = power.Select((v, i) => Math.Abs(v - double.Parse(a[3 + i]))).Max();
        modal.WriteLine($"{name},{order},{nm},{f.PT:R},{f.PR:R},{f.ST:R},{f.SR:R},{a[7]},{err:R}");
        max = Math.Max(err, max);
    }
    Console.WriteLine($"{name} ±{order}  n={group.Count()}  max={max:R}");
}

using var raw = new StreamWriter(Path.Combine(args[1], "bloch.csv")) { AutoFlush = true };
raw.WriteLine("radius_nm,nm,step_nm,window_fs,theta_deg,phi_deg,resolved,p_T,p_R,s_T,s_R");
void Point(int radius, int nm, int dz, double fs, int phi = 90)
{
    var scene = NanoScene.Example with
    {
        Structures = radius == 0 ? [] : [NanoStructure.Pillars with { Radius = radius }],
        IncidenceDegrees = 30, AzimuthDegrees = phi, TimeWindowFs = fs, MeshStep = dz,
        AutoMesh = false, SubpixelInterfaces = true, Solver = NanoSolver.Fdtd, BlochBand = new(nm, nm)
    };
    var sample = NanoSpectrumSolver.Calculate(scene).Single().OriginalSample();
    var f = sample.Polarized!;
    string row = $"{radius},{nm},{dz},{fs},30,{phi},{sample.Resolved},{f.PT:R},{f.PR:R},{f.ST:R},{f.SR:R}";
    Console.WriteLine(row);
    raw.WriteLine(row);
}

Point(0, 600, 10, 100, 37);
if (args[2] == "True")
{
    Point(95, 600, 20, 480);
    Point(95, 568, 20, 1150);
    Point(90, 574, 10, 527.03);
    Point(95, 568, 10, 527.03);
    Point(90, 573, 10, 527.03);
}
'@ | Set-Content (Join-Path $work 'Program.cs')
$reference = (Resolve-Path (Join-Path $PSScriptRoot '../micro-fdtd-resonance/s4.csv')).Path
dotnet run --project (Join-Path $work 'Replay.csproj') -c Release -- $reference $work $IncludePillars.ToString()
if ($LASTEXITCODE) { throw "Wave replay failed ($LASTEXITCODE)" }
Write-Output $work
