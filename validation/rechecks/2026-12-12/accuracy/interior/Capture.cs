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
await Probe.ExactPsfs(repo,output);
static class Probe
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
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
                using var writer=new BinaryWriter(File.Create(Path.Combine(output,name+"-"+channel+".bin")));
                foreach(var point in grid){writer.Write((point.X+1)*639/2);writer.Write((point.Y+1)*479/2);}
                foreach(var value in blurred)writer.Write(value);
                foreach(var value in samples)writer.Write(value);
                Console.WriteLine($"{name} {wave.Micrometers} pitch {pitch} half {half} center {center} {grid[340,478]}");
            }
        }
    }
}
