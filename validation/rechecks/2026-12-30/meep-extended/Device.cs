// Reproduce device.ctl with the actual finite-domain API. Export the complex
// maps and independent step samples before reading any Meep results.
using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var output = Path.GetFullPath(Path.Combine(args[0], "../../../../artifacts/meep-device"));
Directory.CreateDirectory(output);
var sample = MicroOpticsExamples.FiniteBoolean().Scene;
var monitor = sample.FieldMonitor!;
Console.WriteLine("model,res,step,index,Ex,Ey,Ez,Hx,Hy,Hz");
foreach (var (model,res) in new[] { (0,50), (1,50), (2,50), (0,100) })
{
    var scene = sample with
    {
        Structures = model == 0 ? sample.Structures : [],
        MeshStep = 1000d / res,
        Finite = sample.Finite! with
        {
            VerifyMesh = false,
            Dipole = sample.Finite.Dipole with { Axis = model == 0 ? NanoFieldComponent.Ex : NanoFieldComponent.Hy },
            Source = model switch { 0 => sample.Finite.Source, 1 => new(33,0,0,1.25,8,.2), _ => new(67,25,15,1.25) }
        }
    };
    var path = Path.Combine(output,$"{model}-{res}.micro.json");
    await NanoSceneFile.SaveAsync(path,scene);
    scene = await NanoSceneFile.LoadAsync(path);
    var map = NanoFdtd.RunFinite(scene,null,default,null,(step,read) =>
    {
        if (step is not (60 or 140 or 220 or 450)) return;
        for (int i = 0; i < 25; i++)
        {
            var (x,y,z) = monitor.Point(i % 5 * 15 - 30, i / 5 * 20 - 40);
            var values = Enum.GetValues<NanoFieldComponent>().Select(c => read(c,x,y,z).ToString("R"));
            Console.WriteLine($"{model},{res},{step},{i},"+string.Join(',',values));
        }
    });
    if (model == 0 && res == 50)
    {
        var pair = scene with { Finite = scene.Finite! with { VerifyMesh = true } };
        await NanoSceneFile.SaveAsync(Path.Combine(output,"pair.micro.json"),pair);
        var result = NanoFiniteSolver.Calculate(pair);
        if (!result.FieldMesh!.CoarseValues.SequenceEqual(map.Values)) throw new InvalidDataException();
        await NanoFdtdCsv.ExportAsync(Path.Combine(output,"pair.csv"),NanoFdtdTable.Field,result);
    }
    await NanoFdtdCsv.ExportAsync(Path.Combine(output,$"{model}-{res}.csv"),NanoFdtdTable.Field,map);
}
