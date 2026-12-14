using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Rays;
using System.Numerics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
var dir=args[1];
var control=Path.Combine(args[0],"validation/rechecks/2026-12-08/remaining-24/native-led-paired/native-led-paired.json");
var led=Path.Combine(args[0],"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX");
var materials=Optic.CreateBlank().Materials;
var model=ZemaxNonSequentialReader.Read(led).OpenDocument();
Console.WriteLine(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(led))));
Console.WriteLine(JsonSerializer.Serialize(model.TraceSettings));
var source=model.Objects[2];
Console.WriteLine(JsonSerializer.Serialize(source.Parameters));
var waves=model.Wavelengths;
var fixedRows=new List<object>();
foreach(var item in JsonDocument.Parse(File.ReadAllBytes(control)).RootElement.EnumerateArray()){
 var angle=item.GetProperty("angle").GetInt32();
 var phi=item.GetProperty("phi").GetInt32();
 var native=item.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().ToArray();
 var input=native[0];
 double Val(string key)=>input.GetProperty(key).GetDouble();
 Complex E(string axis)=>new(Val("e"+axis+"r"),Val("e"+axis+"i"));
 var origin=new Vector3D(Val("x"),Val("y"),Val("z"));
 var k=new Vector3D(Val("l"),Val("m"),Val("n"));
 var a=Math.PI*angle/180;var b=Math.PI*phi/180;
 var calc=new Vector3D(Math.Sin(a)*Math.Cos(b),Math.Sin(a)*Math.Sin(b),Math.Cos(a));
 foreach(var mode in new[]{"angles","sameK","sameKJones"}){
 var dir0=mode=="angles"?calc:k;
 var jones=mode=="sameKJones"?Polarization(k,E("x"),E("y"),E("z")):new SystemPolarization(false,.6,.8,0,45);
 var batch=WithSource(model,origin,dir0,jones,1,Val("intensity"));
 batch.TraceSettings=batch.TraceSettings with{UsePolarization=true,SplitFresnelRays=false,TraceSurfaceScattering=false,ApplyBulkAbsorption=true};
 var run=new NonSequentialDocumentTracer().Trace(batch,materials);
 var branch=run.Branches.Single();
 var frame=run.Detectors.Single();
 var q=branch.Segments;
 var all=frame.PowerByWavelength.Values.SelectMany(x=>x).Where(v=>v!=0).ToArray();
 var x=new{mode,angle,phi,launchDelta=(dir0-k).Length,launchIndexDelta=q[0].IncidentField!.RefractiveIndex-Val("index"),
    launchPowerDelta=q[0].Intensity-Val("intensity"),energy=run.EnergyBalance,detector=frame.TotalPowerWatts,pixels=all,
    rows=q.Select((s,i)=>new{n=s.IncidentField!.RefractiveIndex,local=s.Intensity,k=s.OutgoingDirection,
    hit=s.End,opl=s.CumulativeOpticalPathLength})};
 fixedRows.Add(x);
 Console.WriteLine($"{angle} {mode} {frame.TotalPowerWatts:G17} {x.launchDelta:G4} {x.launchIndexDelta:G4} {x.launchPowerDelta:G4}");
 }
}
File.WriteAllText(Path.Combine(dir,"fixed.json"),JsonSerializer.Serialize(fixedRows));
if (args.Contains("--launches-only"))
{
    // Compact captures retain all launch records and their original fields.
    // They can replay this product's complete paths without an installed native application.
    var evidence = Path.Combine(args[0], "validation/rechecks/2026-12-13");
    var frozen = Path.Combine(evidence, "led-physics/after");
    if (!File.ReadAllBytes(Path.Combine(dir, "fixed.json")).AsSpan()
        .SequenceEqual(File.ReadAllBytes(Path.Combine(frozen, "fixed.json"))))
        throw new InvalidDataException("The fixed-angle replay changed.");
    var results = new List<object>();
    foreach (var name in new[] { "sample", "sample2" })
    {
        using var inputStream = File.OpenRead(Path.Combine(evidence, "led-total", name + "-events.bin.gz"));
        using var compressed = new GZipStream(inputStream, CompressionMode.Decompress);
        using var expanded = new MemoryStream();
        compressed.CopyTo(expanded);
        var data = expanded.ToArray();
        var separator = Array.IndexOf(data, (byte)'\n');
        if (separator < 0 || (data.Length - separator - 1) % 240 != 0)
            throw new InvalidDataException("Invalid compact ZRD records.");
        using var header = JsonDocument.Parse(data.AsMemory(0, separator));
        var expectedCount = header.RootElement.GetProperty("rays").GetInt32();
        var launchHash = Convert.ToHexString(SHA256.HashData(data.AsSpan(separator + 1)));
        if (!launchHash.Equals(header.RootElement.GetProperty("eventSha256").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Compact ZRD hash mismatch.");

        var emitters = new List<NonSequentialObjectDefinition>(expectedCount);
        for (var offset = separator + 1; offset < data.Length; offset += 240)
        {
            int Integer(int index) => BitConverter.ToInt32(data, offset + index * 4);
            double Value(int index) => BitConverter.ToDouble(data, offset + 40 + index * 8);
            if (Integer(1) != 0) continue;
            var origin = new Vector3D(Value(2), Value(3), Value(4));
            var direction = new Vector3D(Value(5), Value(6), Value(7));
            var polarization = Polarization(direction, new(Value(15), Value(16)), new(Value(17), Value(18)), new(Value(19), Value(20)));
            var emitter = WithSource(model, origin, direction, polarization, Integer(7), Value(12)).Objects[2];
            emitters.Add(emitter with { Id = emitters.Count == 0 ? source.Id : Guid.NewGuid(), Name = $"root {emitters.Count}" });
        }
        if (emitters.Count != expectedCount) throw new InvalidDataException("Launch count mismatch.");
        var objects = model.Objects.ToList();
        objects[2] = emitters[0];
        objects.AddRange(emitters.Skip(1));
        var scene = new NonSequentialDocument(model.Name, waves, objects, model.AmbientMaterial, model.TraceSettings);
        var capture = new Capture();
        var report = new NonSequentialDocumentTracer().Trace(scene, materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly), capture);
        if (capture.First.Count != expectedCount || capture.Count != report.TotalBranchCount)
            throw new InvalidDataException("Incomplete replay.");
        using var reference = new StreamReader(new GZipStream(File.OpenRead(Path.Combine(frozen, name + ".jsonl.gz")), CompressionMode.Decompress));
        for (var i = 0; i < emitters.Count; i++)
        {
            using var row = JsonDocument.Parse(reference.ReadLine() ?? throw new InvalidDataException("Missing baseline launch."));
            var expected = row.RootElement;
            var hits = capture.Hits.GetValueOrDefault(emitters[i].Id);
            if (expected.GetProperty("j").GetInt32() != i
                || expected.GetProperty("localHits").GetInt32() != (hits?.Count ?? 0)
                || expected.GetProperty("local").GetDouble() != (hits?.Sum(branch => branch.Segments[^1].Intensity) ?? 0))
                throw new InvalidDataException($"Detector output changed for {name} launch {i}.");
        }
        if (reference.ReadLine() != null) throw new InvalidDataException("Unexpected trailing baseline launches.");
        results.Add(new { name, launches = expectedCount, launchHash, report.TotalBranchCount, report.TotalSegmentCount, report.EnergyBalance });
        Console.WriteLine($"{name}: {expectedCount} launches match the frozen detector counts and powers.");
    }
    var core = typeof(NonSequentialDocument).Assembly.Location;
    File.WriteAllText(Path.Combine(dir, "launches.json"), JsonSerializer.Serialize(new
    {
        core = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(core))),
        fixedAngles = fixedRows.Count,
        results
    },new JsonSerializerOptions { WriteIndented = true }));
    return;
}
foreach(var name in new[]{"sample","sample2"}){
 var data=File.ReadAllBytes(Path.Combine(dir,"..","..","led-total",name+".zrd"));
 var roots=new List<int>();
 int I(int p)=>BitConverter.ToInt32(data,p);
 double D(int p,int k)=>BitConverter.ToDouble(data,p+40+8*k);
 Vector3D V(int p,int k)=>new(D(p,k),D(p,k+1),D(p,k+2));
 Complex C(int p,int k)=>new(D(p,k),D(p,k+1));
 if(I(0)!=2005)throw new Exception();
 for(int i=8;i<data.Length;){var num=I(i);i+=4;roots.Add(i);i+=240*num;if(num<1||i>data.Length)throw new Exception();}
 Console.WriteLine($"{name} {roots.Count} roots sha256={Convert.ToHexString(SHA256.HashData(data))}");
 var src=roots.Select((p,j)=>{
    var k=V(p,5);var origin=V(p,2);var power=D(p,12);
    var polarization=Polarization(k,C(p,15),C(p,17),C(p,19));
    return WithSource(model,origin,k,polarization,I(p+28),power).Objects[2] with{Id=j==0?source.Id:Guid.NewGuid(),Name="root "+j};
 }).ToArray();
 var objects=model.Objects.ToList();objects[2]=src[0];objects.AddRange(src.Skip(1));
 var batch=new NonSequentialDocument(model.Name,waves,objects,model.AmbientMaterial,model.TraceSettings);
 var cap=new Capture(); foreach(var num in name=="sample"?new[]{370,145,425,355,153}:new[]{2853,4492,7108,7727})cap.All.Add(src[num].Id,new());
 var run=new NonSequentialDocumentTracer().Trace(batch,materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly),cap);
 Console.WriteLine(JsonSerializer.Serialize(new{name,run.TotalBranchCount,run.TotalSegmentCount,run.EnergyBalance}));
 if(run.TotalBranchCount!=cap.Count||cap.First.Count!=src.Length)throw new Exception("Lost branches");
 var outputs=new string[roots.Count];
 for(int j=0;j<roots.Count;j++){
 var p=roots[j];var power=D(p,12);var id=src[j].Id;
 var local=cap.Hits.GetValueOrDefault(id)??new List<NonSequentialRayBranch>();
 var qr=Enumerable.Range(1,I(p-4)-1).Select(i=>p+i*240).ToList();
 var native=qr.Where(q=>I(q+8)==4).ToArray(); if(cap.All.ContainsKey(id)) File.WriteAllText(Path.Combine(dir,$"tree{j}.json"),JsonSerializer.Serialize(cap.All[id].Select(b=>new{b.Id,b.ParentId,status=b.TerminationReason.ToString(),power=b.FinalIntensity,seg=b.Segments.Select(s=>new{obj=model.Objects.ToList().FindIndex(o=>o.Id==s.ObjectId)+1,face=s.FaceNumber,p=s.End,k=s.OutgoingDirection,w=s.Intensity,n=s.IncidentField!.RefractiveIndex,type=s.InteractionKind.ToString()})})));
 var dead=qr.Where(q=>(I(q)&256)!=0).ToList();
 var errors=dead.Sum(q=>D(q,12));
 var first=cap.First[id];
 var firstN=qr[0];
 var matches=new List<object>();
 var localAll=local.Sum(b=>b.Segments[^1].Intensity);var localHits=local.Count;
 bool IsDiffuse(NonSequentialRayBranch b)=>b.Segments.Any(s=>s.InteractionKind?.ToString().StartsWith("Diffuse")==true);
 var localDiff=local.Where(IsDiffuse).Sum(b=>b.Segments[^1].Intensity);
 local.RemoveAll(b=>IsDiffuse(b));
 var specLocal=local.Count;
 var specNative=0;double nativeDiff=0;
 foreach(var hit in native){
 var chain=new List<int>();for(var q=hit;q>p;q=p+I(q+24)*240)chain.Add(q);chain.Reverse();
 if(chain.Any(q=>(I(q)&128)!=0)){nativeDiff+=D(hit,12);continue;}
 specNative++;
 var target=local.Where(b=>b.Segments.Count==chain.Count&&b.Segments.Select((s,i)=>s.ObjectId==model.Objects[I(chain[i]+8)-1].Id).All(a=>a)).OrderBy(b=>(b.Segments[^1].End-V(hit,2)).Length).FirstOrDefault();
 if(target==null)continue;
 local.Remove(target);
 double hitPos=(target.Segments[^1].End-V(hit,2)).Length;
 double hitDir=(target.Segments[^1].OutgoingDirection-V(hit,5)).Length;
 double localW=target.Segments[^1].Intensity,nativeW=D(hit,12);
 double pos=0,dirErr=0,nErr=0,powerErr=0;
 for(int u=0;u<chain.Count;u++){
 var sq=target.Segments[u];var nq=chain[u];
 pos=Math.Max(pos,(sq.End-V(nq,2)).Length);
 if(u>0)dirErr=Math.Max(dirErr,(target.Segments[u-1].OutgoingDirection-V(nq,5)).Length);
 nErr=Math.Max(nErr,Math.Abs(sq.IncidentField!.RefractiveIndex-D(nq,0)));
 powerErr=Math.Max(powerErr,Math.Abs(sq.IncidentField!.PowerWatts-D(nq,12)));
 }
 matches.Add(new{depth=chain.Count,hitPos,hitDir,localW,nativeW,error=localW-nativeW,pos,dirErr,nErr,powerErr});
 }
 outputs[j]=JsonSerializer.Serialize(new{j,w=I(p+28),nError=first.IncidentField!.RefractiveIndex-D(p,0),inputPowerError=first.IncidentField.PowerWatts-power,firstHit=(first.End-V(firstN,2)).Length,firstObject=first.ObjectId==model.Objects[I(firstN+8)-1].Id,ndead=dead.Count,errors,native=native.Sum(q=>D(q,12)),local=localAll,nativeHits=native.Length,localHits,specLocal,specNative,nativeDiff,localDiff,matches});
 } using var fs=File.Create(Path.Combine(dir,name+".jsonl.gz"));
 using var gz=new System.IO.Compression.GZipStream(fs,System.IO.Compression.CompressionLevel.Optimal);
 using var str=new StreamWriter(gz);foreach(var row in outputs)str.WriteLine(row);
}
NonSequentialDocument WithSource(NonSequentialDocument template,Vector3D origin,Vector3D direction,SystemPolarization jones,int wave,double power){
 var doc=template.Clone();
 var physics=((SourceParameters)source.Parameters).Physics??new();
 var ray=source with{Kind=NonSequentialObjectKind.SourceRay,LocalCoordinateSystem=new(origin),ReferenceObjectId=null,
  Parameters=new SourceRayParameters(power,wave,LocalDirection:direction){Physics=physics with{Polarization=jones,PositiveTimePhaseConvention=true}}};
 doc.Replace(source.Id,ray);return doc;
}
SystemPolarization Polarization(Vector3D dir,Complex ex,Complex ey,Complex ez){
 dir/=dir.Length;
 var y=new Vector3D(0,dir.Z,-dir.Y);y/=y.Length;
 var x=new Vector3D(y.Y*dir.Z-y.Z*dir.Y,y.Z*dir.X,-y.Y*dir.X);x/=x.Length;
 var field=new ComplexElectricField(ex,ey,ez);
 var a=field.Dot(x);var b=field.Dot(y);
 return new(false,a.Magnitude,b.Magnitude,a.Phase*180/Math.PI,b.Phase*180/Math.PI);
}

class Capture: INonSequentialTraceSink{
 public Dictionary<Guid,NonSequentialRaySegment> First=new(); public Dictionary<Guid,List<NonSequentialRayBranch>> All=new();
 public Dictionary<Guid,List<NonSequentialRayBranch>> Hits=new();
 public int Count;
 public void OnBranch(NonSequentialRayBranch b){
    var id=b.SourceObjectId!.Value;if(All.TryGetValue(id,out var keep))keep.Add(b);
    Count++;
    if(b.Segments.Count>0)First.TryAdd(id,b.Segments[0]);
    if(b.TerminationReason.ToString()=="DetectorHit"){
      if(!Hits.TryGetValue(id,out var list))Hits.Add(id,list=new());
      list.Add(b);
    }
 }
}


