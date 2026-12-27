using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int nm = int.Parse(args[0]);
int n = int.Parse(args[1]);
var scene = NanoScene.Example with
{
    IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
    Structures = [NanoStructure.Pillars with { Radius = nm == 568 ? 95 : 90 }],
    Precision = new(nm, nm, .25, n) { CircularNormals = true }
};
// Run the application's complete three-order and same-order control path.
var sample = NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa, progress: new ProgressLog()).Single();
var review = sample.OrderReview!;
void Print(string form, int order, NanoSpectrumSample raw)
{
    var p = raw.Polarized!;
    Console.WriteLine($"{nm},{n},{form},{order},{p.PT:R},{p.PR:R},{p.ST:R},{p.SR:R},{raw.Resolved}," +
        $"{review.PPowerChange:R},{review.SPowerChange:R},{review.DirectPowerChange:R},{review.PowerValid},{sample.Resolved}");
}
Print("nv", review.LowOrder, review.Low);
Print("nv", review.MiddleOrder, review.Middle);
Print("nv", review.HighOrder, review.High);
Print("ref", review.HighOrder, review.Direct!);

sealed class ProgressLog : IProgress<NanoProgress>
{
    public void Report(NanoProgress p) =>
        Console.Error.WriteLine($"{DateTime.Now:T} {p.Wavelength} nm ±{p.FourierOrder} {p.Completed}/{p.Total}");
}
