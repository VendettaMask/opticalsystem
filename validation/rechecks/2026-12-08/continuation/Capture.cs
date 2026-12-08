using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using SkiaSharp;

var repo = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
var product = Path.Combine(repo, "src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = Path.Combine(product, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
NativeLibrary.SetDllImportResolver(Assembly.Load("SkiaSharp"), (name, _, _) => name.Contains("SkiaSharp", StringComparison.Ordinal)
    ? NativeLibrary.Load(Path.Combine(product, "runtimes/win-x64/native/libSkiaSharp.dll")) : IntPtr.Zero);
if (args.Contains("--chief-control")) await Probe.Chief(output);
else if (args.Contains("--nsc-detectors")) await Probe.NscDetectors(repo, output);
else if (args.Contains("--field-check")) await Probe.FieldCheck(repo, output);
else if (args.Contains("--mapping-probe")) await Probe.Mapping(repo, output);
else if (args.Contains("--projector-detectors")) await Probe.NscDetectors(repo, output, true);
else if (args.Contains("--projector-paths")) await Probe.ProjectorPaths(repo, output);
else if (args.Contains("--angular-pulses")) await Probe.AngularPulses(repo, output);
else if (args.Contains("--angular-pulses64")) await Probe.AngularPulses(repo, output,64);
else if (args.Contains("--angular-even")) await Probe.AngularPulses(repo, output,64,true);
else if (args.Contains("--psf-grids")) await Probe.PsfGrids(repo, output);
else if (args.Contains("--mapping-controls")) await Probe.MappingControls(repo, output);
else if (args.Contains("--exact-psfs")) await Probe.ExactPsfs(repo, output);
else if (args.Contains("--inverse-control")) await Probe.InverseControl(repo, output);
else await Probe.Run(repo, output);

static class Probe
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task InverseControl(string repo,string output)
    {
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/final-images/image-comparison.json")));
        var engine=typeof(ImageSimulationEngine);var records=new List<object>();
        object Call(string name,params object[] values)=>engine.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,values)!;
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
            var file=Directory.EnumerateFiles(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples"),"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            var optic=await new ZemaxZmxImporter().ImportFileAsync(file);var runtime=new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
            var analysis=runtime.GetType().GetMethod("CreateAnalysis",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(runtime,["Image Simulation",settings])!;
            var config=(ImageSimulationConfig)analysis.GetType().GetField("_config",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(analysis)!;
            var working=(Optic)Call("PrepareOptic",optic,config,640,480,true);var center=((double X,double Y))Call("SamplingFieldCenter",working,config);
            var half=((double X,double Y))Call("ResolveNormalizedFieldExtent",working,config.FieldHeight,640,480);
            var reference=(OpticalSystemDesign.Core.Domain.Wavelength)Call("ResolveReferenceWavelength",working,config);
            var pitch=(double)Call("EstimateDetectorPixelPitch",working,reference,half.X,half.Y,640,480,center.X,center.Y);
            var coordinates=working.SurfaceGroup.Items[^1].CoordinateSystem;
            var chief=(OpticalSystemDesign.Core.Rays.RayTraceSample)Call("TraceGeometricImageSample",working,center.X,center.Y,reference.Micrometers);
            var chiefDirection=coordinates.ToLocalDirection(chief.Direction);
            foreach(var wavelength in config.WavelengthsMicrometers)
            {
                var wave=new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=wavelength};
                var grid=ImageSimulationEngine.GenerateDistortionGrid(working,wave,480,640,9,5,half.X,half.Y,reference,center.X,center.Y,0,pitch,640,480);
                OpticalSystemDesign.Core.Backend.Vector3D Forward(double hx,double hy)
                {
                    var hit=(OpticalSystemDesign.Core.Rays.RayTraceSample)Call("TraceGeometricImageSample",working,hx,hy,wavelength);
                    return (OpticalSystemDesign.Core.Backend.Vector3D)Call("ProjectAfocalDirection",coordinates.ToLocalDirection(hit.Direction),chiefDirection);
                }
                foreach(var (x,y) in name=="Binocular_System"?new[]{(638,245),(637,245)}:new[]{(639,206),(638,206)})
                {
                    var p=grid[y,x];var hx=center.X+p.X*639/640*half.X;var hy=center.Y-p.Y*479/480*half.Y;
                    if(Math.Abs(hx)>1 || Math.Abs(hy)>1)
                    {
                        records.Add(new{name,wavelength,x,y,initialSourceX=(p.X+1)*639/2,initialSourceY=(p.Y+1)*479/2,outsideField=true});
                        continue;
                    }
                    var tx=chiefDirection.X+(x-319.5)*pitch;var ty=chiefDirection.Y+(239.5-y)*pitch;
                    var start=Forward(hx,hy);var initialResidual=Math.Sqrt(Math.Pow(start.X-tx,2)+Math.Pow(start.Y-ty,2));
                    for(var i=0;i<8;i++)
                    {
                        var at=Forward(hx,hy);var ex=at.X-tx;var ey=at.Y-ty;
                        if(Math.Max(Math.Abs(ex),Math.Abs(ey))<1e-15)break;
                        const double d=1e-6;
                        var dx=(Forward(hx+d,hy)-Forward(hx-d,hy))/(2*d);var dy=(Forward(hx,hy+d)-Forward(hx,hy-d))/(2*d);
                        var det=dx.X*dy.Y-dx.Y*dy.X;
                        hx-=(ex*dy.Y-ey*dy.X)/det;hy-=(ey*dx.X-ex*dx.Y)/det;
                    }
                    var final=Forward(hx,hy);
                    records.Add(new{name,wavelength,x,y,initialSourceX=(p.X+1)*639/2,initialSourceY=(p.Y+1)*479/2,
                        tracedInverseSourceX=319.5+(hx-center.X)/half.X*320,tracedInverseSourceY=239.5-(hy-center.Y)/half.Y*240,
                        initialResidual,finalResidual=Math.Sqrt(Math.Pow(final.X-tx,2)+Math.Pow(final.Y-ty,2))});
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"inverse-control.json"),JsonSerializer.Serialize(records,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task ExactPsfs(string repo,string output)
    {
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/final-images/image-comparison.json")));
        var engine=typeof(ImageSimulationEngine);var reports=new List<object>();
        object Call(string name,params object[] v)=>engine.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,v)!;
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
            var file=Directory.EnumerateFiles(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples"),"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            var optic=await new ZemaxZmxImporter().ImportFileAsync(file);var runtime=new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
            var analysis=runtime.GetType().GetMethod("CreateAnalysis",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(runtime,["Image Simulation",settings])!;
            var config=(ImageSimulationConfig)analysis.GetType().GetField("_config",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(analysis)!;
            using var bitmap=SKBitmap.Decode(settings["SourceFile"]);var w=bitmap.Width;var h=bitmap.Height;
            var working=(Optic)Call("PrepareOptic",optic,config,w,h,true);
            var center=((double X,double Y))Call("SamplingFieldCenter",working,config);
            var half=((double X,double Y))Call("ResolveNormalizedFieldExtent",working,config.FieldHeight,w,h);
            var reference=(OpticalSystemDesign.Core.Domain.Wavelength)Call("ResolveReferenceWavelength",working,config);
            var pitch=(double)Call("EstimateDetectorPixelPitch",working,reference,half.X,half.Y,w,h,center.X,center.Y);
            var weights=config.WavelengthsMicrometers.Select(wave=>(double[,])Call("ImageIlluminationGrid",working,
                new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=wave},half.X,half.Y,config.NumRays,center.X,center.Y,false,true,3,3)).ToArray();
            var exposure=weights.Max(v=>v.Cast<double>().Max());var pixels=new double[3,h,w];
            var oldBases=new List<object>();
            for(var channel=0;channel<3;channel++)
            {
                var wave=new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=config.WavelengthsMicrometers[channel]};
                var tuple=((double[,] Samples,string[] Modes,int Fallbacks))Call("SamplePsfGrid",working,wave,config,half.X,half.Y,pitch,weights[channel]);
                var samples=tuple.Samples;var size=config.PsfSize;var src=new double[h,w];
                for(var y=0;y<h;y++)for(var x=0;x<w;x++){var c=bitmap.GetPixel(x,y);src[y,x]=(channel==0?c.Red:channel==1?c.Green:c.Blue)/255d;}
                Call("ApplyIlluminationGrid",src,weights[channel],exposure);
                var blurred=new double[h,w];var anchorX=size/2;var anchorY=(size-1)/2;
                var taps=Enumerable.Range(0,size*size).Where(t=>Enumerable.Range(0,9).Any(f=>samples[f,t]!=0)).ToArray();
                var coefficients=new double[4];var fields=new int[4];
                for(var y=0;y<h;y++)for(var x=0;x<w;x++)
                {
                    var power=src[y,x];if(power==0)continue;
                    var fx=x*2d/(w-1);var fy=y*2d/(h-1);var left=Math.Min(1,(int)fx);var top=Math.Min(1,(int)fy);fx-=left;fy-=top;
                    fields[0]=top*3+left;fields[1]=fields[0]+1;fields[2]=fields[0]+3;fields[3]=fields[0]+4;
                    coefficients[0]=(1-fx)*(1-fy);coefficients[1]=fx*(1-fy);coefficients[2]=(1-fx)*fy;coefficients[3]=fx*fy;
                    foreach(var tap in taps)
                    {
                        var value=0d;for(var k=0;k<4;k++)value+=coefficients[k]*samples[fields[k],tap];
                        var tx=x+tap%size-anchorX;var ty=y+tap/size-anchorY;
                        if((uint)tx<(uint)w&&(uint)ty<(uint)h)blurred[ty,tx]+=power*value;
                    }
                }
                var grid=ImageSimulationEngine.GenerateDistortionGrid(working,wave,h,w,config.DistortionGridSize,
                    config.DistortionPolynomialDegree,half.X,half.Y,reference,center.X,center.Y,0,pitch,w,h);
                var warp=engine.GetMethod("WarpImage",BindingFlags.Static|BindingFlags.NonPublic)!;
                var result=(double[,])warp.Invoke(null,[blurred,grid,true])!;
                for(var y=0;y<h;y++)for(var x=0;x<w;x++)pixels[channel,y,x]=result[y,x];
            }
            var peak=pixels.Cast<double>().Max();var gain=1/peak;
            using var image=new SKBitmap(w,h);using var difference=new SKBitmap(w,h);
            using var native=SKBitmap.Decode(Path.Combine(repo,"validation/rechecks/2026-11-29/full-resolution-image/native",name,"photo-on.png"));
            long sum=0;var maximum=0;object? largest=null;
            for(var y=0;y<h;y++)for(var x=0;x<w;x++)
            {
                var values=Enumerable.Range(0,3).Select(c=>(byte)Math.Clamp(Math.Round(255*pixels[c,y,x]*gain),0,255)).ToArray();
                image.SetPixel(x,y,new(values[0],values[1],values[2]));var expected=native.GetPixel(x,y);var a=new[]{expected.Red,expected.Green,expected.Blue};
                var delta=values.Zip(a,(v,e)=>Math.Abs(v-e)).ToArray();
                for(var c=0;c<3;c++){sum+=delta[c];if(delta[c]>maximum){maximum=delta[c];largest=new{x,y,c,actual=values[c],reference=a[c]};}}
                difference.SetPixel(x,y,new((byte)delta[0],(byte)delta[1],(byte)delta[2]));
            }
            foreach(var pair in new[]{(image,name+".png"),(difference,name+"-difference.png")})
            {using var data=pair.Item1.Encode(SKEncodedImageFormat.Png,100);using var stream=File.Create(Path.Combine(output,pair.Item2));data.SaveTo(stream);}
            reports.Add(new{name,maximum,mae=sum/(3d*w*h),largest,method="Direct bilinear interpolation of all nine normalized, nonnegative PSFs; independent diagnostic",pitch});
            Console.WriteLine("DONE "+name+" "+maximum+" "+sum/(3d*w*h));
        }
        await File.WriteAllTextAsync(Path.Combine(output,"exact-psf-diagnostic.json"),JsonSerializer.Serialize(reports,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task MappingControls(string repo,string output)
    {
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/final-images/image-comparison.json")));
        var records=new List<object>();
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;
            var original=Directory.EnumerateFiles(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples"),"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            foreach(var (pattern,mode) in new[]{("x-low","None"),("x-high","None"),("white","None"),("white","Geometric")})
            {
                using var app=WorkbenchApplication.Create(userCatalogDirectory:Path.Combine(output,"isolated-catalog"),
                    lensLibraryDirectory:Path.Combine(repo,"src/OpticalSystemDesign.App/bin/Release/net10.0/LensLibrary"));
                await app.Documents.OpenAsync(original);
                var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
                settings["SourceFile"]=Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/mapping-controls-native",pattern+".bmp");
                settings["AberrationMode"]=mode=="None"?"无":"几何的";settings["RelativeIllumination"]="false";
                var folder=Path.Combine(output,name);Directory.CreateDirectory(folder);
                settings["OutputFile"]=Path.Combine(folder,pattern+"-"+mode+".png");
                using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var result=await app.Analyses.RunAsync(new(Guid.NewGuid(),1,"Image Simulation",settings),cts.Token);
                if(!File.Exists(settings["OutputFile"]))throw new InvalidDataException(result.View.OutcomeReason);
                records.Add(new{name,pattern,mode,settings,result.View.Outcome,result.View.OutcomeReason});
                Console.WriteLine("DONE "+name+" "+pattern+" "+mode);
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"core-mapping-controls.json"),JsonSerializer.Serialize(records,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task PsfGrids(string repo,string output)
    {
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/final-images/image-comparison.json")));
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
            var file=Directory.EnumerateFiles(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples"),"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            var optic=await new ZemaxZmxImporter().ImportFileAsync(file);var runtime=new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
            var analysis=runtime.GetType().GetMethod("CreateAnalysis",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(runtime,["Image Simulation",settings])!;
            var config=(ImageSimulationConfig)analysis.GetType().GetField("_config",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(analysis)!;
            var result=(RgbImage)typeof(ImageSimulationEngine).GetMethod("RenderPsfGrid",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[optic,config])!;
            using var bitmap=new SKBitmap(result.Width,result.Height);
            for(var y=0;y<result.Height;y++)for(var x=0;x<result.Width;x++)
            {
                byte Byte(int c)=>(byte)Math.Clamp(Math.Round(result[c,y,x]*255),0,255);
                bitmap.SetPixel(x,y,new(Byte(0),Byte(1),Byte(2)));
            }
            using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);using var stream=File.Create(Path.Combine(output,name+".png"));encoded.SaveTo(stream);
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task AngularPulses(string repo,string output,int size=16,bool even=false)
    {
        var folder=Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/",even?"angular-even":size==16?"angular-pulses":"angular-pulses64");
        var optic=await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder,"plane-afocal.zmx"));
        using var references=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-angular-pulses.json")));
        var records=new List<object>();
        foreach(var r in references.RootElement.EnumerateArray())
        {
            var x=r.GetProperty("location")[0].GetInt32();var y=r.GetProperty("location")[1].GetInt32();
            var source=new double[3,size,size];for(var c=0;c<3;c++)source[c,y,x]=1;
            var outputSize=2*size+(even?0:1);
            var result=ImageSimulationEngine.Simulate(optic,new(source),new()
            { ImageWidth=size,ImageHeight=size,OutputWidth=outputSize,OutputHeight=outputSize,PixelSizeDirectionCosines=r.GetProperty("pitch").GetDouble(),
                FieldHeight=1,Padding=0,NumRays=32,PsfSize=32,PsfGridRows=3,PsfGridColumns=3,Components=3,
                AberrationMode="Geometric",UseRelativeIllumination=false,ApplyFixedApertures=true,Reference="chief" });
            var nonzero=new List<object>();
            for(var row=0;row<outputSize;row++)for(var col=0;col<outputSize;col++)
                if(result.Simulated.Values[0,row,col]>.001)nonzero.Add(new{x=col,y=row,value=result.Simulated.Values[0,row,col]});
            records.Add(new{sourceX=x,sourceY=y,nonzero});
        }
        await File.WriteAllTextAsync(Path.Combine(output,"core-angular-pulses.json"),JsonSerializer.Serialize(records,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task ProjectorPaths(string repo,string output)
    {
        var doc=ZemaxNonSequentialReader.Read(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx")).Document!;
        var registry=new OpticalSystemDesign.Core.Materials.MaterialRegistry();var materials=new List<object>();
        foreach(var binding in doc.MaterialSnapshots)
        {var m=OpticalSystemDesign.Core.Serialization.ComponentSnapshotFactory.ToMaterial(binding.Value,binding.Key,registry);materials.Add(new{binding.Key,m.Name,n550=m.RefractiveIndex(550),binding.Value});}
        foreach(var catalog in new[]{"SCHOTT","MISC"})foreach(var name in new[]{"B270","BK7","N-BK7"})
            if(registry.TryResolveExternalGlass(name,[catalog],out var m))materials.Add(new{catalog,requestedName=name,m.Name,n550=m.RefractiveIndex(550)});
        await File.WriteAllTextAsync(Path.Combine(output,"projector-materials.json"),JsonSerializer.Serialize(materials,Json));
        var results=new List<object>();
        foreach(var variant in new[]{"projector-rays-watts","projector-rays-watts-exact","projector-rays-segments32","projector-rays-segments64"})
        {
            var path=Path.Combine(repo,"validation/rechecks/2026-12-06/continuation",variant,"native-projector-rays.json");
            if(!File.Exists(path))continue;
            using var references=JsonDocument.Parse(File.ReadAllText(path));
            foreach(var row in references.RootElement.EnumerateArray())
            {
                OpticalSystemDesign.Core.Backend.Vector3D Vector(JsonElement a)=>new(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());
                var trace=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,
                    new(DirectRay:new(Vector(row.GetProperty("position")),Vector(row.GetProperty("direction")),doc.Wavelengths[0].Nanometers)));
                var actual=trace.Branches.Last().Segments;var native=row.GetProperty("segments").EnumerateArray().Skip(1).ToArray();
                double position=0,direction=0,opticalPath=0,pathError=0,pixel=0;var sameSequence=actual.Count==native.Length;
                for(var i=0;i<Math.Min(actual.Count,native.Length);i++)
                {
                    var n=native[i];
                    OpticalSystemDesign.Core.Backend.Vector3D V(JsonElement r,string x,string y,string z)=>new(r.GetProperty(x).GetDouble(),r.GetProperty(y).GetDouble(),r.GetProperty(z).GetDouble());
                    sameSequence &= n.GetProperty("hitObj").GetInt32()==doc.Objects.ToList().FindIndex(o=>o.Id==actual[i].ObjectId)+1;
                    position=Math.Max(position,(actual[i].End-V(n,"x","y","z")).Length);
                    if(i+1<native.Length)direction=Math.Max(direction,(actual[i].OutgoingDirection-V(native[i+1],"l","m","n")).Length);
                    opticalPath+=n.GetProperty("pathLength").GetDouble()*n.GetProperty("index").GetDouble();
                    pathError=Math.Max(pathError,Math.Abs(actual[i].CumulativeOpticalPathLength-opticalPath));
                }
                foreach(var d in row.GetProperty("detectors").EnumerateArray())
                {
                    var frame=trace.Detectors.Single(f=>f.DetectorId==doc.Objects[d.GetProperty("number").GetInt32()-1].Id);
                    var expected=d.GetProperty("pixels").EnumerateArray().Select(v=>v.GetDouble()).ToArray();
                    var values=frame.PowerByWavelength.TryGetValue(1,out var p)?p:new double[expected.Length];
                    pixel=Math.Max(pixel,expected.Zip(values,(a,b)=>Math.Abs(a-b)).Max());
                }
                results.Add(new{variant,control=row.GetProperty("control").GetInt32(),sameSequence,position,direction,pathError,pixel,
                    positionGate=1e-10,directionGate=1e-12,pathGate=1e-10,pixelGate=1e-12,
                    rawWithinGates=sameSequence&&position<=1e-10&&direction<=1e-12&&pathError<=1e-10&&pixel<=1e-12,
                    referenceConvergenceCertified=false});
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"projector-paired-errors.json"),JsonSerializer.Serialize(results,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Chief(string output)
    {
        var doc=ZemaxNonSequentialReader.Read(Path.Combine(output,"chief-input.zmx")).OpenDocument();
        var ideal=doc.Clone();
        foreach(var item in ideal.Objects.Where(o=>o.Parameters.MirrorSubstrate is not null).ToArray())
            ideal.Replace(item.Id,item with{Parameters=item.Parameters with{MirrorSubstrate=null}});
        var before=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(ideal,Optic.CreateBlank().Materials);
        await File.WriteAllTextAsync(Path.Combine(output,"ideal-mirror-control.json"),JsonSerializer.Serialize(new{
            control="Same single launch and original optics; only the mirror substrate removed to reproduce the previous ideal-mirror semantics",before.EnergyBalance,before.Branches},Json));
        var trace=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
        await File.WriteAllTextAsync(Path.Combine(output,"current-chief.json"),JsonSerializer.Serialize(new{doc.TraceSettings,
            trace.EnergyBalance,trace.Branches,objects=doc.Objects.Select((o,i)=>new{number=i+1,o.Id,o.Kind,o.Parameters})},Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task NscDetectors(string repo, string output, bool projector = false)
    {
        Directory.CreateDirectory(output);
        foreach(var relative in projector ? new[]{"Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx"} : new[] { "Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX", "Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX", "Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX" })
        {
            var path=Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples",relative);
            var import=ZemaxNonSequentialReader.Read(path);
            if(!import.CanApply)throw new InvalidDataException(string.Join("\n",import.Diagnostics));
            var document=import.Document!;
            Console.WriteLine("START "+relative);
            var timer=Stopwatch.StartNew();
            var trace=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(document,Optic.CreateBlank().Materials,
                new(OutputMode:OpticalSystemDesign.Core.NonSequential.NonSequentialTraceOutputMode.SummaryOnly));
            var record=new { file=relative,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),seconds=timer.Elapsed.TotalSeconds,
                assemblySha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Optic).Assembly.Location))),
                rays=OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer.SourceRayCount(document),trace.EnergyBalance,
                detectors=trace.Detectors.Select(d=>new { number=document.Objects.ToList().FindIndex(o=>o.Id==d.DetectorId)+1,
                    shape=new[]{d.PixelsY,d.PixelsX},units="watts",hits=d.HitCountByWavelength!.Values.Sum(h=>h.Sum()),
                    flux=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Values.Sum(p=>p[i])).ToArray(),
                    photometricFlux=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Sum(p=>p.Value[i]*
                        OpticalSystemDesign.Core.NonSequential.NonSequentialColorimetry.PhotopicLumensPerWatt([
                            new(document.Wavelengths[p.Key-1].Nanometers,1)]))).ToArray() }) };
            await File.WriteAllTextAsync(Path.Combine(output,"current-"+Path.GetFileNameWithoutExtension(path)+".json"),JsonSerializer.Serialize(record,Json));
            Console.WriteLine("DONE "+relative+" "+timer.Elapsed.TotalSeconds);
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Mapping(string repo,string output)
    {
        var all=new List<object>();var engine=typeof(ImageSimulationEngine);
        object Call(string name,params object[] values)=>engine.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,values)!;
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/image-pupil64/image-comparison.json")));
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
            var file=Directory.EnumerateFiles(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples"),"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            var optic=await new ZemaxZmxImporter().ImportFileAsync(file);var runtime=new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
            var analysis=runtime.GetType().GetMethod("CreateAnalysis",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(runtime,["Image Simulation",settings])!;
            var config=(ImageSimulationConfig)analysis.GetType().GetField("_config",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(analysis)!;
            var working=(Optic)Call("PrepareOptic",optic,config,640,480,true);
            var center=((double X,double Y))Call("SamplingFieldCenter",working,config);
            var half=((double X,double Y))Call("ResolveNormalizedFieldExtent",working,config.FieldHeight,640,480);
            var reference=(OpticalSystemDesign.Core.Domain.Wavelength)Call("ResolveReferenceWavelength",working,config);
            var pitch=(double)Call("EstimateDetectorPixelPitch",working,reference,half.X,half.Y,640,480,center.X,center.Y);
            foreach(var wavelength in config.WavelengthsMicrometers)
            {
                var wave=new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=wavelength};
                var grid=ImageSimulationEngine.GenerateDistortionGrid(working,wave,480,640,config.DistortionGridSize,
                    config.DistortionPolynomialDegree,half.X,half.Y,reference,center.X,center.Y,0,pitch,640,480);
                foreach(var point in name=="Binocular_System"?new[]{(638,245),(639,245),(637,245)}:new[]{(639,206),(638,206),(637,206)})
                {
                    var mapped=grid[point.Item2,point.Item1];
                    all.Add(new{name,wavelength,pitch,x=point.Item1,y=point.Item2,sourceX=(mapped.X+1)*639/2,sourceY=(mapped.Y+1)*479/2});
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"mapping.json"),JsonSerializer.Serialize(all,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task FieldCheck(string repo, string output)
    {
        var records = new List<object>();
        foreach (var relative in new[] { "Objectives/Double Gauss 28 degree field.zmx", "Image Simulation/Example 1, A singlet eyepiece.ZMX" })
        {
            try
            {
                var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples", relative));
                var originalFields = optic.Fields.Select(f=>(f.X,f.Y)).ToArray();
                var maximum = optic.Fields.Max(f=>Math.Sqrt(f.X*f.X+f.Y*f.Y));
                ImageSimulationConfig Config(int rows, double center, double height) => new() {
                    ImageWidth=16, ImageHeight=16, Padding=0, PsfGridRows=rows, PsfGridColumns=1,
                    PsfSize=16, NumRays=16, Components=rows, PixelSizeMillimeters=.5,
                    FieldCenterY=center, FieldHeight=height, AberrationMode="Geometric", UseRelativeIllumination=false };
                var wave = optic.Wavelengths.First(w=>w.IsPrimary);
                var basis = ImageSimulationEngine.GenerateBasis(optic, wave, Config(3,.9,.4*maximum));
                var expanded = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples", relative));
                foreach(var field in expanded.Fields) { field.X*=2; field.Y*=2; }
                var errors = new List<object>();
                for(var row=0;row<3;row++)
                {
                    var physicalNormalizedCenter=1.1-.2*row;
                    var reference=ImageSimulationEngine.GenerateBasis(expanded,wave,Config(1,physicalNormalizedCenter/2,1e-8)).MeanPsf;
                    var values=(double[,])basis.MeanPsf.Clone();
                    for(var c=0;c<basis.EigenPsfs.Length;c++) for(var y=0;y<16;y++) for(var x=0;x<16;x++)
                        values[y,x]+=basis.CoefficientGrid[c,row,0]*basis.EigenPsfs[c][y,x];
                    var error=values.Cast<double>().Zip(reference.Cast<double>(),(a,b)=>Math.Abs(a-b)).Max();
                    errors.Add(new { row,physicalNormalizedCenter,error,withinOriginalGate=error<=1e-7 });
                }
                records.Add(new { file=relative,maximumField=maximum,sourceFieldsRetained=optic.Fields.Select(f=>(f.X,f.Y)).SequenceEqual(originalFields),errors });
            }
            catch(Exception e) { records.Add(new { file=relative,error=e.ToString() }); }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"psf-extended-field-control.json"),JsonSerializer.Serialize(records,Json));
        Console.WriteLine(JsonSerializer.Serialize(records,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Run(string repo, string output)
    {
        Directory.CreateDirectory(output);
        var nscRoot = Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
        var audit = new List<object>();
        foreach (var path in Directory.EnumerateFiles(nscRoot, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase)).Order())
        {
            try
            {
                var r = ZemaxNonSequentialReader.Read(path);
                audit.Add(new { file = Path.GetRelativePath(nscRoot, path), mode = r.Mode.ToString(), r.CanApply,
                    objects = r.Objects.Count, mapped = r.Objects.Count(o => o.MappedObject is not null),
                    bytesPreserved = File.ReadAllBytes(path).SequenceEqual(r.OriginalBytes()),
                    blocking = r.Diagnostics.Where(d => d.Blocking).Select(d => new { d.Code, d.ObjectNumber, d.Message }).ToArray() });
            }
            catch (Exception e) { audit.Add(new { file = Path.GetRelativePath(nscRoot, path), error = e.ToString() }); }
        }
        await File.WriteAllTextAsync(Path.Combine(output, "nsc-import-audit.json"), JsonSerializer.Serialize(audit, Json));
        Console.WriteLine($"AUDIT {audit.Count} originals");
        var examples = Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        using var profiles = JsonDocument.Parse(File.ReadAllText(Path.Combine(examples, "workspaces.json")));
        var images = new List<object>();
        foreach (var item in new[] { (Name: "Binocular_System", Height: "2.1213203"), (Name: "Beam Expander", Height: "0.1") })
        {
            Console.WriteLine("START " + item.Name);
            var timer = Stopwatch.StartNew();
            try
            {
                using var app = WorkbenchApplication.Create(userCatalogDirectory: Path.Combine(output, "isolated-catalog"),
                    lensLibraryDirectory: Path.Combine(repo, "src/OpticalSystemDesign.App/bin/Release/net10.0/LensLibrary"));
                var path = Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories).Single(p =>
                    Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(p) == item.Name);
                await app.Documents.OpenAsync(path);
                var profile = profiles.RootElement.EnumerateObject().Single(e => e.Name.Replace('\\', '/') == Path.GetRelativePath(examples, path).Replace('\\', '/'));
                var window = Windows(profile.Value.GetProperty("layout")).FirstOrDefault(w => w.GetProperty("kind").GetString() == "Image Simulation");
                var saved = window.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<Dictionary<string,string>>(window.GetProperty("settings").GetRawText());
                var settings = app.Analyses.MergeSettings("Image Simulation", saved);
                settings["SourceMode"] = "外部位图";
                settings["SourceFile"] = Path.Combine(examples, "Images/Demo picture -  640 x 480.bmp");
                settings["OutputFile"] = Path.Combine(output, item.Name + ".png");
                settings["PreviewReduction"] = "1"; settings["NumRays"] = (Environment.GetEnvironmentVariable("IMAGE_CONTROL_PUPIL") ?? "32") + " x " + (Environment.GetEnvironmentVariable("IMAGE_CONTROL_PUPIL") ?? "32");
                settings["FieldHeight"] = item.Height;
                settings["WavelengthNumber"] = "RGB";
                settings["RelativeIllumination"] = "true";
                if(Environment.GetEnvironmentVariable("IMAGE_CONTROL_COMPONENTS") is { } components)settings["EigenPsfComponents"]=components;
                if(Environment.GetEnvironmentVariable("IMAGE_CONTROL_DISTORTION_GRID") is { } grid)settings["DistortionGridSize"]=grid;
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
                var request = new OpticalSystemDesign.Application.Contracts.AnalysisRequestDto(Guid.NewGuid(), 1, "Image Simulation", settings)
                    { UseGpuAcceleration = Environment.GetEnvironmentVariable("IMAGE_CONTROL_GPU") == "1" };
                var result = await app.Analyses.RunAsync(request, cts.Token);
                using(var raw=new BinaryWriter(File.Create(Path.Combine(output,item.Name+"-rgb.bin"))))
                    foreach(var point in result.View.Series.SelectMany(s=>s.Points).Where(p=>p.Red.HasValue))
                    {raw.Write(point.Red!.Value);raw.Write(point.Green??0);raw.Write(point.Blue??0);}
                if (!File.Exists(settings["OutputFile"])) throw new InvalidOperationException($"No exported image: {result.View.Outcome}, {result.View.OutcomeReason}");
                var native = Path.Combine(repo, "validation/rechecks/2026-11-29/full-resolution-image/native", item.Name, "photo-on.png");
                using var a = SKBitmap.Decode(settings["OutputFile"]);
                using var b = SKBitmap.Decode(native);
                if (a.Width != 640 || a.Height != 480 || b.Width != 640 || b.Height != 480) throw new InvalidOperationException("Unexpected full-frame size");
                long sum = 0, right = 0; int maximum = 0; var peaks = new List<object>();
                using var diff = new SKBitmap(a.Width, a.Height);
                for (var y = 0; y < a.Height; y++) for (var x = 0; x < a.Width; x++)
                {
                    var ac = a.GetPixel(x,y); var bc = b.GetPixel(x,y);
                    var av = new[] { ac.Red, ac.Green, ac.Blue }; var bv = new[] { bc.Red, bc.Green, bc.Blue };
                    var d = new int[3];
                    for (var c = 0; c < 3; c++)
                    {
                        d[c] = Math.Abs(av[c]-bv[c]); sum += d[c]; if (x >= a.Width-16) right += d[c];
                        if (d[c] > maximum) { maximum = d[c]; peaks.Clear(); }
                        if (d[c] == maximum && peaks.Count < 100) peaks.Add(new { x, y, channel = "RGB"[c].ToString(), actual = av[c], reference = bv[c] });
                    }
                    diff.SetPixel(x,y,new SKColor((byte)d[0],(byte)d[1],(byte)d[2]));
                }
                using (var encoded = diff.Encode(SKEncodedImageFormat.Png, 100))
                using (var file = File.Create(Path.Combine(output, item.Name + "-difference.png"))) encoded.SaveTo(file);
                images.Add(new { item.Name, seconds = timer.Elapsed.TotalSeconds, outcome = result.View.Outcome.ToString(),
                    result.View.OutcomeReason, result.Provenance.GpuDeviceUsed, a.Width, a.Height, maximum, mae = sum / (3d*a.Width*a.Height),
                    right16Mae = right / (3d*16*a.Height), peaks, settings,
                    referenceSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(native))) });
            }
            catch (Exception e) { images.Add(new { item.Name, seconds=timer.Elapsed.TotalSeconds, error=e.ToString() }); }
            await File.WriteAllTextAsync(Path.Combine(output, "image-comparison.json"), JsonSerializer.Serialize(images, Json));
            Console.WriteLine("DONE " + item.Name);
        }
    }
    private static IEnumerable<JsonElement> Windows(JsonElement pane)
    {
        if(pane.TryGetProperty("windows", out var ws)) foreach(var w in ws.EnumerateArray()) yield return w;
        if(pane.TryGetProperty("children", out var cs)) foreach(var c in cs.EnumerateArray()) foreach(var w in Windows(c)) yield return w;
    }
}



