using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using SkiaSharp;

var repo = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
var product = Path.Combine(repo, "src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = Path.Combine(product, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
NativeLibrary.SetDllImportResolver(Assembly.Load("SkiaSharp"), (name, _, _) => name.Contains("SkiaSharp", StringComparison.Ordinal)
    ? NativeLibrary.Load(Path.Combine(product, "runtimes/win-x64/native/libSkiaSharp.dll")) : IntPtr.Zero);
if (args.Contains("--chief-control")) await Probe.Chief(output);
else if (args.Contains("--nsc-detectors")) await Probe.NscDetectors(repo, output);
else if (args.Contains("--field-check")) await Probe.FieldCheck(repo, output);
else await Probe.Run(repo, output);

static class Probe
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Chief(string output)
    {
        var doc=ZemaxNonSequentialReader.Read(Path.Combine(output,"chief-input.zmx")).OpenDocument();
        var ideal=doc.Clone();
        foreach(var item in ideal.Objects.Where(o=>o.Parameters.MirrorSubstrate is not null).ToArray())
            ideal.Replace(item.Id,item with{Parameters=item.Parameters with{MirrorSubstrate=null}});
        var before=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(ideal,Optic.CreateBlank().Materials);
        await File.WriteAllTextAsync(Path.Combine(output,"ideal-mirror-control.json"),JsonSerializer.Serialize(new{
            control="Same single launch and original optics; only the mirror substrate removed to reproduce the previous ideal-mirror semantics",before.EnergyBalance,before.Branches},Json));
        var trace=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
        await File.WriteAllTextAsync(Path.Combine(output,"current-chief.json"),JsonSerializer.Serialize(new{doc.TraceSettings,
            trace.EnergyBalance,trace.Branches,objects=doc.Objects.Select((o,i)=>new{number=i+1,o.Id,o.Kind,o.Parameters})},Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task NscDetectors(string repo, string output)
    {
        Directory.CreateDirectory(output);
        foreach(var relative in new[] { "Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX", "Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX", "Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX" })
        {
            var path=Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples",relative);
            var import=ZemaxNonSequentialReader.Read(path);
            if(!import.CanApply)throw new InvalidDataException(string.Join("\n",import.Diagnostics));
            var document=import.Document!;
            Console.WriteLine("START "+relative);
            var timer=Stopwatch.StartNew();
            var trace=new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer().Trace(document,Optic.CreateBlank().Materials,
                new(OutputMode:OpticalSystemDesign.Core.NonSequential.NonSequentialTraceOutputMode.SummaryOnly));
            var record=new { file=relative,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),seconds=timer.Elapsed.TotalSeconds,
                assemblySha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Optic).Assembly.Location))),
                rays=OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer.SourceRayCount(document),trace.EnergyBalance,
                detectors=trace.Detectors.Select(d=>new { number=document.Objects.ToList().FindIndex(o=>o.Id==d.DetectorId)+1,
                    shape=new[]{d.PixelsY,d.PixelsX},units="watts",hits=d.HitCountByWavelength!.Values.Sum(h=>h.Sum()),
                    flux=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Values.Sum(p=>p[i])).ToArray() }) };
            await File.WriteAllTextAsync(Path.Combine(output,"current-"+Path.GetFileNameWithoutExtension(path)+".json"),JsonSerializer.Serialize(record,Json));
            Console.WriteLine("DONE "+relative+" "+timer.Elapsed.TotalSeconds);
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task FieldCheck(string repo, string output)
    {
        var records = new List<object>();
        foreach (var relative in new[] { "Objectives/Double Gauss 28 degree field.zmx", "Image Simulation/Example 1, A singlet eyepiece.ZMX" })
        {
            try
            {
                var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples", relative));
                var originalFields = optic.Fields.Select(f=>(f.X,f.Y)).ToArray();
                var maximum = optic.Fields.Max(f=>Math.Sqrt(f.X*f.X+f.Y*f.Y));
                ImageSimulationConfig Config(int rows, double center, double height) => new() {
                    ImageWidth=16, ImageHeight=16, Padding=0, PsfGridRows=rows, PsfGridColumns=1,
                    PsfSize=16, NumRays=16, Components=rows, PixelSizeMillimeters=.5,
                    FieldCenterY=center, FieldHeight=height, AberrationMode="Geometric", UseRelativeIllumination=false };
                var wave = optic.Wavelengths.First(w=>w.IsPrimary);
                var basis = ImageSimulationEngine.GenerateBasis(optic, wave, Config(3,.9,.4*maximum));
                var expanded = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples", relative));
                foreach(var field in expanded.Fields) { field.X*=2; field.Y*=2; }
                var errors = new List<object>();
                for(var row=0;row<3;row++)
                {
                    var physicalNormalizedCenter=1.1-.2*row;
                    var reference=ImageSimulationEngine.GenerateBasis(expanded,wave,Config(1,physicalNormalizedCenter/2,1e-8)).MeanPsf;
                    var values=(double[,])basis.MeanPsf.Clone();
                    for(var c=0;c<basis.EigenPsfs.Length;c++) for(var y=0;y<16;y++) for(var x=0;x<16;x++)
                        values[y,x]+=basis.CoefficientGrid[c,row,0]*basis.EigenPsfs[c][y,x];
                    var error=values.Cast<double>().Zip(reference.Cast<double>(),(a,b)=>Math.Abs(a-b)).Max();
                    errors.Add(new { row,physicalNormalizedCenter,error,withinOriginalGate=error<=1e-7 });
                }
                records.Add(new { file=relative,maximumField=maximum,sourceFieldsRetained=optic.Fields.Select(f=>(f.X,f.Y)).SequenceEqual(originalFields),errors });
            }
            catch(Exception e) { records.Add(new { file=relative,error=e.ToString() }); }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"psf-extended-field-control.json"),JsonSerializer.Serialize(records,Json));
        Console.WriteLine(JsonSerializer.Serialize(records,Json));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task Run(string repo, string output)
    {
        Directory.CreateDirectory(output);
        var nscRoot = Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
        var audit = new List<object>();
        foreach (var path in Directory.EnumerateFiles(nscRoot, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase)).Order())
        {
            try
            {
                var r = ZemaxNonSequentialReader.Read(path);
                audit.Add(new { file = Path.GetRelativePath(nscRoot, path), mode = r.Mode.ToString(), r.CanApply,
                    objects = r.Objects.Count, mapped = r.Objects.Count(o => o.MappedObject is not null),
                    bytesPreserved = File.ReadAllBytes(path).SequenceEqual(r.OriginalBytes()),
                    blocking = r.Diagnostics.Where(d => d.Blocking).Select(d => new { d.Code, d.ObjectNumber, d.Message }).ToArray() });
            }
            catch (Exception e) { audit.Add(new { file = Path.GetRelativePath(nscRoot, path), error = e.ToString() }); }
        }
        await File.WriteAllTextAsync(Path.Combine(output, "nsc-import-audit.json"), JsonSerializer.Serialize(audit, Json));
        Console.WriteLine($"AUDIT {audit.Count} originals");
        var examples = Path.Combine(repo, "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        using var profiles = JsonDocument.Parse(File.ReadAllText(Path.Combine(examples, "workspaces.json")));
        var images = new List<object>();
        foreach (var item in new[] { (Name: "Binocular_System", Height: "2.1213203"), (Name: "Beam Expander", Height: "0.1") })
        {
            Console.WriteLine("START " + item.Name);
            var timer = Stopwatch.StartNew();
            try
            {
                using var app = WorkbenchApplication.Create(userCatalogDirectory: Path.Combine(output, "isolated-catalog"),
                    lensLibraryDirectory: Path.Combine(repo, "src/OpticalSystemDesign.App/bin/Release/net10.0/LensLibrary"));
                var path = Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories).Single(p =>
                    Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(p) == item.Name);
                await app.Documents.OpenAsync(path);
                var profile = profiles.RootElement.EnumerateObject().Single(e => e.Name.Replace('\\', '/') == Path.GetRelativePath(examples, path).Replace('\\', '/'));
                var window = Windows(profile.Value.GetProperty("layout")).FirstOrDefault(w => w.GetProperty("kind").GetString() == "Image Simulation");
                var saved = window.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<Dictionary<string,string>>(window.GetProperty("settings").GetRawText());
                var settings = app.Analyses.MergeSettings("Image Simulation", saved);
                settings["SourceMode"] = "外部位图";
                settings["SourceFile"] = Path.Combine(examples, "Images/Demo picture -  640 x 480.bmp");
                settings["OutputFile"] = Path.Combine(output, item.Name + ".png");
                settings["PreviewReduction"] = "1";
                settings["FieldHeight"] = item.Height;
                settings["WavelengthNumber"] = "RGB";
                settings["RelativeIllumination"] = "true";
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Image Simulation", settings), cts.Token);
                if (!File.Exists(settings["OutputFile"])) throw new InvalidOperationException($"No exported image: {result.View.Outcome}, {result.View.OutcomeReason}");
                var native = Path.Combine(repo, "validation/rechecks/2026-11-29/full-resolution-image/native", item.Name, "photo-on.png");
                using var a = SKBitmap.Decode(settings["OutputFile"]);
                using var b = SKBitmap.Decode(native);
                if (a.Width != 640 || a.Height != 480 || b.Width != 640 || b.Height != 480) throw new InvalidOperationException("Unexpected full-frame size");
                long sum = 0, right = 0; int maximum = 0; var peaks = new List<object>();
                using var diff = new SKBitmap(a.Width, a.Height);
                for (var y = 0; y < a.Height; y++) for (var x = 0; x < a.Width; x++)
                {
                    var ac = a.GetPixel(x,y); var bc = b.GetPixel(x,y);
                    var av = new[] { ac.Red, ac.Green, ac.Blue }; var bv = new[] { bc.Red, bc.Green, bc.Blue };
                    var d = new int[3];
                    for (var c = 0; c < 3; c++)
                    {
                        d[c] = Math.Abs(av[c]-bv[c]); sum += d[c]; if (x >= a.Width-16) right += d[c];
                        if (d[c] > maximum) { maximum = d[c]; peaks.Clear(); }
                        if (d[c] == maximum && peaks.Count < 100) peaks.Add(new { x, y, channel = "RGB"[c].ToString(), actual = av[c], reference = bv[c] });
                    }
                    diff.SetPixel(x,y,new SKColor((byte)d[0],(byte)d[1],(byte)d[2]));
                }
                using (var encoded = diff.Encode(SKEncodedImageFormat.Png, 100))
                using (var file = File.Create(Path.Combine(output, item.Name + "-difference.png"))) encoded.SaveTo(file);
                images.Add(new { item.Name, seconds = timer.Elapsed.TotalSeconds, outcome = result.View.Outcome.ToString(),
                    result.View.OutcomeReason, a.Width, a.Height, maximum, mae = sum / (3d*a.Width*a.Height),
                    right16Mae = right / (3d*16*a.Height), peaks, settings,
                    referenceSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(native))) });
            }
            catch (Exception e) { images.Add(new { item.Name, seconds=timer.Elapsed.TotalSeconds, error=e.ToString() }); }
            await File.WriteAllTextAsync(Path.Combine(output, "image-comparison.json"), JsonSerializer.Serialize(images, Json));
            Console.WriteLine("DONE " + item.Name);
        }
    }
    private static IEnumerable<JsonElement> Windows(JsonElement pane)
    {
        if(pane.TryGetProperty("windows", out var ws)) foreach(var w in ws.EnumerateArray()) yield return w;
        if(pane.TryGetProperty("children", out var cs)) foreach(var c in cs.EnumerateArray()) foreach(var w in Windows(c)) yield return w;
    }
}

