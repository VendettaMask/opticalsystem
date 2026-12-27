using OpticalSystemDesign.MicroOptics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// Single order probe. Leave finite rejected samples intact for the comparison.
Console.WriteLine("form,order,nm,pT,pR,sT,sR");
foreach (string key in args)
{
    string[] fields = key.Split('/');
    int order = int.Parse(fields[0]);
    double nm = double.Parse(fields[1]);
    bool nv = fields[2] == "nv";
    var scene = NanoScene.Example with
    {
        Structures = [NanoStructure.Pillars with { Radius = nm == 568 ? 95 : 90 }],
        IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
        AutoMesh = false, MeshStep = 20, TimeWindowFs = 527.03,
        Precision = new(nm, nm, .25, order) { CircularNormals = nv }
    };
    var powers = NanoRcwa.PrecisionBasis(new NanoUnitCell(scene), order).Orders(nm);
    var p = NanoRcwa.SampleFromOrders(scene, nm, powers, retainFailedPower: true).Polarized!;
    Console.WriteLine($"{fields[2]},{order},{nm},{p.PT:R},{p.PR:R},{p.ST:R},{p.SR:R}");
}
