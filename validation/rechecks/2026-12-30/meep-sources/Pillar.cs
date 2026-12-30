// Same broadband run as ../micro-meep/NormalFlux.cs. Only the observers differ.
using System.Globalization;
using System.IO.Compression;
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string FileIn(string name) => Path.Combine(args[0], name);
        var rows = File.ReadLines(FileIn("dft.csv")).Skip(1)
            .Select(line => line.Split(',').Select(s => double.Parse(s)).ToArray()).ToArray();
        if (!rows.Select(row => row[0]).SequenceEqual(Enumerable.Range(9, 7).Select(i => i * 50d)))
            throw new InvalidDataException("Expected seven frequency samples.");

        // Physical point (0.04,0.02,-0.015) um in the original cell, z=0 at the
        // substrate top (-0.315 um) in the product scene.
        var probe = new NanoTimeProbe(40, 20, 300);
        var monitor = new NanoFieldMonitor(NanoFieldPlane.XY, 300, NanoFieldComponent.Ex, 600) { Probe = probe };
        var scene = NanoScene.Example with { Solver = NanoSolver.Fdtd, SourceZ = 1075, MonitorZ = 845, FieldMonitor = monitor };
        var cell = new NanoUnitCell(scene);
        var grid = Plan(cell);
        var solver = new NanoFdtd(cell, grid, false, default, monitor);
        // Observe all frequencies on the same time steps. Read only fields from
        // these recorders, never the material chart of another wavelength.
        var recorders = (from row in rows
                         from c in new[] { NanoFieldComponent.Ex, NanoFieldComponent.Hy }
                         select solver.RealRecorder(cell, grid, monitor with
                         {
                             Component = c, WavelengthNm = row[0], Probe = row[0] == 600 ? probe : null
                         }, null, default)).ToArray();
        solver.Propagate(false, null, default, step =>
        {
            foreach (var recorder in recorders) recorder.Record(step);
        });
        var slices = recorders.Select(r => r.Slice()).ToArray();
        int n = slices[0].Step;
        var ex = slices[6].Trace!;
        var hy = slices[7].Trace!;
        if (ex.Samples.Count != n + 1 || hy.Samples.Count != n + 1 || ex.Shift != 0 || hy.Shift != .5)
            throw new InvalidDataException("Unexpected trace or time shift.");
        using var file = File.OpenRead(FileIn("trace.csv.gz"));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var trace = new StreamReader(gzip);
        if (trace.ReadLine() != "step,Ex,Hy") throw new InvalidDataException("Unexpected trace header.");
        double[] worst = [0, 0];
        for (int step = 0; step <= n; step++)
        {
            var row = trace.ReadLine()?.Split(',');
            if (row?.Length != 3 || int.Parse(row[0]) != step) throw new InvalidDataException($"Missing step {step}.");
            worst[0] = Math.Max(worst[0], Complex.Abs(ex.Samples[step] - double.Parse(row[1])));
            worst[1] = Math.Max(worst[1], Complex.Abs(hy.Samples[step] - double.Parse(row[2])));
        }
        if (trace.ReadLine() != null) throw new InvalidDataException("More Meep samples than product steps.");
        Console.WriteLine("nm,component,samples,max_trace_error,native_re,native_im,product_re,product_im,complex_error,phase_error_rad");
        for (int i = 0; i < slices.Length; i++)
        {
            var field = slices[i];
            int x = (int)Math.Round((probe.XNm - field.LeftNm) / field.DuNm);
            int y = (int)Math.Round((probe.YNm - field.BottomNm) / field.DvNm);
            if (field.LeftNm + x * field.DuNm != probe.XNm || field.BottomNm + y * field.DvNm != probe.YNm)
                throw new InvalidDataException("Probe must coincide with a field pixel.");
            var f = field.Values[y * field.Width + x];
            var row = rows[i / 2];
            int k = 1 + 2 * (i % 2);
            var reference = new Complex(row[k], row[k + 1]);
            if (reference == Complex.Zero || f == Complex.Zero) throw new InvalidDataException("Undefined phase.");
            double delta = Complex.Abs(f - reference);
            double phase = Math.Abs((f * Complex.Conjugate(reference)).Phase);
            Console.WriteLine($"{row[0]},{field.Monitor.Component},{n+1},{worst[i%2]:R},{reference.Real:R},{reference.Imaginary:R},{f.Real:R},{f.Imaginary:R},{delta:R},{phase:R}");
            if (!(worst[i % 2] <= 2e-12 && delta <= 1e-13 && double.IsFinite(phase)))
                throw new InvalidDataException($"Field mismatch at {row[0]} nm, {field.Monitor.Component}.");
        }
    }
}
