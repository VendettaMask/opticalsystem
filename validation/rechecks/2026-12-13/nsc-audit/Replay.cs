using System.Security.Cryptography;
using System.Text.Json;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.NonSequential;
using D = OpticalSystemDesign.Application.Contracts;

var root = Path.GetFullPath("../../../..");
var bin = Path.GetFullPath("temp/assemblies");
if (Environment.GetEnvironmentVariable("CHECK_CORE") is {} changedCore)
    AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(changedCore));
AssemblyLoadContext.Default.Resolving += (_,n) => AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
return await Replay.Run(root,args.Select(int.Parse).ToHashSet());

static class Replay
{
    static bool photometric;
    static string Hash<T>(T data) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    static string FileHash(string name)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(name)));

    static object Trace(NonSequentialDocument doc,int target,string key,bool gridsOnly)
    {
        var ids=doc.Objects.Select((o,j)=>(o.Id,i:j+1)).ToDictionary(p=>p.Id,p=>p.i);
        using var output=gridsOnly?null:new BinaryWriter(File.Create(Path.Combine("temp",$"a-{key}.dat")));
        var sink=new Capture(ids,doc.Objects.Where(o=>o.Kind.ToString().StartsWith("Detector")).Select(o=>o.Id).ToHashSet(),output);
        var request=new NonSequentialDocumentTraceRequest(OutputMode:NonSequentialTraceOutputMode.SummaryOnly){Progress=sink};
        var expected=NonSequentialDocumentTracer.SourceRayCount(doc,request);
        var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,request,sink);
        var progress=sink.Progress!;
        if(!progress.IsCompleted || expected!=progress.LaunchedRays || progress.Segments!=trace.TotalSegmentCount ||
           sink.Totals.Values.Sum()!=trace.TotalBranchCount)throw new Exception("Incomplete trace");
        sink.Flush();
        var digest=Convert.ToHexString(sink.Digest.GetHashAndReset());
        sink.Digest.Dispose();
        return new{x=doc.Objects[target].LocalCoordinateSystem.Origin.X,expected,rays=progress.LaunchedRays,segments=trace.TotalSegmentCount,branches=trace.TotalBranchCount,
          termination=sink.Totals,events=sink.Events,facePower=sink.Powers,digest,trace.EnergyBalance,first=sink.Preview,
          detectors=trace.Detectors.ToDictionary(d=>ids[d.DetectorId],d=>new{rows=d.PixelsY,cols=d.PixelsX,power=d.TotalPowerWatts,
            pixels=Enumerable.Range(0,d.PixelsY*d.PixelsX).Select(i=>d.PowerByWavelength.Values.Sum(b=>b[i])).ToArray(),
            lumens=photometric ? Enumerable.Range(0,d.PixelsY*d.PixelsX)
                .Select(i=>d.PowerByWavelength.Sum(p=>p.Value[i]*683*NonSequentialColorimetry.Response(doc.Wavelengths[p.Key-1].Nanometers).Y)).ToArray():null,
            hits=d.HitCountByWavelength?.Values.Sum(bin=>bin.Sum())})};
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<int> Run(string root,HashSet<int> requested)
    {
        var catalog=Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
        using var manifest=JsonDocument.Parse(File.ReadAllText(requested.Count==0?"cases.json":"grids.json"));
        var folder=Environment.GetEnvironmentVariable("CHECK_OUTPUT")??".";
        Directory.CreateDirectory(folder);
        var builds=new Dictionary<string,string>{{"Core",FileHash(typeof(Optic).Assembly.Location)},{"Application",FileHash(typeof(WorkbenchApplication).Assembly.Location)}};
        Directory.CreateDirectory("temp");
        var missing = new HashSet<int>(requested);
        var failed = new List<int>();
        foreach(var row in manifest.RootElement.EnumerateArray())
        {
            var id=row.GetProperty("id").GetInt32();
            if(requested.Count!=0&&!requested.Contains(id))continue;
            missing.Remove(id);
            try{
            var name=row.GetProperty("file").GetString()!;
            var f=Path.Combine(catalog,name);
            var original=ZemaxNonSequentialReader.Read(f);
            photometric=original.Records.First(p=>p.Keyword=="UNIT").Values[2]=="L";
            if(!original.CanApply)throw new Exception($"{name} import failed");
            using var app=WorkbenchApplication.Create("blank");
            await app.Documents.OpenAsync(f);
            app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
            async Task<object> Inspect()
            {
                var session=await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene=(await app.Visualization.BuildSceneAsync(D.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                if(session.IsStale || scene.Surfaces.Count==0)throw new Exception("Missing layout");
                return new{geometry=Hash(new{scene.Surfaces,scene.LensElements}),rays=Hash(scene.Rays),
                       surfaces=scene.Surfaces.Select(z=>new{z.SurfaceNumber,faces=z.Faces.Count}),
                       session.BranchCount,session.SegmentCount,session.SourcePowerWatts,session.DetectorPowerWatts,session.EscapedPowerWatts,
                       session.TruncatedPowerWatts,session.AbsorbedPowerWatts,session.GeometryErrorPowerWatts};
            }
            async Task<NonSequentialDocument> Load(string path)=>(await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
            var data=new Dictionary<string,object>{{"id",id},{"file",name},{"builds",builds},{"sha",FileHash(f)}};
            var path=Path.GetFullPath($"temp/edited-{id}.staropt");
            var target=row.GetProperty("target").GetInt32()-1;
            var o=app.NonSequential.GetDocument().Objects[target];
            var x=row.GetProperty("after").GetDouble();
            if(o.X!=row.GetProperty("before").GetDouble()||x==o.X)throw new Exception("Unexpected coordinate");
            data["layout"]=await Inspect();
            Console.WriteLine($"Start {id} {DateTime.Now:o}");
            data["original"]=Trace(original.OpenDocument(),target,id+"original",requested.Count!=0);
            app.NonSequential.UpdateObject(new(o.Id,o.Enabled,o.Visible,o.Kind,o.Name,o.ReferenceObjectId,o.ContainingObjectId,
                x,o.Y,o.Z,o.TiltXDegrees,o.TiltYDegrees,o.TiltZDegrees,o.Parameters,o.SurfaceBsdf));
            double ReadX()=>app.NonSequential.GetDocument().Objects.Single(v=>v.Id==o.Id).X;
            if(ReadX()!=x || !app.Documents.Undo() || ReadX()!=o.X || !app.Documents.Redo() || ReadX()!=x)throw new Exception("Editor mismatch");
            data["undoRedo"]=true;
            data["editedLayout"]=await Inspect();
            var direct=original.OpenDocument();
            var obj=direct.Objects[target];
            var cs=obj.LocalCoordinateSystem;
            direct.Replace(obj.Id,obj with{LocalCoordinateSystem=cs with{ Origin=new(x,cs.Origin.Y,cs.Origin.Z) }});
            data["edited"]=Trace(direct,target,id+"edited",requested.Count!=0);
            await app.Documents.SaveAsync(path);
            await app.Documents.OpenAsync(path);
            app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
            if(ReadX()!=x)throw new Exception("Archive mismatch");
            data["archiveSha"]=FileHash(path);
            data["reopenedLayout"]=await Inspect();
            data["reopened"]=Trace(await Load(path),target,id+"reopened",requested.Count!=0);
            data["traceEqual"]=Hash(data["edited"])==Hash(data["reopened"]);
            data["layoutEqual"]=Hash(data["editedLayout"])==Hash(data["reopenedLayout"]);
            var destination = Path.Combine(folder,$"app-{id}.json.gz");
            var temporary = destination + ".tmp";
            using (var output = new GZipStream(File.Create(temporary), CompressionLevel.SmallestSize))
                JsonSerializer.Serialize(output, data);
            File.Move(temporary, destination, overwrite: true);
            Console.WriteLine($"{id} {name} traceEqual={data["traceEqual"]} layoutEqual={data["layoutEqual"]}");
            if (data["traceEqual"] is not true || data["layoutEqual"] is not true)
                throw new InvalidDataException("Edited and reopened results differ.");
            }catch(Exception e)when(requested.Count!=0)
            {
                failed.Add(id);
                Console.WriteLine($"App error {id} {e}");
                File.WriteAllText(Path.Combine(folder,$"app-failure-{id}.txt"),e.ToString());
            }
        }
        if (failed.Count == 0 && missing.Count == 0) return 0;
        Console.Error.WriteLine($"Failed cases [{string.Join(", ", failed)}]; unknown cases [{string.Join(", ", missing.Order())}].");
        return 1;
    }
}

class Capture(Dictionary<Guid,int> ids,HashSet<Guid> detectors,BinaryWriter? output):INonSequentialTraceSink,IProgress<NonSequentialTraceProgress>
{
    public NonSequentialTraceProgress? Progress;
    public void Report(NonSequentialTraceProgress value)=>Progress=value;
    public Dictionary<string,long> Totals=new(),Events=new();
    public Dictionary<string,double> Powers=new();
    public List<object> Preview=new();
    public IncrementalHash Digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    readonly byte[] word=new byte[8192];
    int used;
    public void Flush(){ Digest.AppendData(word,0,used);used=0; }
    void Append(double x){ BitConverter.TryWriteBytes(word.AsSpan(used),x);used+=8;if(used==word.Length)Flush(); }
    public void OnBranch(NonSequentialRayBranch b)
    {
        var reason=b.TerminationReason.ToString();
        Totals[reason]=Totals.GetValueOrDefault(reason)+1;
        Append(b.Id);Append(b.ParentId??-1);Append((int)b.TerminationReason);Append(b.FinalIntensity);
        bool show=Preview.Count<(output==null ? 2 : 200);
        var sample=show?new List<object>():null;
        foreach(var s in b.Segments)
        {
            var i=s.ObjectId is {} id ? ids[id]:0;
            if(output!=null && s.ObjectId is {} number && detectors.Contains(number)){
                var start=b.Segments[0].Start;
                output.Write(ids[b.SourceObjectId!.Value]);output.Write(i);
                output.Write(start.X);output.Write(start.Y);output.Write(start.Z);
                output.Write(s.End.X);output.Write(s.End.Y);output.Write(s.End.Z);
                output.Write(s.OutgoingDirection.X);output.Write(s.OutgoingDirection.Y);output.Write(s.OutgoingDirection.Z);
                output.Write(s.Intensity);
            }
            var key=$"{i}/{s.FaceNumber}";
            Events[key]=Events.GetValueOrDefault(key)+1;
            Powers[key]=Powers.GetValueOrDefault(key)+s.Intensity;
            Append(i);Append(s.FaceNumber);Append(s.End.X);Append(s.End.Y);Append(s.End.Z);Append(s.OutgoingDirection.X);Append(s.OutgoingDirection.Y);
            Append(s.OutgoingDirection.Z);Append(s.CumulativePathLength);Append(s.CumulativeOpticalPathLength);Append(s.WavelengthNanometers);Append(s.Intensity);
            sample?.Add(new{i,s.FaceNumber,kind=s.InteractionKind.ToString(),start=new[]{s.Start.X,s.Start.Y,s.Start.Z},
                end=new[]{s.End.X,s.End.Y,s.End.Z},outgoing=new[]{s.OutgoingDirection.X,s.OutgoingDirection.Y,s.OutgoingDirection.Z},
                s.CumulativePathLength,s.CumulativeOpticalPathLength,s.Intensity});
        }
        if(show)Preview.Add(new{b.Id,b.ParentId,reason,b.FinalIntensity,segments=sample});
    }
}
