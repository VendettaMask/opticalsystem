#requires -Version 7.0
param(
    [ValidateSet("pillar", "films", "small")]
    [string]$Case = "pillar",
    [double]$Nm = 573,
    [int]$Order = 9,
    [switch]$Normals,
    [switch]$Fdtd
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/micro-precision-$([guid]::NewGuid().ToString('N'))"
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
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Replay.cs') -Destination $work
$wave = $Nm.ToString([cultureinfo]::InvariantCulture)
dotnet run --project (Join-Path $work 'Replay.csproj') -c Release -- $Case.ToLowerInvariant() $wave $Order $Normals.IsPresent $Fdtd.IsPresent
if ($LASTEXITCODE) { throw "Precision replay failed ($LASTEXITCODE)" }
