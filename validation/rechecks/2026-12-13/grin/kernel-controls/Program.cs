using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

var folder = Path.GetFullPath(args.Single());
AssemblyLoadContext.Default.Resolving += (context, name) =>
    File.Exists(Path.Combine(folder, name.Name + ".dll"))
    ? context.LoadFromAssemblyPath(Path.Combine(folder, name.Name + ".dll")) : null;
Run();

[MethodImpl(MethodImplOptions.NoInlining)]
static void Run()
{
    var core = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(GridGradientIndexProfile).Assembly.Location)));
    var random = new Random(4009);
    var coefficients = new double[9 * 8 * 7 * 11];
    for (var i = 0; i < coefficients.Length; i += 11)
    {
        coefficients[i] = 1.4 + random.NextDouble() * .002;
        coefficients[i + 2] = .02 + random.NextDouble() * .001;
    }
    GridGradientIndexProfile CreateGrid() =>
        new(9, 8, 7, new(-.459, -.421, 0), new(.119, .131, .15), coefficients);
    var original = CreateGrid();
    for (var i = 0; i < coefficients.Length; i += 11) coefficients[i] += .024;
    ISpatialRefractiveIndex[] profiles = [
        new Gradient1IndexProfile(1.55, .003, .01),
        new Gradient2IndexProfile(2.25, .02, .001),
        new Gradient3IndexProfile(1.55, .003, .0001, .0003, .035, .002, .00001),
        new Gradient4IndexProfile(1.55, .01, .03, .02, .006, .004, .005),
        original, CreateGrid()
    ];
    foreach (var profile in profiles)
    {
        var results = new List<GradientIndexTraceResult>();
        foreach (var wave in new[] { 470d, 505, 531, 612, 660, 470 })
        foreach (var direction in new[] { -1, 1 })
        foreach (var radius in new[] { -30d, 55d })
        {
            var start = direction < 0 ? .85 : .05;
            var end = direction < 0 ? .05 : .85;
            var ray = GradientIndexRayIntegrator.TraceToSurface(profile, CoordinateSystem.Global,
                new(direction * .072, .049, start), new(.042, -.03, direction), wave,
                new StandardGeometry(radius), new CoordinateSystem(new(0, 0, end)),
                2, new(MaximumStep: .2, RetainPath: true));
            if (ray.Termination != GradientIndexTermination.SurfaceReached) throw new InvalidOperationException();
            results.Add(ray);
        }
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(results)));
        Console.WriteLine(JsonSerializer.Serialize(new { core, profile = profile.GetType().Name,
            rays = results.Count, attempts = results.Sum(r => r.IntegrationAttempts),
            evaluations = results.Sum(r => r.DifferentialEvaluations),
            points = results.Sum(r => r.Path.Count), hash }));
    }
}
