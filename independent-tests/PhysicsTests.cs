using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;

namespace IndependentAcceptance;

/// <summary>
/// Closed-form physics checks. The expected values are written from the formulas
/// in docs/COMPUTATION_FORMULAS.md (Snell, Fresnel, ABCD, thin film, OTF), not
/// from product output arrays.
/// </summary>
internal static class PhysicsTests
{
    public static void FresnelNormalIncidence()
    {
        var f = FresnelPower.Evaluate(1d, 1.5d, 1d);
        var expected = Math.Pow((1.5d - 1d) / (1.5d + 1d), 2);
        var rs2 = f.ReflectionS.Magnitude * f.ReflectionS.Magnitude;
        var rp2 = f.ReflectionP.Magnitude * f.ReflectionP.Magnitude;
        var ts2 = f.TransmissionS.Magnitude * f.TransmissionS.Magnitude;
        var tp2 = f.TransmissionP.Magnitude * f.TransmissionP.Magnitude;
        Check.Near(expected, rs2, 1e-15, "normal-incidence S reflectance");
        Check.Near(expected, rp2, 1e-15, "normal-incidence P reflectance");
        Check.Near(1d, rs2 + ts2, 1e-14, "S power flux balance R+T");
        Check.Near(1d, rp2 + tp2, 1e-14, "P power flux balance R+T");
        Check.True(!f.TotalInternalReflection, "normal incidence is not total internal reflection");
    }

    public static void FresnelBrewsterAndTotalInternalReflection()
    {
        const double n1 = 1d, n2 = 1.5d;
        var brewsterCosine = 1d / Math.Sqrt(1d + (n2 / n1) * (n2 / n1));
        var brewster = FresnelPower.Evaluate(n1, n2, brewsterCosine);
        Check.Near(0d, brewster.ReflectionP.Magnitude, 1e-14, "P reflection at Brewster angle");
        Check.True(brewster.ReflectionS.Magnitude > 0.1, "S reflection remains at Brewster angle");
        Check.Near(1d,
            brewster.ReflectionS.Magnitude * brewster.ReflectionS.Magnitude
            + brewster.TransmissionS.Magnitude * brewster.TransmissionS.Magnitude,
            1e-14, "S power conservation at Brewster angle");

        var tir = FresnelPower.Evaluate(1.5d, 1d, 0.5d);
        Check.True(tir.TotalInternalReflection, "60 degree glass-to-air is beyond the critical angle");
        Check.Near(1d, tir.ReflectionS.Magnitude * tir.ReflectionS.Magnitude, 1e-14, "TIR S reflectance magnitude");
        Check.Near(1d, tir.ReflectionP.Magnitude * tir.ReflectionP.Magnitude, 1e-14, "TIR P reflectance magnitude");
    }

    public static void QuarterWaveFilmAntiReflection()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var substrate = new ConstantIndexMaterial("substrate", 1.5d);
        var filmIndex = Math.Sqrt(1.5d);
        var film = new ConstantIndexMaterial("ideal AR film", filmIndex);
        const double wavelength = 550d;
        var thickness = wavelength / (4d * filmIndex);
        var solver = new CoherentThinFilmSolver(air, substrate,
            new[] { new CoherentFilm(film, thickness) });

        var coated = solver.Evaluate(wavelength, 0d, ThinFilmPolarization.Unpolarized);
        Check.True(coated.Reflectance >= 0d, "reflectance is non-negative");
        Check.Near(0d, coated.Reflectance, 1e-12, "ideal quarter-wave film reflectance");
        Check.Near(1d, coated.Reflectance + coated.Transmittance + coated.Absorptance, 1e-12,
            "coated substrate power conservation");

        var bare = new CoherentThinFilmSolver(air, substrate, Array.Empty<CoherentFilm>())
            .Evaluate(wavelength, 0d, ThinFilmPolarization.Unpolarized);
        Check.Near(0.04d, bare.Reflectance, 1e-12, "bare n=1.5 interface normal reflectance");
    }

    public static void ThinFilmObliquePowerConservation()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var substrate = new ConstantIndexMaterial("substrate", 1.5d);
        var film = new ConstantIndexMaterial("film", 1.38d);
        var solver = new CoherentThinFilmSolver(air, substrate,
            new[] { new CoherentFilm(film, 90d) });
        foreach (var angle in new[] { 0d, 25d, 45d, 70d })
        {
            var p = solver.Evaluate(532d, angle, ThinFilmPolarization.Unpolarized);
            Check.Near(1d, p.Reflectance + p.Transmittance + p.Absorptance, 1e-12,
                $"power conservation at {angle} degrees");
            Check.True(double.IsFinite(p.LogTransmittance), $"finite log transmittance at {angle} degrees");
        }
    }

    public static void ThickLensMatrixMatchesClosedForm()
    {
        var optic = TestOptics.CreateSinglet();
        var matrix = optic.Paraxial.GetTransferMatrix(1, 2, TestOptics.DLineNanometers);
        var n = optic.SurfaceGroup.Items[1].MaterialAfter.RefractiveIndex(TestOptics.DLineNanometers);
        var r1 = TestOptics.FrontRadius;
        var r2 = TestOptics.RearRadius;
        var d = TestOptics.CenterThickness;

        // R_i = [[1, 0], [-(n_out - n_in)/(n_out R_i), n_in/n_out]]
        // built with a plain 2x2 multiplication, independently of Core.
        static (double A, double B, double C, double D) Mul(
            (double A, double B, double C, double D) x, (double A, double B, double C, double D) y) =>
            (x.A * y.A + x.B * y.C, x.A * y.B + x.B * y.D,
             x.C * y.A + x.D * y.C, x.C * y.B + x.D * y.D);
        var front = (A: 1d, B: 0d, C: -(n - 1d) / (n * r1), D: 1d / n);
        var gap = (A: 1d, B: d, C: 0d, D: 1d);
        var rear = (A: 1d, B: 0d, C: (n - 1d) / r2, D: n);
        var expected = Mul(Mul(rear, gap), front);

        Check.Near(expected.A, matrix.A, 1e-12, "thick-lens A");
        Check.Near(expected.B, matrix.B, 1e-12, "thick-lens B");
        Check.Near(expected.C, matrix.C, 1e-12, "thick-lens C");
        Check.Near(expected.D, matrix.D, 1e-12, "thick-lens D");
        Check.Near(1d, matrix.A * matrix.D - matrix.B * matrix.C, 1e-12, "air-to-air matrix determinant");
        Check.Near(-matrix.C, optic.Paraxial.ElementOpticalPower(1, 2, TestOptics.DLineNanometers),
            1e-13, "element optical power is -C");
        Check.Near(-1d / matrix.C, optic.Paraxial.EstimateEffectiveFocalLength(), 1e-9,
            "effective focal length is -1/C");
    }

    public static void RealRefractionObeysVectorSnell()
    {
        var optic = TestOptics.CreateSinglet();
        const double pupilY = 0.08;
        var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
            0, 0, 0, pupilY, TestOptics.DLineNanometers / 1000d);
        var incident = bundle.Rays[0].Direction;
        var sample = optic.SequentialRayTracer.TraceGenericSurfaceSample(
            0, 0, 0, pupilY, TestOptics.DLineNanometers / 1000d, 1);
        Check.True(sample is not null, "front-surface ray sample exists");
        Check.True(!sample!.Vignetted, "pupil ray is not vignetted at front surface");
        var outgoing = sample.Direction;
        var before = sample.RefractiveIndexBefore ?? throw new CheckFailedException("incident index is missing");
        var after = sample.RefractiveIndexAfter ?? throw new CheckFailedException("transmitted index is missing");
        Check.Near(1d, before, 1e-12, "air incident index");
        Check.Near(optic.SurfaceGroup.Items[1].MaterialAfter.RefractiveIndex(TestOptics.DLineNanometers),
            after, 1e-12, "glass transmitted index");
        Check.Near(1d, incident.Length, 1e-12, "incident direction unit length");
        Check.Near(1d, outgoing.Length, 1e-12, "refracted direction unit length");

        var surface = optic.SurfaceGroup.Items[1];
        var vertex = surface.CoordinateSystem.Origin;
        var sphereCenter = new Vector3D(vertex.X, vertex.Y, vertex.Z + surface.Radius);
        var normal = sample.Position - sphereCenter;
        normal /= normal.Length;
        var lhs = Cross(incident, normal) * before;
        var rhs = Cross(outgoing, normal) * after;
        Check.Near(0d, (lhs - rhs).Length, 2e-13, "n1*(d_in x N) = n2*(d_out x N)");
        Check.True(Dot(incident, normal) < 0d && Dot(outgoing, normal) < 0d,
            "refracted ray stays on the forward side of the sphere normal");
    }

    public static void RealMarginalRayFocusesAtParaxialFocus()
    {
        var optic = TestOptics.CreateSinglet();
        var matrix = optic.Paraxial.GetTransferMatrix(1, 2, TestOptics.DLineNanometers);
        var bfl = -matrix.A / matrix.C;
        var final = optic.SequentialRayTracer.TraceGenericFinalSample(
            0, 0, 0, 1e-3, TestOptics.DLineNanometers / 1000d);
        Check.True(final is not null, "final ray sample exists");
        Check.True(!final!.Vignetted && final.Intensity > 0d, "small on-axis pupil ray reaches the image plane");
        Check.True(final.Direction.Z > 0d, "focused ray direction is forward");
        var slope = final.Direction.Y / final.Direction.Z;
        Check.True(Math.Abs(slope) > 1e-12, "focused marginal ray has a non-zero slope");
        var rearVertexZ = optic.SurfaceGroup.Items[2].CoordinateSystem.Origin.Z;
        var focusZ = final.Position.Z - final.Position.Y / slope;
        Check.Near(bfl, focusZ - rearVertexZ, 2e-3, "real near-axis focus distance to second vertex");
        Check.Near(-1d / matrix.C, bfl / matrix.A, 4e-4, "BFL=A*EFL relation sanity");
    }

    public static void OnAxisFftPsfSymmetryAndMtfNormalization()
    {
        var optic = TestOptics.CreateSinglet();
        var wavelength = optic.Wavelengths[0];
        var psf = DiffractionEngine.ComputeFftPsf(optic, (0, 0), wavelength, 32, 64);
        var n = psf.GridSize;
        Check.Equal(64, n, "FFT PSF grid size");
        var max = 0d;
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var v = psf.Values[y, x];
            Check.True(double.IsFinite(v) && v >= 0d, $"PSF value at ({x},{y}) is finite and non-negative");
            max = Math.Max(max, v);
        }
        Check.True(max > 0d, "PSF has positive peak");
        var center = n / 2;
        for (var y = 0; y < n; y++)
        for (var x = 1; x < center; x++)
        {
            var a = psf.Values[y, center + x];
            var b = psf.Values[y, center - x];
            Check.Near(b, a, max * 1e-9, $"PSF x-mirror symmetry at ({x},{y})");
            var c = psf.Values[center + x, y];
            var d = psf.Values[center - x, y];
            Check.Near(d, c, max * 1e-9, $"PSF y-mirror symmetry at ({x},{y})");
        }

        var mtf = DiffractionEngine.ComputeFftMtf(psf, optic, wavelength);
        Check.True(mtf.Frequency.Count == mtf.Tangential.Count && mtf.Tangential.Count == mtf.Sagittal.Count,
            "MTF arrays have equal lengths");
        Check.True(mtf.Frequency.Count > 1, "MTF has frequencies");
        Check.Near(1d, mtf.Tangential[0], 1e-9, "tangential MTF at zero frequency");
        Check.Near(1d, mtf.Sagittal[0], 1e-9, "sagittal MTF at zero frequency");
        foreach (var value in mtf.Tangential.Concat(mtf.Sagittal))
            Check.InRange(value, 0d, 1d + 1e-8, "MTF bounded by 1");
        Check.True(mtf.CutoffFrequency > 0d, "MTF cutoff frequency is positive");
    }

    public static void NBk7CatalogIdentity()
    {
        var optic = TestOptics.CreateSinglet();
        var glass = optic.Materials.Resolve("N-BK7");
        var nd = glass.RefractiveIndex(587.5618);
        Check.Near(1.5168d, nd, 1.5e-3, "N-BK7 catalog nd near 587.56 nm");
        var nf = glass.RefractiveIndex(486.1327);
        var nc = glass.RefractiveIndex(656.2725);
        var vd = (nd - 1d) / (nf - nc);
        Check.InRange(vd, 63.5d, 64.8d, "N-BK7 Abbe number from catalog dispersion");
        Check.True(nf > nd && nd > nc, "normal dispersion nF > nd > nC for N-BK7");
    }

    public static void FirstOrderAnalysisAgreesWithParaxialMatrix()
    {
        var optic = TestOptics.CreateSinglet();
        var data = optic.Analyses.Create("First Order").GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome, "First Order analysis outcome");
        Check.True(data.Values.TryGetValue("EffectiveFocalLength", out var value)
            && value is double, "First Order contains EffectiveFocalLength");
        var matrix = optic.Paraxial.GetTransferMatrix(1, 2, TestOptics.DLineNanometers);
        Check.Near(-1d / matrix.C, (double)value!, 1e-9, "First Order EFL equals -1/C");
    }

    public static void MirrorReflectionFollowsReflectionLaw()
    {
        var z = Math.Sqrt(1d - 0.3d * 0.3d - 0.2d * 0.2d);
        var incoming = new Vector3D(0.3d, 0.2d, z);
        var normal = new Vector3D(0, 0, 1);
        var model = new RefractiveReflectiveInteractionModel(isReflective: true);
        var context = new SurfaceInteractionContext(normal, 1d, 1d, TestOptics.DLineNanometers, true);
        var result = model.Interact(new RealRay(new Vector3D(0, 0, -1), incoming, TestOptics.DLineNanometers), context);

        Check.Equal(RayInteractionKind.Reflected, result.Kind, "mirror interaction kind");
        var expected = incoming - normal * (2d * Dot(incoming, normal));
        Check.Near(expected.X, result.Ray.Direction.X, 1e-14, "mirror reflected direction X");
        Check.Near(expected.Y, result.Ray.Direction.Y, 1e-14, "mirror reflected direction Y");
        Check.Near(expected.Z, result.Ray.Direction.Z, 1e-14, "mirror reflected direction Z");
        Check.Near(1d, result.Ray.Direction.Length, 1e-14, "reflected direction unit length");
    }

    public static void EncircledEnergyIsMonotoneAndReachesUnitPower()
    {
        var optic = TestOptics.CreateSinglet();
        var data = new DiffractionEncircledEnergyAnalysis(
            optic, pupilSampling: 32, imageSampling: 64, numPoints: 81,
            wavelengthNumber: 1, fieldNumber: 1, type: "encircled",
            reference: "centroid", maximumDistanceMicrometers: 60d).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome, $"encircled energy outcome: {data.OutcomeReason}");
        var series = data.PlotSeries;
        Check.True(series.Count >= 2, "encircled energy has an expected curve plus field curve");
        var actual = series[^1];
        Check.True(actual.Points.Count == 81, "encircled energy has the requested number of radius knots");
        var previous = double.NegativeInfinity;
        foreach (var point in actual.Points)
        {
            Check.True(double.IsFinite(point.Y), "encircled energy is finite");
            Check.True(point.Y + 1e-14 >= previous, "encircled energy is non-decreasing with radius");
            previous = point.Y;
        }
        Check.InRange(actual.Points[0].Y, 0d, 1e-12, "encircled energy at zero radius");
        Check.InRange(actual.Points[^1].Y, 0.99d, 1d + 1e-9, "encircled energy near 60 micrometres");
    }

    private static Vector3D Cross(Vector3D a, Vector3D b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
