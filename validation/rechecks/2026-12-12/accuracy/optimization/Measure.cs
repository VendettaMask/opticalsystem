using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

var baseDir = Path.GetFullPath("src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = Path.Combine(baseDir, name.Name + ".dll");
    if (!File.Exists(path)) return null;
    using var stream = new MemoryStream(File.ReadAllBytes(path));
    return AssemblyLoadContext.Default.LoadFromStream(stream);
};
await Measure.Run(Path.GetFullPath(args[0]), args[1]);
static class Measure
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Run(string folder, string label)
    {
        using var controls = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-fnumbers.json")));
        var result = new List<object>();
        foreach (var row in controls.RootElement.EnumerateArray())
        {
            var file = row.GetProperty("file").GetString()!;
            var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder,file));
            var errors = new Dictionary<string,object>();
            foreach(var element in row.EnumerateObject().Where(c => c.Name != "file"))
            {
                var read = MeritFunctionCatalog.Evaluate(optic,new MeritOperandDefinition{Type=element.Name});
                var expected=element.Value.GetDouble();
                errors.Add(element.Name,double.IsFinite(read.Value) ? new{read.Value,expected,delta=Math.Abs(read.Value-expected)} : new{read.Error,expected});
            }
            try
            {
                var axes=DiffractionEngine.WorkingFNumbers(optic,(0,0),optic.Wavelengths.First(),strictFullPupil:true);
                errors.Add("axes",new{axes.Tangential,axes.Sagittal});
            } catch(Exception e){errors.Add("axes",e.Message);}
            var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, 1, .55, false);
            using var trace = optic.SequentialRayTracer.Trace(bundle, TraceRequest.FullHistory());
            var history = new List<object>();
            for (int i=0; i<optic.SurfaceGroup.Items.Count;i++)
            {
                var s=optic.SurfaceGroup.Items[i];
                var n=s.MaterialAfter.RefractiveIndex(550);
                history.Add(trace.TryGetSample(0,i,out var hit)?new {i, n, before=s.MaterialBefore.Name, after=s.MaterialAfter.Name, k=s.MaterialAfter.ExtinctionCoefficient(550), type=s.Geometry.GetType().Name, hit.Position.Y, hit.Position.Z, L=hit.Direction.Y, M=hit.Direction.Z, hit.CumulativeOpticalPathLength, hit.Vignetted, hit.Intensity}:new {i,n});
            }
            errors.Add("trace",history);
            var report = new{file, errors};
            Console.WriteLine(JsonSerializer.Serialize(report));
            result.Add(report);
        }
        await File.WriteAllTextAsync(Path.Combine(folder,label+".json"), JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        if (label != "wfno-after" && label != "transmission-before") return;
        var referenceLens = await File.ReadAllTextAsync(Path.Combine(folder, "paraxial-4.zmx"));
        var glasses = new Dictionary<string,IMaterial>();
        using var native = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-transmission.json")));
        var errorsByGlass = new List<object>();
        foreach(var row in native.RootElement.EnumerateArray())
        {
            var glass=row.GetProperty("glass").GetString()!;
            var wavelength=row.GetProperty("wave").GetDouble()*1000;
            if(!glasses.TryGetValue(glass,out var material))
            {
                var imported = new ZemaxZmxImporter().Import(referenceLens.Replace("GLAS N-BK7 ","GLAS "+glass+" "));
                material=imported.SurfaceGroup.Items[1].MaterialAfter;
                if(material is not CatalogGlassMaterial { ZemaxData: not null }) throw new InvalidOperationException(glass+" is not AGF.");
                glasses.Add(glass,material);
            }
            var k=material.ExtinctionCoefficient(wavelength);
            var power=HomogeneousPowerAttenuation.Evaluate(k,wavelength,5);
            var ratio=row.GetProperty("ratio").GetDouble();
            var error=Math.Abs(power-ratio);
            errorsByGlass.Add(new {glass,wavelength,k,power,ratio,error,within1eMinus10=error<=1e-10});
        }
        await File.WriteAllTextAsync(Path.Combine(folder,label+"-transmission.json"), JsonSerializer.Serialize(errorsByGlass,new JsonSerializerOptions{WriteIndented=true}));
        if (label != "wfno-after") return;
        var optic4 = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder,"paraxial-4.zmx"));
        using var powers = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-power.json")));
        using var rays = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-reference.json")));
        var comparisons = new List<object>();
        foreach(var row in rays.RootElement.EnumerateArray())
        {
            var py = row.GetProperty("py").GetDouble();
            var bundle = optic4.SequentialRayTracer.RayGenerator.GenerateGeneric(0,0,0,py,.55,false);
            using var trace = optic4.SequentialRayTracer.Trace(bundle, TraceRequest.FullHistory());
            var paths = new double[4];
            var samples = new List<object>();
            foreach (var expected in row.GetProperty("samples").EnumerateArray())
            {
                var i = expected.GetProperty("i").GetInt32();
                if (!trace.TryGetSample(0,i,out var hit) || hit.Vignetted)
                    throw new InvalidOperationException($"Full aperture ray failed at {py} S{i}");
                var pos = optic4.SurfaceGroup.Items[i].CoordinateSystem.ToLocalPoint(hit.Position);
                paths[i] = hit.CumulativeOpticalPathLength;
                double delta(string code, double value) => Math.Abs(value - expected.GetProperty(code).GetDouble());
                samples.Add(new {i, y=delta("REAY",pos.Y),z=delta("REAZ",pos.Z),b=delta("REAB",hit.Direction.Y),
                    c=delta("REAC",hit.Direction.Z),opticalPath=delta("OPTH",paths[i])});
            }
            trace.TryGetSample(0,1,out var entry);trace.TryGetSample(0,2,out var reference);
            var expectedRatio=powers.RootElement.EnumerateArray().Single(x=>x.GetProperty("py").GetDouble()==py).GetProperty("ratio").GetDouble();
            var ratio=reference.Intensity/entry.Intensity;
            var error=Math.Abs(expectedRatio-ratio);
            comparisons.Add(new {py, ratio,expectedRatio,error,within1eMinus10=error<=1e-10,segment12=Math.Abs(paths[2]-paths[1]-row.GetProperty("segment12").GetDouble()),
                segment23=Math.Abs(paths[3]-paths[2]-row.GetProperty("segment23").GetDouble()),samples});
        }
        await File.WriteAllTextAsync(Path.Combine(folder,"reference-errors.json"), JsonSerializer.Serialize(comparisons,new JsonSerializerOptions{WriteIndented=true}));
    }
}
