using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var work = Path.GetFullPath(Path.Combine(args[0], "../../../../artifacts/meep-adv-replay"));
var scene = MicroOpticsExamples.FiniteRadiation().Scene;
var data = NanoFiniteSolver.Calculate(scene);
var file = Path.Combine(work, "radiation.micro.json");
await NanoSceneFile.SaveProjectAsync(file, new(scene, [], data));
var r = (await NanoSceneFile.LoadProjectAsync(file)).FiniteField!.Radiation!;
double[] Pair(Complex x) => [x.Real, x.Imaginary];
using var csv = new StreamWriter(Path.Combine(work, "managed.csv"));
void Row(string name, params double[] numbers)
{
    var line = name + "," + string.Join(",", numbers.Select(x => x.ToString("R")));
    csv.WriteLine(line);
    Console.WriteLine(line);
}
Row("steps", data.Step);
Row("surface", r.Flux,r.ForceX,r.ForceY,r.ForceZ);
Row("density", [r.Ldos!.Value,..Pair(r.F),..Pair(r.J)]);
Row("radiation", r.FarField.SelectMany(Pair).ToArray());
var signal = Enumerable.Range(0, 4000).Select(i =>
    .7 * Complex.Exp(new Complex(-.031, -2 * Math.PI * 1.63) * (i * .008)) +
    new Complex(.24,-.03) * Complex.Exp(new Complex(-.062, -2 * Math.PI * 1.78) * (i * .008))).ToArray();
foreach (var m in NanoHarminv.Analyze(signal, .008, 1.5, 1.9))
    Row("mode", m.Frequency, m.ImaginaryFrequency, m.Q, m.Amplitude.Real, m.Amplitude.Imaginary, m.Error);
await NanoFdtdCsv.ExportAsync(Path.Combine(work, "radiation.csv"), NanoFdtdTable.Diagnostics, data);
var nonlinear = scene with
{
    Finite = scene.Finite! with
    {
        Radiation = new(NanoFieldPlane.XZ, 3,77,-4,95,90,600,250,1350,-123),
        Nonlinearity = new(NanoMaterial.Silica,2e-5,7e-9,1e-5,4e-9)
    }
};
var non = NanoFiniteSolver.Calculate(nonlinear);
var q = non.Radiation!;
Row("nsteps", non.Step);
Row("nsurface", q.Flux,q.ForceX,q.ForceY,q.ForceZ);
Row("ndensity", [q.Ldos!.Value,..Pair(q.F),..Pair(q.J)]);
Row("nradiation", q.FarField.SelectMany(Pair).ToArray());
await NanoSceneFile.SaveProjectAsync(Path.Combine(work, "nonlinear.micro.json"), new(nonlinear, [], non));
await NanoFdtdCsv.ExportAsync(Path.Combine(work, "nonlinear.csv"), NanoFdtdTable.Diagnostics, non);

var cwScene = MicroOpticsExamples.FiniteCw().Scene;
var cw = NanoFiniteSolver.Calculate(cwScene);
Console.Error.WriteLine(cw.ContinuousWave);
foreach (var map in cw.AllFields())
    Row("cw", new[] { (1,3), (3,3), (4,2) }.SelectMany(p => Pair(map.Values[p.Item1 + p.Item2 * map.Width])).ToArray());
await NanoSceneFile.SaveProjectAsync(Path.Combine(work, "cw.micro.json"), new(cwScene, [], cw));
await NanoFdtdCsv.ExportAsync(Path.Combine(work, "cw.csv"), NanoFdtdTable.Field, cw);
var modalScene = MicroOpticsExamples.FiniteModes().Scene;
var modal = NanoFiniteSolver.Calculate(modalScene);
var mr = modal.Radiation!;
Row("msteps", modal.Step);
Row("msurface", mr.Flux, mr.ForceX, mr.ForceY, mr.ForceZ);
Row("mradiation", mr.FarField.SelectMany(Pair).ToArray());
foreach (var mode in mr.Modes!)
    Row("coefficient", [..Pair(mode.Forward), ..Pair(mode.Backward), mode.GroupVelocity]);
await NanoSceneFile.SaveProjectAsync(Path.Combine(work, "modes.micro.json"), new(modalScene, [], modal));
await NanoFdtdCsv.ExportAsync(Path.Combine(work, "modes.csv"), NanoFdtdTable.Diagnostics, modal);
