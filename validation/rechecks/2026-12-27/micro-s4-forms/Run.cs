using System.Globalization;
using OpticalSystemDesign.MicroOptics;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var names = args[0].Split(',');
var orders = args[1].Split(',').Select(int.Parse);
var waves = args[2].Split(',').Select(int.Parse);
bool circular = args[3] == "True";
NanoS4Options Options(string name) =>
    new(Enum.Parse<NanoS4Form>(name.TrimEnd('L')), 8, name.EndsWith('L'), 1.25, 2, circular);
if (args[4] == "True")
{
    Console.WriteLine("form,cell,pol,m,n,T,R");
    foreach (var name in names)
    foreach (bool ridge in new[] { true, false })
    {
        var top = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box, Width = 360, Length = ridge ? 660 : 240,
            Height = 90, Z = 175, PitchX = 800, PitchY = 660
        };
        var bottom = top with
        {
            Shape = ridge ? NanoShape.Box : NanoShape.Cylinder, Material = NanoMaterial.Silica,
            X = 105, Y = ridge ? 0 : -70, Z = 65, Width = 230, Radius = 115, Height = 130
        };
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 22, AzimuthDegrees = 31, Structures = [top, bottom], S4 = Options(name)
        };
        var powers = new NanoRcwa(new NanoUnitCell(scene), ridge ? 5 : 3).Orders(574);
        for (int i = 0; i < 2; i++)
        foreach (var p in powers[i])
            Console.WriteLine($"{name},{(ridge ? "ridge" : "posts")},{(i == 0 ? "p" : "s")},{p.M},{p.N},{p.Transmission:R},{p.Reflection:R}");
    }
    return;
}
Console.WriteLine("form,order,nm,pT,pR,sT,sR,passive");
foreach (int order in orders)
foreach (string name in names)
foreach (int nm in waves)
{
    var scene = NanoScene.Example with
    {
        IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
        Structures = [NanoStructure.Pillars with { Radius = nm == 568 ? 95 : 90 }],
        Precision = new(nm, nm, .25, Math.Max(3, order)),
        S4 = Options(name)
    };
    var rcwa = NanoRcwa.PrecisionBasis(new NanoUnitCell(scene), order);
    var raw = NanoRcwa.SampleFromOrders(scene, nm, rcwa.Orders(nm), retainFailedPower: true);
    var p = raw.Polarized!;
    Console.WriteLine($"{name},{order},{nm},{p.PT:R},{p.PR:R},{p.ST:R},{p.SR:R},{raw.Resolved}");
}
