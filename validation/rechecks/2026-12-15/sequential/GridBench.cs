using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

internal static class GridBench
{
    internal static void Run(string root)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(GridGradientIndexProfile).Assembly.Location)));
        var values = File.ReadLines(Path.Combine(root, "src/OpticalSystemDesign.Core/Materials/Data/sample-grid-gradient.ggd"))
            .Skip(1).SelectMany(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(3))
            .Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        var target = new CoordinateSystem(new(0, 0, 3.8));
        var plane = new PlaneGeometry();
        var options = new GradientIndexIntegrationOptions(MaximumStep: 1, RetainPath: false);
        foreach (var waves in new[] { 1, 8 })
        {
            var profile = new GridGradientIndexProfile(21, 21, 21, new(-.5, -.5, 0), new(.05, .05, .19), values);
            var results = new GradientIndexTraceResult[waves == 1 ? 484 : 64];
            for (var iteration = 0; iteration < 10; iteration++)
            {
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                var timer = Stopwatch.StartNew();
                for (var i = 0; i < results.Length; i++)
                {
                    var x = (i % 22 - 10.5) * .013;
                    var y = (i / 22 - 10.5) * .013;
                    var wave = waves == 1 ? 550 : 420 + i % waves * 40;
                    results[i] = GradientIndexRayIntegrator.TraceToSurface(profile, CoordinateSystem.Global,
                        new(x, y, 0), new(x * .7, y * .7, 1), wave, plane, target, 100000, options);
                }
                var ms = timer.Elapsed.TotalMilliseconds;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                if (results.Any(t => t.Termination != GradientIndexTermination.SurfaceReached))
                    throw new InvalidDataException("Ray missed its target surface");
                Console.WriteLine(JsonSerializer.Serialize(new { hash, waves, iteration, rays = results.Length, ms, allocated,
                    evals = results.Sum(t => t.DifferentialEvaluations),
                    paths = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(results))) }));
            }
        }
    }
}
