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

    public static Model FiniteBoolean()
    {
        var prism = NanoStructure.Pillars with
        {
            Name = "多边形棱柱", CountX = 1, CountY = 1, Material = NanoMaterial.Silica,
            X = 0, Y = 0, Z = 0, Height = 62, Shape = NanoShape.Prism,
            Vertices = [new(-53, -37), new(51, -37), new(51, 43), new(11, 5), new(-53, 43)]
        };
        var hole = prism with
        {
            Name = "圆孔", Shape = NanoShape.Cylinder, Vertices = null, Height = 90,
            X = -19, Y = -11, Radius = 13, Operation = NanoOperation.Difference
        };
        var mask = prism with
        {
            Name = "椭球", Shape = NanoShape.Ellipsoid, Vertices = null, Width = 113, Length = 93,
            Height = 87, Operation = NanoOperation.Intersection
        };
        return new("finite-boolean", NanoScene.Example with
        {
            Name = "石英棱柱 · 斜截面与双网格", Solver = NanoSolver.Fdtd, Structures = [prism, hole, mask],
            MeshStep = 20, AutoMesh = false, GaussianWidthFs = .5, TimeWindowFs = 100, Pml = new(40),
            Finite = new(240, 240, 240, false, new(NanoFieldComponent.Ex, 7, -8, 43))
            {
                Source = new(67, 25, 0, 1.25), VerifyMesh = true
            },
            FieldMonitor = new(NanoFieldPlane.Oblique, 9, NanoFieldComponent.Hy, 600)
            {
                Section = new(3, 5, 60, 80, 30, 40), Probe = new(3, 5, 9)
            }
        });
    }

    public static Model FiniteMedia()
    {
        var s = FiniteRadiation().Scene;
        return new("finite-media", s with
        {
            Name = "旋磁介质 · 聚焦高斯光束", SubpixelInterfaces = false,
            Finite = s.Finite! with
            {
                Media = [new(NanoMaterial.Silica, new(2,2.2,2.4,.1,.04,.07), NanoTensor.Isotropic(1),
                    [new(NanoPoleKind.GyroLorentz,2.3,.05,NanoTensor.Isotropic(.31),new(.12,-.05,.17))],[])],
                Source = new(140,150) { Beam = new(new(0,0,52),new(0,0,1),80,new(1,0,0)) },
                Radiation = s.Finite.Radiation! with { Ldos = false, CenteredFlux = true,
                    EnergyVolume = new(new(2,-4,12),new(104,71,53)) }
            }
        });
    }

    public static Model FiniteModes()
    {
        var s = FiniteRadiation().Scene;
        return new("finite-modes", s with
        {
            Name = "真空模式源 · 前后向分解",
            Finite = s.Finite! with
            {
                Dipole = new(NanoFieldComponent.Ex, 7, -8, -63),
                Source = new(85, 80, 0, 1.25) { VacuumMode = true },
                Radiation = s.Finite.Radiation! with { Ldos = false, Decompose = true }
            }
        });
    }

    public static Model FiniteCw()
    {
        var block = NanoStructure.Pillars with
        {
            Name = "介质块", Shape = NanoShape.Box, CountX = 1, CountY = 1,
            Width = 42, Length = 36, Height = 30, Z = 13
        };
        NanoFieldMonitor Monitor(NanoFieldComponent component) => new(NanoFieldPlane.XY, 20, component, 600);
        return new("finite-cw", NanoScene.Example with
        {
            Name = "介质块 · 连续波稳态", Solver = NanoSolver.Fdtd, Structures = [block],
            MeshStep = 20, AutoMesh = false, SubpixelInterfaces = false, Wavelength = 600,
            Pml = new(40), Finite = new(200, 200, 200, false, new(NanoFieldComponent.Ex, 7, -8, -23))
            {
                Source = new(Amplitude: 1.25, EndFs: 100),
                SolveCw = new(2.25, 1e-10, 1000, 4)
            },
            FieldMonitor = Monitor(NanoFieldComponent.Ex),
            AdditionalMonitors = Enum.GetValues<NanoFieldComponent>().Skip(1).Select(Monitor).ToArray()
        });
    }

    public static Model FiniteRadiation()
    {
        var cone = NanoStructure.Pillars with
        {
            Name = "圆台", Shape = NanoShape.Cone, Material = NanoMaterial.Silica, CountX = 1, CountY = 1,
            Radius = 26, TopRadius = 11, Height = 57, X = -32, Y = 5, Z = 9
        };
        var wedge = cone with
        {
            Name = "扇形柱", Shape = NanoShape.Wedge, Radius = 33, TopRadius = null, WedgeDegrees = -225,
            Height = 49, X = 18, Y = 11, Z = 6
        };
        return new("finite-radiation", NanoScene.Example with
        {
            Name = "石英圆台 · 近远场与光学力", Solver = NanoSolver.Fdtd, Structures = [cone, wedge],
            MeshStep = 20, AutoMesh = false, SubpixelInterfaces = true, GaussianWidthFs = .5, TimeWindowFs = 100,
            Pml = new(40), Finite = new(320, 320, 320, false, new(NanoFieldComponent.Ex, 7, -8, -43))
            {
                Source = new(0, 0, 0, 1.25),
                Radiation = new(NanoFieldPlane.XY, 3, -4, 67, 95, 90, 600, 250, -123, 1350)
            },
            FieldMonitor = new(NanoFieldPlane.XY, 67, NanoFieldComponent.Ex, 600) { Probe = new(3, -4, 67) }
        });
    }

    public static Model FiniteMixed()
    {
        var sample = FiniteBoolean().Scene;
        var glass = sample.Structures[0] with
        {
            Name = "三维体素", Shape = NanoShape.Voxels, Vertices = null, VoxelMask = "110\n010\n\n010\n011",
            Width = 81, Length = 54, Height = 54, X = 1, Y = 2, Z = 3
        };
        return new("finite-mixed", sample with
        {
            Name = "体素石英 · 双源与双截面", Structures = [glass],
            Finite = sample.Finite! with
            {
                VerifyMesh = false,
                AdditionalSources = [new(new(NanoFieldComponent.Hy, -7, 8, -43), new(33, 0, 0, -.75, 8, .2), 550, null)]
            },
            AdditionalMonitors = [sample.FieldMonitor! with
            {
                Component = NanoFieldComponent.Ex, WavelengthNm = 550, OffsetNm = -11, Probe = new(3, 5, -11)
            }]
        });
    }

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
