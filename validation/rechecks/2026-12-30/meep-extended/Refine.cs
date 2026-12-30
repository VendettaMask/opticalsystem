// Use the saved prism project. Refine the mesh without changing the device,
// illumination, time window or PML. The second cut is below the prism.
using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var output = Path.GetFullPath(Path.Combine(args[0], "../../../../artifacts/meep-device"));
Directory.CreateDirectory(output);
var scene = await NanoSceneFile.LoadAsync(Path.Combine(args[0], "device.micro.json"));
var monitor = scene.FieldMonitor!;
Console.WriteLine("z_nm,coarse_steps,fine_steps,points,difference,relative,passed");
foreach (int z in new[] { 9, -55 })
{
    var input = scene with
    {
        MeshStep = 10,
        FieldMonitor = monitor with { OffsetNm = z, Probe = monitor.Probe! with { ZNm = z } }
    };
    var prefix = Path.Combine(output, $"dense-{z}");
    await NanoSceneFile.SaveAsync(prefix + ".micro.json", input);
    var plan = NanoFiniteSolver.Plan(input);
    var field = NanoFiniteSolver.Calculate(input);
    var review = field.FieldMesh!;
    Console.WriteLine($"{z},{plan.Mesh.Steps},{field.Step},{field.Values.Count},{review.Difference:R},{review.RelativeDifference:R},{review.Passed}");
    await NanoFdtdCsv.ExportAsync(prefix + ".csv", NanoFdtdTable.Field, field);
}
