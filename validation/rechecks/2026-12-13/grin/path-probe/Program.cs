using System.Diagnostics;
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
var options = new GradientIndexIntegrationOptions(MaximumStep:1,RetainPath:true);
GradientIndexTraceResult Trace(int i) {
 var x = (i%11-5)*.026; var y = (i/11-5)*.026;
 return GradientIndexRayIntegrator.TraceToSurface(profile,CoordinateSystem.Global,new(x,y,0),new(x*.7,y*.7,1),550,plane,frame,100000,options);
}
var exceptions = 0;
AppDomain.CurrentDomain.FirstChanceException += (_,e) => { if (e.Exception is SpatialIndexDomainException) exceptions++; };
var res = new GradientIndexTraceResult[121];
for(int j=0;j<7;j++){
 exceptions=0;
 var sw = Stopwatch.StartNew();
 for(int i=0;i<res.Length;i++) res[i]=Trace(i);
 sw.Stop();
 var sha=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(res.Select(t=>t with { DifferentialEvaluations=0 }))));
 Console.WriteLine(JsonSerializer.Serialize(new { ms=sw.Elapsed.TotalMilliseconds,exceptions,sha,steps=res.Sum(i=>i.IntegrationAttempts),evals=res.Sum(i=>i.DifferentialEvaluations),reached=res.Count(i=>i.Termination==GradientIndexTermination.SurfaceReached) }));
}
