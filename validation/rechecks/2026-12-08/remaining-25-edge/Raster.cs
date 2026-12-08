using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using SkiaSharp;
var repo=args[0];var input=args[1];var output=args[2];Directory.CreateDirectory(output);
var bin=Path.Combine(repo,"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,name)=>c.LoadFromAssemblyPath(Path.Combine(bin,name.Name+".dll"));
System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(System.Reflection.Assembly.Load("SkiaSharp"),(name,assembly,paths)=>
    name.Contains("SkiaSharp")?System.Runtime.InteropServices.NativeLibrary.Load(Path.Combine(bin,"runtimes/win-x64/native/libSkiaSharp.dll")):IntPtr.Zero);
await Probe.Run(input,output);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static async Task Run(string input,string output)
    {
        using var settingsDoc=JsonDocument.Parse(File.ReadAllText(Path.Combine(input,"native-raster.json")));
        var results=new List<object>();
        foreach(var row in settingsDoc.RootElement.EnumerateArray())
        {
            var pattern=row.GetProperty("pattern").GetString()!;var scale=row.GetProperty("scale").GetDouble();
            var tag=pattern+"-"+scale.ToString("G",System.Globalization.CultureInfo.InvariantCulture);if(scale==1)tag+=".0";
            using var app=WorkbenchApplication.Create(userCatalogDirectory:Path.Combine(output,"catalog"));
            await app.Documents.OpenAsync(Path.Combine(input,"plane-afocal.zmx"));
            var settings=app.Analyses.MergeSettings("Image Simulation",new Dictionary<string,string>{
                ["SourceMode"]="外部位图",["SourceFile"]=Path.Combine(input,pattern+".bmp"),["PreviewReduction"]="1",
                ["FieldHeight"]="1",["WavelengthNumber"]="RGB",["NumRays"]="32 x 32",["PsfSize"]="32 x 32",
                ["PsfGridRows"]="3",["PsfGridColumns"]="3",["AberrationMode"]="几何的",["RelativeIllumination"]="false",
                ["GuardBand"]="无",["Oversampling"]="无",["PixelSize"]=row.GetProperty("pitch").GetDouble().ToString("G17",System.Globalization.CultureInfo.InvariantCulture),
                ["DetectorXPixels"]="640",["DetectorYPixels"]="480",["OutputFile"]=Path.Combine(output,tag+".png") });
            var run=await app.Analyses.RunAsync(new(Guid.NewGuid(),1,"Image Simulation",settings));
            if(!File.Exists(settings["OutputFile"]))throw new InvalidOperationException(run.View.OutcomeReason);
            using var a=SKBitmap.Decode(settings["OutputFile"]);using var b=SKBitmap.Decode(Path.Combine(input,tag+".png"));
            long sum=0;var maximum=0;var peaks=new List<object>();
            for(var y=0;y<480;y++)for(var x=0;x<640;x++)
            {
                var av=a.GetPixel(x,y);var bv=b.GetPixel(x,y);var aa=new[]{av.Red,av.Green,av.Blue};var bb=new[]{bv.Red,bv.Green,bv.Blue};
                for(var c=0;c<3;c++){var d=Math.Abs(aa[c]-bb[c]);sum+=d;if(d>maximum){maximum=d;peaks.Clear();}if(d==maximum&&peaks.Count<5)peaks.Add(new{x,y,c,actual=aa[c],native=bb[c]});}
            }
            results.Add(new{tag,maximum,mae=sum/(640d*480*3),peaks,settings});
            Console.WriteLine(tag+" max="+maximum);
        }
        await File.WriteAllTextAsync(Path.Combine(output,"core-raster.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
