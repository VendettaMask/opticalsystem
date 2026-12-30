using System.Numerics;
using System.Text.RegularExpressions;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    internal static void NativeMaterial(string file)
    {
        Console.WriteLine("case,x_um,epsilon_real,epsilon_imag,n,k,err_epsilon,err_index");
        foreach (var group in File.ReadLines(file).Skip(1).Select(x => x.Split(',')).GroupBy(r => r[0]))
        {
            int id = int.Parse(group.Key);
            var mat = id == 9 ? NanoMaterial.Silica : NanoMaterial.Silicon;
            var scene = NanoScene.Example with
            {
                Structures = [new("Ridge", NanoShape.Box, mat, 10, 20, 20, 60, 40, 20, 1, 1, 0, 0, 30)],
                Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false, SourceZ = 1075, MonitorZ = 845,
                TimeWindowFs = 100, Pml = id < 11 ? new(320, 1e-12, 2) : null,
                BlochBand = id >= 11 ? new(600, 600, false) : null, SubpixelInterfaces = id == 12,
                FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Ex, 600)
            };
            var f = NanoSpectrumSolver.Calculate(scene).Single(r => r.Field != null).Field!;
            foreach (var r in group)
            {
                double x = double.Parse(r[1]);
                int i = (int)Math.Round((1000 * x - f.LeftNm) / f.DuNm) + f.Width * (f.Height / 2);
                var eps = f.Dielectric!.Permittivity[i];
                var n = f.Dielectric.IndexAt(i);
                double Err(Complex z, int j) => (z - new Complex(double.Parse(r[j]), double.Parse(r[j + 1]))).Magnitude;
                Console.WriteLine($"{group.Key},{x:R},{eps.Real:R},{eps.Imaginary:R},{n.Real:R},{n.Imaginary:R},{Err(eps,2):R},{Err(n,4):R}");
            }
        }
    }

    internal static void NativeTraces(string file)
    {
        Console.WriteLine("pol,kind,step,time_um_c,real,imag,peak_squared,maximum_squared,ratio,err_time,err_complex,err_peak,err_maximum,err_ratio");
        foreach (var group in File.ReadLines(file).Skip(1).Select(x => x.Split(',')).GroupBy(r => r[0]))
        {
            bool s = group.Key == "s";
            var cell = new NanoUnitCell(NanoScene.Example with
            {
                Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
                IncidenceDegrees = 45, AzimuthDegrees = 37, SourceZ = 1075, MonitorZ = 847.5, TimeWindowFs = 200,
                FieldMonitor = new(NanoFieldPlane.XZ, 0, s ? NanoFieldComponent.Hy : NanoFieldComponent.Ex, 600, s)
                {
                    Probe = new(3, -2, 315.6, 10)
                }
            });
            var grid = Plan(cell);
            var trace = ScanBloch(cell, grid, null, [600], null, default).Single().Field!.Trace!;
            int window = 0;
            foreach (var r in group)
            {
                double Diff(double value, int k) => Math.Abs(value - double.Parse(r[k]));
                if (r[1] == "sample")
                {
                    int step = int.Parse(r[2]);
                    var z = trace.Samples[step];
                    double time = step * grid.Dt / 1000;
                    double err = (z - new Complex(double.Parse(r[4]), double.Parse(r[5]))).Magnitude;
                    Console.WriteLine($"{group.Key},sample,{step},{time:R},{z.Real:R},{z.Imaginary:R},,,,{Diff(time,3):R},{err:R},,,");
                }
                else
                {
                    var w = trace.Windows[window++];
                    double t = w.Step * grid.Dt / 1000;
                    Console.WriteLine($"{group.Key},decay,{w.Step},{t:R},,,{w.PeakSquared:R},{w.MaximumSquared:R},{w.Ratio:R}," +
                        $"{Diff(t,3):R},,{Diff(w.PeakSquared,6):R},{Diff(w.MaximumSquared,7):R},{Diff(w.Ratio!.Value,8):R}");
                }
            }
            if (window != trace.Windows.Count || trace.Samples.Count != 16663)
                throw new InvalidDataException("Unexpected trace length.");
        }
    }

    // Read at the 850 nm front plane from the 80 degree regression.
    internal static void NativeGrazing(string file, double? gaussianWidthFs = null, NanoPmlOptions? pml = null)
    {
        Console.WriteLine("nm,pol,air_steps,steps,air_front,air_back,T,R,err_air_front,err_air_back,err_T,err_R,air_mismatch,field_delta,order_change,stable,issues");
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, TimeWindowFs = 100,
            IncidenceDegrees = 80, AzimuthDegrees = 145, GaussianWidthFs = gaussianWidthFs, Pml = pml
        });
        var grid = Plan(cell);
        foreach (var row in File.ReadLines(file).Skip(1).Select(r => r.Split(',')))
        {
            double nm = double.Parse(row[0]);
            bool s = row[1] == "s";
            var (a, b) = BlochYee.MeasureAir(cell, grid, nm, s);
            BlochYee.Solve(cell, grid, nm, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var w);
            if (grid.AirSteps != int.Parse(row[2]) || w.Steps != int.Parse(row[3]))
                throw new InvalidDataException("Time step mismatch.");
            double Error(double value, int i) => Math.Abs(value - double.Parse(row[i]));
            Console.WriteLine($"{nm},{row[1]},{grid.AirSteps},{w.Steps},{a:R},{b:R},{w.MonitorT:R},{w.MonitorR:R}," +
                $"{Error(a,4):R},{Error(b,5):R},{Error(w.MonitorT,6):R},{Error(w.MonitorR,7):R}," +
                $"{w.IncidentMismatch:R},{w.FieldChange:R},{w.PowerChange:R},{w.Stable},{w.Issues.ToString().Replace(", ", "|")}");
        }
    }

    internal static void NativeRidge(string file, bool custom = false)
    {
        Console.WriteLine((custom ? "case" : "pol") + ",step,component,real,imag,abs_diff");
        var scene = NanoScene.Example with
        {
            Structures = [new("SiO2", NanoShape.Box, NanoMaterial.Silica, 10, 20, 20, 60, 40, 20, 1, 1, 0, 0, 30)],
            Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false, SourceZ = 1075, MonitorZ = 845,
            TimeWindowFs = 100, Pml = new(320, 1e-12, 2)
        };
        foreach (var row in File.ReadLines(file).Skip(1).Select(r => r.Split(',')))
        {
            var run = !custom ? scene : row[0] == "14" ? scene with { GaussianWidthFs = 2 } :
                scene with { GaussianWidthFs = 3, Pml = null, SourceZ = 1080, Margin = 130, BlochBand = new(600, 600, false) };
            bool s = row[0] == "s";
            foreach (var c in new[] { s ? NanoFieldComponent.Ey : NanoFieldComponent.Ex, s ? NanoFieldComponent.Hx : NanoFieldComponent.Hy })
            {
                var model = run with { FieldMonitor = new(NanoFieldPlane.XY, 30, c, 600, s) };
                var cell = new NanoUnitCell(model) { ForceComplexFields = row[0] == "16" };
                var slice = Scan(cell, null, default).Single(r => r.Field != null).Field!;
                if (slice.Step != int.Parse(row[1])) throw new InvalidDataException("Time step mismatch.");
                var value = slice.Values[slice.Width * (slice.Height / 2) + slice.Width / 2];
                int i = c is NanoFieldComponent.Ex or NanoFieldComponent.Ey ? 2 : 4;
                var err = (value - new Complex(double.Parse(row[i]), double.Parse(row[i + 1]))).Magnitude;
                Console.WriteLine($"{row[0]},{slice.Step},{c},{value.Real:R},{value.Imaginary:R},{err:R}");
            }
        }
    }

    internal static void NativePhasors(string file)
    {
        Console.WriteLine("pol,step,component,real,imag,abs_diff");
        foreach (var row in File.ReadLines(file).Skip(1).Select(r => r.Split(',')))
        foreach (var c in new[] { NanoFieldComponent.Ex, NanoFieldComponent.Hy })
        {
            var cell = new NanoUnitCell(NanoScene.Example with
            {
                Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
                IncidenceDegrees = 45, AzimuthDegrees = 37, SourceZ = 1075, MonitorZ = 847.5, TimeWindowFs = 200,
                FieldMonitor = new(NanoFieldPlane.XZ, 0, c, 600, row[0] == "s")
            });
            var slice = ScanBloch(cell, Plan(cell), null, [600], null, default).Single().Field!;
            if (slice.Step != int.Parse(row[1])) throw new InvalidDataException("Time step mismatch.");
            int x = (int)Math.Round(-slice.LeftNm / slice.DuNm);
            int z = (int)Math.Round((320 - slice.BottomNm) / slice.DvNm);
            var value = slice.Values[z * slice.Width + x];
            int i = c == NanoFieldComponent.Ex ? 2 : 4;
            double err = (value - new Complex(double.Parse(row[i]), double.Parse(row[i + 1]))).Magnitude;
            Console.WriteLine($"{row[0]},{slice.Step},{c},{value.Real:R},{value.Imaginary:R},{err:R}");
        }
    }

    internal static void NativeFields(string file)
    {
        Console.WriteLine("pol,step,x_um,y_um,z_um,component,real,imag,abs_diff");
        foreach (var group in File.ReadLines(file).Skip(1).Select(r => r.Split(',')).GroupBy(r => r[0]))
        {
            var cell = new NanoUnitCell(NanoScene.Example with
            {
                Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
                IncidenceDegrees = 45, AzimuthDegrees = 37, SourceZ = 1075, MonitorZ = 847.5, TimeWindowFs = 200
            });
            BlochYee.CheckPoints(cell, Plan(cell), group.Key == "s", group.ToArray());
        }
    }

    // Native 3D vacuum/slab inputs. The front plane is at +0.5325 um
    // to retain two consecutive E and H sites per lateral Yee edge.
    internal static void NativePlates(string file)
    {
        var rows = File.ReadLines(file).Skip(1).Select(r => r.Split(',')).ToDictionary(r => r[0] + "/" + r[1]);
        Console.WriteLine("case,pol,air_steps,steps,air_front,air_back,T,R,err_air_front,err_air_back,err_T,err_R,field_delta,order_change,stable");
        var cases = new[] { "01-plate-a45-f37-d10", "02-plate-a80-f145-d10", "03-plate-a80-f145-d10" };
        string[] records = new string[cases.Length * 2];
        Parallel.For(0, records.Length, i =>
        {
            int c = i / 2;
            bool s = i % 2 == 1;
            var scene = NanoScene.Example with
            {
                Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
                IncidenceDegrees = c == 0 ? 45 : 80, AzimuthDegrees = c == 0 ? 37 : 145,
                SourceZ = c == 0 ? 1075 : 1080, MonitorZ = 847.5, TimeWindowFs = c == 0 ? 200 : 100,
                Pml = c == 2 ? new NanoPmlOptions(320, 1e-12, 2) : null
            };
            var cell = new NanoUnitCell(scene);
            var grid = Plan(cell);
            var (a,b) = BlochYee.MeasureAir(cell, grid, 600, s);
            BlochYee.Solve(cell, grid, 600, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var w);
            char pol = s ? 's' : 'p';
            var row = rows[$"{cases[c]}/{pol}"];
            if (grid.AirSteps != int.Parse(row[2]) || w.Steps != int.Parse(row[3]))
                throw new InvalidDataException($"Mismatched time steps in {cases[c]}/{pol}");
            double Error(double value, int column) => Math.Abs(value - double.Parse(row[column]));
            records[i] = $"{cases[c]},{pol},{grid.AirSteps},{w.Steps},{a:R},{b:R}," +
                $"{w.MonitorT:R},{w.MonitorR:R},{Error(a,4):R},{Error(b,5):R}," +
                $"{Error(w.MonitorT,6):R},{Error(w.MonitorR,7):R},{w.FieldChange:R},{w.PowerChange:R},{w.Stable}";
        });
        foreach (var record in records) Console.WriteLine(record);
    }

    // A convergence test, independent of the external archive. Keep the
    // user's source, lateral wave vector and physical monitors fixed. Vary
    // one integration length at a time and report the incident power too.
    // Independent optical check copied from NanoObliqueFdtdTests.Airy.
    // This is only a validation reference. It never supplies an FDTD result.
    private static double Airy(NanoScene scene, double wavelength)
    {
        double n = Math.Sqrt(NanoOpticalConstants.Permittivity(NanoMaterial.Silica, wavelength).Real);
        double ci = Math.Cos(scene.IncidenceDegrees * Math.PI / 180);
        double ct = Math.Sqrt(1 - (1 - ci * ci) / (n * n));
        double phase = 2 * Math.PI * n * ct * scene.Thickness / wavelength;
        double T(double a, double b)
        {
            double r = Math.Pow((a - b) / (a + b), 2);
            return 1 / (1 + 4 * r * Math.Pow(Math.Sin(phase) / (1 - r), 2));
        }
        return .5 * (T(n * ci, ct) + T(ci, n * ct));
    }

    internal static async Task CheckGlancingSpectrum()
    {
        // Round-trip a real v10 file before invoking the normal product scan.
        var model = NanoScene.Example with
        {
            Name = "SiO2 300 nm - 80 deg - FDTD",
            Structures = [], Solver = NanoSolver.Fdtd, IncidenceDegrees = 80, AzimuthDegrees = 145,
            MeshStep = 10, TimeWindowFs = 100, GaussianWidthFs = 100,
            Pml = new(1000, 1e-60), AutoMesh = false
        };
        string path = Path.Combine(AppContext.BaseDirectory, "plate-80.micro.json");
        await NanoSceneFile.SaveAsync(path, model);
        var scene = await NanoSceneFile.LoadAsync(path);
        var scan = NanoSpectrumSolver.Calculate(scene);
        if (scan.Length != 301) throw new InvalidDataException("Expected 301 wavelengths.");
        Console.WriteLine("nm,resolved,theta_deg,phi_deg,raw_T,raw_R,one_minus_T_R,airy_T,abs_delta_T,p_stable,s_stable,passes_all_checks");
        foreach (var p in scan)
        {
            var ray = p.Orders.Single().Direction;
            double expected = Airy(scene, p.Wavelength);
            double delta = Math.Abs(p.Transmission - expected);
            bool pass = p.Resolved && Math.Round(ray.PolarDegrees, 10) == 80 &&
                ray.AzimuthDegrees is double a && Math.Round(a, 10) == 145 &&
                delta <= .0035 && Math.Abs(p.PowerBalance) <= .0001;
            Console.WriteLine($"{p.Wavelength},{p.Resolved},{ray.PolarDegrees:R},{ray.AzimuthDegrees:R}," +
                $"{p.Transmission:R},{p.Reflection:R},{p.PowerBalance:R},{expected:R},{delta:R}," +
                $"{p.BlochReview!.P.Stable},{p.BlochReview.S.Stable},{pass}");
        }
    }

    internal static void CheckGlancingMesh()
    {
        var scene = NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, IncidenceDegrees = 80, AzimuthDegrees = 145,
            MeshStep = 10, TimeWindowFs = 100, GaussianWidthFs = 100,
            Pml = new(1000, 1e-60), AutoMesh = false, CheckMesh = true
        };
        var cell = new NanoUnitCell(scene);
        var (fine, coarse) = PlanPair(cell);
        Console.WriteLine("nm,grid_nm,steps,stable,p_T,p_R,s_T,s_R,T,R,one_minus_T_R,airy_T,abs_delta_T,mesh_change,resolved");
        foreach (var r in ScanBloch(cell, fine, coarse, [450, 600, 750], null, default))
        {
            var check = r.MeshReview!;
            double reference = Airy(scene, r.Wavelength);
            foreach (var (mesh, p) in new[] { (coarse!, check.Coarse), (fine, check.Fine) })
            {
                var a = p.Polarized!;
                Console.WriteLine($"{p.Wavelength},{mesh.Mesh.Step},{mesh.Mesh.Steps},{p.Resolved}," +
                    $"{a.PT:R},{a.PR:R},{a.ST:R},{a.SR:R},{p.Transmission:R},{p.Reflection:R},{p.PowerBalance:R}," +
                    $"{reference:R},{Math.Abs(reference - p.Transmission):R},{check.MaximumPowerChange:R},{r.Resolved}");
            }
        }
    }

    internal static void CheckBandwidth(string mode)
    {
        Console.WriteLine("nm,pol,width_fs,after_fs,pml_nm,air_steps,steps,air_front,air_back,air_ratio_error,T,R,field_delta,order_change,stable,issues");
        double[] widths = mode switch
        {
            "attenuation" => [100],
            "combined" => [100, 150],
            _ => [15, 50, 100, 150]
        };
        foreach (double width in widths)
        {
            var cell = new NanoUnitCell(NanoScene.Example with
            {
                Structures = [], Solver = NanoSolver.Fdtd, IncidenceDegrees = 80, AzimuthDegrees = 145,
                MeshStep = 10, TimeWindowFs = 100, GaussianWidthFs = width,
                Pml = mode switch
                {
                    "attenuation" => new(1000, 1e-60),
                    "combined" => new(1000),
                    _ => null
                }
            });
            var grid = Plan(cell);
            foreach (int nm in new[] { 450, 600, 750 })
            foreach (bool s in new[] { false, true })
            {
                var (a, b) = BlochYee.MeasureAir(cell, grid, nm, s);
                BlochYee.Solve(cell, grid, nm, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var w);
                Console.WriteLine($"{nm},{(s ? 's' : 'p')},{width},100,{grid.Mesh.PmlThicknessNm},{grid.AirSteps},{w.Steps}," +
                    $"{a:R},{b:R},{w.IncidentMismatch:R},{w.MonitorT:R},{w.MonitorR:R}," +
                    $"{w.FieldChange:R},{w.PowerChange:R},{w.Stable},{w.Issues.ToString().Replace(", ", "|")}");
            }
        }
    }

    internal static void CheckGlancing()
    {
        Console.WriteLine("nm,pol,fs,pml_nm,air_steps,steps,air_front,air_back,air_ratio_error,T,R,field_delta,order_change,stable");
        var scenario = NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, IncidenceDegrees = 80, AzimuthDegrees = 145,
            MeshStep = 10, TimeWindowFs = 100
        };
        // The last two runs use the 1 um PML in Meep v1.25.0
        // python/examples/refl-angular.py. Keep interior dimensions fixed.
        foreach (var (duration, prolongAir, depth) in new[]
            { (100, false, 16), (1200, false, 16), (1200, true, 16), (1200, true, 100), (100, false, 100) })
        {
            var cell = new NanoUnitCell(scenario with
            {
                TimeWindowFs = duration, Pml = depth == 16 ? null : new(depth * scenario.MeshStep)
            });
            var grid = Plan(cell);
            if (prolongAir) grid = grid with { AirSteps = grid.Mesh.Steps };
            foreach (int nm in new[] { 450, 600, 750 })
            {
                foreach (bool s in new[] { false, true })
                {
                    var (a, b) = BlochYee.MeasureAir(cell, grid, nm, s);
                    BlochYee.Solve(cell, grid, nm, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var w);
                    Console.WriteLine($"{nm},{(s ? 's' : 'p')},{duration},{grid.Pml * grid.Mesh.Step},{grid.AirSteps},{w.Steps}," +
                        $"{a:R},{b:R},{Math.Abs(a / b - 1):R},{w.MonitorT:R},{w.MonitorR:R}," +
                        $"{w.FieldChange:R},{w.PowerChange:R},{w.Stable}");
                }
            }
        }
    }

    internal static void CheckGrating()
    {
        Console.WriteLine("angle,nm,step,cutoff,stable,change,zero_T,first_T,T,R,p_field_delta,s_field_delta");
        var grating = MicroOpticsExamples.Structures().Single(e => e.Id == "silica-grating").Scene;
        foreach (int angle in new[] { 30, -30 })
        {
            var cell = new NanoUnitCell(grating with
            {
                Solver = NanoSolver.Fdtd, CheckMesh = true, MeshStep = 20,
                IncidenceDegrees = angle, AzimuthDegrees = 90, TimeWindowFs = 250
            });
            var (fine, coarse) = PlanPair(cell);
            foreach (var result in ScanBloch(cell, fine, coarse, [600, 640], null, default))
            {
                var m = result.MeshReview!;
                foreach (var (step, point) in new[] { (m.CoarseStepNm, m.Coarse), (m.FineStepNm, m.Fine) })
                {
                    var t = point.Orders.Single(o => o.N == 0);
                    var u = point.Orders.Single(o => o.N != 0);
                    Console.WriteLine($"{angle},{point.Wavelength},{step},{m.NearCutoff},{point.Resolved}," +
                        $"{m.MaximumPowerChange:R},{t.Transmission:R},{u.Transmission:R}," +
                        $"{point.Transmission:R},{point.Reflection:R},{point.BlochReview!.P.FieldChange:R},{point.BlochReview.S.FieldChange:R}");
                }
            }
        }
    }

    // The aligned .ctl files (733498ea:inputs/) specify one Meep cell per
    // wavelength and polarization. Read the external archive only here.
    internal static void CompareOblique(string file, string[] cases)
    {
        var rows = File.ReadLines(file).Skip(1).Select(r => r.Split(','))
            .Where(r => r[1] == "Meep").ToDictionary(r => r[0] + "/" + r[2]);
        Console.WriteLine("case,nm,pol,steps,air_front,air_back,T,R,err_air_front,err_air_back,err_T,err_R,stable,field_delta,order_change");
        if (cases is ["all"]) cases = rows.Keys.ToArray();
        var results = new string[cases.Length * 2];
        Parallel.For(0, cases.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            string key = cases[i];
            if (!rows.TryGetValue(key, out var row)) throw new InvalidDataException(key);
            var match = Regex.Match(row[0], @"^(.+)-a(-?\d+)-f(\d+)-d(\d+)(?:-t(\d+))?$");
            int Read(int i) => int.Parse(match.Groups[i].Value);
            var scene = MicroOpticsExamples.Structures().Single(m => m.Id == match.Groups[1].Value).Scene with
            {
                IncidenceDegrees = Read(2), AzimuthDegrees = Read(3), AutoMesh = false,
                MeshStep = Read(4), TimeWindowFs = match.Groups[5].Success ? Read(5) : 200,
                // Aligned cell coordinates in 733498ea, expressed relative to
                // the top of the substrate (z=-.29 or -.315 micrometres).
                SourceZ = Read(4) == 10 ? 1075 : 1070, MonitorZ = Read(4) == 10 ? 847.5 : 855,
                Solver = NanoSolver.Fdtd
            };
            // Only the archived inputs have the -1e-9 um lateral block
            // translation and +1e-9 um cylinder radius. Retain those values
            // when importing the cell instead of recentering the first solid.
            scene = scene with
            {
                Structures = scene.Structures.Select(o => o.Shape == NanoShape.Box
                    ? o with { X = -1e-6, Y = -1e-6 }
                    : o with { Radius = o.Radius + 1e-6 }).ToArray()
            };
            var cell = new NanoUnitCell(scene, centerFirst: false);
            var grid = Plan(cell);
            results[2 * i] = BlochYee.CheckInput(cell, grid, row, false);
            results[2 * i + 1] = BlochYee.CheckInput(cell, grid, row, true);
        });
        foreach (var result in results) Console.WriteLine(result);
    }

    private sealed partial class BlochYee
    {
        private Func<Complex> PointReader(NanoFieldComponent c, double x, double y, double z,
            NanoDirection ray, double nm)
        {
            var taps = ProbeStencil(_grid, c, x, y, z, ray, nm, _parity, Index);
            var read = Reader(c);
            return () =>
            {
                Complex sum = 0;
                foreach (var tap in taps) sum += tap.Weight * read(tap.Index);
                return sum;
            };
        }

        internal static void CheckPoints(NanoUnitCell cell, Grid grid, bool s, string[][] rows)
        {
            var field = new BlochYee(cell, grid, 600, false, s, default);
            var ray = cell.Scene.Incident;
            var points = rows.GroupBy(r => int.Parse(r[1])).ToArray();
            var stops = points.Select(p => p.Key).ToArray();
            using var sequence = field.Run(ray, s, 37, [new(0, 0, ray)], stops, null, default).GetEnumerator();
            foreach (var group in points)
            {
                if (!sequence.MoveNext()) throw new InvalidDataException();
                foreach (var row in group)
                {
                    double At(int i) => double.Parse(row[i]);
                    foreach (var c in Enum.GetValues<NanoFieldComponent>())
                    {
                        var value = field.PointReader(c, At(2) * 1000, At(3) * 1000, At(4) * 1000 + 315, ray, 600)();
                        int i = 5 + 2 * (int)c;
                        var delta = (value - new Complex(At(i), At(i+1))).Magnitude;
                        Console.WriteLine($"{string.Join(',', row.Take(5))},{c},{value.Real:R},{value.Imaginary:R},{delta:R}");
                    }
                }
            }
        }

        internal static (double, double) MeasureAir(NanoUnitCell cell, Grid grid, double nm, bool s)
        {
            var ray = cell.Scene.Incident;
            var orders = new PortOrder[] { new(0, 0, ray) };
            double angle = cell.Scene.AzimuthDegrees;
            double area = (cell.UniformX ? 20 : cell.X) * (cell.UniformY ? 20 : cell.Y) / 1e6;
            var empty = new BlochYee(cell, grid, nm, true, s, default);
            var incident = empty.Run(ray, s, angle, orders, [grid.AirSteps], null, default).Single()[0];
            return (-area * incident.Front.Flux, -area * incident.Back.Flux);
        }

        internal static string CheckInput(NanoUnitCell cell, Grid grid, string[] row, bool s)
        {
            double nm = double.Parse(row[2]);
            var (a, b) = MeasureAir(cell, grid, nm, s);
            Solve(cell, grid, nm, s, BlochCheckpoints(grid.Mesh.Steps, false), null, default, out var window);
            double t = window.MonitorT, r = window.MonitorR;
            double Diff(double value, int col) => value - double.Parse(row[col + (s ? 2 : 0)]);
            return $"{row[0]},{nm},{(s ? 's' : 'p')},{grid.Mesh.Steps},{a:R},{b:R},{t:R},{r:R}," +
                $"{Diff(a,14):R},{Diff(b,15):R},{Diff(t,10):R},{Diff(r,11):R},{window.Stable},{window.FieldChange:R},{window.PowerChange:R}";
        }
    }
}
