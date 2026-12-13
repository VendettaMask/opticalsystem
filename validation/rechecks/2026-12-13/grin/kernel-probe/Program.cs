using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

var grid = File.ReadAllLines("src/OpticalSystemDesign.Core/Materials/Data/sample-grid-gradient.ggd");
var data = grid.Skip(1).Where(x => x.Trim().Length > 0).SelectMany(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(3).Select(double.Parse)).ToArray();
var profile = new GridGradientIndexProfile(21,21,21,new(-.5,-.5,0),new(.05,.05,.19),data);
var plane = new PlaneGeometry();
var frame = new CoordinateSystem(new(0,0,3.8));
var options = new GradientIndexIntegrationOptions(MaximumStep:1,RetainPath:false);
var random = new Random(430);
var points = Enumerable.Range(0,262144).Select(i=>new Vector3D(
    profile.Origin.X+random.NextDouble()*(profile.Nx-1)*profile.Spacing.X,
    profile.Origin.Y+random.NextDouble()*(profile.Ny-1)*profile.Spacing.Y,
    profile.Origin.Z+random.NextDouble()*(profile.Nz-1)*profile.Spacing.Z)).ToArray();
var samples = new SpatialIndexSample[points.Length];
var results = new GradientIndexTraceResult[484];
for(int j=0;j<10;j++)
{
 var timer = Stopwatch.StartNew();
 for(int i=0;i<points.Length;i++) profile.TryPropagationSample(points[i],500+(i%3)*50,out samples[i]);
 double msField=timer.Elapsed.TotalMilliseconds;
 timer.Restart();
 for(int i=0;i<results.Length;i++){
  var x=(i%22-10.5)*.013; var y=(i/22-10.5)*.013;
  results[i]=GradientIndexRayIntegrator.TraceToSurface(profile,CoordinateSystem.Global,new(x,y,0),new(x*.7,y*.7,1),550,plane,frame,100000,options);
 }
 double msPath=timer.Elapsed.TotalMilliseconds;
 Console.WriteLine(JsonSerializer.Serialize(new {msField,msPath,
    evals=results.Sum(t=>t.DifferentialEvaluations),
    paths=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(results))),
    fields=Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(samples.AsSpan())))}));
}
