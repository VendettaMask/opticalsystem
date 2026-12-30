using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args[1] == "field-demo")
{
    var source = MicroOpticsExamples.Structures().Single(x => x.Id == "silica-grating").Scene;
    var model = source with
    {
        Solver = NanoSolver.Fdtd, TimeWindowFs = 150, BlochBand = new(600, 600, false),
        FieldMonitor = new(NanoFieldPlane.YZ, 0, NanoFieldComponent.Hy, 600) { Probe = new(0, 0, 120) }
    };
    var directory = AppContext.BaseDirectory;
    string path = Path.Combine(directory, "silica-field.micro.json");
    await NanoSceneFile.SaveAsync(path, model);
    var reopened = await NanoSceneFile.LoadAsync(path);
    var data = NanoSpectrumSolver.Calculate(reopened);
    foreach (var table in Enum.GetValues<NanoFdtdTable>())
        await NanoFdtdCsv.ExportAsync(Path.Combine(directory, $"fdtd-{table.ToString().ToLowerInvariant()}.csv"), table, data);
    Console.WriteLine(directory);
    return;
}
if (args[1] == "glancing-spectrum")
{
    await NanoFdtd.CheckGlancingSpectrum();
    return;
}
if (args[1] == "glancing-mesh")
{
    NanoFdtd.CheckGlancingMesh();
    return;
}
if (args[1] == "long")
{
    NanoFdtd.NativeGrazing(args[0], 100, new(1000, 1e-60));
    return;
}
if (args[1] == "pulse")
{
    NanoFdtd.NativeGrazing(args[0], 15);
    return;
}
if (args[1] == "width")
{
    NanoFdtd.NativeRidge(args[0], custom: true);
    return;
}
if (args[1] is "bandwidth" or "combined" or "attenuation")
{
    NanoFdtd.CheckBandwidth(args[1]);
    return;
}
if (args[1] == "material")
{
    NanoFdtd.NativeMaterial(args[0]);
    return;
}
if (args[1] == "trace")
{
    NanoFdtd.NativeTraces(args[0]);
    return;
}
if (args[1] == "grazing")
{
    NanoFdtd.NativeGrazing(args[0]);
    return;
}
if (args[1] == "ridge")
{
    NanoFdtd.NativeRidge(args[0]);
    return;
}
if (args[1] == "phasor")
{
    NanoFdtd.NativePhasors(args[0]);
    return;
}
if (args[1] == "fields")
{
    NanoFdtd.NativeFields(args[0]);
    return;
}
if (args[1] == "native")
{
    NanoFdtd.NativePlates(args[0]);
    return;
}
if (args[1] == "glancing")
{
    NanoFdtd.CheckGlancing();
    return;
}
if (args[1] == "grating")
{
    NanoFdtd.CheckGrating();
    return;
}
if (args[1] == "oblique")
{
    NanoFdtd.CompareOblique(args[0], args[2..]);
    return;
}
if (args[1] is "normal" or "plane")
{
    var inputs = File.ReadLines(args[0]).Skip(1).Select(line => line.Split(','))
        .Where(r => r[0] == "pillars" && r[1] == "Meep-fine" && r[9] == "compared").ToArray();
    if (!inputs.Select(r => int.Parse(r[2])).SequenceEqual(Enumerable.Range(9, 7).Select(i => i * 50)))
        throw new InvalidDataException("Missing gridded normal incidence reference.");
    // The fine .ctl cell has the substrate at -.315 um, the source at
    // +.76 um and the front port at +.53 um. Match physical coordinates.
    var scene = NanoScene.Example with { Solver = NanoSolver.Fdtd, SourceZ = 1075, MonitorZ = 845 };
    if (args[1] == "plane")
    {
        NanoFdtd.CompareNormalFlux(scene, inputs);
        return;
    }
    var data = NanoSpectrumSolver.Calculate(scene);
    Console.WriteLine("nm,reference_T,reference_R,T,R,err_T,err_R,resolved");
    foreach (var r in inputs)
    {
        var sample = data.Single(s => s.Wavelength == int.Parse(r[2]));
        double dt = sample.Transmission - double.Parse(r[5]), dr = sample.Reflection - double.Parse(r[6]);
        Console.WriteLine($"{r[2]},{r[5]},{r[6]},{sample.Transmission:R},{sample.Reflection:R},{dt:R},{dr:R},{sample.Resolved}");
        if (!sample.Resolved || !double.IsFinite(dt + dr))
            throw new InvalidDataException("Unresolved pulse at " + r[2]);
    }
    return;
}
var rows = File.ReadLines(args[0]).Skip(1).Select(line => line.Split(','))
    .Where(r => r[0] == "50580702328" && r[1] == "95" && r[2] == "568" && r[3] == "50");
Console.WriteLine("pol,until_um,air_front,air_back,err_air_front,err_air_back,T,R,err_T,err_R,zero_T,zero_R");
foreach (var pol in new[] { "p", "s" })
{
    var series = rows.Where(r => r[4] == pol).ToArray();
    int count = pol == "p" ? 2 : 6;
    if (!series.Select(r => int.Parse(r[5])).SequenceEqual(Enumerable.Range(1, count).Select(n => n * 170)))
        throw new InvalidDataException("Incomplete Meep reference series for " + pol);
    NanoFdtd.Compare(pol == "s", series, bool.Parse(args[1]));
}

namespace OpticalSystemDesign.MicroOptics
{
    internal sealed partial class NanoFdtd
    {
        internal static void Compare(bool s, string[][] rows, bool airOnly) => BlochYee.Compare(s, rows, airOnly);

        private sealed partial class BlochYee
        {
            internal static void Compare(bool s, string[][] rows, bool airOnly)
            {
                // meep-r95-w568-d50-{p,s}.ctl. z decreases with k, starting at 1.4 um.
                const int nm = 568;
                var cell = new NanoUnitCell(NanoScene.Example with
                {
                    Solver = NanoSolver.Fdtd, BlochBand = new(nm, nm), AutoMesh = false,
                    IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
                    MeshStep = 20, SourceZ = 1070, MonitorZ = 852.5
                });
                var steps = rows.Select(r => int.Parse(r[5]) * 125).ToArray();
                var grid = new Grid(new(20, 20, 20, 20, steps[0]), 15, 15, 141, 31, 42, 108,
                    24, 85, 100, 8, [(0, 0)]) { SourceFraction = .5, FrontFraction = .375, BackFraction = .125 };
                var ray = cell.Scene.Incident;
                IEnumerable<BlochPorts> Simulate(BlochYee solver, int[] times) =>
                    solver.Run(ray, s, 90, [new(0, 0, ray)], times, null, default).Select(p => p[0]);
                var input = Simulate(new BlochYee(cell, grid, nm, true, s, default), [56 * 125]).Single();
                double front = -.3 * .3 * input.Front.Flux, back = -.3 * .3 * input.Back.Flux;
                if (!double.IsFinite(front) || !double.IsFinite(back) || front >= 0 || back >= 0)
                    throw new InvalidDataException("Invalid empty-cell flux.");
                string prefix = $"{front:R},{back:R},{front - double.Parse(rows[0][8]):R},{back - double.Parse(rows[0][9]):R}";
                // Double-precision consistency guard, as in micro-yee.
                const double tolerance = 1e-10;
                if (Math.Abs(front - double.Parse(rows[0][8])) > tolerance ||
                    Math.Abs(back - double.Parse(rows[0][9])) > tolerance)
                    throw new InvalidDataException($"Empty-cell mismatch {prefix}");
                if (airOnly)
                {
                    Console.WriteLine($"{rows[0][4]},56,{prefix},,,,,,");
                    return;
                }
                var solver = new BlochYee(cell, grid, nm, false, s, default);
                foreach (var (field, r) in Simulate(solver, steps).Zip(rows))
                {
                    double t = -solver.PlaneFlux(false, ray, default) / back;
                    double refl = solver.PlaneFlux(true, ray, input.Front) / front;
                    double zeroT = field.Back.Flux / input.Back.Flux;
                    double zeroR = -(field.Front - input.Front).Flux / input.Front.Flux;
                    if (!double.IsFinite(t) || !double.IsFinite(refl))
                        throw new InvalidDataException("Invalid specimen flux.");
                    Console.WriteLine($"{r[4]},{r[5]},{prefix},{t:R},{refl:R},{t - double.Parse(r[6]):R},{refl - double.Parse(r[7]):R},{zeroT:R},{zeroR:R}");
                    // The Scheme input saves the reference DFT through
                    // create_data(single_precision=true) before load-minus-flux.
                    // Keep the in-memory calculation in double precision.
                    double expectedR = double.Parse(r[7]);
                    double spacing = MathF.BitIncrement((float)expectedR) - (float)expectedR;
                    if (Math.Abs(t - double.Parse(r[6])) > tolerance || Math.Abs(refl - expectedR) > spacing)
                        throw new InvalidDataException($"Plane flux mismatch for {r[4]} at {r[5]} um/c.");
                }
            }
        }
    }
}
