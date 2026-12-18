using System.Reflection;
using OpticalSystemDesign.MicroOptics;

static partial class ObliqueCheck
{
    // The public method returns averaged powers. Inspect the two unaveraged order
    // lists in the exact same Release DLL without modifying the application API.
    static void CheckPolarizations(Case[] cases)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type Get(string name) => typeof(NanoScene).Assembly.GetType($"OpticalSystemDesign.MicroOptics.{name}", true)!;
        object Create(string name, params object[] args) => Activator.CreateInstance(Get(name), flags, null, args, null)!;
        var orders = Get("NanoRcwa").GetMethod("Orders", flags)!;
        var transmission = Get("DiffractionPower").GetProperty("Transmission")!;
        var reflection = Get("DiffractionPower").GetProperty("Reflection")!;
        var lines = new List<string> { "case,nm,pol,product_T,product_R,S4_T,S4_R,abs_T,abs_R" };
        foreach (var c in cases.Where(c => c.Scene.MeshStep == 20 && c.Scene.TimeWindowFs == 200))
        {
            var solver = Create("NanoRcwa", Create("NanoUnitCell",c.Scene), c.Scene.FourierOrder);
            var reference = File.ReadAllLines($"ref-50316615879/{c.Id}-S4.csv");
            var averaged = File.ReadAllLines($"product/{c.Id}-rcwa.csv");
            foreach (int nm in ReferenceInputs.Wavelengths)
            {
                var actual = (Array[])orders.Invoke(solver, [nm, CancellationToken.None])!;
                var raw = reference[nm-450].Split(',').Select(double.Parse).ToArray();
                if (raw[0] != nm || actual.Length != 2) throw new InvalidDataException(c.Id);
                double meanT=0, meanR=0;
                for (int pol=0; pol<2; pol++)
                {
                    var powers = actual[pol].Cast<object>().ToArray();
                    double t = powers.Sum(order => (double)transmission.GetValue(order)!);
                    double r = powers.Sum(order => (double)reflection.GetValue(order)!);
                    double tr = raw[2*pol+1], rr = raw[2*pol+2];
                    if (!double.IsFinite(t+r+tr+rr) || tr+rr>1.01 || Math.Min(tr,rr)<-1e-10)
                        throw new InvalidDataException($"{c.Id} at {nm} nm");
                    meanT+=t/2; meanR+=r/2;
                    lines.Add($"{c.Id},{nm},{(pol==0?"p":"s")},{t:R},{r:R},{tr:R},{rr:R},{Math.Abs(t-tr):R},{Math.Abs(r-rr):R}");
                }
                var q = averaged[nm-450].Split(',');
                if (Math.Abs(meanT-double.Parse(q[1])) > 1e-11 || Math.Abs(meanR-double.Parse(q[2])) > 1e-11)
                    throw new InvalidDataException("Polarization sum does not reproduce product spectrum");
            }
        }
        Directory.CreateDirectory("report");
        File.WriteAllLines("report/polarization.csv",lines);
        Console.WriteLine($"{lines.Count-1} polarized comparisons");
    }
}
