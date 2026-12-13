using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using D = OpticalSystemDesign.Application.Contracts;

var root = Path.GetFullPath(args[0]);
var bin = Path.Combine(root, "src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (_,n) => AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
await Replay.Run(root);

static class Replay
{
    static string Hash<T>(T data) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Run(string root)
    {
        var folder = Path.Combine(root,"validation/rechecks/2026-12-13/edit");
        var path = Path.Combine(folder,"obj","replay.staropt");
        var catalog = Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
        var cases = new List<object>();
        var failed = 0;
        foreach(var f in Directory.EnumerateFiles(catalog,"*",SearchOption.AllDirectories)
            .Where(f=>Path.GetExtension(f).Equals(".zmx",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            var original=ZemaxNonSequentialReader.Read(f);
            if (original.Mode!="NSC" || !original.CanApply) continue;
            var name = Path.GetRelativePath(catalog,f).Replace('\\','/');
            try
            {
                using var app=WorkbenchApplication.Create("blank");
                await app.Documents.OpenAsync(f);
                app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
                async Task<(string geometry,string rays,string powers,long branches,long segments,int surfaces)> Inspect()
                {
                    var session=await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                    var scene=(await app.Visualization.BuildSceneAsync(D.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                    if(session.IsStale || scene.Surfaces.Count==0) throw new InvalidOperationException("Incomplete 3D layout");
                    return (Hash(new{scene.Surfaces,scene.LensElements}),Hash(scene.Rays),
                        Hash(new{session.SourcePowerWatts,session.DetectorPowerWatts,session.AbsorbedPowerWatts,
                            session.EscapedPowerWatts,session.TruncatedPowerWatts,session.GeometryErrorPowerWatts}),
                        session.BranchCount,session.SegmentCount,scene.Surfaces.Count);
                }
                var initial=await Inspect();
                var rows = app.NonSequential.GetDocument().Objects;
                var o=rows.FirstOrDefault(i=>i.Enabled && i.Visible && i.Parameters is not D.SourceParameters && i.Kind!=D.NonSequentialObjectKind.Null)
                    ?? rows.First(i=>i.Enabled);
                var x=o.X+.01;
                app.NonSequential.UpdateObject(new(o.Id,o.Enabled,o.Visible,o.Kind,o.Name,o.ReferenceObjectId,o.ContainingObjectId,
                    x,o.Y,o.Z,o.TiltXDegrees,o.TiltYDegrees,o.TiltZDegrees,o.Parameters,o.SurfaceBsdf));
                double ReadX()=>app.NonSequential.GetDocument().Objects.Single(v=>v.Id==o.Id).X;
                if(ReadX()!=x || !app.Documents.Undo() || ReadX()!=o.X || !app.Documents.Redo() || ReadX()!=x)
                    throw new Exception("Editor or undo/redo mismatch");
                var edited=await Inspect();
                await app.Documents.SaveAsync(path);
                await app.Documents.OpenAsync(path);
                app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
                if(ReadX()!=x)throw new Exception("Edited coordinate lost");
                var reopened=await Inspect();
                var ok=edited==reopened;
                cases.Add(new{file=name,original.SourceSha256,o.Kind,o.Name,o.X,editedX=x,initial.branches,initial.segments,
                    originalGeometry=initial.geometry,editedGeometry=edited.geometry,restoredGeometry=reopened.geometry,
                    edited.rays,restoredRays=reopened.rays,edited.powers,restoredPower=reopened.powers,
                    editedBranches=edited.branches,editedSegments=edited.segments,reopened.surfaces,ok});
                if(!ok)failed++;
                Console.WriteLine($"{cases.Count} {ok} {name} {edited.geometry==reopened.geometry} {edited.rays==reopened.rays}");
            }
            catch(Exception e){failed++;cases.Add(new{file=name,ok=false,error=e.ToString()});Console.WriteLine($"Failed {name} {e.Message}");}
            await File.WriteAllTextAsync(Path.Combine(folder,"results.json"),JsonSerializer.Serialize(cases,new JsonSerializerOptions{WriteIndented=true}));
        }
        if(failed>0||cases.Count!=64)throw new Exception($"Failed {failed} of {cases.Count}");
    }
}
