using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Serialization;

// Compare conventions only. The product OPD trace and its phase never change.
var cases = new List<object>();
using var inputs = JsonDocument.Parse(File.ReadAllBytes("../geometry/inputs.json"));
foreach (var test in inputs.RootElement.EnumerateArray().Where(t => t.GetProperty("mode").GetInt32() == 1))
{
    var id = test.GetProperty("id").GetInt32();
    var file = Path.GetFullPath($"../geometry/obj/{id}-1.zmx");
    if (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))) != test.GetProperty("source").GetString())
        throw new InvalidDataException(file);
    var optic = (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(file)).Configurations[0];
    var settings = JsonSerializer.Deserialize<Request[]>(File.ReadAllText("requests.json"))!.Single(r => r.id == id);
    var first = Compare(optic, settings);
    var saved = Path.GetFullPath($"obj/{id}.optic.json");
    await OpticJsonStore.SaveAsync(optic, saved);
    var reopened = await OpticJsonStore.LoadAsync(saved);
    var second = Compare(reopened, settings);
    if (JsonSerializer.Serialize(first) != JsonSerializer.Serialize(second))
        throw new InvalidDataException($"Reopen mismatch at {id}");
    cases.Add(first);
    Console.WriteLine($"{id} passed deterministic reopen");
}
File.WriteAllText("local.json", JsonSerializer.Serialize(cases));

static object Compare(Optic o, Request a)
{
    int n = a.NumberOfRaysEachSide;
    double wave = o.Wavelengths[a.WavelengthNumber-1].Micrometers;
    var (hx,hy) = SpotAnalysisEngine.DefinedFields(o)[a.FieldNumber-1];
    var data = new OpticalPathDifferenceAnalysis(o,0,n,false,a.VignettedPupil,a.CheckApertures,
        a.WavelengthNumber,a.FieldNumber,-1).GenerateData();
    var fans = data.PlotPanes!.SelectMany(p => p.Series).ToArray();
    if (fans.Length != 2) throw new InvalidOperationException("Expected one wavelength and one field");
    var values = fans.Select((fan,j) =>
    {
        var x = fan.Points.Select(t => t.X).ToArray();
        var physical = fan.Points.Select(t => t.Y).ToArray();
        if (x.Length != 2*n+1) throw new InvalidOperationException("Incomplete physical fan");
        var fine = PhaseDifference(o,hx,hy,wave,j == 0,n,64);
        var coarse = PhaseDifference(o,hx,hy,wave,j == 0,n,32);
        // The fan reports reference path minus ray path. Subtract the excess path.
        var radial = physical.Zip(fine,(y,d) => y-d).ToArray();
        return new { x, physical, radial, convergenceWaves = fine.Zip(coarse,(u,v) => Math.Abs(u-v)).Max() };
    }).ToArray();
    return new { a.id, wave, hx, hy, values };
}

// Extra surface phase in waves if the projected radial integral is used
// instead of the physical plane wave at the output of a front-focal lens.
static double[] PhaseDifference(Optic o,double hx,double hy,double wave,bool tangential,int n,int subdivisions)
{
    var s = o.SurfaceGroup.Items[1];
    var cs = s.CoordinateSystem;
    var launch = o.SequentialRayTracer.RayGenerator;
    if (s.Geometry is not PlaneGeometry || s.InteractionModel is not ParaxialLensInteractionModel { OpdMode:1 } lens
        || lens.PowerX != lens.PowerY || !ParaxialPhaseRules.IsFrontFocalPlane(o.SurfaceGroup.Items[0],cs,lens.PowerX)
        || !o.RayAimingEnabled || launch.GetPupilVignetting(hx,hy) != PupilVignetting.Identity)
        throw new NotSupportedException("Requires a mode-1 collimator and an unshifted aimed pupil");
    var sample = launch.CreatePupilRaySampler(hx,hy,wave,true);
    var source = sample(0,0).Origin;
    var q = cs.ToLocalPoint(source);
    (Vector3D P,Vector3D U) Hit(double t)
    {
        var ray = tangential ? sample(0,t) : sample(t,0);
        var u = cs.ToLocalDirection(ray.Direction);
        if (ray.Origin != source || !(u.Z > 0)) throw new ArithmeticException("No common finite object point");
        var p = q - (q.Z/u.Z)*u;
        return (new(p.X,p.Y,0),new(u.X,u.Y,0));
    }
    var (c,u0) = Hit(0);
    var vals = new double[n*2+1];
    foreach (int sign in new[]{-1,1})
    {
        var (u1,u2) = (u0,u0);
        var (r1,r2) = (0d,0d);
        Vector3D fine=default, coarse=default;
        for (int k=1; k<=n*subdivisions; k++)
        {
            var (p,u) = Hit((double)(sign*k)/(n*subdivisions));
            var dr = p-c;
            double r = dr.Length;
            if (!(r > r1)) throw new ArithmeticException("Non-monotone radial pupil");
            // Integrate both direction cosines as functions of the measured radius.
            fine += (u+u1)*(.5*(r-r1)); r1=r; u1=u;
            if (k%2 != 0) continue;
            coarse += (u+u2)*(.5*(r-r2)); r2=r; u2=u;
            if (k%subdivisions != 0) continue;
            var integral = (4*fine-coarse)/3;
            var sum = p+c-2*q;
            var incident = (sum.X*dr.X+sum.Y*dr.Y)/((p-q).Length+(c-q).Length);
            var projected = (integral.X*dr.X+integral.Y*dr.Y)/r;
            vals[n+sign*k/subdivisions] = (incident-projected)*1000/wave;
        }
    }
    return vals;
}
record Request(int id,int NumberOfRaysEachSide,int WavelengthNumber,int FieldNumber,bool CheckApertures,bool VignettedPupil);
