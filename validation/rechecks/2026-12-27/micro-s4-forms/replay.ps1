#requires -Version 7
param(
    [string[]]$Forms = @('Closed','Normal','Vector','Jones','Fft','FftNormal','FftVector','FftJones','Subpixel','Experimental','ClosedL','NormalL','VectorL','JonesL','FftL','FftNormalL','FftVectorL','FftJonesL'),
    [int[]]$Orders = @(5,7,9),
    [ValidateSet(568,573,574)][int[]]$Nm = @(568,573,574),
    [switch]$Circular,
    [switch]$Layers
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/s4-forms-$([guid]::NewGuid().ToString('N'))"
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
'@ | Set-Content -LiteralPath (Join-Path $work 'Replay.csproj')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Run.cs') -Destination $work
dotnet build (Join-Path $work 'Replay.csproj') -c Release --nologo | Out-Host
if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
dotnet (Join-Path $work 'bin/Release/net10.0/Replay.dll') ($Forms -join ',') ($Orders -join ',') ($Nm -join ',') ($Circular.IsPresent.ToString()) ($Layers.IsPresent.ToString())
if ($LASTEXITCODE) { throw "RCWA failed ($LASTEXITCODE)" }
