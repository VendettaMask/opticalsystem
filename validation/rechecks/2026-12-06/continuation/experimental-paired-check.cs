using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialProjectorNativeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task CompleteProjectorMatchesNativeForEachPairedLaunchAndKeepsAllResultsOnReopen()
    {
        var root=ProductDependencyArchitectureTests.RepositoryRoot();
        var imported=ZemaxNonSequentialReader.Read(Path.Combine(root,
            "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx"));
        Assert.True(imported.CanApply,string.Join("\n",imported.Diagnostics));
        var document=imported.Document!;using var files=new CameraSensorFileTests.TemporaryFiles();var file=files.Path("projector.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:document),file);
        var reopened=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
        using var references=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,
            "validation/rechecks/2026-12-06/continuation/projector-rays-watts/native-projector-rays.json")));
        foreach(var row in references.RootElement.EnumerateArray())
        {
            Vector3D Vector(JsonElement a)=>new(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());
            var request=new NonSequentialDocumentTraceRequest(DirectRay:new(Vector(row.GetProperty("position")),
                Vector(row.GetProperty("direction")),document.Wavelengths[0].Nanometers));
            var trace=new NonSequentialDocumentTracer().Trace(document,Optic.CreateBlank().Materials,request);
            var after=new NonSequentialDocumentTracer().Trace(reopened,Optic.CreateBlank().Materials,request);
            Assert.Equal(JsonSerializer.Serialize(trace.Detectors),JsonSerializer.Serialize(after.Detectors));
            Assert.Equal(JsonSerializer.Serialize(trace.Branches),JsonSerializer.Serialize(after.Branches));
            var actual=Assert.Single(trace.Branches).Segments;
            var native=row.GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            Assert.True(row.GetProperty("status").GetProperty("succeeded").GetBoolean());
            Assert.Equal(0,row.GetProperty("status").GetProperty("errors").GetDouble());
            Assert.Equal(native.Length,actual.Count);
            double position=0,direction=0,path=0,opticalPath=0,pixel=0;
            for(var i=0;i<native.Length;i++)
            {
                var n=native[i];
                Vector3D V(JsonElement r,string x,string y,string z)=>new(r.GetProperty(x).GetDouble(),r.GetProperty(y).GetDouble(),r.GetProperty(z).GetDouble());
                Assert.Equal(n.GetProperty("hitObj").GetInt32(),document.Objects.ToList().FindIndex(o=>o.Id==actual[i].ObjectId)+1);
                position=Math.Max(position,(actual[i].End-V(n,"x","y","z")).Length);
                if(i+1<native.Length)direction=Math.Max(direction,(actual[i].OutgoingDirection-V(native[i+1],"l","m","n")).Length);
                opticalPath+=n.GetProperty("pathLength").GetDouble()*n.GetProperty("index").GetDouble();
                path=Math.Max(path,Math.Abs(actual[i].CumulativeOpticalPathLength-opticalPath));
            }
            foreach(var d in row.GetProperty("detectors").EnumerateArray())
            {
                var id=document.Objects[d.GetProperty("number").GetInt32()-1].Id;
                var frame=trace.Detectors.Single(f=>f.DetectorId==id);
                var expected=d.GetProperty("pixels").EnumerateArray().Select(p=>p.GetDouble()).ToArray();
                var values=frame.PowerByWavelength.TryGetValue(1,out var p)?p:new double[expected.Length];
                pixel=Math.Max(pixel,expected.Zip(values,(a,b)=>Math.Abs(a-b)).Max());
            }
            output.WriteLine(JsonSerializer.Serialize(new{control=row.GetProperty("control").GetInt32(),position,direction,path,pixel}));
            Assert.InRange(position,0,1e-10);Assert.InRange(direction,0,1e-12);
            Assert.InRange(path,0,1e-10);Assert.InRange(pixel,0,1e-12);
        }
    }
}
