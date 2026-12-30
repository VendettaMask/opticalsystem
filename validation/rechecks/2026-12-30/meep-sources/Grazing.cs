// Full-band form of ../micro-meep/Oblique.cs::NativeGrazing and CheckPoints.
// Each pair is solved independently. There is no native data input in this program.
using System.Globalization;
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var scene = NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, TimeWindowFs = 100,
            IncidenceDegrees = 80, AzimuthDegrees = 145
        };
        var names = from point in new[] { "front", "plate" }
                    from c in Enum.GetValues<NanoFieldComponent>()
                    from part in new[] { "Re", "Im" }
                    select $"{point}_{c}_{part}";
        Console.WriteLine("nm,pol,air_steps,steps,air_front,air_back,T,R," + string.Join(',', names) + ",stable,issues");
        var results = new string[602];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            int nm = 450 + i / 2;
            bool s = (i & 1) != 0;
            var cell = new NanoUnitCell(scene);
            var grid = Plan(cell);
            var (a, b) = BlochYee.MeasureAir(cell, grid, nm, s);
            BlochYee.Solve(cell, grid, nm, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var w);
            var fields = BlochYee.EndSample(cell, grid, nm, s);
            results[i] = $"{nm},{(s ? 's' : 'p')},{grid.AirSteps},{w.Steps},{a:R},{b:R},{w.MonitorT:R},{w.MonitorR:R}," +
                string.Join(',', fields.Select(z => $"{z.Real:R},{z.Imaginary:R}")) +
                $",{w.Stable},{w.Issues.ToString().Replace(", ", "|")}";
        });
        foreach (var line in results) Console.WriteLine(line);
    }

    private sealed partial class BlochYee
    {
        internal static IEnumerable<Complex> EndSample(NanoUnitCell cell, Grid grid, int nm, bool s)
        {
            var field = new BlochYee(cell, grid, nm, false, s, default);
            var ray = cell.Scene.Incident;
            field.Run(ray, s, cell.Scene.AzimuthDegrees, [new(0, 0, ray)], [grid.Mesh.Steps], null, default).Single();
            // cell z = 0.535 and -0.470 um, with substrate top at -0.315 um.
            foreach (double z in new[] { 850d, -155d })
            foreach (var c in Enum.GetValues<NanoFieldComponent>())
                yield return field.PointReader(c, 0, 0, z, ray, nm)();
        }
    }
}
