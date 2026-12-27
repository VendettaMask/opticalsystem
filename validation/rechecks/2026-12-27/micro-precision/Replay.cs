using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var plate = NanoScene.Example with
{
    Structures = [], Solver = NanoSolver.Fdtd, AutoMesh = false, SubpixelInterfaces = true,
    Thickness = 100, SourceZ = 240, MonitorZ = 160, Margin = 80, TimeWindowFs = 100, MeshStep = 10
};
if (args[0] == "films")
{
    Console.WriteLine("material,nm,referenceT,referenceR,controlT,controlR,fixedT,fixedR,control_error,fixed_error,fixed_pass,autoT,autoR,auto_error,auto_pass,auto_fine_nm");
    foreach (var material in new[] { NanoMaterial.Silicon, NanoMaterial.Titania, NanoMaterial.Silica, NanoMaterial.SiliconNitride })
    foreach (int wave in new[] { 460, 550, 660, 740 })
    {
        var scene = plate with { BaseMaterial = material, Precision = new(wave, wave) };
        var n = Complex.Sqrt(NanoOpticalConstants.Permittivity(material, wave));
        var r = (1 - n) / (1 + n);
        var phase = Complex.Exp(2 * Math.PI * Complex.ImaginaryOne * n * scene.Thickness / wave);
        var denominator = 1 - r * r * phase * phase;
        var t0 = Math.Pow(((1 - r * r) * phase / denominator).Magnitude, 2);
        var r0 = Math.Pow((r * (1 - phase * phase) / denominator).Magnitude, 2);
        var exact = NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa).Single();
        double Error(NanoSpectrumSample p) => Math.Max(Math.Abs(p.Transmission - exact.Transmission), Math.Abs(p.Reflection - exact.Reflection));
        if (!exact.Resolved || Math.Max(Math.Abs(t0 - exact.Transmission), Math.Abs(r0 - exact.Reflection)) > 1e-11)
            throw new ArithmeticException("Film reference mismatch");
        var original = NanoSpectrumSolver.Calculate(scene with { Precision = null, MeshStep = 5, BlochBand = new(wave, wave) }).Single();
        var local = NanoSpectrumSolver.Calculate(scene).Single();
        var auto = NanoSpectrumSolver.Calculate(scene with { AutoMesh = true }).Single();
        string Pair(NanoSpectrumSample s) => $"{s.Transmission:R},{s.Reflection:R}";
        Console.WriteLine($"{material},{wave},{Pair(exact)},{Pair(original)},{Pair(local)},{Error(original):R},{Error(local):R},{local.Resolved}," +
            $"{Pair(auto)},{Error(auto):R},{auto.Resolved},{auto.MeshReview!.FineStepNm}");
    }
    return;
}
bool small = args[0] == "small", normals = bool.Parse(args[3]), fdtd = bool.Parse(args[4]);
double nm = small ? 650.5 : double.Parse(args[1]);
var cylinder = small
    ? NanoStructure.Pillars with { Radius = 32, Height = 80, Z = 40, PitchX = 100, PitchY = 120 }
    : NanoStructure.Pillars with { Radius = nm == 568 ? 95 : 90 };
var model = (small ? plate : NanoScene.Example with { MeshStep = 20, TimeWindowFs = 527.03 }) with
{
    Structures = [cylinder], IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
    AutoMesh = false, Precision = new(nm, nm, .25, int.Parse(args[2])) { CircularNormals = normals && !fdtd },
    Solver = fdtd ? NanoSolver.Fdtd : NanoSolver.Rcwa
};
var sample = NanoSpectrumSolver.Calculate(model).Single();
void Print(double key, NanoSpectrumSample raw, double dp, double ds)
{
    var f = raw.Polarized!;
    Console.WriteLine($"{nm},{model.Solver},{model.Precision!.CircularNormals},{key},{f.PT:R},{f.PR:R},{f.ST:R},{f.SR:R}," +
        $"{raw.Transmission:R},{dp:R},{ds:R},{sample.Resolved},{raw.Resolved}");
}
if (sample.OrderReview is { } o)
{
    Print(o.LowOrder, o.Low, o.PPowerChange, o.SPowerChange);
    Print(o.MiddleOrder, o.Middle, o.PPowerChange, o.SPowerChange);
    Print(o.HighOrder, o.High, o.PPowerChange, o.SPowerChange);
    if (o.Direct is { } control)
        Console.Error.WriteLine($"Direct ±{o.HighOrder}: {control.Polarized}, difference bound = {o.DirectPowerChange:R}");
}
if (sample.MeshReview is { } m)
{
    Print(m.CoarseStepNm, m.Coarse, m.PPowerChange!.Value, m.SPowerChange!.Value);
    Print(m.FineStepNm, m.Fine, m.PPowerChange!.Value, m.SPowerChange!.Value);
}
