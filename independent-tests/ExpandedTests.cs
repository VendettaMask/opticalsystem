using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.CoatingDesign.Engine;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Analysis.Assembly;
using OpticalSystemDesign.Core.Analysis.Imaging;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

namespace IndependentAcceptance;

internal static class ExpandedTests
{
    public static void CauchyAndSellmeierDispersionFollowFormulas()
    {
        var cauchy = new CauchyMaterial("synthetic Cauchy", 1.5d, 0.01d, 0.0001d);
        const double lambdaNanometers = 500d;
        var lambdaMicrometers = lambdaNanometers / 1000d;
        var lambdaSquared = lambdaMicrometers * lambdaMicrometers;
        var expectedCauchy = 1.5d + 0.01d / lambdaSquared + 0.0001d / (lambdaSquared * lambdaSquared);
        Check.Near(expectedCauchy, cauchy.RefractiveIndex(lambdaNanometers), 1e-14,
            "Cauchy n(lambda) = A + B/lambda^2 + C/lambda^4");
        Check.Near(0d, cauchy.ExtinctionCoefficient(lambdaNanometers), 1e-15,
            "transparent Cauchy extinction");
        Check.True(cauchy.RefractiveIndex(400d) > cauchy.RefractiveIndex(700d),
            "Cauchy model has normal dispersion for positive B");

        var sellmeier = new SellmeierMaterial("synthetic Sellmeier",
            new[] { 0.5d, 0.2d }, new[] { 0.01d, 0.05d });
        const double wavelength = 600d;
        var sellmeierLambda = wavelength / 1000d;
        var sellmeierLambdaSquared = sellmeierLambda * sellmeierLambda;
        var expectedSellmeierSquared = 1d
            + 0.5d * sellmeierLambdaSquared / (sellmeierLambdaSquared - 0.01d)
            + 0.2d * sellmeierLambdaSquared / (sellmeierLambdaSquared - 0.05d);
        Check.Near(Math.Sqrt(expectedSellmeierSquared), sellmeier.RefractiveIndex(wavelength), 1e-14,
            "Sellmeier n^2 = 1 + sum B_i lambda^2/(lambda^2-C_i)");
        Check.Throws<ArgumentException>(
            () => new SellmeierMaterial("bad", new[] { 1d }, Array.Empty<double>()),
            "Sellmeier rejects mismatched B/C coefficient arrays");
    }

    public static void ThinFilmPolarizationAverageAndAbsorption()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var glass = new ConstantIndexMaterial("glass", 1.5d);
        var film = new ConstantIndexMaterial("film", 1.38d);
        var solver = new CoherentThinFilmSolver(air, glass,
            new[] { new CoherentFilm(film, 90d) });
        foreach (var angle in new[] { 0d, 30d, 60d })
        {
            var s = solver.Evaluate(532d, angle, ThinFilmPolarization.S);
            var p = solver.Evaluate(532d, angle, ThinFilmPolarization.P);
            var u = solver.Evaluate(532d, angle, ThinFilmPolarization.Unpolarized);
            Check.Near((s.Reflectance + p.Reflectance) / 2d, u.Reflectance, 1e-14,
                $"unpolarized R averages S/P at {angle} degrees");
            Check.Near((s.Transmittance + p.Transmittance) / 2d, u.Transmittance, 1e-14,
                $"unpolarized T averages S/P at {angle} degrees");
            Check.Near((s.Absorptance + p.Absorptance) / 2d, u.Absorptance, 1e-14,
                $"unpolarized A averages S/P at {angle} degrees");
            Check.Near(1d, s.Reflectance + s.Transmittance + s.Absorptance, 1e-12,
                $"S power conservation at {angle} degrees");
            Check.Near(1d, p.Reflectance + p.Transmittance + p.Absorptance, 1e-12,
                $"P power conservation at {angle} degrees");
        }
        Check.True(Math.Abs(solver.Evaluate(532d, 60d, ThinFilmPolarization.S).Reflectance
            - solver.Evaluate(532d, 60d, ThinFilmPolarization.P).Reflectance) > 1e-4,
            "oblique thin-film reflectance is polarization dependent");

        var absorbingFilm = new ConstantIndexMaterial("absorbing film", 1.5d, 0.2d);
        var absorbing = new CoherentThinFilmSolver(air, glass,
            new[] { new CoherentFilm(absorbingFilm, 80d) });
        foreach (var polarization in new[]
                 {
                     ThinFilmPolarization.S, ThinFilmPolarization.P, ThinFilmPolarization.Unpolarized
                 })
        {
            var power = absorbing.Evaluate(550d, 35d, polarization);
            Check.True(double.IsFinite(power.Reflectance) && double.IsFinite(power.Transmittance)
                && double.IsFinite(power.Absorptance), $"absorbing film returns finite powers ({polarization})");
            Check.InRange(power.Reflectance, 0d, 1d + 1e-12, $"absorbing film R bounds ({polarization})");
            Check.InRange(power.Transmittance, 0d, 1d + 1e-12, $"absorbing film T bounds ({polarization})");
            Check.InRange(power.Absorptance, 0d, 1d + 1e-12, $"absorbing film A bounds ({polarization})");
            Check.Near(1d, power.Reflectance + power.Transmittance + power.Absorptance, 1e-12,
                $"absorbing film R+T+A conservation ({polarization})");
            Check.True(power.Absorptance > 1e-9, $"absorbing film has positive absorptance ({polarization})");
        }
    }

    public static void QuarterWaveThicknessUsesObliqueRefractiveAngle()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var film = new ConstantIndexMaterial("film", 1.5d);
        const double wavelength = 550d;
        var normal = CoherentThinFilmSolver.QuarterWaveThickness(film, air, wavelength, 0d);
        Check.Near(wavelength / (4d * 1.5d), normal, 1e-14,
            "normal-incidence quarter-wave physical thickness");
        const double angleDegrees = 30d;
        var expected = wavelength / (4d * Math.Sqrt(1.5d * 1.5d
            - Math.Sin(angleDegrees * Math.PI / 180d) * Math.Sin(angleDegrees * Math.PI / 180d)));
        var oblique = CoherentThinFilmSolver.QuarterWaveThickness(film, air, wavelength, angleDegrees);
        Check.Near(expected, oblique, 1e-13,
            "oblique quarter-wave thickness uses the refracted normal wavevector");
        Check.True(oblique > normal, "oblique quarter-wave film is physically thicker than at normal incidence");
    }

    public static void GaussianBeamFreeSpaceMatchesClosedForm()
    {
        var optic = new Optic("free-space Gaussian control");
        optic.Fields.Add(new FieldPoint { Label = "On axis", Weight = 1 });
        optic.Wavelengths.Add(new Wavelength { Label = "d", Nanometers = 550d, Weight = 1, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces(new[]
        {
            new OpticalSurface { Label = "Object", Thickness = double.PositiveInfinity, Material = "Air", SemiDiameter = 10d },
            new OpticalSurface { Label = "Plane", Thickness = 100d, Material = "Air", SemiDiameter = 10d },
            new OpticalSurface { Label = "Image", Thickness = 0d, Material = "Air", SemiDiameter = 10d }
        });
        var wave = optic.Wavelengths[0];
        const double waist = 0.1d;
        var lambdaMillimeters = wave.Micrometers / 1000d;
        var rayleigh = Math.PI * waist * waist / lambdaMillimeters;
        var distance = optic.SurfaceGroup.Items[1].Thickness;
        var expectedSize = waist * Math.Sqrt(1d + (distance / rayleigh) * (distance / rayleigh));
        var beam = optic.Paraxial.GaussianBeam(
            surfaceNumber: 2, wavelengthMicrometers: wave.Micrometers,
            embeddedWaist: waist, surfaceOneToWaist: 0d);
        Check.Near(expectedSize, beam.Size, expectedSize * 1e-12, "Gaussian beam free-space radius");
        Check.Near(waist, beam.Waist, waist * 1e-12, "Gaussian beam constant waist in homogeneous space");
        Check.Near(distance, beam.WaistToSurface, distance * 1e-12, "Gaussian beam waist position");
        Check.Near(rayleigh, beam.RayleighRange, rayleigh * 1e-12, "Gaussian beam Rayleigh range");
        Check.Near(waist / rayleigh, beam.SemiDivergenceRadians, 1e-12,
            "Gaussian beam far-field half-divergence");
        var expectedCurvature = distance + rayleigh * rayleigh / distance;
        Check.Near(expectedCurvature, beam.PhaseRadius, expectedCurvature * 1e-12,
            "Gaussian beam wavefront radius of curvature");
        var scaled = optic.Paraxial.GaussianBeam(
            surfaceNumber: 2, wavelengthMicrometers: wave.Micrometers,
            embeddedWaist: waist, surfaceOneToWaist: 0d, mSquared: 4d);
        Check.Near(2d * beam.Size, scaled.Size, scaled.Size * 1e-12,
            "M^2=4 scales Gaussian beam radius by two");
        Check.Near(2d * beam.Waist, scaled.Waist, scaled.Waist * 1e-12,
            "M^2=4 scales derived beam waist by two");
        Check.Near(2d * beam.SemiDivergenceRadians, scaled.SemiDivergenceRadians, 1e-12,
            "M^2=4 scales Gaussian half-divergence by two");
        Check.Near(beam.RayleighRange, scaled.RayleighRange, 1e-12,
            "M^2 scaling leaves the embedded Rayleigh range unchanged");
        Check.Near(wave.Micrometers, optic.Wavelengths[0].Micrometers, 0,
            "Gaussian beam query leaves the source wavelength unchanged");
    }

    public static void GeometryNormalAndSphereIntersectionMatchClosedForm()
    {
        var asphere = new EvenAsphereGeometry(80d, -0.5d, new[] { 2e-5d, 3e-8d });
        const double x = 12d;
        const double y = 7d;
        var point = new Vector3D(x, y, asphere.Sag(x, y));
        var normal = asphere.SurfaceNormal(point);
        Check.Near(1d, normal.Length, 1e-13, "asphere normal is unit length");
        const double h = 1e-5d;
        var dzdx = (asphere.Sag(x + h, y) - asphere.Sag(x - h, y)) / (2d * h);
        var dzdy = (asphere.Sag(x, y + h) - asphere.Sag(x, y - h)) / (2d * h);
        var expected = new Vector3D(-dzdx, -dzdy, 1d);
        expected /= expected.Length;
        Check.Near(1d, Math.Abs(Dot(normal, expected)), 1e-8,
            "asphere normal is parallel to (-dz/dx,-dz/dy,1)");

        var sphere = new StandardGeometry(100d, 0d);
        var origin = new Vector3D(4d, -2d, -25d);
        var direction = new Vector3D(0.05d, 0.02d, 1d);
        direction /= direction.Length;
        var hit = sphere.DistanceToIntersection(origin, direction);
        Check.True(hit.IsHit, $"sphere intersection succeeds (status {hit.Status})");
        Check.Near(0d, hit.Residual, 1e-11, "sphere intersection residual");
        var byDistance = origin + direction * hit.Distance;
        Check.Near(0d, (byDistance - hit.Point).Length, 1e-12, "intersection point equals origin + t*dir");
        Check.Near(sphere.Sag(hit.Point.X, hit.Point.Y), hit.Point.Z, 1e-10,
            "sphere intersection satisfies the declared sag equation");
        Check.Near(1d, hit.Normal.Length, 1e-12, "intersection normal is unit length");
    }

    public static void CoordinateSystemRoundTripPreservesPointsAndLengths()
    {
        var system = new CoordinateSystem(new Vector3D(3d, -2d, 5d), 30d, -25d, 40d);
        var localPoint = new Vector3D(4d, -1d, 6d);
        var globalPoint = system.ToGlobalPoint(localPoint);
        var backPoint = system.ToLocalPoint(globalPoint);
        Check.Near(0d, (backPoint - localPoint).Length, 1e-14, "coordinate point roundtrip");
        Check.True((globalPoint - localPoint).Length > 1d, "rotated coordinate system actually transforms point");
        var localDirection = new Vector3D(0.2d, 0.5d, 0.7d);
        var globalDirection = system.ToGlobalDirection(localDirection);
        Check.Near(localDirection.Length, globalDirection.Length, 1e-14,
            "rotation preserves direction length");
        var backDirection = system.ToLocalDirection(globalDirection);
        Check.Near(0d, (backDirection - localDirection).Length, 1e-14,
            "coordinate direction roundtrip");
    }

    public static void ApodizationModelsMatchAnalyticFormulas()
    {
        const double x = 0.3d;
        const double y = 0.4d;
        const double radiusSquared = x * x + y * y;
        var gaussian = new GaussianApodization(0.8d);
        Check.Near(Math.Exp(-radiusSquared / (2d * 0.8d * 0.8d)), gaussian.Intensity(x, y), 1e-15,
            "Gaussian apodization intensity exp(-r^2/(2 sigma^2))");
        Check.Near(1d, gaussian.Intensity(0d, 0d), 1e-15, "Gaussian apodization is normalized on axis");

        var cosine = new CosineSquaredApodization(1.2d);
        var radius = Math.Sqrt(radiusSquared);
        var cosineExpected = Math.Pow(Math.Cos(Math.PI * radius / (2d * 1.2d)), 2d);
        Check.Near(cosineExpected, cosine.Intensity(x, y), 1e-15,
            "cosine-squared apodization cos^2(pi r/(2 R))");
        Check.Near(0d, cosine.Intensity(1.2d, 0d), 0d, "cosine-squared apodization ends at its radius");

        var zemax = new ZemaxApodization(ZemaxApodizationType.Gaussian, 0.7d);
        Check.Near(Math.Exp(-2d * 0.7d * radiusSquared), zemax.Intensity(x, y), 1e-15,
            "Zemax Gaussian apodization intensity exp(-2 G rho^2)");
        Check.Near(0.7d, zemax.Factor, 0d, "Zemax apodization retains its factor");
    }

    public static void RemainingApodizationModelsMatchAnalyticProfiles()
    {
        const double x = 0.3d;
        const double y = 0.4d;
        var radius = Math.Sqrt(x * x + y * y);
        var hann = new HannApodization(2d);
        Check.Near(0.5d * (1d - Math.Cos(2d * Math.PI * radius / 2d)),
            hann.Intensity(x, y), 1e-15, "Hann apodization intensity formula");
        Check.Near(0d, hann.Intensity(1d, 0d), 0d, "Hann apodization ends at half-diameter radius");

        var polynomial = new PolynomialApodization(1d, 2d);
        Check.Near(Math.Pow(1d - radius * radius, 2d),
            polynomial.Intensity(x, y), 1e-15, "polynomial apodization (1-r^2)^p");
        Check.Near(0d, polynomial.Intensity(1d, 0d), 0d, "polynomial apodization ends at its radius");

        var superGaussian = new SuperGaussianApodization(1d, 4d);
        Check.Near(Math.Exp(-Math.Pow(radius, 4d)),
            superGaussian.Intensity(x, y), 1e-15, "super-Gaussian exp(-(r/w)^p)");
        Check.Throws<ArgumentOutOfRangeException>(
            () => new SuperGaussianApodization(1d, 1.5d),
            "super-Gaussian rejects exponent below two");

        var tukey = new TukeyApodization(1d, 0.5d);
        Check.Near(1d, tukey.Intensity(0.5d, 0d), 0d,
            "Tukey flat region is unity inside the taper start");
        var taperRadius = 0.875d;
        var argument = Math.PI * (taperRadius - 0.75d) / 0.25d;
        Check.Near(0.5d * (1d + Math.Cos(argument)),
            tukey.Intensity(taperRadius, 0d), 1e-15, "Tukey cosine taper formula");
        Check.Near(0d, tukey.Intensity(1d, 0d), 0d, "Tukey apodization ends at its radius");
        Check.Throws<ArgumentOutOfRangeException>(
            () => new TukeyApodization(1d, 1.1d),
            "Tukey rejects alpha above one");
    }

    public static void WavefrontStatisticsRemovePistonTiltAndComputeRms()
    {
        var wavefront = new List<WavefrontSample>();
        var pupils = new List<PupilSample>();
        const int side = 5;
        for (var iy = 0; iy < side; iy++)
        for (var ix = 0; ix < side; ix++)
        {
            var x = -1d + 2d * ix / (side - 1);
            var y = -1d + 2d * iy / (side - 1);
            var opd = 2d + 3d * x + 4d * y + 5d * (x * x + y * y);
            wavefront.Add(new WavefrontSample(x, y, 0, 0, 0, opd, 1d));
            pupils.Add(new PupilSample(x, y, 1d));
        }
        var total = pupils.Sum(pupil => pupil.Weight);
        var meanRadiusSquared = wavefront.Sum(sample =>
            sample.NormalizedPupilX * sample.NormalizedPupilX
            + sample.NormalizedPupilY * sample.NormalizedPupilY) / wavefront.Count;
        var residual = wavefront.Select(sample =>
            5d * (sample.NormalizedPupilX * sample.NormalizedPupilX
                + sample.NormalizedPupilY * sample.NormalizedPupilY - meanRadiusSquared)).ToArray();
        var expectedRms = Math.Sqrt(residual.Sum(value => value * value) / residual.Length);
        var expectedPv = residual.Max() - residual.Min();
        var actual = WavefrontStatistics.Measure(
            wavefront, pupils, WavefrontReferenceKind.Centroid, useIntensityWeights: false);
        Check.Equal(side * side, actual.SampleCount, "wavefront statistics retain all valid samples");
        Check.Near(expectedRms, actual.Rms, 1e-13, "wavefront RMS after centroid piston/tilt projection");
        Check.Near(expectedPv, actual.PeakToValley, 1e-13, "wavefront peak-to-valley after detrending");
        Check.True(total > 0d, "synthetic pupil weights are positive");

        var chief = WavefrontStatistics.Measure(
            wavefront, pupils, WavefrontReferenceKind.ChiefRay, useIntensityWeights: false);
        Check.True(chief.Rms > actual.Rms, "centroid reference removes synthetic tilt in addition to piston");
    }

    public static void SeededDiskSamplesAreDeterministicAndNormalized()
    {
        var first = ApertureSampler.GenerateSeededUniformDisk(257, 42UL);
        var repeated = ApertureSampler.GenerateSeededUniformDisk(257, 42UL);
        var different = ApertureSampler.GenerateSeededUniformDisk(257, 43UL);
        Check.Equal(first.Count, repeated.Count, "seeded disk sample count");
        Check.Near(1d, first.Sum(sample => sample.Weight), 1e-14, "seeded disk weights sum to one");
        var maximumDifference = 0d;
        var differentSeedDifference = 0d;
        for (var i = 0; i < first.Count; i++)
        {
            Check.Near(first[i].X, repeated[i].X, 0d, $"seed-42 sample {i} X repeats");
            Check.Near(first[i].Y, repeated[i].Y, 0d, $"seed-42 sample {i} Y repeats");
            Check.Near(first[i].Weight, repeated[i].Weight, 0d, $"seed-42 sample {i} weight repeats");
            Check.InRange(first[i].X * first[i].X + first[i].Y * first[i].Y, 0d, 1d + 1e-12,
                $"sample {i} lies inside the unit disk");
            maximumDifference = Math.Max(maximumDifference, Math.Abs(first[i].X) + Math.Abs(first[i].Y));
            differentSeedDifference = Math.Max(differentSeedDifference,
                Math.Abs(first[i].X - different[i].X));
        }
        Check.True(maximumDifference > 0.5d, "disk samples are not all at the origin");
        Check.True(differentSeedDifference > 1e-12, "different seeds produce different disk samples");
    }

    public static void HuygensPsfRejectsInvalidSamplingArguments()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        const double pitch = 0.001d;
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeHuygensPsf(optic, (0, 0), wave, 1, 16, pitch),
            "Huygens PSF rejects a single pupil sample");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeHuygensPsf(optic, (0, 0), wave, 8, 0, pitch),
            "Huygens PSF rejects a zero image grid");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeHuygensPsf(optic, (0, 0), wave, 8, 16, 0d),
            "Huygens PSF rejects a zero pixel pitch");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeHuygensPsf(optic, (0, 0), wave, 8, 16, double.NaN),
            "Huygens PSF rejects a NaN pixel pitch");
    }

    public static void PolarizedSingletPowerMatchesBareInterfaceProduct()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("glass", 1.5d);
        var source = optic.SequentialRayTracer.RayGenerator
            .GenerateGeneric(0d, 0d, 0d, 0d, wave.Micrometers).Rays.Single();
        const double n = 1.5d;
        var interfaceTransmission = 4d * n / ((n + 1d) * (n + 1d));
        var expected = interfaceTransmission * interfaceTransmission;
        var target = optic.SurfaceGroup.Items.Count - 1;
        var xPolarized = optic.SequentialRayTracer.TracePolarized(
            source, new JonesInputState(1d, 0d), target,
            inputCoordinates: optic.SurfaceGroup.Items[0].CoordinateSystem,
            includePropagationPhase: false);
        var yPolarized = optic.SequentialRayTracer.TracePolarized(
            source, new JonesInputState(0d, 1d), target,
            inputCoordinates: optic.SurfaceGroup.Items[0].CoordinateSystem,
            includePropagationPhase: false);
        Check.Near(expected, xPolarized.PolarizedIntensity, 2e-10,
            "X-polarized on-axis singlet transmission equals two bare interfaces");
        Check.Near(expected, yPolarized.PolarizedIntensity, 2e-10,
            "Y-polarized on-axis singlet transmission equals two bare interfaces");
        Check.Near(xPolarized.PolarizedIntensity, yPolarized.PolarizedIntensity, 1e-12,
            "on-axis polarization transmission is rotationally symmetric");
        foreach (var input in new[]
                 {
                     new JonesInputState(1d, 1d, 0d, 0d),
                     new JonesInputState(1d, 1d, 0d, 45d),
                     new JonesInputState(1d, 1d, 0d, 90d)
                 })
        {
            var trace = optic.SequentialRayTracer.TracePolarized(
                source, input, target,
                inputCoordinates: optic.SurfaceGroup.Items[0].CoordinateSystem,
                includePropagationPhase: false);
            Check.Near(expected, trace.PolarizedIntensity, 2e-10,
                "diagonal, elliptical and circular on-axis inputs retain the same normal-incidence power");
        }
        Check.True(double.IsFinite(xPolarized.UnpolarizedIntensity),
            "polarized trace also returns a finite unpolarized power");
    }

    public static void SurfaceSemiDiameterVignettesOutsidePupil()
    {
        var optic = TestOptics.CreateSinglet();
        optic.SurfaceGroup.Items[1].SemiDiameterDefinesPhysicalAperture = true;
        optic.SurfaceGroup.Items[2].SemiDiameterDefinesPhysicalAperture = true;
        optic.SurfaceGroup.Items[1].SemiDiameter = 3d;
        optic.SurfaceGroup.Items[2].SemiDiameter = 3d;
        var wave = optic.Wavelengths[0];
        var inside = optic.SequentialRayTracer.RayGenerator
            .GenerateGeneric(0d, 0d, 0d, 0.5d, wave.Micrometers).Rays.Single();
        var outside = optic.SequentialRayTracer.RayGenerator
            .GenerateGeneric(0d, 0d, 0d, 1d, wave.Micrometers).Rays.Single();
        var insideSample = optic.SequentialRayTracer.TraceFinalSamples(new RealRayBundle(new[] { inside })).Single();
        var outsideSample = optic.SequentialRayTracer.TraceFinalSamples(new RealRayBundle(new[] { outside })).Single();
        Check.True(insideSample is not null && !insideSample.Vignetted && insideSample.Intensity > 0d,
            "pupil ray inside the physical semi-diameter reaches the image");
        Check.True(outsideSample is null || outsideSample.Vignetted || outsideSample.Intensity <= 0d,
            "ray outside the surface semi-diameter is vignetted or receives zero intensity");
    }

    public static void DampedLeastSquaresRespectsVariableBounds()
    {
        var x = 0.25d;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable("bounded x", () => x, value => x = value, 0d, 1d));
        problem.AddOperand(new Operand("target outside the upper bound", 5d, 1d, () => x));
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 50);
        Check.InRange(x, 0d, 1d, "DLS variable remains inside its declared bounds");
        Check.True(result.FinalMerit <= 16d + 1e-8d,
            $"DLS reaches the constrained boundary optimum (merit {result.FinalMerit:R})");
        Check.True(result.FinalMerit >= 16d - 1e-6d,
            "unattainable target cannot beat the boundary least-squares residual");
    }

    public static void SeededMonteCarloRepeatsAndRestoresState()
    {
        static double[] TrialMerits(int seed)
        {
            var optic = TestOptics.CreateSinglet();
            var x = 0d;
            var variable = new DelegateVariable("x", () => x, value => x = value, -5d, 5d);
            var tolerancing = optic.CreateTolerancing();
            tolerancing.AddPerturbation(new VariablePerturbation(
                "unit normal", variable, new NormalSampler(0d, 1d)));
            tolerancing.AddOperand(new Operand("squared error", 0d, 1d, () => x * x));
            var trials = new MonteCarlo(optic, tolerancing).RunDetailed(trials: 5, seed: seed);
            Check.Near(0d, x, 0d, "Monte Carlo restores the perturbed variable after each trial");
            return trials.Select(trial => trial.Merit).ToArray();
        }
        var first = TrialMerits(1234);
        var repeated = TrialMerits(1234);
        var other = TrialMerits(4321);
        Check.Equal(first.Length, repeated.Length, "seeded Monte Carlo trial counts");
        for (var i = 0; i < first.Length; i++)
            Check.Near(first[i], repeated[i], 0d, $"same seed repeats trial {i} merit");
        Check.True(first.Zip(other, (a, b) => Math.Abs(a - b)).Max() > 1e-12,
            "different seeds produce a different random tolerance draw");
        Check.True(first.Sum() > 0d, "normal perturbations generate non-zero squared error");
    }

    public static void ComplexSnapshotSurvivesRealJsonRoundTrip()
    {
        var original = Optic.CreateDemo();
        var options = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        var json = JsonSerializer.Serialize(original.ToSnapshot(), options);
        var snapshot = JsonSerializer.Deserialize<OpticSnapshot>(json, options)
            ?? throw new CheckFailedException("snapshot JSON deserialized to null");
        var restored = Optic.FromSnapshot(snapshot);
        Check.Equal(original.SurfaceGroup.Items.Count, restored.SurfaceGroup.Items.Count,
            "complex snapshot JSON restores surface count");
        Check.Equal(original.Wavelengths.Count, restored.Wavelengths.Count,
            "complex snapshot JSON restores wavelength count");
        Check.Equal(original.Fields.Count, restored.Fields.Count,
            "complex snapshot JSON restores field count");
        Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
            restored.Paraxial.EstimateEffectiveFocalLength(), 1e-11,
            "complex snapshot JSON restores effective focal length");
        Check.Equal(Array.FindIndex(original.SurfaceGroup.Items.ToArray(), surface => surface.IsStop),
            Array.FindIndex(restored.SurfaceGroup.Items.ToArray(), surface => surface.IsStop),
            "complex snapshot JSON preserves the stop surface");
        Check.Equal(original.SurfaceGroup.Items[2].Material, restored.SurfaceGroup.Items[2].Material,
            "complex snapshot JSON preserves material identity");
    }

    public static void MultiConfigurationBasePropagationHonorsBrokenLinks()
    {
        var multi = new OpticalSystemDesign.Core.Multiconfig.MultiConfiguration(TestOptics.CreateSinglet());
        multi.AddConfiguration();
        var rear = multi.Configurations[0].SurfaceGroup.Items[2].Number;
        multi.SetRadius(1, rear, 150d);
        multi.SetRadius(0, rear, 120d);
        multi.PropagateBaseProperty(rear, "radius");
        Check.Near(120d, multi.Configurations[0].SurfaceGroup.Items[2].Radius, 1e-12,
            "base radius was updated");
        Check.Near(150d, multi.Configurations[1].SurfaceGroup.Items[2].Radius, 1e-12,
            "broken radius link does not overwrite the independent configuration");

        multi.SetThickness(0, rear, 13d);
        multi.PropagateBaseProperty(rear, "thickness");
        Check.Near(13d, multi.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
            "linked thickness propagates to the other configuration");
    }

    public static void FresnelPowerReflectanceIsReciprocalAcrossAnInterface()
    {
        const double n1 = 1d;
        const double n2 = 1.5d;
        foreach (var angleDegrees in new[] { 10d, 30d, 45d, 60d })
        {
            var angle = angleDegrees * Math.PI / 180d;
            var cosine1 = Math.Cos(angle);
            var sine2 = n1 / n2 * Math.Sin(angle);
            var cosine2 = Math.Sqrt(1d - sine2 * sine2);
            var forward = FresnelPower.Evaluate(n1, n2, cosine1);
            var reverse = FresnelPower.Evaluate(n2, n1, cosine2);
            Check.Near(forward.ReflectionS.Magnitude, reverse.ReflectionS.Magnitude, 1e-14,
                $"Fresnel S amplitude reciprocity at {angleDegrees} degrees");
            Check.Near(forward.ReflectionP.Magnitude, reverse.ReflectionP.Magnitude, 1e-14,
                $"Fresnel P amplitude reciprocity at {angleDegrees} degrees");
            Check.Near(forward.ReflectionS.Magnitude * forward.ReflectionS.Magnitude
                + forward.TransmissionS.Magnitude * forward.TransmissionS.Magnitude, 1d, 1e-14,
                $"forward S power balance at {angleDegrees} degrees");
            Check.Near(reverse.ReflectionS.Magnitude * reverse.ReflectionS.Magnitude
                + reverse.TransmissionS.Magnitude * reverse.TransmissionS.Magnitude, 1d, 1e-14,
                $"reverse S power balance at {angleDegrees} degrees");
        }
    }

    public static void ThinFilmThicknessDerivativeMatchesFiniteDifference()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var substrate = new ConstantIndexMaterial("glass", 1.5d);
        var low = new ConstantIndexMaterial("low", 1.38d);
        var high = new ConstantIndexMaterial("high", 2.2d);
        var thicknesses = new[] { 90d, 48d };
        var solver = new CoherentThinFilmSolver(air, substrate, new[]
        {
            new CoherentFilm(low, thicknesses[0]),
            new CoherentFilm(high, thicknesses[1])
        });
        const double wavelength = 532d;
        const double angle = 20d;
        const double h = 1e-3d;
        var sensitivity = solver.EvaluateThicknessSensitivity(
            wavelength, angle, ThinFilmPolarization.S);
        Check.Equal(thicknesses.Length, sensitivity.Layers.Length,
            "one thickness derivative per film layer");
        for (var layer = 0; layer < thicknesses.Length; layer++)
        {
            var plus = thicknesses.ToArray();
            var minus = thicknesses.ToArray();
            plus[layer] += h;
            minus[layer] -= h;
            var a = solver.WithThicknesses(plus).Evaluate(wavelength, angle, ThinFilmPolarization.S);
            var b = solver.WithThicknesses(minus).Evaluate(wavelength, angle, ThinFilmPolarization.S);
            var derivative = sensitivity.Layers[layer];
            Check.Near((a.Reflectance - b.Reflectance) / (2d * h), derivative.Reflectance, 2e-6,
                $"dR/dd for layer {layer}");
            Check.Near((a.Transmittance - b.Transmittance) / (2d * h), derivative.Transmittance, 2e-6,
                $"dT/dd for layer {layer}");
            Check.Near((a.Absorptance - b.Absorptance) / (2d * h), derivative.Absorptance, 2e-6,
                $"dA/dd for layer {layer}");
            Check.Near((Math.Log(a.Transmittance) - Math.Log(b.Transmittance)) / (2d * h),
                derivative.LogTransmittance, 2e-6, $"d(log T)/dd for layer {layer}");
        }
        Check.Near(0d, sensitivity.Layers.Sum(layer => layer.Reflectance
            + layer.Transmittance + layer.Absorptance), 1e-12,
            "thickness derivatives preserve R+T+A=1");
    }

    public static void ThinFilmSpectrumGridAndMeasurementAreConsistent()
    {
        var grid = ThinFilmSpectrum.Grid(450d, 650d, 200);
        Check.Equal(201, grid.Length, "thin-film spectrum grid includes both endpoints");
        Check.Near(450d, grid[0], 0d, "thin-film spectrum grid lower endpoint");
        Check.Near(650d, grid[^1], 0d, "thin-film spectrum grid upper endpoint");
        Check.True(grid.Zip(grid.Skip(1), (a, b) => b > a).All(increasing => increasing),
            "thin-film spectrum grid is strictly increasing");
        var air = new ConstantIndexMaterial("air", 1d);
        var substrate = new ConstantIndexMaterial("glass", 1.5d);
        var film = new ConstantIndexMaterial("film", 1.38d);
        var solver = new CoherentThinFilmSolver(air, substrate,
            new[] { new CoherentFilm(film, 90d) });
        var samples = ThinFilmSpectrum.Sample(solver: solver, wavelengths: grid,
            angleDegrees: 0d, polarization: ThinFilmPolarization.Unpolarized);
        Check.Equal(grid.Length, samples.Length, "thin-film spectrum sample count");
        Check.True(samples.All(sample => sample.Power.Reflectance >= 0d
            && sample.Power.Transmittance >= 0d && sample.Power.Absorptance >= -1e-12),
            "all sampled thin-film powers are non-negative: "
            + $"min R={samples.Min(sample => sample.Power.Reflectance):R}, "
            + $"min T={samples.Min(sample => sample.Power.Transmittance):R}, "
            + $"min A={samples.Min(sample => sample.Power.Absorptance):R}");
        var metrics = ThinFilmSpectrum.Measure(samples);
        Check.InRange(metrics.PeakWavelengthNanometers, 450d, 650d,
            "measured thin-film peak wavelength lies inside the sampled range");
        Check.InRange(metrics.PeakTransmittance, 0d, 1d + 1e-12,
            "measured thin-film peak transmittance is a fraction");
        Check.True(metrics.MaximumReflectance >= metrics.MinimumReflectance,
            "measured reflectance range is ordered");
        Check.True(metrics.FwhmNanometers is null or > 0d,
            "measured thin-film FWHM, when present, is positive");
    }

    public static void FftMtfCutoffEqualsInverseWavelengthFNumber()
    {
        var optic = FocusedSinglet();
        var wavelength = optic.Wavelengths[0];
        var psf = DiffractionEngine.ComputeFftPsf(optic, (0, 0), wavelength, 32, 64);
        var mtf = DiffractionEngine.ComputeFftMtf(psf, optic, wavelength);
        var expected = 1d / (wavelength.Micrometers * 1e-3d * psf.WorkingFNumber);
        Check.True(psf.WorkingFNumber > 0d, "FFT PSF carries a positive working F-number");
        Check.RelativeNear(expected, mtf.CutoffFrequency, 1e-12,
            "in-focus circular-pupil cutoff frequency is 1/(lambda * F-number)");
        Check.Near(1d, mtf.Tangential[0], 1e-9, "tangential MTF starts at unity");
        Check.Near(1d, mtf.Sagittal[0], 1e-9, "sagittal MTF starts at unity");
        var tangentialIncrease = mtf.Tangential.Zip(mtf.Tangential.Skip(1), (a, b) => b - a).Max();
        var sagittalIncrease = mtf.Sagittal.Zip(mtf.Sagittal.Skip(1), (a, b) => b - a).Max();
        Check.True(tangentialIncrease <= 1e-9,
            $"tangential in-focus MTF does not increase with frequency: max increase {tangentialIncrease:E3}");
        Check.True(sagittalIncrease <= 1e-9,
            $"sagittal in-focus MTF does not increase with frequency: max increase {sagittalIncrease:E3}");
    }

    public static void ZernikeStandardAndAnnularFitsRecoverSyntheticCoefficients()
    {
        static List<(double X, double Y)> Samples(double innerRadius)
        {
            var points = new List<(double X, double Y)>();
            for (var ring = 0; ring < 12; ring++)
            for (var angleIndex = 0; angleIndex < 16; angleIndex++)
            {
                var radius = innerRadius + (1d - innerRadius) * (ring + 0.5d) / 12d;
                var angle = 2d * Math.PI * angleIndex / 16d;
                points.Add((radius * Math.Cos(angle), radius * Math.Sin(angle)));
            }
            return points;
        }
        static WavefrontSample Sample((double X, double Y) point, double opd) =>
            new(point.X, point.Y, 0d, 0d, 0d, opd, 1d);

        var standardPoints = Samples(0d);
        var standardZero = standardPoints.Select(point => Sample(point, 0d)).ToArray();
        var standardKnown = ZernikeFitEngine.FitStandard(standardZero, 15, requireFullRank: true)
            .Select((coefficient, index) => coefficient with
            {
                Value = (index % 3 - 1) * 0.01d * (index + 1)
            }).ToArray();
        var standardWavefront = standardPoints.Select(point => Sample(point,
            ZernikeFitEngine.EvaluateStandard(standardKnown, point.X, point.Y))).ToArray();
        var standardFit = ZernikeFitEngine.FitStandard(standardWavefront, 15, requireFullRank: true);
        for (var i = 0; i < standardKnown.Length; i++)
            Check.Near(standardKnown[i].Value, standardFit[i].Value, 2e-9,
                $"standard Zernike term {i + 1} recovery");

        const double obscuration = 0.4d;
        var annularPoints = Samples(obscuration);
        var annularZero = annularPoints.Select(point => Sample(point, 0d)).ToArray();
        var annularKnown = ZernikeFitEngine.FitAnnular(annularZero, 15, obscuration, requireFullRank: true)
            .Select((coefficient, index) => coefficient with
            {
                Value = (index % 2 == 0 ? 0.012d : -0.007d) * (index + 1)
            }).ToArray();
        var annularWavefront = annularPoints.Select(point => Sample(point,
            ZernikeFitEngine.EvaluateAnnular(annularKnown, point.X, point.Y, obscuration))).ToArray();
        var annularFit = ZernikeFitEngine.FitAnnular(
            annularWavefront, 15, obscuration, requireFullRank: true);
        for (var i = 0; i < annularKnown.Length; i++)
            Check.Near(annularKnown[i].Value, annularFit[i].Value, 2e-8,
                $"annular Zernike term {i + 1} recovery");
    }

    public static void AlternateSequentialTextFormatsRoundTripSinglet()
    {
        var original = TestOptics.CreateSinglet();
        var expectedEfl = original.Paraxial.EstimateEffectiveFocalLength();
        var eflTolerance = Math.Abs(expectedEfl) * 1e-5d;
        foreach (var extension in new[] { ".txt", ".seq", ".len" })
        {
            var text = OpticalFormatCatalog.Export(original, extension);
            Check.True(text.Length > 20, $"{extension} export produced text");
            var imported = OpticalFormatCatalog.Import(text, extension);
            Check.Equal(original.SurfaceGroup.Items.Count, imported.SurfaceGroup.Items.Count,
                $"{extension} roundtrip surface count");
            Check.Near(expectedEfl, imported.Paraxial.EstimateEffectiveFocalLength(), eflTolerance,
                $"{extension} roundtrip effective focal length");
            Check.Near(original.SurfaceGroup.Items[1].Radius, imported.SurfaceGroup.Items[1].Radius, 1e-6,
                $"{extension} roundtrip front radius");
            Check.Near(original.SurfaceGroup.Items[2].Thickness, imported.SurfaceGroup.Items[2].Thickness, 1e-6,
                $"{extension} roundtrip rear thickness");
        }
    }

    public static void RichZmxRoundTripPreservesFieldsWavelengthsStopAndConic()
    {
        var original = TestOptics.CreateSinglet();
        original.Fields.Add(new FieldPoint
        {
            Label = "Oblique", YAngleDegrees = 2d, Weight = 0.5d
        });
        original.Wavelengths.Add(new Wavelength
        {
            Label = "F", Nanometers = 486.1327d, Weight = 0.5d, IsPrimary = false
        });
        original.SurfaceGroup.Items[1].Conic = -0.25d;
        original.SurfaceGroup.Items[2].IsStop = true;
        original.SurfaceGroup.Items[2].SemiDiameter = 14d;
        var text = OpticalFormatCatalog.Export(original, ".zmx");
        var imported = OpticalFormatCatalog.Import(text, ".zmx");
        Check.Equal(original.Fields.Count, imported.Fields.Count, "rich ZMX field count");
        Check.Equal(original.Wavelengths.Count, imported.Wavelengths.Count, "rich ZMX wavelength count");
        Check.Near(2d, imported.Fields[1].YAngleDegrees, 1e-8, "rich ZMX oblique field angle");
        Check.Near(0.5d, imported.Fields[1].Weight, 1e-8, "rich ZMX oblique field weight");
        Check.Near(486.1327d, imported.Wavelengths[1].Nanometers, 1e-7,
            "rich ZMX second wavelength");
        Check.Near(0.5d, imported.Wavelengths[1].Weight, 1e-8, "rich ZMX second wavelength weight");
        Check.True(imported.SurfaceGroup.Items[2].IsStop, "rich ZMX preserves stop surface");
        Check.Near(-0.25d, imported.SurfaceGroup.Items[1].Conic, 1e-9,
            "rich ZMX preserves front conic constant");
        Check.Near(14d, imported.SurfaceGroup.Items[2].SemiDiameter, 1e-6,
            "rich ZMX preserves surface semi-diameter");
        Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
            imported.Paraxial.EstimateEffectiveFocalLength(), 1e-6,
            "rich ZMX preserves primary effective focal length");
    }

    public static void OpticJsonStoreSavesAndLoadsASnapshotDocument()
    {
        var path = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-{Guid.NewGuid():N}.json");
        try
        {
            var original = Optic.CreateDemo();
            OpticJsonStore.SaveAsync(original, path).GetAwaiter().GetResult();
            Check.True(File.Exists(path), "Optic JSON store wrote its document");
            var loaded = OpticJsonStore.LoadAsync(path).GetAwaiter().GetResult();
            Check.Equal(original.SurfaceGroup.Items.Count, loaded.SurfaceGroup.Items.Count,
                "Optic JSON store preserves surface count");
            Check.Equal(original.Fields.Count, loaded.Fields.Count,
                "Optic JSON store preserves field count");
            Check.Equal(original.Wavelengths.Count, loaded.Wavelengths.Count,
                "Optic JSON store preserves wavelength count");
            Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
                loaded.Paraxial.EstimateEffectiveFocalLength(), 1e-11,
                "Optic JSON store preserves effective focal length");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    public static void CommonSequentialAnalysesReturnFiniteResults()
    {
        var optic = Optic.CreateCookeTriplet();
        var names = new[]
        {
            "Cardinal Points Data",
            "Seidel Coefficients",
            "Spot Diagram",
            "Ray Fan",
            "Field Curvature and Distortion",
            "RMS vs Field",
            "Wavefront",
            "Zernike",
            "FFT PSF Cross Section",
            "Surface Sag Table",
            "Relative Illumination",
            "Paraxial Gaussian Beam Data"
        };
        foreach (var name in names)
        {
            AnalysisData data;
            try
            {
                data = optic.Analyses.Create(name).GenerateData();
            }
            catch (Exception error)
            {
                throw new CheckFailedException($"analysis '{name}' threw {error.GetType().Name}: {error.Message}");
            }
            Check.Equal(AnalysisOutcome.Success, data.Outcome,
                $"analysis '{name}' succeeds: {data.OutcomeReason}");
            var finitePoint = true;
            foreach (var point in data.PlotSeries.SelectMany(series => series.Points))
                finitePoint &= double.IsFinite(point.X) && double.IsFinite(point.Y);
            Check.True(finitePoint, $"analysis '{name}' emits only finite plot coordinates");
            if (data.Table is not null)
            {
                var finiteCells = true;
                foreach (var row in data.Table.Rows)
                foreach (var cell in row)
                    if (double.TryParse(cell, out var numeric))
                        finiteCells &= double.IsFinite(numeric);
                Check.True(finiteCells, $"analysis '{name}' table contains no non-finite number");
            }
        }
        Check.Throws<UnknownAnalysisException>(
            () => optic.Analyses.Create("Independent test deliberately unknown analysis"),
            "unknown analysis name is rejected explicitly");
    }

    public static void NativeProjectAndProjectArchiveRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-archive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var project = new StarOptProjectDocument(
                new[] { TestOptics.CreateSinglet() }, ActiveConfigurationIndex: 0);
            var projectPath = Path.Combine(root, "source", ProjectArchiveStore.ProjectPath);
            Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
            StarOptProjectStore.SaveAsync(project, projectPath).GetAwaiter().GetResult();
            var loadedProject = StarOptProjectStore.LoadAsync(projectPath).GetAwaiter().GetResult();
            Check.Equal(1, loadedProject.Configurations.Count,
                "native project save/load preserves configuration count");
            Check.Near(project.Configurations[0].Paraxial.EstimateEffectiveFocalLength(),
                loadedProject.Configurations[0].Paraxial.EstimateEffectiveFocalLength(), 1e-11,
                "native project save/load preserves EFL");

            var resourcePath = Path.Combine(root, "source", "assets", "note.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(resourcePath)!);
            File.WriteAllText(resourcePath, "independent archive resource\n");
            var archivePath = Path.Combine(root, "exports", "independent.starpack");
            var manifest = ProjectArchiveStore.CreateAsync(
                archivePath, "Independent archive", "acceptance", 7, "Sequential",
                new[]
                {
                    new ProjectArchiveSource(ProjectArchiveStore.ProjectPath, "project", projectPath),
                    new ProjectArchiveSource("assets/note.txt", "resource", resourcePath)
                }).GetAwaiter().GetResult();
            Check.Equal(ProjectArchiveStore.Format, manifest.Format,
                "project archive declares its format");
            Check.Equal(ProjectArchiveStore.Version, manifest.Version,
                "project archive declares its version");
            Check.Equal(2, manifest.Entries.Count, "project archive records both source entries");
            var inspected = ProjectArchiveStore.InspectAsync(archivePath).GetAwaiter().GetResult();
            Check.Equal(manifest.Entries.Count, inspected.Entries.Count,
                "archive inspection reads the same entry count");
            Check.True(inspected.Entries.Any(entry => entry.RelativePath == ProjectArchiveStore.ProjectPath
                && entry.Kind == "project" && entry.Required), "archive retains the required native project");

            var restoreDirectory = Path.Combine(root, "restored");
            var restored = ProjectArchiveStore.RestoreAsync(archivePath, restoreDirectory)
                .GetAwaiter().GetResult();
            Check.Equal(Path.Combine(restoreDirectory, ProjectArchiveStore.ProjectPath),
                restored.ProjectPath, "archive restores the native project at its declared path");
            Check.Equal("independent archive resource\n",
                File.ReadAllText(Path.Combine(restoreDirectory, "assets", "note.txt")),
                "archive restores source resource bytes");
            var restoredProject = StarOptProjectStore.LoadAsync(restored.ProjectPath)
                .GetAwaiter().GetResult();
            Check.Near(project.Configurations[0].Paraxial.EstimateEffectiveFocalLength(),
                restoredProject.Configurations[0].Paraxial.EstimateEffectiveFocalLength(), 1e-11,
                "restored project opens with the original effective focal length");
            var restoredManifest = ProjectArchiveStore.ReadRestoredManifest(restoreDirectory);
            Check.Equal(manifest.Entries.Count, restoredManifest.Entries.Count,
                "restored manifest records all archive entries");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    public static void StagedToleranceCompensationOptimizesOnlyItsOwnActuators()
    {
        var x = 0d;
        var y = 0d;
        var final = new Tolerancing();
        final.AddOperand(new Operand("combined output", 4d, 1d, () => x + y));
        final.AddCompensator(new DelegateVariable(
            "stage-one x", () => x, value => x = value, -5d, 5d), stage: 1);
        final.AddCompensator(new DelegateVariable(
            "stage-two y", () => y, value => y = value, -5d, 5d), stage: 2);
        var firstStage = new Tolerancing();
        firstStage.AddOperand(new Operand("set x to three", 3d, 1d, () => x));
        var secondStage = new Tolerancing();
        secondStage.AddOperand(new Operand("set y to two", 2d, 1d, () => y));
        final.SetStageObjective(1, firstStage);
        final.SetStageObjective(2, secondStage);
        var result = final.EvaluateCompensated(20, CancellationToken.None);
        Check.Near(3d, x, 2e-3, "stage-one compensator reaches its own target");
        Check.Near(2d, y, 2e-3, "stage-two compensator reaches its own target without disturbing prior x");
        Check.True(result.Stages is { Count: 2 }, "compensation result retains both stages");
        Check.Near(3d, result.Stages![0].Compensators.Single().Value, 2e-3,
            "stage-one reported compensator is x");
        Check.Near(2d, result.Stages![1].Compensators.Single().Value, 2e-3,
            "stage-two reported compensator is y");
        Check.Near(1d, result.Criterion, 2e-2,
            "final criterion follows the final-stage objective");
    }

    public static void DampedLeastSquaresOptimizesARealLensSurface()
    {
        var optic = TestOptics.CreateSinglet();
        var rear = optic.SurfaceGroup.Items[2];
        const double targetFocalLength = 80d;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable(
            "rear radius", () => rear.Radius, value => rear.Radius = value,
            -200d, -20d, stepHint: 1d));
        problem.AddOperand(new Operand(
            "effective focal length target", targetFocalLength, 1d,
            () => optic.Paraxial.EstimateEffectiveFocalLength()));
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 80);
        var finalFocalLength = optic.Paraxial.EstimateEffectiveFocalLength();
        var recomputedMerit = (finalFocalLength - targetFocalLength) * (finalFocalLength - targetFocalLength);
        Check.Near(recomputedMerit, result.FinalMerit, 1e-8,
            $"reported DLS merit equals the declared objective at the final state: radius={rear.Radius:R}, "
            + $"EFL={finalFocalLength:R}, reported={result.FinalMerit:R}, recomputed={recomputedMerit:R}");
        Check.True(result.Success, $"real-lens DLS reports success: {result.Message}");
        Check.Near(targetFocalLength, finalFocalLength, 0.05,
            $"optimized real-lens effective focal length approaches target; radius={rear.Radius:R}; "
            + $"success={result.Success}; message={result.Message}; merit={result.FinalMerit:R}");
        Check.InRange(rear.Radius, -200d, -20d, "optimized rear radius stays in its bounds");
        Check.True(result.FinalMerit < 0.01d,
            $"optimized real-lens merit is small: {result.FinalMerit:E3}");
    }

    public static void JonesPupilPreservesOnAxisRotationalSymmetry()
    {
        var optic = TestOptics.CreateSinglet();
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("glass", 1.5d);
        var result = JonesPupilEngine.Generate(
            optic, (0d, 0d), optic.Wavelengths[0], gridSize: 5, useFresnelCoatings: true);
        Check.Equal(25, result.Samples.Count, "Jones pupil has one sample per grid cell");
        var center = result.Samples.Single(sample =>
            Math.Abs(sample.Px) < 1e-12 && Math.Abs(sample.Py) < 1e-12);
        Check.True(center.IsValid, "on-axis center Jones sample is valid");
        var diagonal = center.Jxx.Magnitude;
        Check.True(diagonal > 0d, "center Jones diagonal is non-zero");
        Check.Near(diagonal, center.Jyy.Magnitude, 2e-10,
            "rotationally symmetric on-axis Jones matrix has equal diagonal magnitudes");
        Check.Near(0d, center.Jxy.Magnitude, 2e-10, "center Jones X-to-Y leakage is zero");
        Check.Near(0d, center.Jyx.Magnitude, 2e-10, "center Jones Y-to-X leakage is zero");
        var outside = result.Samples.First(sample =>
            sample.Px * sample.Px + sample.Py * sample.Py > 1d + 1e-12);
        Check.True(!outside.IsValid, "Jones pupil marks cells outside the unit circle invalid");
    }

    public static void CardinalPointsMatchParaxialSymmetryAndFocalDistances()
    {
        var optic = TestOptics.CreateSinglet();
        var cardinal = optic.Paraxial.EstimateCardinalPoints();
        var matrix = optic.Paraxial.GetTransferMatrix(1, 2, TestOptics.DLineNanometers);
        var frontVertex = optic.SurfaceGroup.Items[1].CoordinateSystem.Origin.Z;
        var rearVertex = optic.SurfaceGroup.Items[2].CoordinateSystem.Origin.Z;
        Check.Near(optic.Paraxial.EstimateEffectiveFocalLength(), cardinal.EffectiveFocalLength, 1e-12,
            "cardinal point EFL equals the paraxial EFL");
        Check.Near(-matrix.A / matrix.C, cardinal.BackFocalPosition - rearVertex, 1e-10,
            "cardinal back focal distance equals -A/C from the rear vertex");
        Check.Near(-matrix.D / matrix.C, frontVertex - cardinal.FrontFocalPosition, 1e-10,
            "cardinal front focal distance equals -D/C from the front vertex");
        Check.Near(frontVertex + rearVertex,
            cardinal.FrontPrincipalPlanePosition + cardinal.BackPrincipalPlanePosition, 1e-10,
            "symmetric singlet principal planes are symmetric about the lens centre");
        Check.Near(cardinal.FrontPrincipalPlanePosition, cardinal.FrontNodalPlanePosition, 1e-12,
            "air-to-air front principal and nodal planes coincide");
        Check.Near(cardinal.BackPrincipalPlanePosition, cardinal.BackNodalPlanePosition, 1e-12,
            "air-to-air back principal and nodal planes coincide");
    }

    public static void ThinLensInteractionMatchesThinLensSlopeLaw()
    {
        const double focalLength = 50d;
        const double originX = 2d;
        const double originY = -1d;
        const double slopeX = 0.02d;
        const double slopeY = -0.01d;
        var incoming = new Vector3D(slopeX, slopeY, 1d);
        incoming /= incoming.Length;
        var model = new ThinLensInteractionModel(focalLength);
        var context = new SurfaceInteractionContext(
            new Vector3D(0, 0, 1), 1d, 1d, TestOptics.DLineNanometers, IsReflective: false);
        var result = model.Interact(
            new RealRay(new Vector3D(originX, originY, 0), incoming, TestOptics.DLineNanometers),
            context);
        Check.Equal(RayInteractionKind.Transmitted, result.Kind, "thin lens transmits the ray");
        var expectedSlopeX = slopeX - originX / focalLength;
        var expectedSlopeY = slopeY - originY / focalLength;
        Check.Near(expectedSlopeX, result.Ray.Direction.X / result.Ray.Direction.Z, 1e-13,
            "thin-lens output x slope is input slope minus x/F");
        Check.Near(expectedSlopeY, result.Ray.Direction.Y / result.Ray.Direction.Z, 1e-13,
            "thin-lens output y slope is input slope minus y/F");
    }

    public static void EveryCanonicalOptimizerSolvesAOneDimensionalQuadratic()
    {
        var canonical = new[]
        {
            "Damped Least Squares",
            "Nelder-Mead",
            "Coordinate Pattern Search",
            "Momentum Gradient Descent",
            "Greedy Random Perturbation"
        };
        Check.Equal(canonical.Length, OptimizerCatalog.Names.Count,
            "optimizer catalog count matches implemented canonical algorithms");
        foreach (var name in canonical)
        {
            Check.True(OptimizerCatalog.Names.Contains(name), $"{name} is present in the optimizer catalog");
            var x = 3d;
            var problem = new OptimizationProblem();
            problem.AddVariable(new DelegateVariable("x", () => x, value => x = value, -10d, 10d));
            problem.AddOperand(new Operand("target at one", 1d, 1d, () => x));
            OptimizerResult result;
            try
            {
                result = OptimizerCatalog.Create(name).Optimize(problem, 300);
            }
            catch (Exception error)
            {
                throw new CheckFailedException($"optimizer '{name}' threw {error.GetType().Name}: {error.Message}");
            }
            Check.True(result.Success, $"optimizer '{name}' reports success: {result.Message}");
            Check.Near(1d, x, 2e-3, $"optimizer '{name}' moves x toward one");
            Check.True(result.FinalMerit < 1e-5,
                $"optimizer '{name}' reduces the quadratic merit: {result.FinalMerit:E3}");
        }
    }

    public static void MeritOperandEvaluatesEfflAndRayHeightConsistently()
    {
        var optic = TestOptics.CreateSinglet();
        var eflDefinition = new MeritOperandDefinition { Type = "EFFL" };
        var efl = MeritFunctionCatalog.Evaluate(optic, eflDefinition);
        Check.Equal(string.Empty, efl.Error, "EFFL merit operand evaluates without error");
        Check.Near(optic.Paraxial.EstimateEffectiveFocalLength(), efl.Value, 1e-10,
            "EFFL operand equals the public paraxial effective focal length");

        var rayDefinition = new MeritOperandDefinition
        {
            Type = "REAY",
            Surface = optic.SurfaceGroup.Items[^1].Number,
            Field = 1,
            Wavelength = 1,
            Py = 0.5d
        };
        var rayHeight = MeritFunctionCatalog.Evaluate(optic, rayDefinition);
        var direct = optic.SequentialRayTracer.TraceGenericFinalSample(
            0d, 0d, 0d, 0.5d, TestOptics.DLineNanometers / 1000d);
        Check.True(direct is not null, "direct trace for the REAY comparison reaches the image plane");
        Check.Equal(string.Empty, rayHeight.Error, "REAY merit operand evaluates without error");
        Check.Near(direct!.Position.Y, rayHeight.Value, 1e-10,
            "REAY operand equals the final image-plane ray height");
    }

    public static void ConstructedPointSourceConeDepositsAllPowerOnDetector()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint) with
        {
            Parameters = new SourcePointParameters(1, 1, 30d, 8, 8)
            {
                Physics = new() { UseSobolSampling = true }
            }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new CoordinateSystem(new Vector3D(0, 0, 5)),
            Parameters = new DetectorRectangleParameters(
                12, 12, 100, 100, FrontOnly: false, Absorb: true)
        };
        var document = new NonSequentialDocument(
            "independent point cone", new[] { new NonSequentialWavelength("green", 550, 1, true) },
            new[] { source, detector });
        var trace = new NonSequentialDocumentTracer().Trace(
            document, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: 100));
        Check.Equal(8, trace.TotalBranchCount, "point-cone scene produces the requested eight rays");
        Check.Equal(8, trace.MatchedBranchCount, "all point-cone branches reach the detector");
        Check.Equal(1, trace.Detectors.Count, "point-cone scene has one detector frame");
        Check.Near(1d, trace.EnergyBalance.SourcePowerWatts, 1e-12, "point source emits unit power");
        Check.Near(1d, trace.EnergyBalance.DetectorPowerWatts, 1e-12,
            "the large detector receives all emitted point-source power");
        Check.Near(0d, trace.EnergyBalance.AbsorbedPowerWatts, 1e-12, "no point-cone power is absorbed");
        Check.Near(0d, trace.EnergyBalance.EscapedPowerWatts, 1e-12, "no point-cone power escapes");
        Check.Near(0d, trace.EnergyBalance.TruncatedPowerWatts, 1e-12, "no point-cone power is truncated");
        var frame = trace.Detectors[0];
        Check.Equal(100, frame.PixelsX, "detector frame x resolution");
        Check.Equal(100, frame.PixelsY, "detector frame y resolution");
        Check.Near(1d, frame.TotalPowerWatts, 1e-12, "detector frame reports the deposited unit power");
        Check.Near(1d, frame.PowerByWavelength.Sum(item => item.Value.Sum()), 1e-12,
            "detector pixel powers sum to the emitted power");
        var maximumRadius = 5d * Math.Tan(30d * Math.PI / 180d);
        foreach (var branch in trace.Branches)
        {
            Check.Equal(1, branch.Segments.Count, "each direct point-cone branch has one detector segment");
            var segment = branch.Segments[0];
            Check.Near(5d, segment.End.Z, 1e-12, "point-cone ray lands on the detector plane z=5");
            Check.InRange(double.Hypot(segment.End.X, segment.End.Y), 0d, maximumRadius + 1e-9,
                "point-cone ray lies inside its declared half-angle cone");
            Check.Near(0.125d, segment.Intensity, 1e-14,
                "each of eight equal-weight point-cone branches carries 1/8 power");
        }
    }

    public static void ExtendedSequentialAnalysesReturnFiniteResults()
    {
        var optic = Optic.CreateCookeTriplet();
        var names = new[]
        {
            "MTF", "Huygens MTF", "Geometric MTF", "Sampled MTF",
            "PSF", "Huygens PSF", "FFT PSF Cross Section", "Huygens PSF Cross Section",
            "Optical Path Difference", "Interferogram",
            "Centroid Sphere Wavefront", "Best Fit Sphere Wavefront",
            "Jones Pupil", "Polarization Transmission",
            "Polarization Ray Trace", "Polarization Pupil Map",
            "Polarization Phase Aberration", "Transmission Fan",
            "Surface Sag", "Surface Curvature", "Surface Slope", "Surface Phase",
            "Through Focus", "FFT Surface MTF", "Fourier Through Focus MTF",
            "Geometric Through Focus MTF", "RMS vs Wavelength", "RMS vs Focus",
            "Color Focus Shift", "Lateral Color", "Axial Aberration",
            "Grid Distortion", "Vignetting Diagram", "Radiant Intensity"
        };
        foreach (var name in names)
        {
            AnalysisData data;
            try
            {
                data = optic.Analyses.Create(name).GenerateData();
            }
            catch (Exception error)
            {
                throw new CheckFailedException($"analysis '{name}' threw {error.GetType().Name}: {error.Message}");
            }
            Check.Equal(AnalysisOutcome.Success, data.Outcome,
                $"extended analysis '{name}' succeeds: {data.OutcomeReason}");
            Check.True(data.PlotSeries.SelectMany(series => series.Points)
                .All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)),
                $"extended analysis '{name}' emits finite plot coordinates");
            if (data.Table is not null)
            {
                foreach (var row in data.Table.Rows)
                foreach (var cell in row)
                    if (double.TryParse(cell, out var numeric))
                        Check.True(double.IsFinite(numeric),
                            $"extended analysis '{name}' table contains a non-finite numeric cell");
            }
        }
    }

    public static void SurfaceFringePowerPerturbationMatchesCurvatureFormulaAndReverts()
    {
        var optic = TestOptics.CreateSinglet();
        var surface = optic.SurfaceGroup.Items[2];
        var originalRadius = surface.Radius;
        var originalGeometry = surface.Geometry;
        const double testWavelengthMicrometers = 632.8d;
        const double fringes = 2d;
        const double apertureRadius = 20d;
        var perturbation = new SurfaceFringePerturbation(
            "power fringe over full clear aperture", 2, SurfaceFringeMode.Power,
            testWavelengthMicrometers, 0d, fringes, normalDistribution: false);
        perturbation.ApplyMaximum(optic);
        var curvature = 1d / originalRadius
            + testWavelengthMicrometers * 0.001d * fringes / (apertureRadius * apertureRadius);
        var expectedRadius = 1d / curvature;
        Check.Near(expectedRadius, surface.Radius, 1e-10,
            "surface fringe power adds lambda*fringes/r^2 to curvature");
        Check.True(Math.Abs(surface.Radius - originalRadius) > 1d,
            "two fringes produce a detectable radius change");
        perturbation.Revert(optic);
        Check.Near(originalRadius, surface.Radius, 0d,
            "surface fringe power perturbation restores the original radius");
        Check.True(ReferenceEquals(originalGeometry, surface.Geometry),
            "surface fringe power perturbation restores the original geometry instance");
    }

    public static void ScalarAngularSpectrumPropagatesUniformPlaneWaveWithUnitMagnitude()
    {
        const int size = 16;
        const double pitch = 0.01d;
        const double wavelengthMillimeters = 0.00055d;
        const double distance = 0.1d;
        var input = new Complex[size, size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            input[y, x] = Complex.One;
        var output = AngularSpectrumEngine.PropagateScalar(
            input, pitch, pitch, wavelengthMillimeters, Complex.One, distance);
        var expected = Complex.FromPolarCoordinates(
            1d, 2d * Math.PI * distance / wavelengthMillimeters);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            Check.Near(1d, output[y, x].Magnitude, 1e-13,
                $"uniform plane wave keeps unit amplitude at ({x},{y})");
            Check.Near(0d, (output[y, x] - expected).Magnitude, 1e-12,
                $"uniform plane wave acquires exp(i k d) phase at ({x},{y})");
        }

        const int vectorSize = 8;
        var vectorInput = new ComplexElectricField[vectorSize, vectorSize];
        for (var y = 0; y < vectorSize; y++)
        for (var x = 0; x < vectorSize; x++)
            vectorInput[y, x] = new ComplexElectricField(Complex.One, Complex.Zero, Complex.Zero);
        var vectorResult = AngularSpectrumEngine.PropagateVector(
            vectorInput, pitch, pitch, wavelengthMillimeters, Complex.One, distance,
            projectTransverse: true);
        for (var y = 0; y < vectorSize; y++)
        for (var x = 0; x < vectorSize; x++)
        {
            var field = vectorResult.Electric[y, x];
            Check.Near(0d, (field.X - expected).Magnitude, 1e-12,
                $"vector plane wave x component keeps exp(i k d) phase at ({x},{y})");
            Check.Near(0d, field.Y.Magnitude, 1e-12,
                $"vector plane wave y component stays zero at ({x},{y})");
            Check.Near(0d, field.Z.Magnitude, 1e-12,
                $"vector plane wave z component stays zero at ({x},{y})");
        }
        var longitudinal = new ComplexElectricField[vectorSize, vectorSize];
        for (var y = 0; y < vectorSize; y++)
        for (var x = 0; x < vectorSize; x++)
            longitudinal[y, x] = new ComplexElectricField(Complex.Zero, Complex.Zero, Complex.One);
        Check.Throws<ArgumentException>(
            () => AngularSpectrumEngine.PropagateVector(
                longitudinal, pitch, pitch, wavelengthMillimeters, Complex.One, distance,
                projectTransverse: false),
            "vector angular spectrum rejects a k-dot-E != 0 spectrum when projection is not requested");
        Check.Throws<ArgumentException>(
            () => AngularSpectrumEngine.PropagateScalar(
                new Complex[4, 8], pitch, pitch, wavelengthMillimeters, Complex.One, 0d),
            "angular spectrum rejects a non-square grid");
        Check.Throws<ArgumentOutOfRangeException>(
            () => AngularSpectrumEngine.PropagateScalar(
                input, -pitch, pitch, wavelengthMillimeters, Complex.One, 0d),
            "angular spectrum rejects a non-positive grid pitch");
        Check.Throws<ArgumentOutOfRangeException>(
            () => AngularSpectrumEngine.PropagateScalar(
                input, pitch, pitch, wavelengthMillimeters, Complex.One, -0.01d),
            "angular spectrum rejects negative forward propagation distance");
        var nonFinite = new Complex[8, 8];
        nonFinite[0, 0] = new Complex(double.NaN, 0d);
        Check.Throws<ArgumentException>(
            () => AngularSpectrumEngine.PropagateScalar(
                nonFinite, pitch, pitch, wavelengthMillimeters, Complex.One, 0d),
            "angular spectrum rejects a non-finite field sample");

        var gaussian = new Complex[size, size];
        var gaussianInputNorm = 0d;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var dx = (x - size / 2d) * pitch;
            var dy = (y - size / 2d) * pitch;
            var value = new Complex(Math.Exp(-(dx * dx + dy * dy) / (2d * 0.02d * 0.02d)), 0d);
            gaussian[y, x] = value;
            gaussianInputNorm += value.Magnitude * value.Magnitude;
        }
        var propagatedGaussian = AngularSpectrumEngine.PropagateScalar(
            gaussian, pitch, pitch, wavelengthMillimeters, Complex.One, distance);
        var gaussianOutputNorm = propagatedGaussian.Cast<Complex>()
            .Sum(value => value.Magnitude * value.Magnitude);
        Check.RelativeNear(gaussianInputNorm, gaussianOutputNorm, 1e-12,
            "propagating scalar angular spectrum conserves L2 norm for sub-cutoff spectrum");
    }

    public static void ToroidalGeometryAxesReduceToTheirSphericalRadii()
    {
        const double tangentialRadius = 100d;
        const double sagittalRadius = 60d;
        var toroid = new ToroidalGeometry(tangentialRadius, sagittalRadius);
        const double y = 7d;
        const double x = 8d;
        var expectedY = tangentialRadius - Math.Sqrt(tangentialRadius * tangentialRadius - y * y);
        var expectedX = sagittalRadius - Math.Sqrt(sagittalRadius * sagittalRadius - x * x);
        Check.Near(expectedY, toroid.Sag(0d, y), 1e-12,
            "toroid sag along the tangential meridian equals its tangent sphere");
        Check.Near(expectedX, toroid.Sag(x, 0d), 1e-12,
            "toroid sag along the sagittal meridian equals its sagittal sphere");
        Check.Near(0d, toroid.Sag(0d, 0d), 0d, "toroid passes through its vertex");
        Check.True(double.IsNaN(toroid.Sag(61d, 0d)),
            "toroid sag outside the sagittal spherical domain is explicitly NaN");
        Check.True(double.IsNaN(toroid.Sag(0d, 101d)),
            "toroid sag outside the tangential spherical domain is explicitly NaN");
    }

    public static void GridSagGeometryLinearInterpolationMatchesExactPlane()
    {
        const int columns = 5;
        const int rows = 5;
        const double spacingX = 2d;
        const double spacingY = 1.5d;
        const double decenterX = 3d;
        const double decenterY = -4d;
        var points = new List<GridSagPoint>();
        for (var j = 0; j < rows; j++)
        for (var i = 0; i < columns; i++)
        {
            var x = decenterX + (i - (columns - 1) / 2d) * spacingX;
            var y = decenterY + ((rows - 1) / 2d - j) * spacingY;
            points.Add(new GridSagPoint(x + 2d * y, 1d, 2d, 0d));
        }
        var grid = new GridSagGeometry(
            0d, 0d, Array.Empty<double>(), columns, rows,
            spacingX, spacingY, decenterX, decenterY, linear: true, points);
        foreach (var (x, y) in new[] { (3d, -4d), (4.6d, -2.75d), (1d, -6d) })
            Check.Near(x + 2d * y, grid.Sag(x, y), 1e-12,
                "linear grid-sag interpolation reproduces an exact plane inside the support");
        Check.True(double.IsNaN(grid.Sag(decenterX + columns * spacingX, decenterY)),
            "linear grid-sag interpolation is NaN outside the stored support");
        Check.Throws<ArgumentException>(
            () => new GridSagGeometry(0d, 0d, Array.Empty<double>(), columns, rows,
                spacingX, spacingY, decenterX, decenterY, linear: true,
                points.Take(points.Count - 1).ToArray()),
            "grid-sag geometry rejects an incomplete point lattice");
    }

    public static void SystemApertureFNumberControlsEntrancePupilDiameter()
    {
        var optic = TestOptics.CreateSinglet();
        var efl = optic.Paraxial.EstimateEffectiveFocalLength();
        Check.Near(8d, optic.Paraxial.EstimateEntrancePupilDiameter(), 1e-12,
            "entrance pupil diameter aperture exposes its diameter");
        Check.Near(Math.Abs(efl) / 8d, optic.Paraxial.EstimateFNumber(), 1e-12,
            "F-number equals EFL / EPD for the diameter aperture");
        optic.Aperture.Kind = ApertureKind.FNumber;
        optic.Aperture.Value = 4d;
        Check.Near(Math.Abs(efl) / 4d, optic.Paraxial.EstimateEntrancePupilDiameter(), 1e-11,
            "F-number aperture derives its entrance-pupil diameter");
        Check.Near(4d, optic.Paraxial.EstimateFNumber(), 1e-12,
            "F-number aperture round-trips F-number");
    }

    public static void MultiConfigurationOperandRowsApplyValuesAndPropagateLinks()
    {
        var multi = new MultiConfiguration(TestOptics.CreateSinglet());
        multi.AddConfiguration();
        var rear = multi.Configurations[0].SurfaceGroup.Items[2].Number;
        var row = new MultiConfigurationOperand(MultiConfigurationOperandKind.Thickness, rear);
        multi.ReplaceOperandRows(new[] { row });
        Check.Equal(1, multi.OperandRows.Count, "one operand row is stored");
        Check.Equal("THIC", MultiConfigurationOperand.Code(row.Kind),
            "thickness operand code is THIC");
        multi.SetOperandValue(1, 0, 8d);
        Check.Near(8d, multi.Configurations[0].SurfaceGroup.Items[2].Thickness, 1e-12,
            "base operand row value updates the base configuration");
        Check.Near(8d, multi.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
            "linked non-base operand cell follows a base row value");
        multi.SetOperandValue(1, 1, 12d);
        Check.Near(8d, multi.Configurations[0].SurfaceGroup.Items[2].Thickness, 1e-12,
            "independently edited non-base cell leaves the base value unchanged");
        Check.Near(12d, multi.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
            "independently edited non-base operand cell takes its own value");
        multi.SetOperandValue(1, 0, 9d);
        Check.Near(8d + 1d, multi.Configurations[0].SurfaceGroup.Items[2].Thickness, 1e-12,
            "second base operand edit updates the base configuration");
        Check.Near(12d, multi.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
            "broken operand link is not overwritten by the later base value");

        var curvature = new MultiConfiguration(TestOptics.CreateSinglet());
        curvature.ReplaceOperandRows(new[]
        {
            new MultiConfigurationOperand(MultiConfigurationOperandKind.Curvature, 2)
        });
        curvature.SetOperandValue(1, 0, 0.02d);
        Check.Near(50d, curvature.Configurations[0].SurfaceGroup.Items[2].Radius, 1e-10,
            "curvature operand value converts to reciprocal radius");
    }

    public static void CameraSensorPipelineQuantizesKnownPhotoElectrons()
    {
        var sensor = new CameraSensorSettings(
            ExposureMilliseconds: 1d,
            PixelPitchMicrometers: 5d,
            ReferenceIrradiance: 0.02d,
            RedQe: 0.5d, GreenQe: 0.6d, BlueQe: 0.45d,
            FullWellElectrons: 5000d,
            ReadNoiseElectrons: 0d,
            DarkElectronsPerSecond: 0d,
            PrnuPercent: 0d,
            DsnuElectrons: 0d,
            GainDnPerElectron: 0.5d,
            BlackLevel: 64,
            BitDepth: 12,
            NoiseEnabled: false,
            Seed: 17,
            Pattern: BayerPattern.RGGB);
        var isp = new CameraIspSettings(Enabled: false);
        var expected = new double[16];
        expected[0] = 0d;
        expected[1] = 100d;
        expected[2] = 1000d;
        expected[3] = 20000d;
        var result = CameraSensorPipeline.SimulatePhotoElectrons(expected, 4, 4, sensor, isp);
        Check.Equal(4, result.Width, "camera sensor result width");
        Check.Equal(4, result.Height, "camera sensor result height");
        Check.Equal(1, result.SaturatedPixels,
            "only the 20000-electron sample saturates the 5000-electron full well");
        var expectedRaw = new ushort[16];
        Array.Fill(expectedRaw, (ushort)64);
        expectedRaw[1] = 114;
        expectedRaw[2] = 564;
        expectedRaw[3] = 2564;
        for (var i = 0; i < expected.Length; i++)
        {
            Check.Near(expected[i], result.PhotoElectrons[i], 0d,
                $"camera pipeline preserves expected photocharge {i}");
            Check.Equal(expectedRaw[i], result.RawDn[i],
                $"camera ADC converts electrons with black=64 and gain=0.5 DN/e- at sample {i}");
            Check.Equal(result.RawDn[i], result.ReferenceRawDn[i],
                $"noise-disabled raw and reference ADC output agree at sample {i}");
        }
        Check.Near(0d, result.RawNoiseRmseDn, 0d,
            "noise-disabled camera pipeline has zero raw-noise RMSE");
        Check.Near(expected.Average(), result.MeanPhotoElectrons, 1e-12,
            "camera pipeline reports the mean photocharge");
        Check.Equal(0, CameraSensorPipeline.ColorAt(BayerPattern.RGGB, 0, 0),
            "RGGB row 0 column 0 is red");
        Check.Equal(1, CameraSensorPipeline.ColorAt(BayerPattern.RGGB, 0, 1),
            "RGGB row 0 column 1 is green");
        Check.Equal(2, CameraSensorPipeline.ColorAt(BayerPattern.RGGB, 1, 1),
            "RGGB row 1 column 1 is blue");
    }

    public static void CoatingStackFormulaExpandsRepetitionAndComputesQuarterWaveThickness()
    {
        var experiment = Examples.Create(DesignKind.Antireflection);
        var parsed = CoatingStackFormula.Parse(experiment, back: false, "H L^2 (H L)^2");
        var high = experiment.HighId;
        var low = experiment.LowId;
        Check.Equal(string.Join(",", new[] { high, low, low, high, low, high, low }),
            string.Join(",", parsed.Layers.Select(layer => layer.MaterialId)),
            "H L^2 (H L)^2 expands to seven layers in source order");
        Check.Equal(7, parsed.Layers.Length, "expanded coating formula layer count");
        Check.Near(parsed.Layers.Sum(layer => layer.ThicknessNm), parsed.TotalThicknessNm, 1e-12,
            "parsed coating total thickness equals the sum of layer thicknesses");
        var wavelength = experiment.EffectiveReferenceWavelengthNm;
        Check.Near(550d, wavelength, 0d, "antireflection example uses its 550 nm reference wavelength");
        var registry = new MaterialRegistry();
        foreach (var layer in parsed.Layers)
        {
            var snapshot = experiment.Materials.Single(material => material.Id == layer.MaterialId);
            var index = snapshot.Resolve(registry).RefractiveIndex(wavelength);
            Check.Near(wavelength / (4d * index), layer.ThicknessNm, 1e-9,
                $"coating formula layer {layer.MaterialId} has quarter-wave thickness at the reference wavelength");
            Check.True(layer.Variable, "formula-created layers default to optimization variables");
        }
        Check.Throws<ArgumentException>(
            () => CoatingStackFormula.Parse(experiment, back: false, "H (L"),
            "unbalanced coating-formula grouping is rejected");
    }

    public static void SurfaceCoatingAnalysisEvaluatesIdealQuarterWaveInterface()
    {
        var optic = TestOptics.CreateSinglet();
        const double wavelength = 550d;
        const double substrateIndex = 1.5d;
        var filmIndex = Math.Sqrt(substrateIndex);
        var filmThickness = wavelength / (4d * filmIndex);
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("glass", substrateIndex);
        optic.SurfaceGroup.Items[1].CoatingModel = new CoherentMultilayerCoating(new[]
        {
            new CoherentFilm(new ConstantIndexMaterial("ideal AR film", filmIndex), filmThickness)
        });
        var settings = new SurfaceCoatingSettings(
            SurfaceIndex: 1, WavelengthNumber: 1,
            MinimumAngle: 0d, MaximumAngle: 30d, IncidenceAngle: 0d,
            Samples: 31, FixedWavelengthNm: wavelength);
        var reflection = new SurfaceCoatingAnalysis(
            optic, SurfaceCoatingAnalysis.Reflection, settings).GenerateData();
        var transmission = new SurfaceCoatingAnalysis(
            optic, SurfaceCoatingAnalysis.Transmission, settings).GenerateData();
        Check.Equal(AnalysisOutcome.Success, reflection.Outcome,
            $"coated-interface reflection analysis: {reflection.OutcomeReason}");
        Check.Equal(AnalysisOutcome.Success, transmission.Outcome,
            $"coated-interface transmission analysis: {transmission.OutcomeReason}");
        var reflectionAverage = reflection.PlotSeries.Single(series => series.Name == "(S + P) / 2");
        var transmissionAverage = transmission.PlotSeries.Single(series => series.Name == "(S + P) / 2");
        var r0 = reflectionAverage.Points.MinBy(point => Math.Abs(point.X))!;
        var t0 = transmissionAverage.Points.MinBy(point => Math.Abs(point.X))!;
        Check.Near(0d, r0.X, 1e-12, "reflection angle scan contains normal incidence");
        Check.Near(0d, r0.Y, 1e-10, "ideal quarter-wave interface has zero normal reflectance");
        Check.Near(1d, t0.Y, 1e-10, "ideal quarter-wave interface has unit normal transmittance");
        var grazing = reflectionAverage.Points.MaxBy(point => point.X)!;
        Check.True(grazing.Y > r0.Y, "reflection rises away from the quarter-wave normal condition");

        var spectrum = new SurfaceCoatingAnalysis(
            optic, SurfaceCoatingAnalysis.Spectrum,
            settings with
            {
                MinimumWavelengthNm = 400d, MaximumWavelengthNm = 700d,
                Samples = 61, FixedWavelengthNm = 0d
            }).GenerateData();
        Check.Equal(AnalysisOutcome.Success, spectrum.Outcome,
            $"coated-interface spectrum analysis: {spectrum.OutcomeReason}");
        Check.Equal(3, spectrum.PlotSeries.Count,
            "spectrum analysis returns S, P and unpolarized-average series");
        var spectrumAverage = spectrum.PlotSeries.Single(series => series.Name == "(S + P) / 2");
        var peakTransmission = spectrumAverage.Points.MaxBy(point => point.Y)!;
        Check.Near(wavelength, peakTransmission.X, 1e-9,
            "the ideal quarter-wave AR spectrum peaks at its design wavelength");
        Check.Near(1d, peakTransmission.Y, 1e-10,
            "the ideal quarter-wave AR spectrum reaches unit transmission at peak");
    }

    public static void SurfaceFormToleranceChangesSagAndRestoresOriginalGeometry()
    {
        var optic = TestOptics.CreateSinglet();
        var surface = optic.SurfaceGroup.Items[2];
        var original = surface.Geometry;
        var perturbation = new SurfaceFormPerturbation(
            "independent fringe-Zernike surface form", surfaceNumber: 2,
            SurfaceFormMode.FringeZernike, maximum: 1d, normalDistribution: false,
            minimumTerm: 2, maximumTerm: 3, IsoSurfaceFormUnit.Fringes,
            testWavelengthMicrometers: 0.6328d);
        perturbation.Apply(optic, new Random(1234));
        Check.True(!ReferenceEquals(original, surface.Geometry),
            "surface-form tolerance replaces the nominal geometry with a manufactured surface");
        var maximumChange = 0d;
        for (var i = 0; i < 32; i++)
        {
            var angle = 2d * Math.PI * i / 32d;
            var x = 18d * Math.Cos(angle);
            var y = 18d * Math.Sin(angle);
            var delta = surface.Geometry.Sag(x, y) - original.Sag(x, y);
            Check.True(double.IsFinite(delta), "manufactured surface sag remains finite");
            maximumChange = Math.Max(maximumChange, Math.Abs(delta));
        }
        Check.True(maximumChange > 1e-8,
            $"surface-form perturbation changes sag on the clear aperture: {maximumChange:E3} mm");
        perturbation.Revert(optic);
        Check.True(ReferenceEquals(original, surface.Geometry),
            "surface-form tolerance revert restores the original geometry instance");
    }

    public static void CameraPixelApertureQuadratureAndChargeScaleAreNormalized()
    {
        var sampling = new CameraPixelSampling(SamplesPerAxis: 2, FillFactor: 0.64d,
            QeIncludesFillFactor: true);
        Check.Equal((4, 4), CameraPixelAperture.OutputDimensions(8, 8, sampling),
            "2x2 pixel aperture reduces the optical sample dimensions");
        Check.Near(1d, CameraPixelAperture.ChargeScale(sampling), 0d,
            "QE covering the full pixel includes pixel fill implicitly");
        var chargeScale = CameraPixelAperture.ChargeScale(
            sampling with { QeIncludesFillFactor = false });
        Check.Near(0.64d, chargeScale, 0d,
            "QE on active area only multiplies charge by the fill factor");
        var quadrature = CameraPixelAperture.Quadrature(sampling);
        Check.Equal(4, quadrature.Count, "2x2 pixel aperture has four Gauss quadrature nodes");
        Check.Near(1d, quadrature.Sum(node => node.Weight), 1e-14,
            "pixel-area quadrature weights sum to unity");
        Check.Near(0d, quadrature.Sum(node => node.XOffsetPixels * node.Weight), 1e-14,
            "pixel-area quadrature is centered in x");
        Check.Near(0d, quadrature.Sum(node => node.YOffsetPixels * node.Weight), 1e-14,
            "pixel-area quadrature is centered in y");
        Check.True(quadrature.All(node => Math.Abs(node.XOffsetPixels) <= 0.4d + 1e-12
            && Math.Abs(node.YOffsetPixels) <= 0.4d + 1e-12),
            "pixel-area quadrature nodes lie inside the centered active square");
        Check.Throws<ArgumentException>(
            () => CameraPixelAperture.Validate(new CameraPixelSampling(1, 0.5d, true)),
            "a one-sample pixel aperture cannot declare partial fill");
    }

    public static void RectangularPupilSamplingCentersCellsInsideTheCircle()
    {
        var samples = ApertureSampler.GenerateRectangularArray(4);
        Check.Equal(12, samples.Count,
            "4x4 equal-area cell centers retain the twelve cells inside the unit circle");
        Check.Near(0d, samples.Average(sample => sample.X), 1e-15,
            "rectangular pupil samples are symmetric in x");
        Check.Near(0d, samples.Average(sample => sample.Y), 1e-15,
            "rectangular pupil samples are symmetric in y");
        Check.True(samples.All(sample => sample.Weight == 1d),
            "rectangular equal-area cells carry unit quadrature weight");
        Check.True(samples.All(sample =>
            sample.X * sample.X + sample.Y * sample.Y <= 1d + 1e-15),
            "rectangular cell centers outside the circular pupil are omitted");
        Check.True(samples.All(sample =>
            samples.Any(other => Math.Abs(other.X + sample.X) < 1e-15
                && Math.Abs(other.Y + sample.Y) < 1e-15)),
            "rectangular pupil samples contain their point-reflections");
        var single = ApertureSampler.GenerateRectangularArray(1);
        Check.Equal(1, single.Count, "1x1 rectangular sampling contains only the center");
        Check.Near(0d, single[0].X, 0d, "1x1 rectangular sample x is zero");
        Check.Near(0d, single[0].Y, 0d, "1x1 rectangular sample y is zero");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ApertureSampler.GenerateRectangularArray(0),
            "zero rectangular axis samples are rejected");
    }

    public static void GaussianAndHexapolarPupilRulesSatisfyTheirQuadratureIdentities()
    {
        const int rings = 3;
        var expectedHexCount = 1 + 3 * rings * (rings + 1);
        Check.Equal(expectedHexCount, ApertureSampler.CountHexapolarRingSamples(rings),
            "hexapolar ring sample count follows 1+3n(n+1)");
        var hex = ApertureSampler.GenerateHexapolarRings(rings);
        Check.Equal(expectedHexCount, hex.Count,
            "generated hexapolar sample count equals its declared count");
        Check.Near(0d, hex[0].X, 0d, "hexapolar ring sampling starts at the pupil center x");
        Check.Near(0d, hex[0].Y, 0d, "hexapolar ring sampling starts at the pupil center y");
        Check.True(hex.Skip(1).All(sample =>
            sample.X * sample.X + sample.Y * sample.Y <= 1d + 1e-14),
            "hexapolar ring samples stay inside the unit pupil");

        const int radial = 4;
        const int azimuthal = 6;
        const double obscuration = 0.2d;
        var gaussianRule = ApertureSampler.GenerateGaussianQuadrature(
            radial, azimuthal, obscuration);
        Check.Equal(radial * azimuthal, gaussianRule.Count,
            "Gaussian quadrature has radialSamples x azimuthalSamples products");
        Check.Near(1d - obscuration * obscuration,
            gaussianRule.Sum(sample => sample.Weight), 1e-14,
            "Gaussian radial quadrature weights sum to the active annular area");
        Check.True(gaussianRule.All(sample =>
            Math.Sqrt(sample.X * sample.X + sample.Y * sample.Y) >= obscuration - 1e-12
            && Math.Sqrt(sample.X * sample.X + sample.Y * sample.Y) <= 1d + 1e-12),
            "Gaussian annular quadrature samples lie between obscuration and unit radius");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ApertureSampler.CountHexapolarRingSamples(-1),
            "negative hexapolar ring count is rejected");
    }

    public static void CameraSensorNoiseIsSeededAndReproducible()
    {
        var baseSensor = new CameraSensorSettings(
            ExposureMilliseconds: 10d,
            PixelPitchMicrometers: 3d,
            ReferenceIrradiance: 0.02d,
            FullWellElectrons: 100000d,
            ReadNoiseElectrons: 2d,
            DarkElectronsPerSecond: 0d,
            PrnuPercent: 1d,
            DsnuElectrons: 0.5d,
            GainDnPerElectron: 0.35d,
            BlackLevel: 64,
            BitDepth: 12,
            NoiseEnabled: true,
            Seed: 42,
            Pattern: BayerPattern.RGGB);
        var input = Enumerable.Repeat(200d, 16).ToArray();
        var isp = new CameraIspSettings(Enabled: false);
        var first = CameraSensorPipeline.SimulatePhotoElectrons(input, 4, 4, baseSensor, isp);
        var repeated = CameraSensorPipeline.SimulatePhotoElectrons(input, 4, 4, baseSensor, isp);
        var otherSeed = CameraSensorPipeline.SimulatePhotoElectrons(
            input, 4, 4, baseSensor with { Seed = 43 }, isp);
        Check.True(first.RawDn.SequenceEqual(repeated.RawDn),
            "same camera noise seed reproduces raw ADC samples exactly");
        Check.True(first.RawDn.SequenceEqual(first.ReferenceRawDn) is false,
            "noise-enabled camera output differs from the noise-free reference path");
        Check.True(!first.RawDn.SequenceEqual(otherSeed.RawDn),
            "different camera noise seeds generate different raw samples");
        Check.True(first.RawNoiseRmseDn > 0d,
            "noise-enabled camera pipeline reports positive raw-noise RMSE");
        Check.True(first.PhotoElectrons.All(value => value == 200d),
            "sensor noise does not alter the stored expected photocharge array");
    }

    public static void CoordinateFrameChangeLeavesPhysicalRelationsInvariant()
    {
        var oldFrame = new CoordinateSystem(new Vector3D(1, 2, 3), 10d, -5d, 20d);
        var newFrame = new CoordinateSystem(new Vector3D(-2, 4, 1), 25d, 15d, -30d);
        var pose = new CoordinateSystem(new Vector3D(5, -1, 2), -10d, 20d, 40d);
        var moved = pose.MoveWithFrame(oldFrame, newFrame);
        foreach (var local in new[]
                 {
                     new Vector3D(0, 0, 0), new Vector3D(2, -3, 4),
                     new Vector3D(-1, 5, -2)
                 })
        {
            var before = oldFrame.ToLocalPoint(pose.ToGlobalPoint(local));
            var after = newFrame.ToLocalPoint(moved.ToGlobalPoint(local));
            Check.Near(0d, (before - after).Length, 1e-10,
                "frame-change point mapping preserves physical coordinates");
        }
        foreach (var direction in new[]
                 {
                     new Vector3D(1, 0, 0), new Vector3D(0.2, 0.5, 0.7),
                     new Vector3D(-0.4, 0.1, -0.8)
                 })
        {
            var before = oldFrame.ToLocalDirection(pose.ToGlobalDirection(direction));
            var after = newFrame.ToLocalDirection(moved.ToGlobalDirection(direction));
            Check.Near(0d, (before - after).Length, 1e-10,
                "frame-change direction mapping preserves physical directions");
        }
    }

    public static void CameraSensorConvertsLinearRadianceToKnownPhotocharge()
    {
        const double exposureMilliseconds = 10d;
        const double pixelPitchMicrometers = 3d;
        const double irradiance = 0.02d;
        const double redQe = 0.5d;
        const double greenQe = 0.6d;
        const double blueQe = 0.45d;
        var sensor = new CameraSensorSettings(
            ExposureMilliseconds: exposureMilliseconds,
            PixelPitchMicrometers: pixelPitchMicrometers,
            ReferenceIrradiance: irradiance,
            RedQe: redQe, GreenQe: greenQe, BlueQe: blueQe,
            FullWellElectrons: 1_000_000d,
            ReadNoiseElectrons: 0d,
            DarkElectronsPerSecond: 0d,
            PrnuPercent: 0d, DsnuElectrons: 0d,
            GainDnPerElectron: 0.1d, BlackLevel: 64, BitDepth: 12,
            NoiseEnabled: false, Seed: 1, Pattern: BayerPattern.RGGB);
        var values = new double[3, 4, 4];
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
            values[channel, y, x] = 1d;
        var result = CameraSensorPipeline.Simulate(
            new RgbImage(values), sensor, new CameraIspSettings(Enabled: false));
        var areaTime = Math.Pow(pixelPitchMicrometers * 1e-6d, 2d)
            * exposureMilliseconds / 1000d;
        var efficiencies = new[] { redQe, greenQe, blueQe };
        var wavelengths = CameraSensorPipeline.BandWavelengthsNanometers;
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
        {
            var channel = CameraSensorPipeline.ColorAt(BayerPattern.RGGB, y, x);
            var expected = irradiance * areaTime * wavelengths[channel] * 1e-9d
                / PhotonRadiometry.PlanckTimesLightSpeed * efficiencies[channel];
            Check.Near(expected, result.PhotoElectrons[y * 4 + x], expected * 1e-12,
                $"photon conversion at row {y} column {x} uses the CFA channel and its QE");
        }
    }

    public static void PolychromaticMultiFieldEnergyPublishesOneSeriesPerFieldPlusLimit()
    {
        var optic = TestOptics.CreateSinglet();
        optic.Fields.Add(new FieldPoint
        {
            Label = "Oblique", YAngleDegrees = 2d, Weight = 1d
        });
        optic.Wavelengths.Add(new Wavelength
        {
            Label = "F", Nanometers = 486.1327d, Weight = 0.5d, IsPrimary = false
        });
        var data = new DiffractionEncircledEnergyAnalysis(
            optic, 32, 64, 41, wavelengthNumber: 0, fieldNumber: 0,
            type: "encircled", reference: "centroid",
            maximumDistanceMicrometers: 60d).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"polychromatic multi-field energy analysis: {data.OutcomeReason}");
        Check.Equal(2, Convert.ToInt32(data.Values["FieldCount"]),
            "analysis reports both defined fields");
        Check.Equal(3, data.PlotSeries.Count,
            "energy plot has one series per field plus the diffraction-limit curve");
        foreach (var series in data.PlotSeries)
        {
            Check.Equal(41, series.Points.Count, "every energy series has the requested radial knots");
            Check.True(series.Points.All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)),
                "every polychromatic/field energy point is finite");
            Check.InRange(series.Points[0].Y, 0d, 1e-12, "every energy series starts at zero");
        }
    }

    public static void NonSequentialPointSourceWithoutDetectorEscapesEmittedPower()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint) with
        {
            Parameters = new SourcePointParameters(1, 1, 30d, 8, 8)
            {
                Physics = new() { UseSobolSampling = true }
            }
        };
        var document = new NonSequentialDocument(
            "independent point cone with no detector",
            new[] { new NonSequentialWavelength("green", 550, 1, true) },
            new[] { source });
        var trace = new NonSequentialDocumentTracer().Trace(
            document, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: 100));
        Check.Equal(8, trace.TotalBranchCount,
            "detector-free point-cone scene still launches all eight branches");
        Check.Equal(0, trace.Detectors.Count,
            "detector-free scene exposes no synthetic detector frame");
        Check.Near(1d, trace.EnergyBalance.SourcePowerWatts, 1e-12,
            "detector-free scene accounts for the full emitted source power");
        Check.Near(0d, trace.EnergyBalance.DetectorPowerWatts, 0d,
            "detector-free scene deposits zero detector power");
        Check.Near(1d, trace.EnergyBalance.EscapedPowerWatts, 1e-12,
            "all rays that miss every object are accounted as escaped power");
        Check.Near(0d, trace.EnergyBalance.AccountedPowerWatts - 1d, 1e-12,
            "escaped rays close the non-sequential power balance");
    }

    public static void OffAxisFftMtfShowsTangentialSagittalAsymmetry()
    {
        var optic = Optic.CreateCookeTriplet();
        var wave = optic.Wavelengths[0];
        var psf = DiffractionEngine.ComputeFftPsf(optic, (0d, 1d), wave, 32, 64);
        var mtf = DiffractionEngine.ComputeFftMtf(psf, optic, wave);
        Check.Equal(mtf.Tangential.Count, mtf.Sagittal.Count,
            "off-axis tangential and sagittal MTF arrays have equal length");
        var worst = mtf.Tangential.Zip(mtf.Sagittal, (t, s) => Math.Abs(t - s)).Max();
        Check.True(worst > 1e-3,
            $"off-axis tangential and sagittal MTF must differ for a non-rotationally-symmetric field: {worst:E3}");
        Check.True(mtf.Tangential.All(double.IsFinite) && mtf.Sagittal.All(double.IsFinite),
            "off-axis MTF curves remain finite");
    }

    public static void SurfaceSagAnalysisValuesMatchGeometryAndDerivatives()
    {
        var optic = TestOptics.CreateSinglet();
        var surface = optic.SurfaceGroup.Items[1];
        var data = new SurfaceAnalysis(
            optic, SurfaceAnalysisKind.Sag,
            new SurfaceAnalysisSettings(SurfaceIndex: 1, Sampling: 5)).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"surface sag map succeeds: {data.OutcomeReason}");
        var series = data.PlotSeries.Single();
        var valid = series.Points.Where(point =>
            point.Value is { } value && double.IsFinite(value)).ToArray();
        Check.True(valid.Length >= 5, "surface sag map contains multiple finite samples");
        foreach (var point in valid)
        {
            var expected = surface.Geometry.Sag(point.X, point.Y);
            Check.Near(expected, point.Value!.Value, 1e-12,
                $"surface sag map point ({point.X:R},{point.Y:R}) equals the geometric sag");
        }
        Check.Equal(valid.Length, Convert.ToInt32(data.Values["ValidSampleCount"]),
            "surface analysis reports the actual finite sample count");
        Check.Near(valid.Min(point => point.Value!.Value),
            Convert.ToDouble(data.Values["Minimum"]), 1e-12,
            "surface analysis reports the actual minimum");
        Check.Near(valid.Max(point => point.Value!.Value),
            Convert.ToDouble(data.Values["Maximum"]), 1e-12,
            "surface analysis reports the actual maximum");
        Check.Near(1d / 100d,
            SurfaceProfileMetrics.AtPoint(surface, SurfaceProfileQuantity.Curvature, 0d, 0d, 0, 0),
            1e-12, "sphere vertex normal curvature equals reciprocal radius");
        var slopeX = SurfaceProfileMetrics.AtPoint(
            surface, SurfaceProfileQuantity.Slope, 10d, 0d, 0, 2);
        var expectedSlope = 10d / Math.Sqrt(100d * 100d - 10d * 10d);
        Check.Near(expectedSlope, slopeX, 1e-12,
            "sphere slope in orientation 2 equals x/sqrt(R^2-x^2-y^2)");
    }

    public static void CoatingMaterialTableParsesExportsAndValidatesOrder()
    {
        const string csv = "wavelength_nm,n,k\n400,1.46,0\n550,1.455,0.01\n700,1.45,0.02\n";
        var material = MaterialTable.Parse("custom table", "independent unit test", csv, "custom:independent");
        var resolved = material.Resolve(new MaterialRegistry());
        Check.Near(1.46d, resolved.RefractiveIndex(400d), 0d, "table material endpoint n at 400 nm");
        Check.Near(1.455d, resolved.RefractiveIndex(550d), 0d, "table material n at 550 nm");
        Check.Near(0.01d, resolved.ExtinctionCoefficient(550d), 0d, "table material k at 550 nm");
        Check.Near(0.02d, resolved.ExtinctionCoefficient(700d), 0d, "table material endpoint k at 700 nm");
        var exported = MaterialTable.Export(material);
        var reparsed = MaterialTable.Parse("custom table copy", "independent unit test", exported,
            "custom:independent-copy");
        var resolvedAgain = reparsed.Resolve(new MaterialRegistry());
        for (var i = 0; i < 3; i++)
        {
            var wavelength = new[] { 400d, 550d, 700d }[i];
            Check.Near(resolved.RefractiveIndex(wavelength),
                resolvedAgain.RefractiveIndex(wavelength), 1e-13,
                $"material table export/import preserves n at {wavelength} nm");
            Check.Near(resolved.ExtinctionCoefficient(wavelength),
                resolvedAgain.ExtinctionCoefficient(wavelength), 1e-15,
                $"material table export/import preserves k at {wavelength} nm");
        }
        Check.Throws<ArgumentException>(
            () => MaterialTable.Parse("unsorted", "independent unit test",
                "wavelength_nm,n,k\n550,1.455,0\n400,1.46,0\n"),
            "material table rejects unsorted wavelengths instead of reordering them");
        Check.Throws<ArgumentException>(
            () => MaterialTable.Parse("bad header", "independent unit test",
                "lambda,n,k\n400,1.46,0\n550,1.455,0\n"),
            "material table rejects an unknown wavelength header");
    }

    public static void OpticalAssemblyConjugatesCalculatesFiniteSingleLensConjugates()
    {
        var conjugates = new AssemblyConjugates(
            TestOptics.CreateSinglet(), TestOptics.DLineNanometers).Calculate();
        Check.Equal(4, conjugates.Count,
            "a singlet yields vertex and curvature-center conjugates for two surfaces");
        Check.True(conjugates.All(item => item.Status is not (AssemblyImageStatus.Unsupported
            or AssemblyImageStatus.Failed or AssemblyImageStatus.NoReflection)),
            "singlet surfaces yield calculable reflection conjugates: "
            + string.Join("; ", conjugates.Select(item => $"{item.SurfaceLabel}/{item.Kind}:{item.Status}")));
        Check.True(conjugates.Any(item => item.Status == AssemblyImageStatus.Finite
            && item.PositionMillimeters is { } position && double.IsFinite(position)),
            "at least one singlet conjugate is finite and positioned");
    }

    public static void CameraPixelApertureAverageIsEqualToBlockMeanForFullFill()
    {
        var values = new double[3, 8, 8];
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            values[channel, y, x] = y * 8 + x;
        var averaged = CameraPixelAperture.Average(
            new RgbImage(values), new CameraPixelSampling(2, 1d, true));
        Check.Equal(3, averaged.Channels, "pixel aperture averaging preserves all three channels");
        Check.Equal(4, averaged.Width, "pixel aperture averaging halves the width");
        Check.Equal(4, averaged.Height, "pixel aperture averaging halves the height");
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
        {
            var expected = (values[channel, 2 * y, 2 * x]
                + values[channel, 2 * y, 2 * x + 1]
                + values[channel, 2 * y + 1, 2 * x]
                + values[channel, 2 * y + 1, 2 * x + 1]) / 4d;
            Check.Near(expected, averaged[channel, y, x], 1e-13,
                $"full-fill 2x2 aperture mean at channel {channel}, row {y}, column {x}");
        }
    }

    public static void IntensityWeightedWavefrontRmsMatchesManualWeightedResidual()
    {
        var wavefront = new[]
        {
            new WavefrontSample(0d, 0d, 0d, 0d, 0d, 0d, 1d),
            new WavefrontSample(1d, 0d, 0d, 0d, 0d, 1d, 3d)
        };
        var pupils = new[]
        {
            new PupilSample(0d, 0d, 1d),
            new PupilSample(1d, 0d, 1d)
        };
        var weighted = WavefrontStatistics.Measure(
            wavefront, pupils, WavefrontReferenceKind.ChiefRay, useIntensityWeights: true);
        var mean = (1d * 0d + 3d * 1d) / 4d;
        var expectedRms = Math.Sqrt((1d * (0d - mean) * (0d - mean)
            + 3d * (1d - mean) * (1d - mean)) / 4d);
        Check.Near(expectedRms, weighted.Rms, 1e-13,
            "intensity-weighted wavefront RMS equals sqrt(sum(w*residual^2)/sum(w))");
        var unweighted = WavefrontStatistics.Measure(
            wavefront, pupils, WavefrontReferenceKind.ChiefRay, useIntensityWeights: false);
        Check.Near(0.5d, unweighted.Rms, 1e-13,
            "unweighted wavefront RMS keeps equal sample weighting");
        Check.True(weighted.Rms < unweighted.Rms,
            "higher intensity at residual one shifts the weighted RMS below the unweighted value");
    }

    public static void SurfaceFringeIrregularityBuildsExpectedItInIrregularGeometry()
    {
        var optic = TestOptics.CreateSinglet();
        var surface = optic.SurfaceGroup.Items[2];
        var original = surface.Geometry;
        const double testWavelengthMicrometers = 632.8d;
        const double fringes = 2d;
        var perturbation = new SurfaceFringePerturbation(
            "irregularity full range", 2, SurfaceFringeMode.Irregularity,
            testWavelengthMicrometers, 0d, fringes, normalDistribution: false);
        perturbation.ApplyMaximum(optic);
        var geometry = surface.Geometry as IrregularGeometry;
        Check.True(geometry is not null,
            "surface fringe irregularity replaces the sphere with IrregularGeometry");
        var expectedCoefficient = testWavelengthMicrometers * 0.001d * fringes / 4d;
        Check.Near(expectedCoefficient, geometry!.Spherical, 1e-12,
            "irregularity spherical coefficient equals lambda*fringes/4 in mm");
        Check.Near(expectedCoefficient, geometry.Astigmatism, 1e-12,
            "irregularity astigmatism coefficient equals the same lambda*fringes/4");
        Check.Near(0d, geometry.Coma, 0d, "surface fringe irregularity has no coma");
        Check.Near(0d, geometry.AngleDegrees, 0d,
            "deterministic maximum irregularity uses zero rotation angle");
        Check.Near(20d, geometry.NormalizationRadius, 0d,
            "irregularity normalization radius equals the clear semi-diameter");
        perturbation.Revert(optic);
        Check.True(ReferenceEquals(original, surface.Geometry),
            "surface fringe irregularity revert restores the original geometry instance");
    }

    public static void SpotDiagramMetricsAreConsistentWithItsPlottedRays()
    {
        var optic = TestOptics.CreateSinglet();
        var settings = new SpotDiagramSettings(
            RayDensity: 3, Pattern: "hexapolar", WavelengthNumber: 1, FieldNumber: 1,
            Reference: "centroid", UseSymbols: true);
        var data = new SpotDiagramAnalysis(optic, settings).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"spot diagram analysis succeeds: {data.OutcomeReason}");
        Check.True(data.PlotPanes is { Count: 1 }, "single selected field produces one spot pane");
        var pane = data.PlotPanes![0];
        var points = pane.Series.SelectMany(series => series.Points).ToArray();
        Check.True(points.Length > 4, "spot pane contains rays");
        Check.Equal(points.Length, Convert.ToInt32(data.Values["RayCount"]),
            "spot diagram ray count equals the number of plotted ray points");
        Check.Near(0d, points.Average(point => point.X), 1e-12,
            "centroid-referenced spot pane has zero mean x");
        Check.Near(0d, points.Average(point => point.Y), 1e-12,
            "centroid-referenced spot pane has zero mean y");
        var rms = Math.Sqrt(points.Average(point =>
            point.X * point.X + point.Y * point.Y));
        var maximum = points.Max(point => Math.Sqrt(point.X * point.X + point.Y * point.Y));
        Check.True(pane.Metrics is { Count: >= 2 }, "spot pane reports RMS and GEO metrics");
        Check.Equal(AnalysisAxisUnit.Millimeter, pane.Series[0].XUnit,
            "focal spot diagram plotting coordinates are in millimetres");
        Check.Near(rms * 1000d, pane.Metrics![0].Value, 1e-7,
            "spot pane RMS metric converts the plotted millimetre radius to micrometres");
        Check.Near(maximum * 1000d, pane.Metrics![1].Value, 1e-7,
            "spot pane GEO metric converts the maximum plotted millimetre radius to micrometres");
    }

    public static void NumericalApertureApertureUsesObjectIndexAndSineRelation()
    {
        var optic = Optic.CreateBlank();
        optic.Aperture.Kind = ApertureKind.NumericalAperture;
        optic.Aperture.Value = 0.1d;
        var wave = optic.Wavelengths[0];
        var objectSurface = optic.SurfaceGroup.Items[0];
        var objectIndex = objectSurface.MaterialAfter.RefractiveIndex(wave.Nanometers);
        var distance = optic.Paraxial.EstimateEntrancePupilLocation() - objectSurface.CoordinateSystem.Origin.Z;
        var sine = optic.Aperture.Value / objectIndex;
        var expected = 2d * distance * Math.Tan(Math.Asin(sine));
        Check.True(distance > 0d, "finite-object numerical-aperture control has a positive pupil distance");
        Check.Near(expected, optic.Paraxial.EstimateEntrancePupilDiameter(), 1e-12,
            "object numerical aperture gives EPD = 2 d tan(asin(NA/n_object))");
        optic.Aperture.Value = 2d;
        Check.Throws<InvalidOperationException>(
            () => optic.Paraxial.EstimateEntrancePupilDiameter(),
            "object numerical aperture greater than the object index is rejected");
    }

    public static void ObjectConeAngleApertureUsesHalfAngleTangentRelation()
    {
        var optic = Optic.CreateBlank();
        optic.Aperture.Kind = ApertureKind.ObjectConeAngle;
        optic.Aperture.Value = 10d;
        var objectSurface = optic.SurfaceGroup.Items[0];
        var distance = optic.Paraxial.EstimateEntrancePupilLocation()
            - objectSurface.CoordinateSystem.Origin.Z;
        var expected = 2d * distance * Math.Tan(10d * Math.PI / 180d);
        Check.True(distance > 0d, "finite-object cone-angle control has positive pupil distance");
        Check.Near(expected, optic.Paraxial.EstimateEntrancePupilDiameter(), 1e-12,
            "object cone-angle aperture gives EPD = 2 d tan(half-angle)");
        optic.Aperture.Value = 181d;
        Check.Throws<InvalidOperationException>(
            () => optic.Paraxial.EstimateEntrancePupilDiameter(),
            "object cone angle above 180 degrees is rejected");
    }

    public static void WavefrontAnalysisRmsAndPeakToValleyMatchItsPlottedValues()
    {
        var optic = TestOptics.CreateSinglet();
        var data = new WavefrontAnalysis(
            optic, numRings: 5, mapSize: 17, pupilSampling: 8,
            wavelengthNumber: 1, fieldNumber: 1, removeTilt: false,
            useExitPupilShape: false, displayAs: "surface").GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"wavefront analysis succeeds: {data.OutcomeReason}");
        var values = data.PlotSeries.Single().Points
            .Where(point => point.Value is { } value && double.IsFinite(value))
            .Select(point => point.Value!.Value).ToArray();
        Check.True(values.Length > 8, "wavefront map has enough finite pupil samples");
        var mean = values.Average();
        var rms = Math.Sqrt(values.Average(value => (value - mean) * (value - mean)));
        var peakToValley = values.Max() - values.Min();
        Check.Near(rms, Convert.ToDouble(data.Values["RmsWaves"]), 1e-12,
            "reported wavefront RMS equals the plotted sample RMS after piston removal");
        Check.Near(peakToValley, Convert.ToDouble(data.Values["PeakToValleyWaves"]), 1e-12,
            "reported wavefront PV equals the plotted sample peak-to-valley range");
        Check.Equal(values.Length, Convert.ToInt32(data.Values["RayCount"]),
            "reported wavefront ray count equals the finite plotted sample count");
        Check.Near(Convert.ToDouble(data.Values["PeakToValleyOpticalPathDifference"]),
            peakToValley * Convert.ToDouble(data.Values["WavelengthMicrometers"]) * 1e-3,
            1e-12, "reported physical PV equals waves times wavelength in millimetres");
    }

    public static void ZernikeAnalysisReturnsConsistentCoefficientAndStrehlStatistics()
    {
        var optic = TestOptics.CreateSinglet();
        var data = new ZernikeAnalysis(
            optic, numRings: 8, numTerms: 15, mapSize: 33,
            wavelengthNumber: 1, fieldNumber: 1).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"Zernike analysis succeeds: {data.OutcomeReason}");
        Check.Equal(15, Convert.ToInt32(data.Values["ZernikeTerms"]),
            "Zernike analysis returns the requested Fringe term count");
        var coefficients = data.Values["CoefficientsWaves"] as double[];
        Check.True(coefficients is not null && coefficients.Length == 15
            && coefficients.All(double.IsFinite), "Zernike coefficient array is complete and finite");
        Check.Equal(15, data.Table!.Rows.Count,
            "Zernike analysis coefficient table has one row per term");
        var rmsCenter = Convert.ToDouble(data.Values["RmsCenterWaves"]);
        var rmsChief = Convert.ToDouble(data.Values["RmsChiefWaves"]);
        var strehl = Convert.ToDouble(data.Values["EstimatedStrehlRatio"]);
        Check.True(rmsCenter >= 0d && rmsChief >= 0d, "Zernike RMS values are non-negative");
        Check.InRange(strehl, 0d, 1d, "Zernike estimated Strehl ratio lies in [0,1]");
        Check.Near(Math.Exp(-Math.Pow(2d * Math.PI * rmsCenter, 2d)), strehl, 1e-14,
            "estimated Strehl ratio equals exp(-(2*pi*RMS_center)^2)");
        var heatmap = data.PlotSeries.Single();
        Check.True(heatmap.Points.Count > 100 && heatmap.Points.All(point =>
            point.Value is { } value && double.IsFinite(value)),
            "Zernike heatmap contains finite fitted OPD values");
    }

    public static void SpotMetricMultiWavelengthWeightingMatchesItsSampledRays()
    {
        var optic = TestOptics.CreateSinglet();
        optic.Wavelengths.Add(new Wavelength
        {
            Label = "F", Nanometers = 486.1327d, Weight = 0.5d, IsPrimary = false
        });
        var samples = new List<PupilSample>();
        for (var iy = -3; iy <= 3; iy++)
        for (var ix = -3; ix <= 3; ix++)
        {
            var x = ix / 3d;
            var y = iy / 3d;
            if (x * x + y * y <= 1d + 1e-12)
                samples.Add(new PupilSample(x, y, 0.5d + 0.1d * ((ix + 7 * iy + 30) % 4)));
        }
        var result = SpotMetricEvaluator.EvaluatePupilSamples(
            optic, 0d, 0d, samples, wavelengthNumber: 0,
            reference: "centroid", includeSurfaceTransmission: false);
        Check.Equal(2, result.Wavelengths.Count,
            "spot metric evaluation returns both defined wavelengths");
        var total = 0d;
        var sx = 0d;
        var sy = 0d;
        var squared = 0d;
        var maximum = 0d;
        foreach (var wave in result.Wavelengths)
        {
            Check.True(wave.SpectralWeight > 0d && double.IsFinite(wave.SpectralWeight),
                "spot metric wavelength has a positive finite spectral weight");
            foreach (var ray in wave.Rays)
            {
                var weight = ray.Weight * wave.SpectralWeight;
                total += weight;
                sx += weight * ray.X;
                sy += weight * ray.Y;
                squared += weight * (ray.X * ray.X + ray.Y * ray.Y);
                maximum = Math.Max(maximum, Math.Sqrt(ray.X * ray.X + ray.Y * ray.Y));
            }
        }
        Check.True(total > 0d, "weighted sampled spot has positive total weight");
        Check.Near(0d, sx / total, 1e-9,
            "multi-wavelength centroid reference zeroes weighted mean X");
        Check.Near(0d, sy / total, 1e-9,
            "multi-wavelength centroid reference zeroes weighted mean Y");
        var rms = Math.Sqrt(squared / total);
        Check.True(result.Metrics is not null, "multi-wavelength spot metric succeeds");
        Check.Near(rms, result.Metrics!.RmsSpotRadius, 1e-9,
            "reported RMS equals weighted root-mean-square across both wavelengths");
        Check.Near(maximum, result.Metrics.MaximumSpotRadius, 1e-10,
            "reported maximum equals maximum sampled radius across both wavelengths");
    }

    public static void NonSequentialPointConeSplitsDetectorPowerAcrossWavelengths()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint) with
        {
            Parameters = new SourcePointParameters(1, 0, 30d, 16, 16)
            {
                Physics = new() { UseSobolSampling = true }
            }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new CoordinateSystem(new Vector3D(0, 0, 5)),
            Parameters = new DetectorRectangleParameters(
                12, 12, 100, 100, FrontOnly: false, Absorb: true)
        };
        var document = new NonSequentialDocument(
            "independent two-wavelength point cone",
            new[]
            {
                new NonSequentialWavelength("green", 550, 1, true),
                new NonSequentialWavelength("other", 650, 1, false)
            },
            new[] { source, detector });
        var trace = new NonSequentialDocumentTracer().Trace(
            document, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: 100));
        Check.Equal(16, trace.TotalBranchCount,
            "two-wavelength point cone launches the requested sixteen branches");
        Check.Equal(1, trace.Detectors.Count, "two-wavelength point cone has one detector frame");
        var frame = trace.Detectors[0];
        Check.Equal(2, frame.PowerByWavelength.Count,
            "detector frame records both emitted wavelengths");
        Check.True(frame.PowerByWavelength.Keys.All(key => key is 1 or 2),
            "detector wavelength keys are the one-based declared wavelength numbers");
        var byWavelength = frame.PowerByWavelength.Values.Select(values => values.Sum()).ToArray();
        Check.True(byWavelength.All(value => double.IsFinite(value) && value > 0d),
            "each emitted wavelength deposits positive finite detector power");
        Check.Near(1d, byWavelength.Sum(), 1e-12,
            "wavelength-resolved detector powers sum to the source power");
        Check.Near(frame.TotalPowerWatts, byWavelength.Sum(), 1e-12,
            "total detector power equals the wavelength-resolved sum");
        Check.Near(1d, trace.EnergyBalance.AccountedPowerWatts, 1e-12,
            "wavelength-resolved detector power closes the emitted energy balance");
    }

    public static void MultiConfigurationSurfaceInsertionRemapsOperandRows()
    {
        var multi = new MultiConfiguration(TestOptics.CreateSinglet());
        var imageNumber = multi.Configurations[0].SurfaceGroup.Items[^1].Number;
        multi.ReplaceOperandRows(new[]
        {
            new MultiConfigurationOperand(MultiConfigurationOperandKind.Thickness, imageNumber)
        });
        Check.Equal(3, imageNumber, "singlet image surface is the fourth surface in zero-based numbering");
        var inserted = multi.AddSurfaceBeforeImage();
        Check.Equal(imageNumber, inserted,
            "AddSurfaceBeforeImage inserts at the old image-surface number");
        Check.Equal(imageNumber + 1, multi.OperandRows[0].SurfaceNumber,
            "operand row targeting the old image surface is remapped to the shifted image");
        Check.Equal(5, multi.Configurations[0].SurfaceGroup.Items.Count,
            "surface insertion adds one surface to the base configuration");
        Check.True(multi.Configurations.All(configuration =>
                configuration.SurfaceGroup.Items.Count == multi.Configurations[0].SurfaceGroup.Items.Count),
            "all configurations receive the same inserted surface count");
    }

    public static void RayFanTangentialOnAxisIsOddInPupilCoordinate()
    {
        var optic = TestOptics.CreateSinglet();
        var data = new RayFanAnalysis(
            optic, numberOfRaysEachSide: 4, wavelengthNumber: 1, fieldNumber: 1,
            tangentialAberration: "Y Aberration", sagittalAberration: "X Aberration",
            checkApertures: true).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"ray fan analysis succeeds: {data.OutcomeReason}");
        Check.True(data.PlotPanes is { Count: 2 },
            "single on-axis field produces tangential and sagittal fan panes");
        var series = data.PlotPanes![0].Series.Single();
        var points = series.Points;
        Check.Equal(9, points.Count, "ray fan has 2*4+1 pupil samples");
        for (var i = 0; i < points.Count; i++)
        {
            var mirror = points[points.Count - 1 - i];
            Check.Near(-points[i].X, mirror.X, 1e-12,
                $"tangential fan sample {i} is mirrored in pupil coordinate");
            Check.True(double.IsFinite(points[i].Y), $"tangential fan sample {i} has a finite aberration");
            Check.Near(-points[i].Y, mirror.Y, 1e-10,
                $"on-axis tangential fan sample {i} is odd under pupil inversion");
        }
        var center = points[points.Count / 2];
        Check.Near(0d, center.Y, 1e-10,
            "on-axis tangential ray fan crosses zero on axis");
    }

    public static void NativeStarOptStorePreservesMultipleConfigurationsAndActiveIndex()
    {
        var path = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-staropt-{Guid.NewGuid():N}.staropt");
        try
        {
            var first = TestOptics.CreateSinglet();
            var second = first.Clone();
            second.SurfaceGroup.Items[2].Thickness = 20d;
            var document = new StarOptProjectDocument(
                new[] { first, second }, ActiveConfigurationIndex: 1);
            StarOptProjectStore.SaveAsync(document, path).GetAwaiter().GetResult();
            var loaded = StarOptProjectStore.LoadAsync(path).GetAwaiter().GetResult();
            Check.Equal(2, loaded.Configurations.Count,
                "native STAROPT round-trip preserves both configurations");
            Check.Equal(1, loaded.ActiveConfigurationIndex,
                "native STAROPT round-trip preserves the active configuration index");
            Check.Near(first.SurfaceGroup.Items[2].Thickness,
                loaded.Configurations[0].SurfaceGroup.Items[2].Thickness, 1e-12,
                "native STAROPT preserves configuration zero thickness");
            Check.Near(20d, loaded.Configurations[1].SurfaceGroup.Items[2].Thickness, 1e-12,
                "native STAROPT preserves configuration one thickness");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    public static void GaussianBeamAnalysisValuesMatchDirectParaxialPropagation()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        const double waist = 0.05d;
        var direct = optic.Paraxial.GaussianBeam(
            surfaceNumber: 2, wavelengthMicrometers: wave.Micrometers,
            embeddedWaist: waist, surfaceOneToWaist: 0d, mSquared: 1d, useX: false);
        var data = new ParaxialGaussianBeamAnalysis(
            optic, new ParaxialGaussianBeamSettings(
                WavelengthNumber: 1, EmbeddedWaist: waist,
                SurfaceOneToWaist: 0d, MSquared: 1d, UseX: false, SelectedSurface: 2)).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"paraxial Gaussian beam analysis succeeds: {data.OutcomeReason}");
        Check.Near(direct.Size, Convert.ToDouble(data.Values["光束半径 (mm)"]), 1e-12,
            "beam analysis radius equals direct Gaussian propagation");
        Check.Near(direct.Waist, Convert.ToDouble(data.Values["束腰半径 (mm)"]), 1e-12,
            "beam analysis waist equals direct Gaussian propagation");
        Check.Near(direct.WaistToSurface, Convert.ToDouble(data.Values["束腰到表面 (mm)"]), 1e-12,
            "beam analysis waist position equals direct Gaussian propagation");
        Check.Near(direct.RayleighRange, Convert.ToDouble(data.Values["瑞利长度 (mm)"]), 1e-12,
            "beam analysis Rayleigh range equals direct Gaussian propagation");
        var table = data.Table;
        Check.True(table is not null, "Gaussian beam analysis returns a surface table");
        Check.Equal(3, table!.Rows.Count,
            "Gaussian beam analysis includes every physical surface after the object");
    }

    public static void DefaultRmsSpotMeritImprovesByOptimizingImageDistance()
    {
        var optic = TestOptics.CreateSinglet();
        var definitions = MeritFunctionCatalog.CreateDefaultRmsSpot(optic);
        Check.True(definitions.Count > 3,
            "default RMS-spot wizard produces a nontrivial operand list");
        var imageThickness = optic.SurfaceGroup.Items[2].Thickness;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable(
            "image distance", () => imageThickness, value =>
            {
                imageThickness = value;
                optic.SurfaceGroup.Items[2].Thickness = value;
                optic.SurfaceGroup.Renumber();
            }, 20d, 120d, stepHint: 2d));
        foreach (var operand in MeritFunctionCatalog.CreateOperands(optic, definitions))
            problem.AddOperand(operand);
        var initial = problem.SumSquared();
        Check.True(initial > 0d && double.IsFinite(initial),
            "defocused default RMS-spot merit is positive and finite");
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 100);
        var final = problem.SumSquared();
        Check.True(result.Success, $"default RMS-spot optimization succeeds: {result.Message}");
        Check.True(final < initial * 0.01d,
            $"default RMS-spot optimization reduces merit substantially: {initial:E3} -> {final:E3}");
        Check.InRange(imageThickness, 20d, 120d,
            "optimized image distance remains within its declared bounds");
        Check.True(imageThickness > 50d,
            "the optimizer moves the image from the defocused 50 mm plane toward focus");
    }

    public static void CardinalPointsAnalysisMatchesParaxialCardinalEstimate()
    {
        var optic = TestOptics.CreateSinglet();
        var cardinal = optic.Paraxial.EstimateCardinalPoints();
        var data = new CardinalPointsDataAnalysis(optic).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"cardinal-points analysis succeeds: {data.OutcomeReason}");
        Check.Near(cardinal.EffectiveFocalLength,
            Convert.ToDouble(data.Values["EffectiveFocalLength"]), 1e-12,
            "cardinal analysis EFL equals paraxial cardinal EFL");
        var positions = data.Values["CardinalPositionsMillimeters"] as double[][];
        Check.True(positions is not null && positions.Length == 6
            && positions.All(row => row.Length == 2),
            "cardinal analysis exposes six object/image position pairs");
        Check.Near(cardinal.FrontFocalPosition - cardinal.FirstReferencePosition,
            positions![1][0], 1e-12,
            "cardinal analysis object focal-plane position is relative to first reference");
        Check.Near(cardinal.BackFocalPosition - cardinal.LastReferencePosition,
            positions[1][1], 1e-12,
            "cardinal analysis image focal-plane position is relative to last reference");
        Check.Near(cardinal.FrontPrincipalPlanePosition - cardinal.FirstReferencePosition,
            positions[2][0], 1e-12, "cardinal analysis object principal plane");
        Check.Near(cardinal.BackNodalPlanePosition - cardinal.LastReferencePosition,
            positions[4][1], 1e-12, "cardinal analysis image nodal plane");
    }

    public static void EveryRegisteredAnalysisCanBeInstantiatedOnAValidOptic()
    {
        var optic = Optic.CreateCookeTriplet();
        var names = optic.Analyses.Names;
        Check.True(names.Count >= 100, "analysis catalog exposes the full registered set");
        Check.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            "registered analysis names are unique case-insensitively");
        foreach (var name in names)
        {
            try
            {
                var analysis = optic.Analyses.Create(name);
                Check.True(!string.IsNullOrWhiteSpace(analysis.Name),
                    $"analysis '{name}' returns an object with a non-empty name");
            }
            catch (Exception error)
            {
                throw new CheckFailedException(
                    $"analysis catalog could not instantiate '{name}': {error.GetType().Name}: {error.Message}");
            }
        }
    }

    public static void RealLensToleranceMonteCarloTrialIsUndone()
    {
        var optic = TestOptics.CreateSinglet();
        var originalRadius = optic.SurfaceGroup.Items[2].Radius;
        var originalEfl = optic.Paraxial.EstimateEffectiveFocalLength();
        var tolerancing = optic.CreateTolerancing();
        tolerancing.AddPerturbation(new DelegatePerturbation(
            "rear radius +1 mm",
            target => target.SurfaceGroup.Items[2].Radius = originalRadius + 1d,
            target => target.SurfaceGroup.Items[2].Radius = originalRadius));
        tolerancing.AddOperand(new Operand(
            "perturbed effective focal length", 0d, 1d,
            () => optic.Paraxial.EstimateEffectiveFocalLength()));
        var probe = TestOptics.CreateSinglet();
        probe.SurfaceGroup.Items[2].Radius = originalRadius + 1d;
        var expectedEfl = probe.Paraxial.EstimateEffectiveFocalLength();
        var trials = new MonteCarlo(optic, tolerancing).RunDetailed(2, seed: 5);
        Check.Equal(2, trials.Count, "Monte Carlo runs both requested real-lens tolerance trials");
        foreach (var trial in trials)
        {
            Check.Near(expectedEfl, Math.Sqrt(trial.Merit), 1e-11,
                "real-lens tolerance merit equals the perturbed EFL residual");
            Check.Near(expectedEfl, Math.Sqrt(trial.CompensatedMerit), 1e-11,
                "real-lens uncompensated candidate merit equals the same residual");
        }
        Check.Near(originalRadius, optic.SurfaceGroup.Items[2].Radius, 0d,
            "real-lens tolerance trial restores the perturbed surface radius");
        Check.Near(originalEfl, optic.Paraxial.EstimateEffectiveFocalLength(), 1e-12,
            "real-lens tolerance trial restores the original effective focal length");
    }

    public static void FirstOrderAnalysisPopulatesFNumberPupilAndPowerConsistently()
    {
        var optic = TestOptics.CreateSinglet();
        var data = new FirstOrderAnalysis(optic).GenerateData();
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"first-order analysis succeeds: {data.OutcomeReason}");
        Check.Equal("Finite", data.Values["EffectiveFocalLengthStatus"],
            "finite-power singlet reports finite EFL status");
        Check.True(Convert.ToBoolean(data.Values["CardinalParametersApplicable"]),
            "finite singlet has applicable cardinal parameters");
        Check.Near(optic.Paraxial.EstimateEffectiveFocalLength(),
            Convert.ToDouble(data.Values["EffectiveFocalLength"]), 1e-12,
            "first-order EFL equals paraxial EFL");
        Check.Near(optic.Paraxial.EstimateFNumber(),
            Convert.ToDouble(data.Values["FNumber"]), 1e-12,
            "first-order F-number equals paraxial F-number");
        Check.Near(optic.Paraxial.EstimateOpticalPower(),
            Convert.ToDouble(data.Values["OpticalPowerInverseMillimeters"]), 1e-12,
            "first-order reciprocal focal length equals paraxial optical power");
    }

    public static void GaussianBeamThroughThinLensMatchesAbcdPropagation()
    {
        var optic = new Optic("independent Gaussian thin lens");
        optic.Fields.Add(new FieldPoint { Label = "On axis", Weight = 1 });
        optic.Wavelengths.Add(new Wavelength
        {
            Label = "d", Nanometers = 550d, Weight = 1, IsPrimary = true
        });
        optic.SurfaceGroup.ImportLegacySurfaces(new[]
        {
            new OpticalSurface { Label = "Object", Thickness = double.PositiveInfinity, Material = "Air", SemiDiameter = 10d },
            new OpticalSurface { Label = "Thin lens", Thickness = 50d, Material = "Air", SemiDiameter = 10d },
            new OpticalSurface { Label = "Image", Thickness = 0d, Material = "Air", SemiDiameter = 10d }
        });
        optic.SurfaceGroup.Items[1].InteractionModel = new ThinLensInteractionModel(50d);
        const double waist = 0.05d;
        var wavelengthMillimeters = optic.Wavelengths[0].Micrometers / 1000d;
        var inputRayleigh = Math.PI * waist * waist / wavelengthMillimeters;
        // Matrix product of an ideal thin lens (f=50 mm) and a 50 mm air gap:
        // [[1,50],[0,1]] * [[1,0],[-1/50,1]].
        var a = 0d;
        var b = 50d;
        var c = -1d / 50d;
        var d = 1d;
        var qIn = new Complex(0d, inputRayleigh);
        var qOut = (a * qIn + b) / (c * qIn + d);
        var expectedWaist = Math.Sqrt(wavelengthMillimeters * qOut.Imaginary / Math.PI);
        var expectedSize = expectedWaist * qOut.Magnitude / qOut.Imaginary;
        var beam = optic.Paraxial.GaussianBeam(
            surfaceNumber: 2, wavelengthMicrometers: optic.Wavelengths[0].Micrometers,
            embeddedWaist: waist, surfaceOneToWaist: 0d);
        Check.Near(qOut.Real, beam.WaistToSurface, 1e-10,
            "Gaussian waist position through thin lens follows complex q propagation");
        Check.Near(qOut.Imaginary, beam.RayleighRange, 1e-10,
            "Gaussian Rayleigh range through thin lens follows complex q propagation");
        Check.Near(expectedWaist, beam.Waist, 1e-10,
            "Gaussian output waist through thin lens follows complex q propagation");
        Check.Near(expectedSize, beam.Size, 1e-10,
            "Gaussian size at image plane through thin lens follows complex q propagation");
    }

    public static void ImageSimulationNoneAberrationPreservesUniformSourceField()
    {
        var optic = Optic.CreateCookeTriplet();
        var sourceValues = new double[3, 16, 16];
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
            sourceValues[channel, y, x] = 0.2d + 0.1d * channel;
        var source = new RgbImage(sourceValues);
        var result = ImageSimulationEngine.Simulate(optic, source, new ImageSimulationConfig
        {
            Padding = 0, OutputWidth = 16, OutputHeight = 16,
            PsfSize = 1, NumRays = 2,
            PsfGridRows = 1, PsfGridColumns = 1, Components = 1,
            PixelSizeMillimeters = 0.01d, FieldHeight = 1d,
            AberrationMode = "None", UseRelativeIllumination = false,
            DistortionGridSize = 5, DistortionPolynomialDegree = 1
        });
        Check.Equal(16, result.Simulated.Width, "none-aberration simulation preserves active width");
        Check.Equal(16, result.Simulated.Height, "none-aberration simulation preserves active height");
        Check.Equal(3, result.Simulated.Channels, "none-aberration simulation preserves source channels");
        Check.True(result.Simulated.Values.Cast<double>().All(value =>
            double.IsFinite(value) && value >= 0d), "simulation output is finite and non-negative");
        Check.True(result.MeanAbsoluteChange >= 0d && result.MaximumValue >= 0d,
            "simulation reports non-negative image statistics");
        for (var channel = 0; channel < 3; channel++)
            Check.Near(0.2d + 0.1d * channel, result.Simulated[channel, 8, 8], 2e-2,
                $"none-aberration simulation approximately preserves uniform channel {channel}");
        Check.Throws<ArgumentException>(
            () => ImageSimulationEngine.Simulate(optic, source, new ImageSimulationConfig
            {
                Padding = 0, OutputWidth = 16, OutputHeight = 16,
                WavelengthsMicrometers = Array.Empty<double>(),
                PsfSize = 1, NumRays = 2, PsfGridRows = 1, PsfGridColumns = 1,
                Components = 1, PixelSizeMillimeters = 0.01d, FieldHeight = 1d,
                AberrationMode = "None", UseRelativeIllumination = false
            }),
            "image simulation rejects an empty wavelength list");
    }

    public static void MtfToleranceMetricDirectionsSatisfyWeightedAverage()
    {
        var optic = Optic.CreateCookeTriplet();
        var average = new MtfToleranceMetric(
            optic, MtfMetricKind.Fourier, ToleranceMtfDirection.Average, 30d, sampling: 1, wave: 0);
        var tangential = new MtfToleranceMetric(
            optic, MtfMetricKind.Fourier, ToleranceMtfDirection.Tangential, 30d, sampling: 1, wave: 0);
        var sagittal = new MtfToleranceMetric(
            optic, MtfMetricKind.Fourier, ToleranceMtfDirection.Sagittal, 30d, sampling: 1, wave: 0);
        var averageFields = average.EvaluateFields();
        var tangentialFields = tangential.EvaluateFields();
        var sagittalFields = sagittal.EvaluateFields();
        Check.Equal(optic.Fields.Count, averageFields.Count,
            "MTF tolerance metric returns one value per defined field");
        var weighted = 0d;
        var weightSum = 0d;
        for (var i = 0; i < averageFields.Count; i++)
        {
            Check.Equal(i + 1, averageFields[i].FieldNumber,
                "MTF tolerance metric field numbering is one-based");
            Check.InRange(averageFields[i].Value, 0d, 1d, "average MTF tolerance value is a modulation");
            Check.Near((tangentialFields[i].Value + sagittalFields[i].Value) / 2d,
                averageFields[i].Value, 1e-12,
                "average MTF tolerance direction is the arithmetic mean of T and S");
            weighted += averageFields[i].Value * optic.Fields[i].Weight;
            weightSum += optic.Fields[i].Weight;
        }
        Check.Near(weighted / weightSum, average.Evaluate(), 1e-12,
            "MTF tolerance overall value is the field-weight average");
    }

    public static void MtfToleranceMetricConfigureRegistersFieldsAndCriterion()
    {
        var optic = Optic.CreateCookeTriplet();
        var tolerancing = optic.CreateTolerancing();
        var metric = new MtfToleranceMetric(
            optic, MtfMetricKind.Fourier, ToleranceMtfDirection.Average, 30d);
        metric.Configure(tolerancing);
        Check.Equal(optic.Fields.Count, tolerancing.Operands.Count,
            "MTF metric configuration registers one operand per positive-weight field");
        Check.True(tolerancing.HigherIsBetter,
            "MTF tolerance criterion is configured as higher-is-better");
        Check.Near(metric.Evaluate(), tolerancing.Evaluate().Criterion, 1e-12,
            "configured tolerance criterion evaluator equals the metric aggregate MTF");
    }

    public static void CameraSensorFieldConfigurationSetsParaxialImageHeight()
    {
        var optic = TestOptics.CreateSinglet();
        CameraImageOptics.ConfigureSensorField(optic, sensorHeight: 480, pixelPitchMicrometers: 5.86d);
        Check.Equal(FieldDefinitionKind.ParaxialImageHeight, optic.FieldDefinition,
            "camera sensor field setup selects paraxial image-height mode");
        Check.Equal(1, optic.Fields.Count, "camera sensor field setup creates one centered field");
        Check.Near(480d * 5.86d * 0.001d / 2d, optic.Fields[0].Y, 1e-15,
            "sensor field half-height equals sensorHeight*pixelPitch/2 in millimetres");
        Check.Near(0d, optic.Fields[0].X, 0d, "sensor field is centered in X");
    }

    public static void PolynomialDispersionMaterialMatchesPowerSeries()
    {
        var coefficients = new[] { 2.1d, 0.02d, -2d, 0.0004d, -4d };
        var material = new PolynomialDispersionMaterial("polynomial test", coefficients);
        const double wavelengthNanometers = 600d;
        var micrometers = wavelengthNanometers / 1000d;
        var nSquared = 2.1d + 0.02d * Math.Pow(micrometers, -2d)
            + 0.0004d * Math.Pow(micrometers, -4d);
        Check.Near(Math.Sqrt(nSquared), material.RefractiveIndex(wavelengthNanometers), 1e-14,
            "polynomial dispersion evaluates n = sqrt(a0 + a1*lambda^p1 + ...)");
        Check.Throws<ArgumentException>(
            () => new PolynomialDispersionMaterial("bad", new[] { 1d, 2d }),
            "polynomial dispersion rejects an even coefficient array lacking an exponent");
        Check.True(!ReferenceEquals(material, material.Clone()),
            "polynomial dispersion clone returns a new material object");
    }

    public static void AbbeMaterialUsesDeclaredNormalizedDispersionSlope()
    {
        var material = new AbbeMaterial("abbe test", 1.5168d, 64.17d);
        const double dWavelength = 587.6d;
        const double fWavelength = 486.1d;
        Check.Near(1.5168d, material.RefractiveIndex(dWavelength), 0d,
            "Abbe material returns Nd at the d-line");
        var dispersion = (1.5168d - 1d) / 64.17d;
        var expectedF = 1.5168d - dispersion * ((fWavelength - dWavelength) / (656.3d - 486.1d));
        Check.Near(expectedF, material.RefractiveIndex(fWavelength), 1e-15,
            "Abbe material uses Nd, Vd and the F/d/C wavelength interval formula");
        Check.True(material.RefractiveIndex(fWavelength) > material.RefractiveIndex(656.3d),
            "Abbe material has higher index at F than at C");
        Check.Near(0d, material.ExtinctionCoefficient(dWavelength), 0d,
            "Abbe material is transparent");
    }

    public static void MaterialRegistryBk7AliasResolvesToCatalogGlassIdentity()
    {
        var registry = new MaterialRegistry();
        var canonical = registry.Resolve("N-BK7");
        var alias = registry.Resolve("BK7");
        var wavelength = TestOptics.DLineNanometers;
        Check.Near(canonical.RefractiveIndex(wavelength), alias.RefractiveIndex(wavelength), 1e-14,
            "BK7 compatibility alias resolves to the same N-BK7 catalog dispersion");
        Check.Near(canonical.ExtinctionCoefficient(wavelength), alias.ExtinctionCoefficient(wavelength), 1e-15,
            "BK7 alias has the same extinction as N-BK7");
    }

    public static void CameraImageOpticsResizeLinearPreservesConstantAndLinearizesSource()
    {
        var values = new double[3, 2, 2];
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 2; y++)
        for (var x = 0; x < 2; x++)
            values[channel, y, x] = 0.21404114d;
        var resized = CameraImageOptics.ResizeLinear(new RgbImage(values), 4, 4);
        Check.Equal(4, resized.Width, "camera linear resize output width");
        Check.Equal(4, resized.Height, "camera linear resize output height");
        var expected = CameraSensorPipeline.SrgbToLinear(0.21404114d);
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
            Check.Near(expected, resized[channel, y, x], 1e-12,
                $"constant sRGB source becomes constant linear output at c={channel}, y={y}, x={x}");
        var same = CameraImageOptics.ResizeLinear(new RgbImage(values), 2, 2);
        Check.Near(expected, same[0, 1, 1], 1e-12,
            "same-size camera resize still converts sRGB to linear");
    }

    public static void CameraSrgbToLinearMatchesTransferBoundaryAndMonotonicity()
    {
        Check.Near(0d, CameraSensorPipeline.SrgbToLinear(0d), 0d,
            "sRGB zero maps to linear zero");
        const double boundary = 0.04045d;
        Check.Near(boundary / 12.92d, CameraSensorPipeline.SrgbToLinear(boundary), 1e-15,
            "sRGB linear segment is v/12.92 at its boundary");
        Check.Near(1d, CameraSensorPipeline.SrgbToLinear(1d), 1e-15,
            "sRGB white maps to linear one");
        var previous = -1d;
        for (var i = 0; i <= 100; i++)
        {
            var value = CameraSensorPipeline.SrgbToLinear(i / 100d);
            Check.True(value >= previous && double.IsFinite(value),
                "sRGB transfer function is finite and non-decreasing");
            previous = value;
        }
    }

    public static void MalformedOpticJsonStoreDocumentIsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-malformed-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ this is not a valid optics snapshot");
            Check.Throws<JsonException>(
                () => OpticJsonStore.LoadAsync(path).GetAwaiter().GetResult(),
                "OpticJsonStore rejects malformed JSON rather than returning a blank optic");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static Optic FocusedSinglet()
    {
        var optic = TestOptics.CreateSinglet();
        var matrix = optic.Paraxial.GetTransferMatrix(
            1, 2, TestOptics.DLineNanometers);
        optic.SurfaceGroup.Items[2].Thickness = -matrix.A / matrix.C;
        optic.SurfaceGroup.Items[2].IsStop = true;
        optic.SurfaceGroup.Renumber();
        return optic;
    }
}
