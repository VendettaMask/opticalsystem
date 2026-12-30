namespace OpticalSystemDesign.MicroOptics;

// Prescriptions only. Create new arrays on each load so editing a reference or
// undoing a change cannot alter the next copy opened from the examples menu.
public static class MicroOpticsExamples
{
    public sealed record Model(string Id, NanoScene Scene);

    public static Model FiniteDipole() => new("finite-dipole", NanoScene.Example with
    {
        Name = "有限石英阵列 · 3 × 3",
        Structures = [NanoStructure.Pillars with
        {
            Material = NanoMaterial.Silica, Radius = 21, Height = 46, Z = 23,
            PitchX = 54, PitchY = 53, CountX = 3, CountY = 3
        }],
        BaseX = 174, BaseY = 158, Thickness = 70, Solver = NanoSolver.Fdtd,
        MeshStep = 20, AutoMesh = false, GaussianWidthFs = .5, TimeWindowFs = 100,
        Finite = new(400, 360, 440, true, new(NanoFieldComponent.Ey, 7, -14, 73)),
        Pml = new(80, 1e-10, 1.6),
        FieldMonitor = new(NanoFieldPlane.XY, 20, NanoFieldComponent.Hy, 600) { Probe = new(40, 40, 20, 5) }
    });

    public static Model[] Structures()
    {
        var pillar = NanoStructure.Pillars;
        var scene = NanoScene.Example;
        NanoScene Array(string name, NanoStructure element) => scene with
        {
            Name = name,
            Structures = [element],
            BaseX = element.CountX * element.PitchX + 200,
            BaseY = element.CountY * element.PitchY + 200
        };

        // Ridges run along X. A box spans a whole period in X, so adjacent
        // copies join without a gap. The period shown in the menu is along Y.
        NanoStructure Ridge(string name, NanoMaterial material, double pitch, double width,
            double height, double bottom = 0) => pillar with
            {
                Name = name,
                Shape = NanoShape.Box,
                Material = material,
                Width = 2400,
                PitchX = 2400,
                CountX = 1,
                Length = width,
                PitchY = pitch,
                CountY = pitch >= 700 ? 5 : 7,
                Height = height,
                Z = bottom + height / 2
            };
        NanoScene Grating(string name, params NanoStructure[] ridges) => scene with
        {
            Name = name,
            Structures = ridges,
            BaseX = ridges[0].Width,
            BaseY = ridges[0].PitchY * ridges[0].CountY,
            FourierOrder = 25,
            TimeWindowFs = 1200
        };
        NanoStructure Film(string name, NanoMaterial material, double bottom, double thickness) =>
            Ridge(name, material, 2400, 2400, thickness, bottom) with { CountY = 1 };

        return
        [
            new("silica-grating", Grating("石英浮雕光栅 · 800 nm",
                Ridge("石英栅条", NanoMaterial.Silica, 800, 400, 320))),
            new("nitride-grating", Grating("氮化硅亚波长光栅 · 320 nm",
                Ridge("氮化硅栅条", NanoMaterial.SiliconNitride, 320, 160, 240))),
            new("step-grating", Grating("双层阶梯光栅 · 400 nm",
                Ridge("下层宽栅条", NanoMaterial.Titania, 400, 280, 120),
                Ridge("上层窄栅条", NanoMaterial.Titania, 400, 120, 120, 120))),
            new("pillars", scene),
            new("rectangles", Array("二维矩形光栅 · 720 × 400 nm", pillar with
            {
                Name = "矩形单元", Shape = NanoShape.Box, Width = 360, Length = 200, Height = 200, Z = 100,
                PitchX = 720, PitchY = 400, CountX = 5, CountY = 7
            }) with { TimeWindowFs = 1200 }),
            new("square-posts", Array("氮化硅方柱阵列", pillar with
            {
                Name = "氮化硅方柱", Shape = NanoShape.Box, Material = NanoMaterial.SiliconNitride,
                Width = 160, Length = 160, PitchX = 320, PitchY = 320, Height = 360, Z = 180
            })),
            new("disks", Array("硅纳米圆盘阵列", pillar with
            {
                Name = "硅圆盘", Material = NanoMaterial.Silicon, Radius = 100,
                PitchX = 320, PitchY = 320, Height = 120, Z = 60
            })),
            new("plate", scene with { Name = "裸石英平板 · 300 nm", Structures = [] }),
            new("multilayer", scene with
            {
                Name = "三层介质膜", Structures =
                [
                    Film("下层氮化硅", NanoMaterial.SiliconNitride, 0, 80),
                    Film("中层二氧化硅", NanoMaterial.Silica, 80, 100),
                    Film("上层氮化硅", NanoMaterial.SiliconNitride, 180, 80)
                ]
            })
        ];
    }

    public static (string Name, GratingDesign Design)[] Gratings() =>
    [
        ("等强二元分束器", new()),
        ("光谱仪 · 600 条/mm", GratingDesign.Spectrometer),
        ("亚波长 · 400 nm", GratingDesign.Subwavelength),
        ("反射光栅 · 1200 条/mm", new(1000d / 1200, 632.8, 20, Reflective: true, Order: -1)),
        ("斜入射 · 空气到玻璃", new(1, 1550, 20, OutputIndex: 1.5, Order: -1, Start: 1300, End: 1650)),
        ("二级衍射 · 1/3 占空比", new(WavelengthNm: 532, DepthNm: 532, DutyPercent: 100d / 3, Order: 2)),
        ("槽深扫描 · 532 nm", new(WavelengthNm: 532, DepthNm: 532, Scan: GratingScan.Depth,
            Start: 0, End: 1064, Samples: 133))
    ];
}
