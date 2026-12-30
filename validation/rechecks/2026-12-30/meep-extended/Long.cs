// Full-band form of ../micro-meep/Oblique.cs. Use the actual saved project.
using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var scene = await NanoSceneFile.LoadAsync(Path.Combine(args[0], "../micro-meep/plate-80.micro.json"));
var cell = new NanoUnitCell(scene);
var grid = NanoFdtd.Plan(cell);
Console.WriteLine("nm,pol,air_steps,steps,T,R,stable,issues");
var band = Enumerable.Range(450, 301).Select(i => (double)i).ToArray();
foreach (var sample in NanoFdtd.ScanBloch(cell, grid, null, band, null, default))
{
    var review = sample.OriginalSample().BlochReview!;
    foreach (var (pol, w) in new[] { ("p", review.P), ("s", review.S) })
        Console.WriteLine($"{sample.Wavelength},{pol},{grid.AirSteps},{w.Steps},{w.MonitorT:R},{w.MonitorR:R},{w.Stable},{w.Issues.ToString().Replace(", ", "|")}");
}
