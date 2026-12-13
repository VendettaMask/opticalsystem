using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
var app=WorkbenchApplication.Create("blank",Path.Combine(Path.GetTempPath(),"catalog"));
app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
var trace=await app.NonSequentialAnalysis.TraceAsync(new());
var path=trace.RayDatabasePath!;
if(!File.Exists(path)||!path.StartsWith(Path.GetTempPath()))throw new Exception();
Console.WriteLine("published "+path);
if(args.Length>0){
    using(var lockRead=File.OpenRead(path))app.Dispose();
    if(!File.Exists(path))throw new Exception("Expected an externally read database to survive the lock.");
    Console.WriteLine("locked cleanup deferred");
}
// Deliberately do not dispose the first application. No UI or user files.
Environment.Exit(0);
