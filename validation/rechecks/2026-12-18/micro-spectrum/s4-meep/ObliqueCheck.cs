using System.Diagnostics;
using OpticalSystemDesign.MicroOptics;

static partial class ObliqueCheck
{
    record Case(string Id, NanoScene Scene, string Group);

    static IEnumerable<Case> Cases(MicroOpticsExamples.Model[] models)
    {
        Case Preset(string id, int angle, int phi, string group, int step = 20, int fs = 200)
        {
            var scene = models.Single(m => m.Id == id).Scene with
            {
                IncidenceDegrees = angle, AzimuthDegrees = phi, AutoMesh = false,
                MeshStep = step, TimeWindowFs = fs
            };
            return new($"{id}-a{angle}-f{phi}-d{step}" + (fs == 200 ? "" : $"-t{fs}"), scene, group);
        }
        foreach (var m in models)
            yield return Preset(m.Id, 30, 90, m.Id switch {
                "plate" or "multilayer" => "film", "rectangles" => "rect",
                "pillars" => "post", "disks" => "disk", "square-posts" => "square", _ => "ridge" });
        yield return Preset("plate", 15, 0, "film");
        yield return Preset("plate", 45, 37, "film");
        yield return Preset("plate", 60, 0, "film");
        yield return Preset("silica-grating", -30, 90, "ridge");
        yield return Preset("nitride-grating", 25, 53, "ridge");
        yield return Preset("square-posts", 30, 37, "conical");
        yield return Preset("plate", 45, 37, "film", 10);
        yield return Preset("silica-grating", 30, 90, "fine", 10);
        yield return Preset("nitride-grating", 30, 90, "fine", 10);
        yield return Preset("step-grating", 30, 90, "fine", 10);
        foreach (string id in new[] { "silica-grating", "nitride-grating", "step-grating" })
            yield return Preset(id, 30, 90, "long", 20, 1200);
        yield return Preset("nitride-grating", 30, 90, "nitride", 10, 1200);
        yield return Preset("step-grating", 30, 90, "steps", 10, 1200);
    }

    public static void Run(MicroOpticsExamples.Model[] models, string mode)
    {
        if (mode == "planar") { WritePlanar(Cases(models)); return; }
        if (mode == "recheck") { CompareAngles(Cases(models).ToArray(), false, matched: true); return; }
        if (mode == "polarization") { CheckPolarizations(Cases(models).ToArray()); return; }
        if (mode is "compare" or "preview") { CompareAngles(Cases(models).ToArray(), mode == "preview"); return; }
        bool controls = mode.StartsWith("long-", StringComparison.Ordinal);
        if (controls) mode = mode[5..];
        var cases = Cases(models).Where(c => (c.Scene.TimeWindowFs > 200) == controls).ToArray();
        if (mode == "inputs") { WriteInputs(cases); return; }
        if (mode == "plan")
        {
            foreach (var c in cases)
            {
                try { Console.WriteLine($"{c.Id} {NanoSpectrumSolver.PlanMesh(c.Scene).Steps}"); }
                catch (InvalidDataException ex) { Console.WriteLine($"{c.Id} {ex.Message}"); }
            }
            return;
        }
        if (mode is "fdtd" or "rcwa")
        {
            var method = mode == "fdtd" ? NanoSolver.Fdtd : NanoSolver.Rcwa;
            Directory.CreateDirectory("product");
            Parallel.ForEach(cases.OrderByDescending(c => c.Group == "rect").ThenBy(c => c.Group == "fine"),
                new ParallelOptions { MaxDegreeOfParallelism = mode == "fdtd" ? 2 : 1 }, c =>
            {
                var file = $"product/{c.Id}-{mode}.csv";
                if (File.Exists(file) && File.ReadLines(file).Count() == NanoSpectrumSolver.Count) return;
                var timer = Stopwatch.StartNew();
                var data = NanoSpectrumSolver.Calculate(c.Scene, method);
                File.WriteAllLines(file, data.Select(s =>
                    $"{s.Wavelength},{s.Transmission:R},{s.Reflection:R},{s.Resolved}"));
                Console.WriteLine($"{c.Id} {mode} {data.Count(s => s.Resolved)}/301 {timer.Elapsed.TotalSeconds:F1}s");
            });
            return;
        }
        throw new ArgumentException(mode);
    }
}
