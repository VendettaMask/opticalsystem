param([string]$Assembly='', [string]$Case='initial')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot/../../../..").Path
$env:TMP=$env:TEMP=(New-Item "$PSScriptRoot/bin/temp" -ItemType Directory -Force).FullName
$work=(New-Item "$PSScriptRoot/bin/probe" -ItemType Directory -Force).FullName
Set-Location $work
$source="$PSScriptRoot/../seq/Probe"
$program=Get-Content "$source/Capture.cs" -Raw
$display=@'
            if (Environment.GetEnvironmentVariable("PSF_VIEW")=="1")
            {
                var view=(RgbImage)Call("RenderPsfGrid",optic,config);
                using var stream=new BinaryWriter(File.Create(Path.Combine(output,name+".grid")));
                for(int channel=0;channel<3;channel++)
                for(int y=0;y<h;y++) for(int x=0;x<w;x++) stream.Write(view[channel,y,x]);
            }
'@
$program=$program.Replace('            var working=(Optic)', $display + [Environment]::NewLine + '            var working=(Optic)')
if($env:OPTICAL_CONTROL){
    $program=$program.Replace('foreach(var row in captured.RootElement.EnumerateArray())','foreach(var row in captured.RootElement.EnumerateArray().Take(1))')
    $program=$program.Replace('var optic=await',@'
file=Environment.GetEnvironmentVariable("OPTICAL_CONTROL")!;
            settings["FieldHeight"]=Environment.GetEnvironmentVariable("OPTICAL_FIELD")!;
            name=Path.GetFileNameWithoutExtension(file);
            var optic=await
'@)
}
$text=@'
                using(var probe=new BinaryWriter(File.Create(Path.Combine(output,name+"-"+channel+".psf"))))
                {
                    foreach(double value in weights[channel])probe.Write(value);
                    foreach(double value in samples)probe.Write(value);
                }
                if(Environment.GetEnvironmentVariable("RAYS")=="1")
                {
                    using var dump=new BinaryWriter(File.Create(Path.Combine(output,name+"-"+channel+".rays")));
                    dump.Write(pitch);
                    var frame=working.SurfaceGroup.Items[^1].CoordinateSystem;
                    for(int a=-1;a<=1;a++)
                    for(int b=-1;b<=1;b++)
                    {
                        var raw=Call("TraceGeometricImageSample",working,b*half.X,-a*half.Y,wave.Micrometers);
                        var chief=frame.ToLocalDirection((OpticalSystemDesign.Core.Backend.Vector3D)raw.GetType().GetProperty("Direction")!.GetValue(raw)!);
                        dump.Write(chief.X); dump.Write(chief.Y); dump.Write(chief.Z);
                        var rays=((System.Collections.IEnumerable)Call("GeometricPsfRays",working,(b*half.X,-a*half.Y),wave,config.NumRays,config.Reference,false)).Cast<object>().ToArray();
                        dump.Write((double)rays.Length);
                        foreach(var ray in rays)
                        foreach(var k in new[]{"X","Y","Intensity"})dump.Write((double)ray.GetType().GetProperty(k)!.GetValue(ray)!);
                    }
                }
'@
$program.Replace('                var concentration=', $text + [Environment]::NewLine + '                var concentration=')|Set-Content "Capture.cs" -Encoding utf8
(Get-Content "$source/Capture.csproj" -Raw).Replace('../../../../../src/',"$repo/src/")|Set-Content "Capture.csproj" -Encoding utf8
dotnet build Capture.csproj -c Release -p:NuGetAudit=false -m:1 -nr:false -p:UseSharedCompilation=false --nologo
if($LASTEXITCODE){throw 'Build failed'}
if(!$Assembly){$Assembly="$repo/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.Core.dll"}
dotnet .\bin\Release\net10.0\Capture.dll $repo "$PSScriptRoot/bin/$Case" $Assembly
if($LASTEXITCODE){throw 'Trace failed'}
