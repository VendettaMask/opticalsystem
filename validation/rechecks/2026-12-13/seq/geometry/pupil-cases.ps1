param([string]$Dll,[string]$Tag)
$ErrorActionPreference='Stop'
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){throw 'Restart PowerShell for each assembly.'}
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash;cases=@()}
foreach($family in 'paraxial','sphere','mirror'){
    foreach($q in 1e-6,-1e-6,1e-8,-1e-8,50,-50,10){
        foreach($t in 5,500,50000){
            $track=if ($family -eq 'mirror') {-$t} else {$t}
            $shape=switch($family){
                'paraxial' {"TYPE PARAXIAL`n  PARM 1 $q`n  PARM 2 1"}
                'sphere' {"TYPE STANDARD`n  CURV $(1/$q)`n  GLAS N-BK7"}
                'mirror' {"TYPE STANDARD`n  CURV $(1/$q)`n  GLAS MIRROR"}
            }
            $source=@"
MODE SEQ
UNIT MM
ENPD 10
GCAT SCHOTT
FTYP 0 0 1 1 0 0 0
XFLN 0
YFLN 0
WAVM 1 .55 1
PWAV 1
SURF 0
  TYPE STANDARD
  DISZ INFINITY
SURF 1
  STOP
  TYPE STANDARD
  DISZ 10
  DIAM 5 1
SURF 2
  $shape
  DISZ $track
  DIAM 12
SURF 3
  TYPE STANDARD
  DIAM 10
"@
            $optic=[OpticalSystemDesign.Core.FileIO.OpticalFormatCatalog]::Import($source,'.zmx')
            $reopen=[OpticalSystemDesign.Core.Optic]::FromSnapshot($optic.ToSnapshot())
            $p=$optic.Paraxial
            $diameter=$p.EstimateExitPupilDiameter()
            $again=$reopen.Paraxial.EstimateExitPupilDiameter()
            if($again -ne $diameter){throw "reopen $family $q $t $again $diameter"}
            $m=$p.MarginalRay(.55)
            $z=$p.EstimateExitPupilLocation()
            $surface=$optic.SurfaceGroup.Items[2]
            $out.cases+=[ordered]@{family=$family;q=$q;t=$track;n=$surface.MaterialAfter.RefractiveIndex(550);radius=$surface.Radius;hstop=$m.Heights[1][0];z=$z;raw=2*($m.Heights[-1][0]+$m.Slopes[-1][0]*$z);diameter=$diameter;reopen=$again}
        }
    }
}
$out|ConvertTo-Json -Depth 6|Set-Content "$PSScriptRoot/pupil-cases-$Tag.json"
