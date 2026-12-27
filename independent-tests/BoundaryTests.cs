using System.Numerics;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Analysis.Imaging;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

namespace IndependentAcceptance;

internal static class BoundaryTests
{
    public static void CoatingAndFresnelRejectNonPhysicalInputs()
    {
        var air = new ConstantIndexMaterial("air", 1d);
        var glass = new ConstantIndexMaterial("glass", 1.5d);
        var film = new ConstantIndexMaterial("film", 1.38d);
        Check.Throws<ArgumentException>(
            () => _ = new CoherentThinFilmSolver(air, glass,
                new[] { new CoherentFilm(film, -1d) }),
            "negative thin-film thickness is rejected by the solver");
        var solver = new CoherentThinFilmSolver(air, glass,
            new[] { new CoherentFilm(film, 90d) });
        Check.Throws<ArgumentException>(
            () => solver.Evaluate(0d, 0d, ThinFilmPolarization.Unpolarized),
            "zero wavelength is rejected by thin-film evaluation");
        Check.Throws<ArgumentException>(
            () => solver.Evaluate(550d, 90d, ThinFilmPolarization.Unpolarized),
            "90-degree incidence is outside the thin-film solver domain");
        Check.Throws<ArgumentException>(
            () => solver.EvaluateAmplitude(550d, 0d, ThinFilmPolarization.Unpolarized),
            "a single amplitude cannot represent unpolarized coherent light");
        Check.Throws<ArgumentOutOfRangeException>(
            () => FresnelPower.Evaluate(1d, 1.5d, 0d),
            "Fresnel evaluation rejects an invalid zero incident cosine");
        Check.Throws<ArgumentOutOfRangeException>(
            () => FresnelPower.Evaluate(1d, 1.5d, 1.01d),
            "Fresnel evaluation rejects an incident cosine above one");
        Check.Throws<ArgumentOutOfRangeException>(
            () => FresnelPower.Evaluate(-1d, 1.5d, 0.5d),
            "Fresnel evaluation rejects a non-positive refractive index");
    }

    public static void LensScalerRejectsInvalidFactorsAndLeavesSourceUnchanged()
    {
        var source = TestOptics.CreateSinglet();
        foreach (var factor in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
            Check.Throws<ArgumentOutOfRangeException>(
                () => LensScaler.Scale(source, factor, 1, 3),
                $"LensScaler rejects invalid scale factor {factor:R}");
        Check.Throws<ArgumentException>(
            () => LensScaler.Scale(source, 2d, 3, 1),
            "LensScaler rejects reversed surface bounds");
        Check.Throws<ArgumentException>(
            () => LensScaler.Scale(source, 2d, -1, 3),
            "LensScaler rejects a missing first surface");
        var same = LensScaler.Scale(source, 1d, 1, 3);
        Check.True(!ReferenceEquals(source, same),
            "even factor one returns an independent clone");
        Check.Near(source.Paraxial.EstimateEffectiveFocalLength(),
            same.Paraxial.EstimateEffectiveFocalLength(), 1e-12,
            "factor-one scaling preserves effective focal length");
        same.SurfaceGroup.Items[1].Radius = 123d;
        Check.Near(TestOptics.FrontRadius, source.SurfaceGroup.Items[1].Radius, 0d,
            "factor-one scaled clone does not alias the original surface state");
    }

    public static void FftPsfRejectsInvalidGridAndImageSpacing()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 0, 64),
            "FFT PSF rejects a zero pupil sampling");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 32, 48),
            "FFT PSF rejects a non-power-of-two grid size");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 32, 16),
            "FFT PSF rejects an image grid smaller than the pupil grid");
        Check.Throws<ArgumentOutOfRangeException>(
            () => DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 32, 64, imageDelta: -1d),
            "non-native FFT PSF rejects negative image spacing");
    }

    public static void RayGeneratorEnforcesNormalizedPupilAndFieldBoundaries()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        Check.Throws<ArgumentOutOfRangeException>(
            () => optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
                0d, 0d, 0.9d, 0.9d, wave.Micrometers),
            "normalized pupil excludes (0.9,0.9) unless outside-unit sampling is explicitly allowed");
        var outside = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
            0d, 0d, 0.9d, 0.9d, wave.Micrometers, allowOutsideUnitPupil: true);
        Check.Equal(1, outside.Rays.Count,
            "explicit allowOutsideUnitPupil accepts a square-corner coordinate outside the unit circle");
        Check.Throws<ArgumentOutOfRangeException>(
            () => optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
                1.01d, 0d, 0d, 0d, wave.Micrometers),
            "normalized field coordinate above one is rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
                0d, 0d, 1.1d, 0d, wave.Micrometers, allowOutsideUnitPupil: true),
            "allowOutsideUnitPupil does not extend a coordinate beyond the normalized square");
        Check.True(optic.SequentialRayTracer.TraceGenericSurfaceSample(
                0d, 0d, 0d, 0d, wave.Micrometers, -1) is null,
            "negative surface trace index returns null instead of throwing");
        Check.True(optic.SequentialRayTracer.TraceGenericSurfaceSample(
                0d, 0d, 0d, 0d, wave.Micrometers, optic.SurfaceGroup.Items.Count) is null,
            "surface trace index equal to the count returns null");
    }

    public static void EmptyFieldAndWavelengthSystemsReturnUnavailableEnergy()
    {
        var noFields = TestOptics.CreateSinglet();
        noFields.Fields.Clear();
        var noFieldData = new DiffractionEncircledEnergyAnalysis(
            noFields, 32, 64, 81, 1, 1, "encircled", "centroid", 60d).GenerateData();
        Check.Equal(AnalysisOutcome.Unavailable, noFieldData.Outcome,
            "energy analysis with no defined fields returns Unavailable");
        Check.Equal(0, noFieldData.PlotSeries.Count,
            "empty-field energy analysis does not fabricate a curve");

        var noWavelengths = TestOptics.CreateSinglet();
        noWavelengths.Wavelengths.Clear();
        var noWavelengthData = new DiffractionEncircledEnergyAnalysis(
            noWavelengths, 32, 64, 81, 1, 1, "encircled", "centroid", 60d).GenerateData();
        Check.Equal(AnalysisOutcome.Unavailable, noWavelengthData.Outcome,
            "energy analysis with no defined wavelengths returns Unavailable");
        Check.Equal(0, noWavelengthData.PlotSeries.Count,
            "empty-wavelength energy analysis does not fabricate a curve");
    }

    public static void ZernikeRejectsEmptyOrInvalidBasisRequests()
    {
        Check.Throws<InvalidOperationException>(
            () => ZernikeFitEngine.FitStandard(
                Array.Empty<WavefrontSample>(), 15, requireFullRank: true),
            "undefined full-rank Zernike fit is rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ZernikeFitEngine.FitStandard(
                Array.Empty<WavefrontSample>(), 0, requireFullRank: false),
            "zero requested standard Zernike terms are rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ZernikeFitEngine.FitAnnular(
                Array.Empty<WavefrontSample>(), 15, 0.96d, requireFullRank: false),
            "annular Zernike obscuration above 0.95 is rejected");
    }

    public static void PolarizationValidationRejectsInvalidJonesState()
    {
        Check.Throws<ArgumentException>(
            () => new SystemPolarization(Unpolarized: false, Jx: 0d, Jy: 0d).Validate(),
            "zero Jones components are rejected when polarization is enabled");
        Check.Throws<ArgumentException>(
            () => new SystemPolarization(Unpolarized: false, Jx: -1d, Jy: 1d).Validate(),
            "negative Jones magnitude is rejected");
        Check.Throws<ArgumentException>(
            () => new SystemPolarization(Unpolarized: false, Jx: double.NaN, Jy: 1d).Validate(),
            "non-finite Jones magnitude is rejected");
        new SystemPolarization().Validate();
        var circular = new SystemPolarization(Unpolarized: false, Jx: 1d, Jy: 1d,
            XPhaseDegrees: 0d, YPhaseDegrees: 90d);
        circular.Validate();
        Check.Equal(1d, circular.Jx, "valid circular polarization retains its X magnitude");
    }

    public static void OptimizationAndToleranceBudgetsRejectOutOfRangeBoundaries()
    {
        Check.Throws<ArgumentOutOfRangeException>(
            () => OptimizationLimits.RequireIterationCount(-1),
            "negative iteration count is rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => OptimizationLimits.RequireIterationCount(1001),
            "iteration count above the shared maximum is rejected");
        Check.Throws<ArgumentException>(
            () => OptimizerCatalog.Create("No Such Optimizer"),
            "unknown optimizer name is rejected with ArgumentException");
        Check.Throws<ArgumentOutOfRangeException>(
            () => new DelegateVariable("invalid bounds", () => 0d, _ => { }, 1d, -1d),
            "optimization variable lower bound above upper bound is rejected");

        var optic = TestOptics.CreateSinglet();
        var tolerancing = optic.CreateTolerancing();
        var monteCarlo = new MonteCarlo(optic, tolerancing);
        Check.Throws<ArgumentOutOfRangeException>(
            () => monteCarlo.RunDetailed(-1),
            "negative Monte Carlo trial count is rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => monteCarlo.RunDetailed(1, seed: 0, compensationIterations: 501),
            "Monte Carlo compensation iterations above 500 are rejected");
        Check.Throws<ArgumentOutOfRangeException>(
            () => monteCarlo.RunDetailed(10001),
            "Monte Carlo trial count above 10000 is rejected");
    }

    public static void SnapshotValidatorRejectsMalformedDocuments()
    {
        var snapshot = TestOptics.CreateSinglet().ToSnapshot();
        Check.Throws<InvalidDataException>(
            () => OpticSnapshotValidator.Validate(snapshot with { SchemaVersion = 0 }),
            "snapshot validates the supported schema-version range");
        Check.Throws<InvalidDataException>(
            () => OpticSnapshotValidator.Validate(snapshot with { Fields = [] }),
            "snapshot requires at least one field");
        Check.Throws<InvalidDataException>(
            () => OpticSnapshotValidator.Validate(snapshot with { Name = null! }),
            "snapshot rejects a null document name");
        Check.Throws<InvalidDataException>(
            () => Optic.FromSnapshot(snapshot with { SchemaVersion = 999 }),
            "Optic.FromSnapshot validates before materializing");
    }

    public static void TotalInternalReflectionAndSnellBoundaryUseCorrectDirections()
    {
        var model = new RefractiveReflectiveInteractionModel();
        var plane = new PlaneGeometry();
        const double angle = 60d * Math.PI / 180d;
        var incoming = new Vector3D(Math.Sin(angle), 0d, Math.Cos(angle));
        var tirContext = new SurfaceInteractionContext(
            new Vector3D(0, 0, 1), 1.5d, 1d, 550d, IsReflective: false,
            Geometry: plane, IncidentDirection: incoming, IncidenceCosineSquared: 0.25d);
        var tir = model.Interact(
            new RealRay(new Vector3D(0, 0, 0), incoming, 550d), tirContext);
        Check.Equal(RayInteractionKind.TotalInternalReflection, tir.Kind,
            "incidence above the critical angle is reported as total internal reflection");
        var reflected = new Vector3D(Math.Sin(angle), 0d, -Math.Cos(angle));
        Check.Near(0d, (tir.Ray.Direction - reflected).Length, 1e-13,
            "total internal reflection reverses the normal component and preserves tangential direction");

        const double below = 20d * Math.PI / 180d;
        var incomingBelow = new Vector3D(Math.Sin(below), 0d, Math.Cos(below));
        var transmittedContext = new SurfaceInteractionContext(
            new Vector3D(0, 0, 1), 1.5d, 1d, 550d, IsReflective: false,
            Geometry: plane, IncidentDirection: incomingBelow,
            IncidenceCosineSquared: Math.Cos(below) * Math.Cos(below));
        var transmitted = model.Interact(
            new RealRay(new Vector3D(0, 0, 0), incomingBelow, 550d), transmittedContext);
        Check.Equal(RayInteractionKind.Transmitted, transmitted.Kind,
            "incidence below the critical angle transmits");
        var sinOut = 1.5d * Math.Sin(below);
        Check.Near(sinOut, transmitted.Ray.Direction.X, 1e-13,
            "Snell tangential component equals n1/n2 times incident sine");
        Check.Near(Math.Sqrt(1d - sinOut * sinOut), transmitted.Ray.Direction.Z, 1e-13,
            "transmitted forward cosine follows the Snell identity");
        Check.Near(1d, transmitted.Ray.Direction.Length, 1e-13,
            "transmitted direction remains unit length");
    }

    public static void RaySphereIntersectionReportsNoHitOutsideItsDomain()
    {
        var sphere = new StandardGeometry(100d, 0d);
        var miss = sphere.DistanceToIntersection(
            new Vector3D(0, 0, -20d), new Vector3D(0, 0, -1d));
        Check.True(!miss.IsHit, "ray directed away from the sphere has no intersection");
        Check.Equal(IntersectionStatus.NoRoot, miss.Status,
            "sphere reports the explicit NoRoot status for a forward-ray miss");
        Check.True(!miss.IsHit, "NoRoot status is not mistaken for a hit");
    }

    public static void WavefrontStatisticsRejectMismatchedAndInvalidSamples()
    {
        var sample = new WavefrontSample(0.2d, 0.3d, 0d, 0d, 0d, 0.25d, 1d);
        var pupil = new PupilSample(0.2d, 0.3d, 1d);
        Check.Throws<ArgumentException>(
            () => WavefrontStatistics.Measure(
                new[] { sample }, Array.Empty<PupilSample>(), WavefrontReferenceKind.Centroid),
            "wavefront statistics reject mismatched sample and pupil counts");
        Check.Throws<InvalidOperationException>(
            () => WavefrontStatistics.Measure(
                new[] { sample }, new[] { new PupilSample(0.2d, 0.3d, -1d) },
                WavefrontReferenceKind.Centroid),
            "wavefront statistics reject a negative pupil weight");
        Check.Throws<InvalidOperationException>(
            () => WavefrontStatistics.Measure(
                new[] { sample with { OpdWaves = double.NaN } }, new[] { pupil },
                WavefrontReferenceKind.Centroid),
            "wavefront statistics reject a non-finite non-zero-weight OPD");
        Check.Throws<AnalysisDataUnavailableException>(
            () => WavefrontStatistics.Measure(
                new[] { sample with { Intensity = 0d } }, new[] { pupil },
                WavefrontReferenceKind.Centroid),
            "wavefront statistics report Unavailable when no sample is valid");
    }

    public static void NativeProjectContainerRejectsTruncatedData()
    {
        Check.Throws<InvalidDataException>(
            () => StarOptProjectStore.Deserialize(new byte[10]),
            "STAROPT deserializer rejects a buffer shorter than its header");
        Check.Throws<InvalidDataException>(
            () => StarOptProjectStore.Deserialize(new byte[64]),
            "STAROPT deserializer rejects a header with invalid magic and payload lengths");
    }

    public static void MultiConfigurationRejectsInvalidOperandRowsAndIndices()
    {
        var multi = new MultiConfiguration(TestOptics.CreateSinglet());
        multi.AddConfiguration();
        multi.ReplaceOperandRows(new[]
        {
            new MultiConfigurationOperand(MultiConfigurationOperandKind.Thickness, 2)
        });
        Check.Throws<ArgumentOutOfRangeException>(
            () => multi.SetOperandValue(2, 0, 5d),
            "operand rows are one-based and reject row index two when only one exists");
        Check.Throws<ArgumentOutOfRangeException>(
            () => multi.SetOperandValue(1, 2, 5d),
            "operand value rejects configuration index equal to the configuration count");
        Check.Throws<ArgumentOutOfRangeException>(
            () => multi.SetOperandValue(1, 0, double.NaN),
            "operand value rejects NaN");
        Check.Throws<ArgumentOutOfRangeException>(
            () => multi.AddConfiguration(-1),
            "adding a configuration rejects a negative source index");
        var surfaceRow = new MultiConfiguration(TestOptics.CreateSinglet());
        surfaceRow.ReplaceOperandRows(new[]
        {
            new MultiConfigurationOperand(MultiConfigurationOperandKind.SemiDiameter, 2)
        });
        Check.Throws<ArgumentOutOfRangeException>(
            () => surfaceRow.SetOperandValue(1, 0, -1d),
            "semi-diameter operand rows reject negative values");
    }

    public static void CameraPipelineRejectsInvalidImagesAndDimensions()
    {
        var sensor = new CameraSensorSettings(
            ExposureMilliseconds: 1d, PixelPitchMicrometers: 3d, NoiseEnabled: false);
        var isp = new CameraIspSettings(Enabled: false);
        var negative = new double[3, 4, 4];
        negative[0, 0, 0] = -1d;
        Check.Throws<ArgumentException>(
            () => CameraSensorPipeline.Simulate(new RgbImage(negative), sensor, isp),
            "camera sensor pipeline rejects negative linear optical intensity");
        var nan = new double[3, 4, 4];
        nan[1, 2, 3] = double.NaN;
        Check.Throws<ArgumentException>(
            () => CameraSensorPipeline.Simulate(new RgbImage(nan), sensor, isp),
            "camera sensor pipeline rejects NaN linear optical intensity");
        Check.Throws<ArgumentException>(
            () => CameraSensorPipeline.SimulatePhotoElectrons(
                new double[15], 4, 4, sensor, isp),
            "camera pipeline rejects a photocharge array whose length does not match dimensions");
        Check.Throws<ArgumentException>(
            () => CameraSensorPipeline.SimulatePhotoElectrons(
                new double[16], 3, 4, sensor, isp),
            "camera pipeline rejects a width below the laboratory minimum");
        Check.Throws<ArgumentException>(
            () => CameraSensorPipeline.SimulatePhotoElectrons(
                new double[] { -1d }.Concat(new double[15]).ToArray(), 4, 4, sensor, isp),
            "camera pipeline rejects negative expected photocharge");
    }

    public static void ApertureSamplerRejectsZeroAndOversizeCounts()
    {
        Check.Throws<ArgumentOutOfRangeException>(
            () => ApertureSampler.GenerateSeededUniformDisk(0, 1UL),
            "seeded uniform disk sampling rejects zero samples");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ApertureSampler.GenerateSeededUniformDisk(1_000_001, 1UL),
            "seeded uniform disk sampling rejects more than the shared maximum sample count");
        Check.Throws<ArgumentOutOfRangeException>(
            () => ApertureSampler.GenerateRectangularArray(1025),
            "rectangular pupil sampling rejects an axis above 1024 samples");
    }

    public static void FloatByStopSizeApertureUsesPhysicalStopSemiDiameter()
    {
        var optic = TestOptics.CreateSinglet();
        optic.Aperture.Kind = ApertureKind.FloatByStopSize;
        Check.Throws<InvalidOperationException>(
            () => optic.Paraxial.EstimateEntrancePupilDiameter(),
            "float-by-stop-size aperture requires an explicit aperture stop");
        var stop = optic.SurfaceGroup.Items[1];
        stop.IsStop = true;
        stop.SemiDiameter = 3.5d;
        Check.Near(7d, optic.Paraxial.EstimateEntrancePupilDiameter(), 1e-12,
            "float-by-stop-size derives EPD from the stop semi-diameter and pupil magnification");
    }

    public static void ProjectArchiveInspectRejectsNonArchiveBytes()
    {
        using var stream = new MemoryStream(new byte[64]);
        Check.Throws<InvalidDataException>(
            () => ProjectArchiveStore.Inspect(stream),
            "project archive inspection rejects an invalid zip/archive stream");
    }
}
