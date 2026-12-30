#requires -Version 7.0
param([string]$NativeCsv, [switch]$Periodic)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/yee-check-$([guid]::NewGuid().ToString('N'))"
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
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Compare.cs') -Destination $work
if (!$NativeCsv) {
    if ($Periodic) {
        $archive = Join-Path $PSScriptRoot '../micro-interfaces/periodic-yee.zip'
        $digest = '469bfabbaead87768122a5f1f688370db16bc00b649eba1d3af3e1c90a16b529'
    } else {
        $archive = Join-Path $PSScriptRoot 'meep-yee.zip'
        $digest = '8a46e4628e4f5e30ad64c53bd228ac6d9747ce8640f403a771f0cb6aa057dfce'
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $digest) {
        throw 'Native reference checksum mismatch'
    }
    Expand-Archive -LiteralPath $archive -DestinationPath $work
    $NativeCsv = Join-Path $work ($Periodic ? 'seams.csv' : 'meep-yee.csv')
}
$inputPath = (Resolve-Path -LiteralPath $NativeCsv).Path
$mode = $Periodic ? 'periodic' : 'pillar'
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $inputPath $mode
if ($LASTEXITCODE) { throw "Tensor comparison failed ($LASTEXITCODE)" }
