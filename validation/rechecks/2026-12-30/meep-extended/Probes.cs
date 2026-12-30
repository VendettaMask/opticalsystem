// Derived from ../meep-sources/Pillar.cs. All records share the same real-field run.
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        NanoTimeProbe[] points = [new(40,20,300), new(-30,50,120), new(70,-35,480), new(0,0,300)];
        var basic = new NanoFieldMonitor(NanoFieldPlane.XY, 300, NanoFieldComponent.Ex, 600);
        var scene = NanoScene.Example with { Solver = NanoSolver.Fdtd, SourceZ = 1075, MonitorZ = 845, FieldMonitor = basic };
        var cell = new NanoUnitCell(scene);
        var grid = Plan(cell);
        var s = new NanoFdtd(cell, grid, false, default, basic);
        double[][] fields = [s._ex, s._ey, s._ez, s._hx, s._hy, s._hz];
        var records = (from p in points
                       from c in Enum.GetValues<NanoFieldComponent>()
                       from nm in Enumerable.Range(9, 7).Select(i => 50 * i)
                       let m = basic with { OffsetNm = p.ZNm, Component = c, WavelengthNm = nm, Probe = nm == 600 ? p : null }
                       select new FieldRecorder(grid, m, nm, 0, (x,y,k) => k*s._plane+y*s._nx+x,
                           i => fields[(int)c][i], null, s._dielectric!, default,
                           new FieldGrid(1,1,p.XNm,p.YNm,10,10), scene.Incident, null)).ToArray();
        s.Propagate(false, null, default, step =>
        {
            foreach (var r in records) r.Record(step);
        });
        var slices = records.Select(r => r.Slice()).ToArray();
        string output = Path.Combine(args[0], "../../../../artifacts/meep-probes");
        Directory.CreateDirectory(output);
        using (var stream = new GZipStream(File.Create(Path.Combine(output, "product.csv.gz")), CompressionLevel.Fastest))
        using (var file = new StreamWriter(stream))
        {
            var traces = slices.Where(f => f.Trace != null).Select(f => f.Trace!).ToArray();
            if (traces.Length != 24 || traces.Any(t => t.Samples.Count != 40697)) throw new InvalidDataException();
            for (int i = 0; i <= 40696; i++)
                file.WriteLine(i + "," + string.Join(',', traces.Select(t => t.Samples[i].Real.ToString("R"))));
        }
        Console.WriteLine("id,nm,re,im");
        for (int i=0;i<slices.Length;i++)
        {
            var value = slices[i].Values.Single();
            Console.WriteLine($"{i/7},{slices[i].Monitor.WavelengthNm},{value.Real:R},{value.Imaginary:R}");
        }
    }
}
