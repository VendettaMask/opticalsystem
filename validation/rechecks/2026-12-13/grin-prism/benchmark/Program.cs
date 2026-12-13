using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using System.Text.Json;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
var doc=ZemaxNonSequentialReader.Read(args[0]).OpenDocument();
var tracer=new NonSequentialDocumentTracer();
var trace=tracer.Trace(doc,Optic.CreateBlank().Materials,new(MaximumRetainedBranches:10000));
Console.WriteLine($"branches {trace.Branches.Count} segments {trace.SegmentCount} unique {trace.Branches.SelectMany(b=>b.Segments).Distinct(ReferenceEqualityComparer.Instance).Count()}");
var full=new List<NonSequentialRayBranch>();int n=0;
foreach(var b in trace.Branches){if(n+b.Segments.Count>NonSequentialDocument.MaximumSegmentsPerRay||full.Count>=512)break;n+=b.Segments.Count;full.Add(b);}
var json=JsonSerializer.SerializeToUtf8Bytes(full);var output=new byte[BrotliEncoder.GetMaxCompressedLength(json.Length)];var read=new byte[json.Length];
Console.WriteLine($"chunk {full.Count} {n} json {json.Length} hash {Convert.ToHexString(SHA256.HashData(json))}");
foreach(var (quality,window) in new[]{(1,22),(2,22),(2,24),(3,22),(4,22),(4,24)}){
var sw=Stopwatch.StartNew();
if(!BrotliEncoder.TryCompress(json,output,out var size,quality,window))throw new Exception();
var elapsed=sw.Elapsed.TotalMilliseconds;sw.Restart();
if(!BrotliDecoder.TryDecompress(output.AsSpan(0,size),read,out var nread)||nread!=json.Length||!json.AsSpan().SequenceEqual(read))throw new Exception();
Console.WriteLine($"q{quality} w{window} bytes {size} compressMS {elapsed:F1} decodeMS {sw.Elapsed.TotalMilliseconds:F1}");
}
if(args.Length==2){
 var sw=Stopwatch.StartNew();
 using var db=new FileStream(Path.Combine(args[1],"roundtrip.starrdb"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,4096,FileOptions.DeleteOnClose);
 using(var writer=new NonSequentialRayDatabaseWriter(db,NonSequentialRayDatabaseHeader.Create(doc),true)){
   foreach(var branch in trace.Branches)writer.OnBranch(branch);
   writer.Complete();
 }
 Console.WriteLine($"full STARRDB v2 bytes {db.Length}, writer {sw.Elapsed.TotalSeconds:F3}s");
 sw.Restart();db.Position=0;int bcount=0,scount=0;
 using var reader=new NonSequentialRayDatabaseReader(db);
 foreach(var branch in reader.ReadBranches()){
  var a=trace.Branches[bcount++];
  if(a.Id!=branch.Id||a.ParentId!=branch.ParentId||a.FinalIntensity!=branch.FinalIntensity||a.TerminationReason!=branch.TerminationReason||a.Segments.Count!=branch.Segments.Count)throw new Exception("branch");
  for(int i=0;i<a.Segments.Count;i++){
   if(a.Segments[i]!=branch.Segments[i])throw new Exception($"segment {bcount}.{i}: "+JsonSerializer.Serialize(a.Segments[i])+" vs "+JsonSerializer.Serialize(branch.Segments[i]));
   scount++;
  }
 }
 if(bcount!=trace.Branches.Count||scount!=trace.SegmentCount)throw new Exception("count");
 Console.WriteLine($"Round-trip exact {bcount} branches, {scount} whole segment records. Reader and comparison {sw.Elapsed.TotalSeconds:F3}s.");
}
