using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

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
await Probe.InverseControl(repo,output);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task InverseControl(string repo,string output)
    {
        using var captured=JsonDocument.Parse(File.ReadAllText(Path.Combine(repo,"validation/rechecks/2026-12-06/continuation/final-images/image-comparison.json")));
        var engine=typeof(ImageSimulationEngine);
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
            foreach(var wavelength in config.WavelengthsMicrometers)
            {
                var wave=new OpticalSystemDesign.Core.Domain.Wavelength{Micrometers=wavelength};
                var grid=ImageSimulationEngine.GenerateDistortionGrid(working,wave,480,640,config.DistortionGridSize,config.DistortionPolynomialDegree,half.X,half.Y,reference,center.X,center.Y,0,pitch,640,480);
                using var gridOut=new BinaryWriter(File.Create(Path.Combine(output, name + "-" + wavelength+".bin")));
                foreach (var (x,y) in grid)
                {
                    gridOut.Write((x+1)*639/2);
                    gridOut.Write((y+1)*479/2);
                }
                Console.WriteLine(name + " " + wavelength + " " + pitch + " " + config.DistortionGridSize);
            }
        }
    }
}
