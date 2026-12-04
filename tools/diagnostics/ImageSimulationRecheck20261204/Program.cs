using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

var repo=Path.GetFullPath(args[0]); var output=Path.GetFullPath(args[1]); var filter=args.Length>2?args[2]:"";
NativeLibrary.SetDllImportResolver(Assembly.Load("SkiaSharp"),(name,assembly,search)=>
    name.Contains("SkiaSharp",StringComparison.Ordinal) ? NativeLibrary.Load(Path.Combine(repo,
        "src/OpticalSystemDesign.App/bin/Release/net10.0/runtimes/win-x64/native/libSkiaSharp.dll")) : IntPtr.Zero);
var profile=args.Contains("--profile"); var full=args.Contains("--full"); var automaticGpu=args.Contains("--gpu");
try { Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.BelowNormal; } catch { }
Directory.CreateDirectory(output); var examples=Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples");
using var workspace=JsonDocument.Parse(File.ReadAllText(Path.Combine(examples,"workspaces.json")));
var options=new JsonSerializerOptions { WriteIndented=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals };
var records=new List<object>();
IEnumerable<JsonElement> Windows(JsonElement pane)
{
    if(pane.TryGetProperty("windows",out var ws)) foreach(var w in ws.EnumerateArray()) yield return w;
    if(pane.TryGetProperty("children",out var cs)) foreach(var c in cs.EnumerateArray()) foreach(var w in Windows(c)) yield return w;
}
void Save() => File.WriteAllText(Path.Combine(output,"measurements.json"),JsonSerializer.Serialize(new {
    scope="Actual saved inputs; timings and full binary outputs; stack sampling is qualitative, not an exact phase-time attribution. Automatic GPU evidence is per completed request.",
    coreSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Optic).Assembly.Location))),
    applicationSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(WorkbenchRuntime).Assembly.Location))),profile,full,automaticGpu,records },options));
foreach(var entry in workspace.RootElement.EnumerateObject().Where(e => new[] {"Example 2, Double Gauss","Example 4, a diffraction","Example 5, spatially"}.Any(s=>e.Name.Contains(s,StringComparison.Ordinal)) && e.Name.Contains(filter,StringComparison.OrdinalIgnoreCase)))
{
    var optic=await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(examples,entry.Name));
    var runtime=new WorkbenchRuntime(optic);
    foreach(var saved in Windows(entry.Value.GetProperty("layout")).Where(w=>w.GetProperty("kind").GetString()=="Image Simulation"))
    {
        var id=saved.GetProperty("id").GetString()!;
        var settings=JsonSerializer.Deserialize<Dictionary<string,string>>(saved.GetProperty("settings").GetRawText())!;
        settings["SourceFile"]=Path.Combine(examples,"Images",settings["SourceFile"]);
        if(full) settings["PreviewReduction"]="1";
        settings=runtime.MergeAnalysisSettings("Image Simulation",settings);
        var analysis=(ImageSimulationAnalysis)typeof(WorkbenchRuntime).GetMethod("CreateAnalysis",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(runtime,["Image Simulation",settings])!;
        var config=(ImageSimulationConfig)typeof(ImageSimulationAnalysis).GetField("_config",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(analysis)!;
        var image=config.SourceImage; var sourceStats=image is null ? null : new { image.Width,image.Height,image.Channels,min=image.Values.Cast<double>().Min(),max=image.Values.Cast<double>().Max(),distinct=image.Values.Cast<double>().Distinct().Take(1024).Count() };
        var prepared=(Optic)typeof(ImageSimulationEngine).GetMethod("PrepareOptic",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[optic,config,image?.Width??config.ImageWidth,image?.Height??config.ImageHeight,true])!;
        var symmetry=typeof(IlluminationMetrics).GetMethod("CanReuseReflectedFields",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[prepared,false,IlluminationSamplingKind.AdaptivePupil,true]);
        Console.WriteLine($"OPTIC symmetry={symmetry} {string.Join("; ",prepared.SurfaceGroup.Items.Select(s=>$"{s.Number}:{s.Geometry.GetType().Name}/{s.InteractionModel.GetType().Name}/{s.MaterialBefore.GetType().Name}/{s.MaterialAfter.GetType().Name}"))}");
        if(args.Contains("--inspect"))continue;
        Console.WriteLine($"START {entry.Name} {id} source={JsonSerializer.Serialize(sourceStats)}");
        var samples=new ConcurrentDictionary<string,int>(); var next=0L;
        Action sample=()=>
        {
            var now=Environment.TickCount64; var expected=Interlocked.Read(ref next);
            if(now<expected || Interlocked.CompareExchange(ref next,now+25,expected)!=expected)return;
            var frames=new StackTrace(false).GetFrames().Select(f=>f.GetMethod()).Where(m=>m?.DeclaringType?.Assembly==typeof(Optic).Assembly && m.DeclaringType!=typeof(ComputationCancellation));
            samples.AddOrUpdate(string.Join(" <- ",frames.Take(9).Select(m=>m!.DeclaringType!.Name+"."+m.Name)),1,(_,n)=>n+1);
        };
        using var observed=profile?(IDisposable)typeof(ComputationCancellation).GetMethod("ObserveCheckpoints",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[sample])!:null;
        var timer=Stopwatch.StartNew(); var progress=new List<object>(); var lastLog=0L; ComputationStage? lastStage=null;
        using var observer=ComputationProgress.Push(new ImmediateProgress(p=>
        {
            lock(progress) if(p.Stage!=lastStage || timer.ElapsedMilliseconds-lastLog>=1000)
            { lastStage=p.Stage;lastLog=timer.ElapsedMilliseconds; progress.Add(new { seconds=timer.Elapsed.TotalSeconds,p.Stage,p.Completed,p.Total }); }
        }));
        var allocated=GC.GetTotalAllocatedBytes();var cpu=Process.GetCurrentProcess().TotalProcessorTime;
        using var gpuSession=new AnalysisGpuSession(automaticGpu);
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(180));using var rays=SequentialTraceMeasurement.Begin();
        object? result=null;string? error=null;
        try
        {
            var data=runtime.BuildAnalysisData("Image Simulation",settings,cts.Token);timer.Stop();
            using var stream=File.Create(Path.Combine(output,id+".bin"));using var writer=new BinaryWriter(stream);
            writer.Write(data.PlotSeries.Count);
            foreach(var series in data.PlotSeries)
            {
                writer.Write(series.Points.Count);
                foreach(var p in series.Points) { writer.Write(p.X);writer.Write(p.Y);writer.Write(p.Red??double.NaN);writer.Write(p.Green??double.NaN);writer.Write(p.Blue??double.NaN); }
            }
            writer.Flush();
            result=new { data.Outcome,data.OutcomeReason,values=data.Values.Where(p=>p.Value is not Array).ToDictionary(),points=data.PlotSeries.Sum(s=>s.Points.Count),
                min=data.PlotSeries.SelectMany(s=>s.Points).Select(p=>p.Red??0).DefaultIfEmpty(0).Min(),
                max=data.PlotSeries.SelectMany(s=>s.Points).Select(p=>p.Red??0).DefaultIfEmpty(0).Max() };
        }
        catch(Exception e){timer.Stop();error=e.ToString();}
        records.Add(new { file=entry.Name,id,settings,config=new { config.NumRays,config.PsfSize,config.PsfGridRows,config.PsfGridColumns,config.AberrationMode,config.PreviewReduction,config.OutputWidth,config.OutputHeight,config.PixelSizeMillimeters,config.WavelengthsMicrometers },sourceStats,
            seconds=timer.Elapsed.TotalSeconds,cpuSeconds=(Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalSeconds,allocatedBytes=GC.GetTotalAllocatedBytes()-allocated,
            raySubmissions=rays.RayCount,gpuDeviceUsed=gpuSession.UsedDevice,progress,samples=samples.OrderByDescending(p=>p.Value).Take(15).ToArray(),result,error,timedOut=cts.IsCancellationRequested });
        Save();Console.WriteLine($"DONE {id} {timer.Elapsed.TotalSeconds:F3}s {(error is null?"OK":"ERROR")}");
    }
}
sealed class ImmediateProgress(Action<ComputationProgressUpdate> action):IProgress<ComputationProgressUpdate>
{ public void Report(ComputationProgressUpdate value)=>action(value); }
