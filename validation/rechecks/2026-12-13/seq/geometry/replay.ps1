param([string]$Dll,[string]$Tag='before')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
if(!$Dll){$Dll=Join-Path $root 'src/OpticalSystemDesign.Core/bin/Release/net10.0/OpticalSystemDesign.Core.dll'}
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){
    throw 'Use a new PowerShell process for each assembly version.'
}
$study=Join-Path $root 'artifacts/validation/accuracy-20261212/study'
$reader = [OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$cases=Get-Content "$PSScriptRoot/inputs.json" -Raw | ConvertFrom-Json
$results=foreach($t in $cases){
    $name="$($t.id)-$($t.mode)"
    $file="$PSScriptRoot/obj/$name.zmx"
    if((Get-FileHash $file).Hash -ne $t.source){throw "Source $name"}
    $r=[ordered]@{name=$name}
    try{
        $set=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult()
        $optic=$set.Configurations[0]
        $surface=$optic.SurfaceGroup.Items[1]
        $r.interaction=$surface.InteractionModel.Kind
        $r.mode=$surface.InteractionModel.OpdMode
        $v=(Get-Content "$study/analyses/$('{0:D4}' -f $t.id)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
        $timer=[Diagnostics.Stopwatch]::StartNew()
        $current=[OpticalSystemDesign.Core.Analysis.OpticalPathDifferenceAnalysis]::new($optic,0,$v.NumberOfRaysEachSide,$false,$v.VignettedPupil,$v.CheckApertures,$v.WavelengthNumber,$v.FieldNumber,-1).GenerateData()
        $r.ms=$timer.Elapsed.TotalMilliseconds
        $r.fans=@(foreach($pane in $current.PlotPanes){foreach($s in $pane.Series){[ordered]@{x=@($s.Points.X);y=@($s.Points.Y)}}})
        if($Tag -ne 'before'){
            $path="$PSScriptRoot/obj/$name.optic.json"
            $null=[OpticalSystemDesign.Core.Serialization.OpticJsonStore]::SaveAsync($optic,$path).GetAwaiter().GetResult()
            $reopen=[OpticalSystemDesign.Core.Serialization.OpticJsonStore]::LoadAsync($path).GetAwaiter().GetResult()
            $r.restoredMode=$reopen.SurfaceGroup.Items[1].InteractionModel.OpdMode
            $restored=[OpticalSystemDesign.Core.Analysis.OpticalPathDifferenceAnalysis]::new($reopen,0,$v.NumberOfRaysEachSide,$false,$v.VignettedPupil,$v.CheckApertures,$v.WavelengthNumber,$v.FieldNumber,-1).GenerateData()
            $curves=@(foreach($pane in $restored.PlotPanes){foreach($s in $pane.Series){[ordered]@{x=@($s.Points.X);y=@($s.Points.Y)}}})
            $r.sameAfterReopen=($r.fans|ConvertTo-Json -Depth 8 -Compress) -ceq ($curves|ConvertTo-Json -Depth 8 -Compress)
        }
    }catch{$r.error=$_.Exception.GetBaseException().Message}
    $r
}
[ordered]@{assembly=(Get-FileHash $Dll).Hash;results=$results}|ConvertTo-Json -Depth 8 | Set-Content "$PSScriptRoot/$Tag.json"
$results|ForEach-Object { "$($_.name) $($_.interaction) $($_.mode) $($_.fans.Count) $($_.ms) $($_.error)" }
