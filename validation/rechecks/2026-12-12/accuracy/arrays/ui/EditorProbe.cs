using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Tests;
using Dto=OpticalSystemDesign.Application.Contracts;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;

var root=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);
var bin=Path.Combine(root,"tests/OpticalSystemDesign.Tests/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>File.Exists(Path.Combine(bin,n.Name+".dll"))?c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll")):null;
AssemblyLoadContext.Default.ResolvingUnmanagedDll+=(a,n)=>NativeLibrary.TryLoad(Path.Combine(bin,"runtimes/win-x64/native",n+".dll"),out var handle)?handle:0;
await Probe.Run(root,output);

static class Probe
{
    public static async Task Run(string root,string output)
    {
        Directory.CreateDirectory(Path.Combine(output,"obj/ui"));
        var entries=new List<object>();
        using var ui=SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await ui.Dispatch(async()=>
        {
            foreach (var (file,faces) in new[]{("Ring Array Example 1- Fly's Eye Array.ZMX",5632),("Ring Array Example 3- Hexapolar Array.ZMX",6336)})
            {
                using var app=WorkbenchApplication.Create();
                await app.Documents.OpenAsync(Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation",file));
                app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
                using var editor=new NonSequentialObjectEditorPanel(app.NonSequential,app.Events);
                var window=new Window{Width=1400,Height=950,Content=editor};
                try
                {
                    window.Show();var item=app.NonSequential.GetDocument().Objects.First(o=>o.Parameters is Dto.LensArrayParameters);
                    var select=typeof(NonSequentialObjectEditorPanel).GetMethod("SelectObjects",BindingFlags.NonPublic|BindingFlags.Instance)!;
                    select.Invoke(editor,[new[]{item.Id},true]);Dispatcher.UIThread.RunJobs();window.UpdateLayout();
                    foreach(var expander in editor.GetVisualDescendants().OfType<Expander>())expander.IsExpanded=true;
                    window.UpdateLayout();
                    var gamma=editor.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="nsc-field-ringGamma");
                    async Task<string> Check(string stage,double angle)
                    {
                        var current=app.NonSequential.GetDocument().Objects.Single(o=>o.Id==item.Id);
                        var ring=((Dto.LensArrayParameters)current.Parameters).Array.Ring!;
                        if(!ring.SharedLensMedium||ring.Gamma!=angle)throw new Exception($"Ring mismatch {stage}: {ring}");
                        var scene=await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                        var surfaces=scene.ThreeDimensional!.Surfaces.Where(o=>o.SurfaceNumber is 3 or 4).ToList();
                        var count=surfaces.Sum(o=>o.Faces.Count);
                        if(count!=faces||surfaces.Count!=2)throw new Exception($"Missing visible faces {stage}: {count}");
                        var geometry=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(surfaces)));
                        var row=new{file,stage,ring.Gamma,ring.SharedLensMedium,faces=count,geometry};
                        entries.Add(row);Console.WriteLine(JsonSerializer.Serialize(row));
                        return geometry;
                    }
                    var original=await Check("original",0);
                    gamma.Text="2";
                    editor.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var edited=await Check("edited",2);
                    if(original==edited)throw new Exception("No new geometry");
                    if(!app.Documents.Undo()||original!=await Check("undo",0))throw new Exception("Undo failed");
                    if(!app.Documents.Redo()||edited!=await Check("redo",2))throw new Exception("Redo failed");
                    var saved=Path.Combine(output,"obj/ui",$"{faces}.staropt");
                    await app.Documents.SaveAsync(saved);await app.Documents.OpenAsync(saved);
                    if(edited!=await Check("reopened",2))throw new Exception("Reopen failed");
                }
                finally{window.Close();}
            }
        },CancellationToken.None);
        File.WriteAllText(Path.Combine(output,"ui.json"),JsonSerializer.Serialize(entries,new JsonSerializerOptions{WriteIndented=true}));
    }
}
