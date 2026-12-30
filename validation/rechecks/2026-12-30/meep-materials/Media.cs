using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var work = Path.GetFullPath(Path.Combine(args[0], "../../../../artifacts/meep-media-replay"));
var scene = MicroOpticsExamples.FiniteRadiation().Scene with { SubpixelInterfaces = false };
using var csv = new StreamWriter(Path.Combine(work, "managed.csv"));
NanoTensor I(double n) => NanoTensor.Isotropic(n);
var one = I(1);
const NanoMaterial silica = NanoMaterial.Silica;
var media = new Dictionary<string,NanoMeepMedium>
{
    ["tensor"] = new(silica, new(2,2.2,2.4,.1,.04,.07), new(1.1,1.05,1.2,.02,-.03,.05), [], []),
    ["poles"] = new(silica, I(1.5), one,
        [new(NanoPoleKind.Drude,1.8,.22,I(.8)),new(NanoPoleKind.Lorentz,2.3,.5,new(.21,.42,.16,.07,-.02,.03))],
        [new(NanoPoleKind.Lorentz,3.2,.46,I(.7))],new(.05,.3,.2),new(.1,.1,.1)),
    ["gyro"] = new(silica, one, one, [new(NanoPoleKind.GyroLorentz,2.3,.05,I(.31),new(.12,-.05,.17))],
        [new(NanoPoleKind.GyroDrude,1.7,.12,I(.04),new(-.15,.07,.2))]),
    ["sat"] = new(silica, one, one, [],
        [new(NanoPoleKind.GyroSaturated,1.7,.12,I(.04),new(-.15,.07,.2),.04)]),
    ["saturated"] = new(silica, one, one, [],
        [new(NanoPoleKind.GyroSaturated,1.7,.001,I(.04),new(-.15,.07,.2),.001)]),
    ["noise"] = new(silica, one, one, [new(NanoPoleKind.Lorentz,2.3,.2,I(.31),Noise:.5)],[]),
    ["beam"] = new(silica,one,one,[],[]),
    ["custom"] = new(silica,one,one,[],[]),
    ["grid"] = new(silica,I(1.5),one,[],[])
    {
        Grid = new(2,2,2,[0,.5,.2,1,.3,.1,.7,.9],I(2.3),[],Beta:2,Eta:.4,Damping:.12)
    },
    ["array"] = new(silica,one,one,[],[]),
    ["atom"] = new(silica,one,one,[],[])
    {
        ElectricAtom = new(new(.001,.001,.001),[.1,0,0],
          [new(0,2,Pump:.03),new(2,1,Rate:.04),new(1,0,.08,0,1.67,.1,new(10,8,5))])
    }
};
media.Add("subpixel",media["tensor"]);
media.Add("faces",media["tensor"]);
media.Add("periodic",media["tensor"]);
foreach (var (name,m) in media)
{
    var input = scene with
    {
        AdditionalMonitors = [new(NanoFieldPlane.XY,5,NanoFieldComponent.Ex,600)],
        Finite = scene.Finite! with { Media = [m], RandomSeed = 1337 }
    };
    if (name is "beam" or "custom")
    {
        var source = name == "beam" ? new NanoSourceProfile(140,150)
        {
            Beam = new(new(10,0,4), new(.2,-1.2,1),80,new(1,1,1))
        } : new NanoSourceProfile(140,150)
        {
            Amplitudes = new(1,1,1,[new(.6,-.2)]),
            Current = new(4/299.792458,[0,new(1,.5),.8,new(.2,-.1),0,new(-.7,.1),0,new(-.5,-.4),0])
        };
        input = input with { Structures = [], Finite = scene.Finite! with
        {
            Radiation = scene.Finite.Radiation! with { Ldos = name == "custom" },
            Dipole = new(NanoFieldComponent.Ey,7,-8,-43), Source = source
        }};
    }
    if (name == "grid")
        input = input with { Structures = [NanoStructure.Pillars with { Material = silica, Shape = NanoShape.Box,
            Width = 92, Length = 83, Height = 55, CountX = 1, CountY = 1, X = 4, Y = 2, Z = 9 }] };
    if (name is "faces" or "periodic")
        input = input with { Finite = input.Finite! with { Boundaries = name == "faces" ?
            new(XHigh:NanoWall.Metallic,ZLow:NanoWall.Metallic) : new(NanoWall.Periodic,NanoWall.Periodic) } };
    if (name == "subpixel")
    {
        var block = NanoStructure.Pillars with { Material = silica, Shape = NanoShape.Box,
            Width = 48, Length = 43, Height = 57, CountX = 1, CountY = 1, X = -47, Y = 5, Z = 9 };
        input = input with { SubpixelInterfaces = true, Structures = [block,
            block with { Shape = NanoShape.Cylinder, Radius = 33, Height = 49, X = 30, Y = 11, Z = 6 }] };
    }
    if (name == "array")
        input = input with { Structures = [], Finite = scene.Finite! with
        {
            Source = new(140,150) { Amplitudes = new(2,2,1,[new(.1,.2),new(.5,-.5),new(-.4,-.3),new(.6,.1)]) }
        }};
    if (name is "grid" or "array")
        input = input with { Finite = input.Finite! with { Radiation = input.Finite.Radiation! with
            { CenteredFlux = true, EnergyVolume = new(new(2,-4,12),new(104,71,53)) } } };
    await NanoSceneFile.SaveAsync(Path.Combine(work,name+".scene.json"),input);
    var series = new List<double>();
    var data = NanoFdtd.RunFinite(input,null,default,null,(step, read) =>
    {
        if (name == "sat" && step is 100 or 400 or 800 or 1200 or 1600 or 2000 or 2400 or 2800 or 3200 or 3600 or 3900)
            series.Add(read(NanoFieldComponent.Ex,20,0,0));
    });
    var file = Path.Combine(work, name+".micro.json");
    await NanoSceneFile.SaveProjectAsync(file, new(input, [], data));
    var result = (await NanoSceneFile.LoadProjectAsync(file)).FiniteField!;
    var r = result.Radiation!;
    double[] Pair(Complex x) => [x.Real, x.Imaginary];
    void Row(string key, params double[] numbers)
    {
        var line = name + "," + key + "," + string.Join(",", numbers.Select(x => x.ToString("R")));
        csv.WriteLine(line);
        Console.WriteLine(line);
    }
    Row("steps", data.Step);
    if (series.Count != 0) Row("samples",series.ToArray());
    if (r.Energy is { } energy) Row("energy",energy.Electric,energy.Magnetic,energy.Total);
    Row("surface", r.Flux,r.ForceX,r.ForceY,r.ForceZ);
    if (r.Ldos.HasValue) Row("density", [r.Ldos.Value,..Pair(r.F),..Pair(r.J)]);
    Row("radiation", r.FarField.SelectMany(Pair).ToArray());
    var eps = result.AllFields().Last();
    int center = eps.Width * eps.Height/2;
    Row("eps", new[]{center+1+eps.Width,center-2,center+1}.SelectMany(j=>Pair(eps.Dielectric!.Permittivity[j])).ToArray());
}

{
    var input = MicroOpticsExamples.FiniteCw().Scene;
    input = input with { Finite = input.Finite! with
        { SolveCw = input.Finite.SolveCw! with { EigenSearch = new(1e-7,3) } } };
    await NanoSceneFile.SaveAsync(Path.Combine(work,"eigen.scene.json"),input);
    var data = NanoFiniteSolver.Calculate(input);
    var result = data.ContinuousWave!.Eigen!;
    Console.WriteLine(result);
    var freq = result.Frequency;
    csv.WriteLine($"eigen,frequency,{freq.Real:R},{freq.Imaginary:R}");
    foreach (var map in data.AllFields())
    {
        var vals = new[] { (1,3),(3,3),(4,2) }.Select(p => map.Values[p.Item1+p.Item2*map.Width]);
        csv.WriteLine("eigen,"+map.Monitor.Component+","+string.Join(",", vals.Select(z=>$"{z.Real:R},{z.Imaginary:R}")));
    }
}
