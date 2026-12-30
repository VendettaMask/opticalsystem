using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string[][] Rows(string file) => File.ReadLines(Path.Combine(args[0], file)).Skip(1).Select(line => line.Split(',')).ToArray();
var phasors = Rows("phasors.csv");
Console.WriteLine("model,step,x_um,y_um,z_um,component,native,computed,absolute_error");
foreach (var group in Rows("probes.csv").GroupBy(x => x[0]))
{
    var name = group.Key;
    var axis = name == "air" ? NanoFieldComponent.Ex : name == "array" ? NanoFieldComponent.Ez : NanoFieldComponent.Ey;
    if (args.Length > 1 && args[1] == "magnetic")
        axis = name == "air" ? NanoFieldComponent.Hx : name == "array" ? NanoFieldComponent.Hz : NanoFieldComponent.Hy;
    int n = name == "grid" ? 3 : 2;
    var scene = NanoScene.Example with
    {
        Name = $"FDTD {name} {axis}",
        Structures = name == "air" ? [] : [NanoStructure.Pillars with
        {
            Material = NanoMaterial.Silica, Radius = n == 3 ? 21 : 26, Height = 46, Z = 23,
            PitchX = n == 3 ? 54 : 74, PitchY = n == 3 ? 53 : 70, CountX = n, CountY = n
        }],
        BaseX = n == 3 ? 174 : 138, BaseY = 158, Thickness = 70, Solver = NanoSolver.Fdtd,
        MeshStep = 20, AutoMesh = false, GaussianWidthFs = .5, TimeWindowFs = 100,
        Finite = new(400, 360, 440, name != "air", new(axis, 7, -14, 73)),
        Pml = name == "air" ? new(80) : new(80, 1e-10, 1.6),
        FieldMonitor = new(NanoFieldPlane.XY, 20, NanoFieldComponent.Hy, 600)
        {
            Probe = new(40, 40, 20, 5)
        }
    };
    string path = Path.Combine(AppContext.BaseDirectory, name + ".micro.json");
    await NanoSceneFile.SaveAsync(path, scene);
    scene = await NanoSceneFile.LoadAsync(path);
    var probes = group.ToLookup(x => int.Parse(x[1]));
    var result = NanoFdtd.RunFinite(scene, null, default, null, (step, read) =>
    {
        foreach (var row in probes[step])
        {
            double X(int j) => double.Parse(row[j]) * 1000;
            foreach (var c in Enum.GetValues<NanoFieldComponent>())
            {
                double a = double.Parse(row[(int)c + 5]), b = read(c, X(2), X(3), X(4));
                Console.WriteLine($"{name},{step},{row[2]},{row[3]},{row[4]},{c},{a:R},{b:R},{Math.Abs(a-b):R}");
                if (!(Math.Abs(a-b) <= 2e-12)) throw new InvalidDataException($"Probe mismatch {name} {c} {step}");
            }
        }
    });
    var r = phasors.Single(t => t[0] == name);
    if (result.Step != int.Parse(r[1])) throw new InvalidDataException("Step mismatch.");
    var f = result.Values[(result.Height / 2 + 2) * result.Width + result.Width / 2 + 2];
    var reference = new Complex(double.Parse(r[2]), double.Parse(r[3]));
    Console.WriteLine($"{name},{result.Step},0.04,0.04,0.02,Hy_Re,{reference.Real:R},{f.Real:R},{Math.Abs(reference.Real-f.Real):R}");
    Console.WriteLine($"{name},{result.Step},0.04,0.04,0.02,Hy_Im,{reference.Imaginary:R},{f.Imaginary:R},{Math.Abs(reference.Imaginary-f.Imaginary):R}");
    if (!(Complex.Abs(reference - f) <= 1e-13)) throw new InvalidDataException($"Phasor mismatch {name}");
}
