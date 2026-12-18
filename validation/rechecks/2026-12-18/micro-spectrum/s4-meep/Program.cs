using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2) throw new ArgumentException("WaveCheck <product|inputs|fine|compare|controls|accuracy|angles-...> <scratch>");
Directory.CreateDirectory(args[1]);
Directory.SetCurrentDirectory(args[1]);
var models = MicroOpticsExamples.Structures();
if (args[0].StartsWith("angles-", StringComparison.Ordinal))
{
    ObliqueCheck.Run(models, args[0][7..]);
    return;
}
if (args[0] == "accuracy")
{
    AccuracyCheck.Run(models);
    return;
}
// Preserve the original resolution in the historical input and control modes.
models = models.Select(m => m with { Scene = m.Scene with
    { AutoMesh = false, FourierOrder = Math.Min(5, m.Scene.FourierOrder) } }).ToArray();
switch (args[0])
{
    case "compare":
    case "controls":
        Compare.Run(models, args[0] == "controls");
        break;
    case "inputs":
        foreach (var model in models) ReferenceInputs.Write(model);
        break;
    case "fine":
        Parallel.ForEach(models.Where(m => m.Id is "pillars" or "disks"), model =>
        {
            var data = NanoSpectrumSolver.Calculate(model.Scene with { MeshStep = 10 }, NanoSolver.Fdtd);
            File.WriteAllLines($"{model.Id}-fine-Fdtd.csv", data.Select(p =>
                $"{p.Wavelength},{p.Transmission:R},{p.Reflection:R},{p.Resolved}"));
            Console.WriteLine($"{model.Id} 10 nm {data.Count(p => p.Resolved)}/{data.Length}");
        });
        break;
    case "product":
        Parallel.ForEach(models.OrderByDescending(m => m.Id == "rectangles"),
            new ParallelOptions { MaxDegreeOfParallelism = 3 }, model =>
        {
            foreach (var method in new[] { NanoSolver.Rcwa, NanoSolver.Fdtd })
            {
                var data = NanoSpectrumSolver.Calculate(model.Scene, method, model.Scene.FourierOrder);
                File.WriteAllLines($"{model.Id}-{method}.csv", data.Select(p =>
                    $"{p.Wavelength},{p.Transmission:R},{p.Reflection:R},{p.Resolved}"));
                Console.WriteLine($"{model.Id} {method} {data.Count(p => p.Resolved)}/{data.Length}");
            }
        });
        break;
    default: throw new ArgumentException("Unknown mode");
}
