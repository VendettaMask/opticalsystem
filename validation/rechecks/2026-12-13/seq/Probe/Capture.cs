using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using SkiaSharp;

var repo = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
var product = Path.Combine(repo, "src/OpticalSystemDesign.App/bin/Release/net10.0");
var binary = File.ReadAllBytes(args.Length > 2 ? args[2] : Path.Combine(product, "OpticalSystemDesign.Core.dll"));
AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(binary));
File.WriteAllText(Path.Combine(output, "core.sha256"), Convert.ToHexString(SHA256.HashData(binary)));
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = Path.Combine(product, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(File.ReadAllBytes(path))) : null;
};
NativeLibrary.SetDllImportResolver(Assembly.Load("SkiaSharp"), (name, _, _) => name.Contains("SkiaSharp", StringComparison.Ordinal)
    ? NativeLibrary.Load(Path.Combine(product, "runtimes/win-x64/native/libSkiaSharp.dll")) : IntPtr.Zero);
await Probe.ExactPsfs(repo,output);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task ExactPsfs(string repo,string output)
    {
        var previous=Path.Combine(repo,"validation/rechecks/2026-12-12/followup");
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(previous,"delivery/image-comparison.json")));
        using var references=JsonDocument.Parse(File.ReadAllText(Path.Combine(previous,"native/native-image-controls.json")));
        var assets=Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples");
        var engine=typeof(ImageSimulationEngine);
        object Call(string name,params object[] v)=>engine.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,v)!;
        foreach(var row in captured.RootElement.EnumerateArray())
        {
            var name=row.GetProperty("Name").GetString()!;var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(row.GetProperty("settings").GetRawText())!;
            var file=Directory.EnumerateFiles(assets,"*",SearchOption.AllDirectories)
                .Single(p=>Path.GetExtension(p).Equals(".zmx",StringComparison.OrdinalIgnoreCase)&&Path.GetFileNameWithoutExtension(p)==name);
            var source=Path.Combine(assets,"Images",Path.GetFileName(settings["SourceFile"].Replace('\\','/')));
            var sourceHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
            var referenceInput=references.RootElement.EnumerateArray().Single(item=>item.GetProperty("file").GetString()==name);
            if (!sourceHash.Equals(referenceInput.GetProperty("inputSha256").GetString(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The source image differs from the frozen reference input.");
            settings["SourceFile"]=source;
            var optic=await new ZemaxZmxImporter().ImportFileAsync(file);var runtime=new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
            var analysis=runtime.GetType().GetMethod("CreateAnalysis",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(runtime,["Image Simulation",settings])!;
            var config=(ImageSimulationConfig)analysis.GetType().GetField("_config",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(analysis)!;
            using var bitmap=SKBitmap.Decode(settings["SourceFile"]);var w=bitmap.Width;var h=bitmap.Height;
            if (w != 640 || h != 480 || !optic.ImageSpaceAfocal || !config.UseRelativeIllumination ||
                config.Padding != 0 || config.PsfSize != 32 || config.NumRays != 32 || config.UsePolarization ||
                config.PsfGridRows != 3 || config.PsfGridColumns != 3 || config.DistortionGridSize != 9 ||
                config.DistortionPolynomialDegree != 5) throw new InvalidDataException("Unexpected simulation settings");
            if (Environment.GetEnvironmentVariable("OPTICAL_CAPTURE_RELEASE")=="1")
            {
                settings["OutputFile"]=Path.Combine(output,name+".png");
                var image=runtime.BuildAnalysisData("Image Simulation",settings);
                if (image.Outcome!=AnalysisOutcome.Success)
                    throw new InvalidDataException(image.OutcomeReason);
                File.WriteAllText(Path.Combine(output,name+".settings.json"),JsonSerializer.Serialize(settings));
            }
            var working=(Optic)Call("PrepareOptic",optic,config,w,h,true);
            var center=((double X,double Y))Call("SamplingFieldCenter",working,config);
            var half=((double X,double Y))Call("ResolveNormalizedFieldExtent",working,config.FieldHeight,w,h);
            var reference=(OpticalSystemDesign.Core.Domain.Wavelength)Call("ResolveReferenceWavelength",working,config);
            var pitch=(double)Call("EstimateDetectorPixelPitch",working,reference,half.X,half.Y,w,h,center.X,center.Y);
            if (Environment.GetEnvironmentVariable("ANGULAR_PROBE_BLUE_UM") is string blue)
            {
                var channels = config.WavelengthsMicrometers.ToArray();
                channels[2] = double.Parse(blue, System.Globalization.CultureInfo.InvariantCulture);
                typeof(ImageSimulationConfig).GetProperty(nameof(ImageSimulationConfig.WavelengthsMicrometers))!
                    .SetValue(config, Array.AsReadOnly(channels));
            }
            var weights=config.WavelengthsMicrometers.Select(wave=>(double[,])Call("ImageIlluminationGrid",working,
                new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=wave},half.X,half.Y,config.NumRays,center.X,center.Y,false,true,3,3)).ToArray();
            var exposure=weights.Max(v=>v.Cast<double>().Max());
            for(var channel=0;channel<3;channel++)
            {
                var wave=new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=config.WavelengthsMicrometers[channel]};
                var tuple=((double[,] Samples,string[] Modes,int Fallbacks))Call("SamplePsfGrid",working,wave,config,half.X,half.Y,pitch,weights[channel]);
                var samples=tuple.Samples;var size=config.PsfSize;var src=new double[h,w];
                for(var y=0;y<h;y++)for(var x=0;x<w;x++){var c=bitmap.GetPixel(x,y);src[y,x]=(channel==0?c.Red:channel==1?c.Green:c.Blue)/255d;}
                Call("ApplyIlluminationGrid",src,weights[channel],exposure,true);
                var convolution=Call("ConvolveSampledPsfGrid",src,samples,config.PsfGridRows,config.PsfGridColumns,size,config.Padding,true,true,true);
                var blurred=(double[,])convolution.GetType().GetProperty("Values")!.GetValue(convolution)!;
                var concentration=(double[,])Call("PsfConcentration",samples,config.PsfGridRows,config.PsfGridColumns);
                var grid=ImageSimulationEngine.GenerateDistortionGrid(working,wave,h,w,config.DistortionGridSize,
                    config.DistortionPolynomialDegree,half.X,half.Y,reference,center.X,center.Y,0,pitch,w,h);
                using var writer=new BinaryWriter(File.Create(Path.Combine(output,name+"-"+channel+".bin")));
                foreach(var point in grid){writer.Write((point.X+1)*(w-1)/2);writer.Write((point.Y+1)*(h-1)/2);}
                foreach(var value in blurred)writer.Write(value);
                foreach(var value in concentration)writer.Write(value);
                var result=(double[,])Call("WarpImage",blurred,grid,true,size,true,concentration,config.Padding);
                foreach(var value in result)writer.Write(value);
                Console.WriteLine($"{name} {wave.Micrometers} pitch {pitch} half {half} center {center}");
            }
        }
    }
}
