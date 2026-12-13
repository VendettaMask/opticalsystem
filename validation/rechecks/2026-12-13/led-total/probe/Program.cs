using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
var root=Path.GetFullPath("../../../../src/OpticalSystemDesign.App");
var read=ZemaxNonSequentialReader.Read(Path.Combine(root,"Assets/NonSequentialExamples/Sources/led_model.ZMX"));
var doc=read.Document!; var sensor=doc.Objects[3]; var emitter=doc.Objects[2];
var asm=typeof(NonSequentialDocument).Assembly;
var coreSha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(asm.Location)));
if(coreSha!=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"bin/Release/net10.0/OpticalSystemDesign.Core.dll")))))throw new Exception("stale library");
var type=asm.GetType("OpticalSystemDesign.Core.NonSequential.NonSequentialDetectorAccumulator")!;
var accumulator=Activator.CreateInstance(type,[sensor,false,null,null])!;
var add=type.GetMethod("Add")!;
int arrivals=0;
using(var input=new BinaryReader(File.OpenRead("sample-arrivals.bin")))while(input.BaseStream.Position<input.BaseStream.Length){
    Vector3D dir=new(input.ReadDouble(),input.ReadDouble(),input.ReadDouble());
    add.Invoke(accumulator,[Vector3D.Zero,dir,1,input.ReadDouble(),null,null,null,0d,false,null]);arrivals++;
}
var frame=(NonSequentialDetectorFrame)type.GetMethod("ToFrame")!.Invoke(accumulator,null)!;
var diffs=new List<double>();
using(var native=new BinaryReader(new GZipStream(File.OpenRead("sample-power.bin.gz"),CompressionMode.Decompress)))
foreach(var v in frame.PowerByWavelength[1])diffs.Add(Math.Abs(native.ReadDouble()-v));
var grid=new{arrivals,frame.TotalPowerWatts,pixels=diffs.Count,maximum=diffs.Max(),mae=diffs.Average(),interpolate=((DetectorRectangleParameters)sensor.Parameters).UsePixelInterpolation};
Console.WriteLine(JsonSerializer.Serialize(grid));
var materials=Optic.CreateBlank().Materials;var tracer=new NonSequentialDocumentTracer();
var replay=new List<object>();
foreach(var key in args){
    using var input=new GZipStream(File.OpenRead(key+"-errors.json.gz"),CompressionMode.Decompress);
    using var records=JsonDocument.Parse(input);
    var errors=records.RootElement.GetProperty("errors").EnumerateArray().ToArray();
    foreach(var error in errors){
        Vector3D Read(string name){var v=error.GetProperty(name);return new(v[0].GetDouble(),v[1].GetDouble(),v[2].GetDouble());}
        var end=Read("endpoint");var dir=Read("direction");var before=end-0.1*dir;
        if(error.GetProperty("object").GetInt32()!=1 || error.GetProperty("face").GetInt32()!=2 || error.GetProperty("level").GetInt32()>=100)continue;
        var power=error.GetProperty("power").GetDouble();
        var wave=error.GetProperty("wavelength").GetDouble()*1000;
        var index=doc.Wavelengths.Select((w,i)=>(w,i:i+1)).Single(x=>Math.Abs(x.w.Nanometers-wave)<1e-5).i;
        var test=doc.Clone();
        test.Replace(emitter.Id,emitter with{Kind=NonSequentialObjectKind.SourceRay,
            Parameters=new SourceRayParameters(power,index,doc.ToLocalPoint(emitter.Id,before),doc.ToLocalDirection(emitter.Id,dir)){Physics=((SourceParameters)emitter.Parameters).Physics}});
        var outp=tracer.Trace(test,materials,new(MaximumRetainedBranches:10000));
        var first=outp.Branches.First().Segments.First();
        replay.Add(new{key,ray=error.GetProperty("ray").GetInt32(),segment=error.GetProperty("segment").GetInt32(),power,wave,
            rightObject=first.ObjectId==doc.Objects[0].Id,first.FaceNumber,maximum=(first.End-end).Length,
            detector=outp.Detectors.Single().TotalPowerWatts,outp.EnergyBalance.TruncatedPowerWatts,closure=outp.EnergyBalance.AccountedPowerWatts-power});
    }
    Console.WriteLine($"{key} {errors.Length}");
}
File.WriteAllText("replay.json",JsonSerializer.Serialize(new{read.SourceSha256,coreSha,grid,replay}));
