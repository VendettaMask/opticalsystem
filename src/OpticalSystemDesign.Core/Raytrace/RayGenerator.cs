using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Raytrace;

public sealed class RayGenerationSettings
{
    public int SamplesPerField { get; set; } = 9;

    public PupilSampling Sampling { get; set; } = PupilSampling.Hexapolar;
}

public sealed partial class RayGenerator
{
    private readonly Optic _optic;
    // Isolated extended-source analyses may span a larger field than the prescription rows.
    internal double? ExtendedSourceFieldRadius { get; set; }
    private const double NormalizedCoordinateTolerance = 1e-12;
    private sealed record FieldRayContext(
        double NormalizedFieldX,
        double NormalizedFieldY,
        PupilVignetting Vignetting,
        Vector3D EntrancePupilGlobalCenter,
        Vector3D BaseOrigin,
        bool TranslateOriginWithPupil)
    {
        // One immutable field/wavelength evaluation only; never retained by the
        // generator or shared across optic revisions or analysis snapshots.
        public Lazy<InfiniteChiefSolution>? InfiniteChief { get; init; }
        public SequentialRayTracer.SurfaceProbe? StopProbe { get; init; }
        public Lazy<FiniteChiefSolution>? FiniteChief { get; init; }
    }
    private sealed record InfiniteChiefSolution(bool Success, Vector3D Origin, double Residual);
    private sealed record FiniteChiefSolution(bool Success, Vector3D Direction, double Residual);

    public RayGenerator(Optic optic)
    {
        _optic = optic;
    }

    public RayGenerationSettings Settings { get; } = new();

    public RealRayBundle Generate()
    {
        return GenerateFor(_optic.Fields, _optic.Wavelengths);
    }

    public RealRayBundle GenerateFor(
        FieldPoint field,
        bool applyFieldWeight = true,
        bool applyWavelengthWeight = true)
    {
        return GenerateFor(new[] { field }, _optic.Wavelengths, applyFieldWeight, applyWavelengthWeight);
    }

    public RealRayBundle GenerateFor(
        Wavelength wavelength,
        bool applyFieldWeight = true,
        bool applyWavelengthWeight = true)
    {
        return GenerateFor(_optic.Fields, new[] { wavelength }, applyFieldWeight, applyWavelengthWeight);
    }

    public RealRayBundle GenerateFor(
        IEnumerable<FieldPoint> fields,
        IEnumerable<Wavelength> wavelengths,
        bool applyFieldWeight = true,
        bool applyWavelengthWeight = true)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        var apertureRadius = EntrancePupilRadius();
        var samples = ApertureSampler.Generate(Settings.SamplesPerField, Settings.Sampling);
        var rays = new List<RealRay>();

        foreach (var field in fields)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var realImageLaunch = ResolveRealImageLaunch(field.X, field.Y);
            foreach (var wavelength in wavelengths)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                foreach (var sample in samples)
                {
                    ComputationCancellation.ThrowIfCancellationRequested();
                    var rayGeometry = CreateFieldRay(
                        field.X,
                        field.Y,
                        sample.X,
                        sample.Y,
                        apertureRadius,
                        applyVignetting: true,
                        realImageLaunch: realImageLaunch);
                    var fieldWeight = applyFieldWeight ? field.Weight : 1.0;
                    var wavelengthWeight = applyWavelengthWeight ? wavelength.Weight : 1.0;

                    var apodization = ApodizationIntensity(sample.X, sample.Y, apertureRadius);
                    rays.Add(new RealRay(
                        rayGeometry.Origin,
                        rayGeometry.Direction,
                        wavelength.Nanometers,
                        fieldWeight * wavelengthWeight * sample.Weight * apodization));
                }
            }
        }

        return new RealRayBundle(rays);
    }

    public RealRayBundle GenerateNormalized(
        double normalizedFieldX,
        double normalizedFieldY,
        double wavelengthMicrometers,
        int sampleCount,
        string distribution)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        ValidateNormalized(normalizedFieldX, nameof(normalizedFieldX));
        ValidateNormalized(normalizedFieldY, nameof(normalizedFieldY));
        var sampling = ParseSampling(distribution);
        var apertureRadius = EntrancePupilRadius();
        var field = NormalizedFieldToValues(normalizedFieldX, normalizedFieldY);
        var realImageLaunch = ResolveRealImageLaunch(field.X, field.Y);
        var wavelengthNanometers = MicrometersToNanometers(wavelengthMicrometers);
        var rays = ApertureSampler.Generate(sampleCount, sampling)
            .Select(sample => CreateRay(
                field.X,
                field.Y,
                sample.X,
                sample.Y,
                apertureRadius,
                wavelengthNanometers,
                sample.Weight,
                realImageLaunch))
            .ToArray();

        return new RealRayBundle(rays);
    }

    public RealRayBundle GenerateGeneric(
        double normalizedFieldX,
        double normalizedFieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers,
        bool aimAtStop = false,
        (double X, double Y)? resolvedRealImageLaunch = null,
        bool allowOutsideUnitPupil = false)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        ValidateNormalized(normalizedFieldX, nameof(normalizedFieldX));
        ValidateNormalized(normalizedFieldY, nameof(normalizedFieldY));
        var field = NormalizedFieldToValues(normalizedFieldX, normalizedFieldY);
        return GenerateAtPhysicalFieldCore(field.X, field.Y, normalizedPupilX, normalizedPupilY,
            wavelengthMicrometers, aimAtStop, resolvedRealImageLaunch, allowOutsideUnitPupil);
    }

    // Reference derivatives need small physical field perturbations even when
    // the editor contains only the axis. Do not invent field rows or change the
    // public normalized-coordinate contract to obtain those rays.
    internal RealRayBundle GenerateAtPhysicalField(
        double fieldX,
        double fieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers,
        bool aimAtStop = false,
        (double X, double Y)? resolvedRealImageLaunch = null,
        bool allowOutsideUnitPupil = false)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        return GenerateAtPhysicalFieldCore(fieldX, fieldY, normalizedPupilX, normalizedPupilY,
            wavelengthMicrometers, aimAtStop, resolvedRealImageLaunch, allowOutsideUnitPupil);
    }

    private RealRayBundle GenerateAtPhysicalFieldCore(
        double fieldX,
        double fieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers,
        bool aimAtStop,
        (double X, double Y)? resolvedRealImageLaunch,
        bool allowOutsideUnitPupil)
    {
        if (!double.IsFinite(fieldX)) throw new ArgumentOutOfRangeException(nameof(fieldX));
        if (!double.IsFinite(fieldY)) throw new ArgumentOutOfRangeException(nameof(fieldY));
        ValidateNormalized(normalizedPupilX, nameof(normalizedPupilX));
        ValidateNormalized(normalizedPupilY, nameof(normalizedPupilY));
        if (!allowOutsideUnitPupil
            && (normalizedPupilX * normalizedPupilX) + (normalizedPupilY * normalizedPupilY) > 1.0 + NormalizedCoordinateTolerance)
        {
            throw new ArgumentOutOfRangeException(nameof(normalizedPupilX), "Normalized pupil coordinates must lie inside the unit pupil.");
        }

        var apertureRadius = EntrancePupilRadius();
        var realImageLaunch = resolvedRealImageLaunch
            ?? ResolveRealImageLaunch(fieldX, fieldY, aimAtStop);
        var ray = CreateRay(
            fieldX,
            fieldY,
            normalizedPupilX,
            normalizedPupilY,
            apertureRadius,
            MicrometersToNanometers(wavelengthMicrometers),
            intensity: 1.0,
            realImageLaunch,
            aimAtStop);
        return new RealRayBundle(new[] { ray });
    }

    // Evaluation-local preparation for adaptive pupil sampling. The caller must
    // not retain this delegate across an optic mutation. Ray geometry, aiming and
    // apodization still use the same formal generator as a normal ray request.
    internal Func<double, double, RealRay> CreatePupilRaySampler(double normalizedFieldX,
        double normalizedFieldY, double wavelengthMicrometers, bool aimAtStop)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        ValidateNormalized(normalizedFieldX, nameof(normalizedFieldX));
        ValidateNormalized(normalizedFieldY, nameof(normalizedFieldY));
        var field = NormalizedFieldToValues(normalizedFieldX, normalizedFieldY);
        var launch = ResolveRealImageLaunch(field.X, field.Y, aimAtStop);
        var apertureRadius = EntrancePupilRadius();
        var wavelength = MicrometersToNanometers(wavelengthMicrometers);
        var vignetting = ResolveVignetting(normalizedFieldX, normalizedFieldY);
        var context = new FieldRayContext(normalizedFieldX, normalizedFieldY, vignetting,
            EntrancePupilGlobalCenter(), FieldOrigin(field.X, field.Y, 0, 0, apertureRadius, launch),
            ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault()));
        context = PrepareStopContext(context, wavelength, aimAtStop);
        context = PrepareInfiniteContinuation(context, field.X, field.Y, apertureRadius, launch, wavelength, aimAtStop);
        // Paraxial transfer and the vignetting transform are affine in pupil
        // coordinates. Resolve their basis with the existing shared calculation.
        var targets = aimAtStop
            ? ParaxialStopTargets([new(0, 0, 1), new(1, 0, 1), new(0, 1, 1)], vignetting) : null;
        return (x, y) =>
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            ValidateNormalized(x, nameof(x));
            ValidateNormalized(y, nameof(y));
            if (x * x + y * y > 1 + NormalizedCoordinateTolerance)
                throw new ArgumentOutOfRangeException(nameof(x), "Normalized pupil coordinates must lie inside the unit pupil.");
            (double X, double Y)? target = targets is null ? null :
                (targets[0].X + x * (targets[1].X - targets[0].X) + y * (targets[2].X - targets[0].X),
                 targets[0].Y + x * (targets[1].Y - targets[0].Y) + y * (targets[2].Y - targets[0].Y));
            return CreateRay(field.X, field.Y, x, y, apertureRadius, wavelength, 1,
                launch, aimAtStop, target, context).Normalize();
        };
    }

    public RealRayBundle GenerateNormalizedPupilSamples(
        double normalizedFieldX,
        double normalizedFieldY,
        double wavelengthMicrometers,
        IEnumerable<PupilSample> pupilSamples,
        bool aimAtStop = false,
        (double X, double Y)? resolvedRealImageLaunch = null,
        bool applyVignettingFactors = true,
        IReadOnlyList<(double X, double Y)>? stopTargets = null)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        ValidateNormalized(normalizedFieldX, nameof(normalizedFieldX));
        ValidateNormalized(normalizedFieldY, nameof(normalizedFieldY));
        var field = NormalizedFieldToValues(normalizedFieldX, normalizedFieldY);
        var realImageLaunch = resolvedRealImageLaunch
            ?? ResolveRealImageLaunch(field.X, field.Y, aimAtStop);
        var apertureRadius = EntrancePupilRadius();
        var wavelengthNanometers = MicrometersToNanometers(wavelengthMicrometers);
        var samples = pupilSamples.ToArray();
        foreach (var sample in samples)
        {
            ValidateNormalized(sample.X, nameof(sample.X));
            ValidateNormalized(sample.Y, nameof(sample.Y));
            if ((sample.X * sample.X) + (sample.Y * sample.Y) > 1.0 + NormalizedCoordinateTolerance)
            {
                throw new ArgumentOutOfRangeException(nameof(pupilSamples), "Normalized pupil coordinates must lie inside the unit pupil.");
            }
        }

        ComputationCancellation.ThrowIfCancellationRequested();
        // Only the existing exact stop solver's ordinary target convention is
        // cached here. Explicit target maps retain their separate semantics.
        var launchCache = aimAtStop && stopTargets is null
            ? _optic.SequentialRayTracer.PupilLaunchCache(normalizedFieldX, normalizedFieldY,
                wavelengthMicrometers, applyVignettingFactors, realImageLaunch, samples) : null;
        if (launchCache is { } cached && cached.Cache.TryGetPupilLaunch(cached.Key, out var existing)) return existing!;

        var vignetting = applyVignettingFactors
            ? ResolveVignetting(normalizedFieldX, normalizedFieldY)
            : PupilVignetting.Identity;
        var fieldRayContext = new FieldRayContext(
            normalizedFieldX,
            normalizedFieldY,
            vignetting,
            EntrancePupilGlobalCenter(),
            FieldOrigin(field.X, field.Y, 0, 0, apertureRadius, realImageLaunch),
            ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault()));
        fieldRayContext = PrepareStopContext(fieldRayContext, wavelengthNanometers, aimAtStop);
        fieldRayContext = PrepareInfiniteContinuation(fieldRayContext, field.X, field.Y,
            apertureRadius, realImageLaunch, wavelengthNanometers, aimAtStop);
        var resolvedStopTargets = aimAtStop
            ? stopTargets ?? ParaxialStopTargets(
                samples,
                vignetting)
            : null;
        if (resolvedStopTargets is not null && resolvedStopTargets.Count != samples.Length)
        {
            throw new ArgumentException(
                "Stop-target count must match the pupil-sample count.",
                nameof(stopTargets));
        }
        var rays = new RealRay[samples.Length];
        if (aimAtStop && resolvedStopTargets is not null && TryGenerateGpuPupils(samples, resolvedStopTargets,
            wavelengthNanometers, apertureRadius, vignetting, rays,
            index => CreateRay(field.X, field.Y, samples[index].X, samples[index].Y, apertureRadius,
                wavelengthNanometers, samples[index].Weight, realImageLaunch, aimAtStop: false, fieldRayContext: fieldRayContext), GenerateRay))
            return Complete();
        void GenerateRay(int index)
        {
            var sample = samples[index];
            try
            {
                rays[index] = CreateRay(
                    field.X,
                    field.Y,
                    sample.X,
                    sample.Y,
                    apertureRadius,
                    wavelengthNanometers,
                    sample.Weight,
                    realImageLaunch,
                    aimAtStop,
                    resolvedStopTargets?[index],
                    fieldRayContext);
            }
            catch (RayAimingException) when (aimAtStop)
            {
                // A batch can legitimately contain pupil samples that cannot reach
                // the stop. Preserve the sample position but mark it invalid; the
                // consuming analysis decides whether enough valid rays remain.
                rays[index] = CreateRay(
                    field.X,
                    field.Y,
                    sample.X,
                    sample.Y,
                    apertureRadius,
                    wavelengthNanometers,
                    intensity: 0,
                    realImageLaunch,
                    aimAtStop: false,
                    fieldRayContext: fieldRayContext);
            }
        }

        if (samples.Length >= 64)
        {
            Parallel.For(
                0,
                samples.Length,
                new ParallelOptions { CancellationToken = ComputationCancellation.Current },
                GenerateRay);
        }
        else
        {
            for (var index = 0; index < samples.Length; index++)
            {
                GenerateRay(index);
            }
        }

        return Complete();

        RealRayBundle Complete()
        {
            var bundle = new RealRayBundle(rays);
            ComputationCancellation.ThrowIfCancellationRequested();
            if (launchCache is { } cache) cache.Cache.StorePupilLaunch(cache.Key, bundle.Rays);
            return bundle;
        }
    }

    public static PupilSampling ParseSampling(string distribution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);
        return distribution.Trim().ToLowerInvariant() switch
        {
            "hexapolar" => PupilSampling.Hexapolar,
            "random" => PupilSampling.Random,
            "sobol" => PupilSampling.Sobol,
            "line_x" or "linex" => PupilSampling.LineX,
            "line_y" or "liney" => PupilSampling.LineY,
            "ring" => PupilSampling.Ring,
            "grid" or "uniform_grid" or "uniform" => PupilSampling.UniformGrid,
            _ => throw new ArgumentException(
                $"Pupil sampling distribution '{distribution}' is not supported.",
                nameof(distribution))
        };
    }

    public static double MicrometersToNanometers(double wavelengthMicrometers)
    {
        if (!double.IsFinite(wavelengthMicrometers) || wavelengthMicrometers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(wavelengthMicrometers), "Wavelength must be a positive finite value in micrometers.");
        }

        return wavelengthMicrometers * 1000.0;
    }

    public static double NanometersToMicrometers(double wavelengthNanometers)
    {
        if (!double.IsFinite(wavelengthNanometers) || wavelengthNanometers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(wavelengthNanometers), "Wavelength must be a positive finite value in nanometers.");
        }

        return wavelengthNanometers / 1000.0;
    }

    private (double X, double Y) NormalizedFieldToValues(double normalizedFieldX, double normalizedFieldY)
    {
        var radius = MaximumField();
        return (normalizedFieldX * radius, normalizedFieldY * radius);
    }

    private RealRay CreateRay(
        double fieldX,
        double fieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double apertureRadius,
        double wavelengthNanometers,
        double intensity,
        (double X, double Y)? realImageLaunch = null,
        bool aimAtStop = false,
        (double X, double Y)? paraxialStopTarget = null,
        FieldRayContext? fieldRayContext = null)
    {
        var geometry = CreateFieldRay(
            fieldX,
            fieldY,
            normalizedPupilX,
            normalizedPupilY,
            apertureRadius,
            applyVignetting: true,
            realImageLaunch: realImageLaunch,
            wavelengthNanometers: wavelengthNanometers,
            aimAtStop: aimAtStop,
            paraxialStopTarget: paraxialStopTarget,
            fieldRayContext: fieldRayContext);
        var apodization = ApodizationIntensity(normalizedPupilX, normalizedPupilY, apertureRadius);
        return new RealRay(geometry.Origin, geometry.Direction, wavelengthNanometers, intensity * apodization);
    }

    private double ApodizationIntensity(double pupilX, double pupilY, double apertureRadius)
    {
        if (_optic.Apodization is not ZemaxApodization { Type: ZemaxApodizationType.CosineCubed } cosine)
        {
            return _optic.Apodization?.Intensity(pupilX, pupilY) ?? 1;
        }

        return cosine.Intensity(pupilX, pupilY, ApodizationMarginalSlope(apertureRadius));
    }

    internal double ApodizationMarginalSlope(double? apertureRadius = null)
    {
        if (_optic.Aperture.Kind == ApertureKind.ObjectConeAngle)
            return Math.Tan(DegreesToRadians(_optic.Aperture.Value));

        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        return ObjectConjugate.IsInfinite(objectSurface)
            ? 0
            : (apertureRadius ?? EntrancePupilRadius()) / (_optic.Paraxial.EstimateEntrancePupilLocation()
                - (objectSurface?.CoordinateSystem.Origin.Z ?? 0));
    }

    private static Vector3D Normalize(Vector3D vector)
    {
        var length = vector.Length;
        return length <= 1e-12 ? new Vector3D(0, 0, 1) : vector / length;
    }

    private static double DegreesToRadians(double degrees)
    {
        return degrees * Math.PI / 180.0;
    }

    private double EntrancePupilRadius()
    {
        if (_optic.Aperture.Kind == ApertureKind.ObjectConeAngle) return 0;
        return _optic.Paraxial.EstimateEntrancePupilDiameter() / 2.0;
    }

    private (Vector3D Origin, Vector3D Direction) CreateFieldRay(
        double fieldX,
        double fieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double apertureRadius,
        bool applyVignetting,
        (double X, double Y)? realImageLaunch = null,
        double wavelengthNanometers = 0,
        bool aimAtStop = false,
        (double X, double Y)? paraxialStopTarget = null,
        FieldRayContext? fieldRayContext = null)
    {
        (double X, double Y) normalizedField = fieldRayContext is null
            ? DefinitionValuesToNormalized(fieldX, fieldY)
            : (fieldRayContext.NormalizedFieldX, fieldRayContext.NormalizedFieldY);
        var vignetting = !applyVignetting ? PupilVignetting.Identity
            : fieldRayContext?.Vignetting ?? ResolveVignetting(normalizedField.X, normalizedField.Y);
        var (pupilX, pupilY) = vignetting.Transform(normalizedPupilX, normalizedPupilY);
        var origin = fieldRayContext is null
            ? FieldOrigin(fieldX, fieldY, pupilX, pupilY, apertureRadius, realImageLaunch)
            : fieldRayContext.TranslateOriginWithPupil
                ? fieldRayContext.BaseOrigin + new Vector3D(
                    pupilX * apertureRadius,
                    pupilY * apertureRadius,
                    0)
                : fieldRayContext.BaseOrigin;

        if (_optic.Aperture.Kind == ApertureKind.ObjectConeAngle)
        {
            var pupilCenter = fieldRayContext?.EntrancePupilGlobalCenter ?? EntrancePupilGlobalCenter();
            return (origin, ObjectConeDirection(pupilCenter - origin, pupilX, pupilY, aimAtStop));
        }

        if (_optic.ObjectSpaceTelecentric || _optic.FieldGroupTelecentric)
        {
            if (_optic.FieldDefinition == FieldDefinitionKind.Angle)
            {
                throw new InvalidOperationException("Angle fields are not valid for object-space telecentric systems.");
            }

            if (_optic.Aperture.Kind != ApertureKind.NumericalAperture)
            {
                throw new InvalidOperationException("Object-space telecentric systems require an object numerical-aperture definition.");
            }

            var sine = _optic.Aperture.Value;
            if (!double.IsFinite(sine) || sine <= 0 || sine > 1)
            {
                throw new InvalidOperationException("Object numerical aperture must be in (0, 1] for a telecentric field.");
            }

            var target = new Vector3D(
                origin.X + pupilX,
                origin.Y + pupilY,
                origin.Z + (Math.Sqrt(1 - (sine * sine)) / sine));
            return (origin, Normalize(target - origin));
        }

        var entrancePupil = (fieldRayContext?.EntrancePupilGlobalCenter ?? EntrancePupilGlobalCenter()) + new Vector3D(
            pupilX * apertureRadius,
            pupilY * apertureRadius,
            0);
        var direction = aimAtStop
            ? AimedPupilDirection(origin, entrancePupil)
            : PupilLaunchDirection(entrancePupil - origin);
        if (ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault())
            && (_optic.FieldDefinition == FieldDefinitionKind.Angle
                || _optic.FieldDefinition == FieldDefinitionKind.RealImageHeight))
        {
            var angles = realImageLaunch ?? (fieldX, fieldY);
            // Preserve the existing floating-point construction at ordinary
            // angles; only transverse/backward fields need an explicit sign.
            if (Math.Abs(angles.Item1) >= 90 || Math.Abs(angles.Item2) >= 90)
            {
                var sign = Math.Abs(angles.Item1) > 90 || Math.Abs(angles.Item2) > 90 ? -1 : 1;
                direction = Normalize(new Vector3D(Math.Tan(DegreesToRadians(angles.Item1)),
                    Math.Tan(DegreesToRadians(angles.Item2)), 1)) * sign;
            }
        }
        if (!aimAtStop)
        {
            return (origin, direction);
        }

        var effectiveWavelength = wavelengthNanometers > 0
            ? wavelengthNanometers
            : PrimaryWavelengthMicrometers() * 1000;
        return ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault())
            ? AimInfiniteRayAtStop(
                origin,
                direction,
                pupilX,
                pupilY,
                effectiveWavelength,
                paraxialStopTarget,
                fieldRayContext)
            : AimFiniteRayAtStop(
                origin,
                direction,
                pupilX,
                pupilY,
                effectiveWavelength,
                paraxialStopTarget, fieldRayContext);
    }

    private Vector3D ObjectConeDirection(Vector3D toPupil, double pupilX, double pupilY, bool aimAtStop)
    {
        if (ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault()) || !(toPupil.Z > 0))
            throw new InvalidOperationException("Object cone angle requires a finite object and a real entrance pupil.");
        if (_optic.ObjectSpaceTelecentric || _optic.FieldGroupTelecentric || aimAtStop)
            throw new NotSupportedException("Object cone angle with object-space telecentricity or ray aiming is not supported.");
        var halfAngle = _optic.Aperture.Value;
        if (halfAngle is <= 0 or > 180)
            throw new InvalidOperationException("Object cone half-angle must be in (0, 180] degrees.");

        var axis = Normalize(toPupil);
        var radius = Math.Sqrt(pupilX * pupilX + pupilY * pupilY);
        if (radius == 0) return axis;
        var radians = DegreesToRadians(halfAngle);
        var theta = _optic.Apodization is ZemaxApodization { Type: ZemaxApodizationType.CosineCubed }
            ? 2 * Math.Asin(Math.Min(1, radius * Math.Sin(radians / 2)))
            : radius * radians;
        var (sine, cosine) = Math.SinCos(theta);

        // The native Y pupil basis stays in the YZ plane for a two-axis
        // field. Complete that basis around the same chief direction.
        var yz = Math.Sqrt(axis.Y * axis.Y + axis.Z * axis.Z);
        var pitchSine = axis.Y / yz;
        var pitchCosine = axis.Z / yz;
        var transverse = new Vector3D(yz * pupilX,
            pitchCosine * pupilY - axis.X * pitchSine * pupilX,
            -pitchSine * pupilY - axis.X * pitchCosine * pupilX);
        return axis * cosine + transverse * (sine / radius);
    }

    private (Vector3D Origin, Vector3D Direction) AimInfiniteRayAtStop(
        Vector3D origin,
        Vector3D direction,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthNanometers,
        (double X, double Y)? paraxialStopTarget = null,
        FieldRayContext? fieldRayContext = null)
    {
        var stopIndex = fieldRayContext?.StopProbe?.SurfaceIndex
            ?? _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex <= 0)
        {
            return (origin, direction);
        }

        var stop = _optic.SurfaceGroup.Items[stopIndex];
        var target = paraxialStopTarget ?? ParaxialStopTarget(normalizedPupilX, normalizedPupilY, stopIndex);
        if (TryAimStopTarget(origin, direction, wavelengthNanometers, stopIndex, target.X, target.Y,
                origin.X, origin.Y, infinite: true, out var aimedOrigin, out _, out var residual, origin, fieldRayContext?.StopProbe))
            return (aimedOrigin, direction);

        // Continue on a traceable chief-to-marginal branch if the direct launch misses.
        var chiefOrigin = origin - new Vector3D(normalizedPupilX * EntrancePupilRadius(),
            normalizedPupilY * EntrancePupilRadius(), 0);
        if (!TryAimStopTarget(chiefOrigin, direction, wavelengthNanometers, stopIndex, 0, 0,
                chiefOrigin.X, chiefOrigin.Y, infinite: true, out aimedOrigin, out _, out residual, chiefOrigin, fieldRayContext?.StopProbe))
        {
            var continued = fieldRayContext?.InfiniteChief?.Value;
            var success = continued is null
                ? TryContinueInfiniteChief(direction, wavelengthNanometers, stopIndex, out aimedOrigin, out residual)
                : continued.Success;
            if (continued is not null) (aimedOrigin, residual) = (continued.Origin, continued.Residual);
            if (!success) throw new RayAimingException(stop.Number, 1, residual);
        }
        var fraction = 0d;
        var increment = 1d / 16;
        for (var step = 1; fraction < 1 && step <= 4096; step++)
        {
            var nextFraction = Math.Min(1, fraction + increment);
            if (!TryAimStopTarget(origin, direction, wavelengthNanometers, stopIndex,
                    target.X * nextFraction, target.Y * nextFraction,
                    aimedOrigin.X, aimedOrigin.Y, infinite: true, out var nextOrigin, out _, out residual, aimedOrigin, fieldRayContext?.StopProbe))
            {
                increment /= 2;
                if (increment < 1e-6)
                {
                    if (TryContinueInfiniteChief(direction, wavelengthNanometers, stopIndex,
                            out var continued, out residual, target.X, target.Y)) return (continued, direction);
                    throw new RayAimingException(stop.Number, step, residual);
                }
                continue;
            }
            aimedOrigin = nextOrigin;
            fraction = nextFraction;
            increment = Math.Min(1d / 16, increment * 1.5);
        }
        if (fraction < 1) throw new RayAimingException(stop.Number, 4096, residual);
        return (aimedOrigin, direction);
    }

    private FieldRayContext PrepareInfiniteContinuation(FieldRayContext context, double fieldX, double fieldY,
        double apertureRadius, (double X, double Y)? launch, double wavelengthNanometers, bool aimAtStop)
    {
        if (!aimAtStop || !context.TranslateOriginWithPupil
            || _optic.FieldDefinition is not (FieldDefinitionKind.Angle or FieldDefinitionKind.RealImageHeight)) return context;
        var stop = _optic.SurfaceGroup.Items.ToList().FindIndex(s => s.IsStop);
        if (stop <= 0) return context;
        var direction = CreateFieldRay(fieldX, fieldY, 0, 0, apertureRadius, true, launch,
            wavelengthNanometers, aimAtStop: false, fieldRayContext: context).Direction;
        return context with
        {
            InfiniteChief = new Lazy<InfiniteChiefSolution>(() =>
            {
                var success = TryContinueInfiniteChief(direction, wavelengthNanometers, stop, out var origin, out var residual);
                return new InfiniteChiefSolution(success, origin, residual);
            })
        };
    }

    private bool TryContinueInfiniteChief(Vector3D direction, double wavelengthNanometers, int stopIndex,
        out Vector3D origin, out double residual, double targetX = 0, double targetY = 0)
    {
        var center = EntrancePupilGlobalCenter();
        var (firstZ, clearance) = InfiniteObjectStart(EntrancePupilRadius());
        origin = new Vector3D(center.X, center.Y, firstZ - clearance);
        if (!TryAimStopTarget(origin, new Vector3D(0, 0, 1), wavelengthNanometers, stopIndex, targetX, targetY,
                origin.X, origin.Y, true, out origin, out _, out residual, origin)) return false;
        var angle = Math.Acos(Math.Clamp(direction.Z, -1, 1));
        var transverseLength = double.Hypot(direction.X, direction.Y);
        if (transverseLength <= 1e-15) return angle <= 1e-15;
        var transverse = new Vector3D(direction.X / transverseLength, direction.Y / transverseLength, 0);
        // Follow a continuous physical chief branch from the axis. This is a
        // checked homotopy solve, not an untraced paraxial fallback.
        var theta = 0d;
        var increment = DegreesToRadians(2);
        var previousOrigin = origin;
        var previousTheta = 0d;
        for (var attempt = 0; theta < angle && attempt < 4096; attempt++)
        {
            var nextTheta = Math.Min(angle, theta + increment);
            var nextDirection = transverse * Math.Sin(nextTheta) + new Vector3D(0, 0, Math.Cos(nextTheta));
            var guess = origin;
            if (theta > previousTheta && Math.Abs(origin.Y - previousOrigin.Y) < 1e-10)
                guess += (origin - previousOrigin) * ((nextTheta - theta) / (theta - previousTheta));
            if (!TryAimStopTarget(guess, nextDirection, wavelengthNanometers, stopIndex, targetX, targetY,
                    guess.X, guess.Y, true, out var nextOrigin, out _, out residual, guess))
            {
                increment /= 2;
                if (increment < DegreesToRadians(.0001)) return false;
                continue;
            }
            previousOrigin = origin;
            previousTheta = theta;
            origin = nextOrigin;
            theta = nextTheta;
            increment = Math.Min(DegreesToRadians(2), increment * 1.5);
        }
        return theta >= angle;
    }

    private (Vector3D Origin, Vector3D Direction) AimFiniteRayAtStop(
        Vector3D origin,
        Vector3D direction,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthNanometers,
        (double X, double Y)? paraxialStopTarget = null,
        FieldRayContext? fieldRayContext = null)
    {
        var stopIndex = fieldRayContext?.StopProbe?.SurfaceIndex
            ?? _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex <= 0)
        {
            return (origin, direction);
        }

        var stop = _optic.SurfaceGroup.Items[stopIndex];
        var (targetX, targetY) = paraxialStopTarget ?? ParaxialStopTarget(
            normalizedPupilX,
            normalizedPupilY,
            stopIndex);
        var slopeX = direction.X / Math.Max(1e-30, direction.Z);
        var slopeY = direction.Y / Math.Max(1e-30, direction.Z);
        if (TryAimFiniteTarget(
                origin,
                wavelengthNanometers,
                stopIndex,
                targetX,
                targetY,
                slopeX,
                slopeY,
                out var aimedDirection,
                out var residual, fieldRayContext?.StopProbe))
        {
            return (origin, aimedDirection);
        }

        // In high-NA finite-conjugate systems, the direct paraxial marginal-ray
        // estimate can miss an early surface before Newton iteration obtains a
        // usable sample. Continue from the chief ray to the requested stop point
        // so every intermediate trial remains on a traceable branch.
        var chief = fieldRayContext?.FiniteChief?.Value
            ?? SolveFiniteChief(origin, EntrancePupilGlobalCenter(), wavelengthNanometers, stopIndex, fieldRayContext?.StopProbe);
        (aimedDirection, residual) = (chief.Direction, chief.Residual);
        if (!chief.Success)
        {
            throw new RayAimingException(stop.Number, 1, residual);
        }

        const int continuationSteps = 16;
        for (var step = 1; step <= continuationSteps; step++)
        {
            slopeX = aimedDirection.X / Math.Max(1e-30, aimedDirection.Z);
            slopeY = aimedDirection.Y / Math.Max(1e-30, aimedDirection.Z);
            var fraction = (double)step / continuationSteps;
            if (!TryAimFiniteTarget(
                    origin,
                    wavelengthNanometers,
                    stopIndex,
                    targetX * fraction,
                    targetY * fraction,
                    slopeX,
                    slopeY,
                    out aimedDirection,
                    out residual, fieldRayContext?.StopProbe))
            {
                throw new RayAimingException(stop.Number, step, residual);
            }
        }

        return (origin, aimedDirection);
    }

    // Local to one immutable field/wavelength evaluation. Independent pupil
    // launches share preparation and, only on fallback, the identical chief
    // solve. Every marginal target retains its original Newton/continuation path.
    private FieldRayContext PrepareStopContext(FieldRayContext context, double wavelength, bool aimAtStop)
    {
        if (!aimAtStop) return context;
        var stop = _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stop <= 0) return context;
        var probe = _optic.SequentialRayTracer.PrepareSurfaceProbe(stop, wavelength);
        var prepared = context with { StopProbe = probe };
        if (!context.TranslateOriginWithPupil && !_optic.SurfaceGroup.Items.Any(surface => surface.ScatteringModel is not null))
            prepared = prepared with
            {
                FiniteChief = new Lazy<FiniteChiefSolution>(() =>
                SolveFiniteChief(context.BaseOrigin, context.EntrancePupilGlobalCenter, wavelength, stop, probe))
            };
        return prepared;
    }

    private Vector3D AimedPupilDirection(Vector3D origin, Vector3D pupil)
    {
        // For a rotated finite object the paraxial B/A distance and the
        // transverse pupil offsets are expressed in the launch frame. A
        // world-Z seed can miss the first lens or converge to a remote root.
        if (_optic.FieldDefinition == FieldDefinitionKind.ObjectHeight &&
            _optic.SurfaceGroup.Items.FirstOrDefault() is { } source && !ObjectConjugate.IsInfinite(source))
        {
            var frame = source.CoordinateSystem;
            if (frame.RotationXDegrees != 0 || frame.RotationYDegrees != 0)
                pupil = frame.ToGlobalPoint(pupil - frame.Origin);
        }
        return PupilLaunchDirection(pupil - origin);
    }

    private FiniteChiefSolution SolveFiniteChief(Vector3D origin, Vector3D pupilCenter, double wavelength,
        int stop, SequentialRayTracer.SurfaceProbe? probe)
    {
        var central = AimedPupilDirection(origin, pupilCenter);
        var success = TryAimFiniteTarget(origin, wavelength, stop, 0, 0,
            central.X / Math.Max(1e-30, central.Z), central.Y / Math.Max(1e-30, central.Z),
            out var direction, out var residual, probe);
        // Keep the original seed available for systems with a separately
        // tilted object and a global-axis lens train.
        if (!success && _optic.FieldDefinition == FieldDefinitionKind.ObjectHeight)
        {
            var initial = PupilLaunchDirection(pupilCenter - origin);
            if (initial != central && initial.Z > 1e-12)
                success = TryAimFiniteTarget(origin, wavelength, stop, 0, 0,
                    initial.X / initial.Z, initial.Y / initial.Z, out direction, out residual, probe);
        }
        return new(success, direction, residual);
    }

    private bool TryAimFiniteTarget(
        Vector3D origin,
        double wavelengthNanometers,
        int stopIndex,
        double targetX,
        double targetY,
        double slopeX,
        double slopeY,
        out Vector3D aimedDirection,
        out double residual,
        SequentialRayTracer.SurfaceProbe? probe = null)
    {
        return TryAimStopTarget(origin, default, wavelengthNanometers, stopIndex, targetX, targetY,
            slopeX, slopeY, infinite: false, out _, out aimedDirection, out residual, preparedProbe: probe);
    }

    private (double X, double Y) ParaxialStopTarget(
        double normalizedPupilX,
        double normalizedPupilY,
        int stopIndex)
    {
        var wavelengthMicrometers = PrimaryWavelengthMicrometers();
        var xTrace = _optic.Paraxial.TraceNormalizedPupil(
            0,
            new[] { normalizedPupilX },
            wavelengthMicrometers);
        var yTrace = _optic.Paraxial.TraceNormalizedPupil(
            0,
            new[] { normalizedPupilY },
            wavelengthMicrometers);
        if (stopIndex >= xTrace.Heights.Count || stopIndex >= yTrace.Heights.Count)
        {
            var stopRadius = _optic.SurfaceGroup.Items[stopIndex].SemiDiameter;
            return (
                normalizedPupilX * stopRadius,
                normalizedPupilY * stopRadius);
        }

        return (
            xTrace.Heights[stopIndex][0],
            yTrace.Heights[stopIndex][0]);
    }

    private (double X, double Y)[]? ParaxialStopTargets(
        IReadOnlyList<PupilSample> samples,
        PupilVignetting vignetting)
    {
        var stopIndex = _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex <= 0 || samples.Count == 0)
        {
            return null;
        }

        // Use the same resolved transform as the launch. In particular, a full-pupil
        // envelope must not silently reapply field vignetting while aiming.
        var pupils = samples.Select(sample => vignetting.Transform(sample.X, sample.Y)).ToArray();
        var pupilX = pupils.Select(pupil => pupil.X).ToArray();
        var pupilY = pupils.Select(pupil => pupil.Y).ToArray();
        var wavelengthMicrometers = PrimaryWavelengthMicrometers();
        var xTrace = _optic.Paraxial.TraceNormalizedPupil(
            0,
            pupilX,
            wavelengthMicrometers);
        var yTrace = _optic.Paraxial.TraceNormalizedPupil(
            0,
            pupilY,
            wavelengthMicrometers);
        var targets = new (double X, double Y)[samples.Count];
        if (stopIndex >= xTrace.Heights.Count || stopIndex >= yTrace.Heights.Count)
        {
            var stopRadius = _optic.SurfaceGroup.Items[stopIndex].SemiDiameter;
            for (var index = 0; index < samples.Count; index++)
            {
                targets[index] = (
                    pupilX[index] * stopRadius,
                    pupilY[index] * stopRadius);
            }

            return targets;
        }

        for (var index = 0; index < samples.Count; index++)
        {
            targets[index] = (
                xTrace.Heights[stopIndex][index],
                yTrace.Heights[stopIndex][index]);
        }

        return targets;
    }

    private Vector3D FieldOrigin(
        double fieldX,
        double fieldY,
        double pupilX,
        double pupilY,
        double apertureRadius,
        (double X, double Y)? realImageLaunch)
    {
        return _optic.FieldDefinition switch
        {
            FieldDefinitionKind.ObjectHeight => ObjectHeightOrigin(fieldX, fieldY),
            FieldDefinitionKind.ParaxialImageHeight => ParaxialImageHeightOrigin(
                fieldX,
                fieldY,
                pupilX,
                pupilY,
                apertureRadius),
            FieldDefinitionKind.RealImageHeight => RealImageHeightOrigin(
                realImageLaunch ?? ResolveRealImageFieldCoordinates(fieldX, fieldY),
                pupilX,
                pupilY,
                apertureRadius),
            _ => AngleFieldOrigin(fieldX, fieldY, pupilX, pupilY, apertureRadius)
        };
    }

    private Vector3D RealImageHeightOrigin(
        (double X, double Y) launchField,
        double pupilX,
        double pupilY,
        double apertureRadius)
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        return ObjectConjugate.IsInfinite(objectSurface)
            ? AngleFieldOrigin(launchField.X, launchField.Y, pupilX, pupilY, apertureRadius)
            : ObjectHeightOrigin(launchField.X, launchField.Y);
    }

    private Vector3D AngleFieldOrigin(
        double fieldX,
        double fieldY,
        double pupilX,
        double pupilY,
        double apertureRadius)
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        var entrancePupilZ = _optic.Paraxial.EstimateEntrancePupilLocation();
        var pupilCenter = EntrancePupilGlobalCenter();
        if (!ObjectConjugate.IsInfinite(objectSurface))
        {
            var objectZ = objectSurface?.CoordinateSystem.Origin.Z ?? 0;
            return new Vector3D(
                pupilCenter.X - Math.Tan(DegreesToRadians(fieldX)) * (entrancePupilZ - objectZ),
                pupilCenter.Y - Math.Tan(DegreesToRadians(fieldY)) * (entrancePupilZ - objectZ),
                objectZ);
        }

        var (firstSurfaceZ, offset) = InfiniteObjectStart(apertureRadius);
        var startZ = firstSurfaceZ - offset;
        var origin = new Vector3D(
            pupilCenter.X + (pupilX * apertureRadius) - (Math.Tan(DegreesToRadians(fieldX)) * (offset + entrancePupilZ)),
            pupilCenter.Y + (pupilY * apertureRadius) - (Math.Tan(DegreesToRadians(fieldY)) * (offset + entrancePupilZ)),
            startZ);
        var sign = Math.Abs(fieldX) > 90 || Math.Abs(fieldY) > 90 ? -1 : 1;
        var direction = Normalize(new Vector3D(Math.Tan(DegreesToRadians(fieldX)), Math.Tan(DegreesToRadians(fieldY)), 1)) * sign;
        if (Math.Abs(direction.Z) < 1e-8)
            return pupilCenter + new Vector3D(pupilX * apertureRadius, pupilY * apertureRadius, 0)
                - direction * InfiniteLaunchExtent(apertureRadius);
        // Above 90 degrees an arbitrary vertex-plane datum may lie inside the
        // front sphere. Start upstream so its first physical branch is selected.
        return direction.Z < 0 ? origin - direction * (InfiniteLaunchExtent(apertureRadius)
            + (origin - pupilCenter).Length) : origin;
    }

    private double InfiniteLaunchExtent(double apertureRadius)
    {
        var first = _optic.SurfaceGroup.Items[1];
        var curvatureExtent = double.IsFinite(first.Radius) ? 2 * Math.Abs(first.Radius) : 0;
        return Math.Max(apertureRadius * 2, curvatureExtent)
            + (EntrancePupilGlobalCenter() - first.CoordinateSystem.Origin).Length + 1;
    }

    private Vector3D ObjectHeightOrigin(double fieldX, double fieldY)
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (ObjectConjugate.IsInfinite(objectSurface))
        {
            throw new InvalidOperationException("Object-height fields require a finite object surface.");
        }

        var sag = objectSurface?.Geometry.Sag(fieldX, fieldY) ?? 0;
        var localOrigin = new Vector3D(fieldX, fieldY, sag);
        return objectSurface?.CoordinateSystem.ToGlobalPoint(localOrigin) ?? localOrigin;
    }

    private Vector3D ParaxialImageHeightOrigin(
        double fieldX,
        double fieldY,
        double pupilX,
        double pupilY,
        double apertureRadius)
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (ObjectConjugate.IsInfinite(objectSurface))
        {
            // The field refers to the primary paraxial focal surface, not a
            // possibly defocused image plane. Moving that plane must not change
            // the incoming object direction.
            var slopePerHeight = _optic.Paraxial.ParaxialImageHeightObjectSlope(1);
            var center = EntrancePupilGlobalCenter();
            var (firstZ, clearance) = InfiniteObjectStart(apertureRadius);
            var distance = center.Z - firstZ + clearance;
            return new Vector3D(center.X + pupilX * apertureRadius - fieldX * slopePerHeight * distance,
                center.Y + pupilY * apertureRadius - fieldY * slopePerHeight * distance, firstZ - clearance);
        }
        var (imageHeightUnit, objectHeightUnit, _) = TraceUnitChiefRay();
        if (Math.Abs(imageHeightUnit) <= 1e-15)
        {
            throw new InvalidOperationException("The paraxial image height cannot be resolved for this optical system.");
        }

        var objectX = objectHeightUnit * (fieldX / imageHeightUnit);
        var objectY = objectHeightUnit * (fieldY / imageHeightUnit);
        var sag = objectSurface?.Geometry.Sag(objectX, objectY) ?? 0;
        var localOrigin = new Vector3D(objectX, objectY, sag);
        return objectSurface?.CoordinateSystem.ToGlobalPoint(localOrigin) ?? localOrigin;
    }

    private (double ImageHeight, double ObjectHeight, double ObjectSlope) TraceUnitChiefRay()
    {
        var surfaces = _optic.SurfaceGroup.Items;
        var stopIndex = surfaces.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex < 0)
        {
            throw new InvalidOperationException("Paraxial image-height fields require an aperture stop.");
        }

        var positions = surfaces.Select(surface => surface.CoordinateSystem.Origin.Z).ToArray();
        var wavelength = PrimaryWavelengthMicrometers();
        var imageTrace = _optic.Paraxial.TraceGeneric(
            new[] { 0.0 },
            new[] { 1.0 },
            positions[stopIndex],
            wavelength,
            stopIndex);
        var objectTrace = _optic.Paraxial.TraceGenericReverse(
            new[] { 0.0 },
            new[] { 1.0 },
            positions[^1] - positions[stopIndex],
            wavelength,
            surfaces.Count - stopIndex);
        return (
            imageTrace.Heights[^1][0],
            objectTrace.Heights[^1][0],
            objectTrace.Slopes[^1][0]);
    }

    private (double X, double Y)? ResolveRealImageLaunch(
        double targetX,
        double targetY,
        bool aimAtStop = false)
    {
        return _optic.FieldDefinition == FieldDefinitionKind.RealImageHeight
            ? ResolveRealImageFieldCoordinates(targetX, targetY, aimAtStop)
            : null;
    }

    internal (double X, double Y) ResolveRealImageFieldCoordinates(
        double targetX,
        double targetY,
        bool aimAtStop = false, bool geometricReference = false)
    {
        if (!double.IsFinite(targetX) || !double.IsFinite(targetY))
        {
            throw new ArgumentOutOfRangeException(nameof(targetX), "Real image-height coordinates must be finite.");
        }

        var guess = InitialRealImageFieldGuess(targetX, targetY);
        if (!TryEvaluateRealImageChief(guess.X, guess.Y, out var current, aimAtStop, geometricReference))
        {
            guess = (0, 0);
            if (!TryEvaluateRealImageChief(guess.X, guess.Y, out current, aimAtStop, geometricReference))
            {
                throw RealImageSolveFailure(targetX, targetY);
            }
        }

        var tolerance = (geometricReference ? 1e-7 : 1e-9) * Math.Max(1, Math.Sqrt((targetX * targetX) + (targetY * targetY)));

        for (var iteration = 0; iteration < 24; iteration++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var errorX = current.X - targetX;
            var errorY = current.Y - targetY;
            var errorNorm = Math.Sqrt((errorX * errorX) + (errorY * errorY));
            if (errorNorm <= tolerance)
            {
                return guess;
            }

            var stepX = Math.Max(DerivativeStep(guess.X, targetX), geometricReference ? .01 : 0);
            var stepY = Math.Max(DerivativeStep(guess.Y, targetY), geometricReference ? .01 : 0);
            var derivativeX = ImageDerivative(guess, current, stepX, varyX: true, aimAtStop, geometricReference);
            var derivativeY = ImageDerivative(guess, current, stepY, varyX: false, aimAtStop, geometricReference);
            var jxx = derivativeX.X;
            var jyx = derivativeX.Y;
            var jxy = derivativeY.X;
            var jyy = derivativeY.Y;
            var determinant = (jxx * jyy) - (jxy * jyx);
            if (!double.IsFinite(determinant) || Math.Abs(determinant) <= 1e-18)
            {
                throw RealImageSolveFailure(targetX, targetY);
            }

            var deltaX = ((-errorX * jyy) + (jxy * errorY)) / determinant;
            var deltaY = ((jyx * errorX) - (jxx * errorY)) / determinant;
            var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
            // The scene's object plane can be the world origin even at a very long conjugate.
            // Its thickness to the first lens vertex sets the finite field scale.
            var objectScale = geometricReference ? objectSurface?.Thickness : objectSurface?.CoordinateSystem.Origin.Z;
            var maximumStep = ObjectConjugate.IsInfinite(objectSurface)
                ? 15.0
                : Math.Max(10.0, 2 * Math.Abs(objectScale ?? 0));
            var deltaNorm = Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
            if (deltaNorm > maximumStep)
            {
                var scale = maximumStep / deltaNorm;
                deltaX *= scale;
                deltaY *= scale;
            }

            var accepted = false;
            for (var lineSearch = 0; lineSearch < 12; lineSearch++)
            {
                var scale = Math.Pow(0.5, lineSearch);
                var candidate = (
                    X: LimitLaunchCoordinate(guess.X + (scale * deltaX)),
                    Y: LimitLaunchCoordinate(guess.Y + (scale * deltaY)));
                if (!TryEvaluateRealImageChief(
                    candidate.X,
                    candidate.Y,
                    out var candidateImage,
                    aimAtStop, geometricReference))
                {
                    continue;
                }

                var candidateErrorX = candidateImage.X - targetX;
                var candidateErrorY = candidateImage.Y - targetY;
                var candidateNorm = Math.Sqrt(
                    (candidateErrorX * candidateErrorX) + (candidateErrorY * candidateErrorY));
                if (candidateNorm < errorNorm)
                {
                    guess = candidate;
                    current = candidateImage;
                    accepted = true;
                    break;
                }
            }

            if (!accepted)
            {
                throw RealImageSolveFailure(targetX, targetY);
            }
        }

        throw RealImageSolveFailure(targetX, targetY);
    }

    private (double X, double Y) InitialRealImageFieldGuess(double targetX, double targetY)
    {
        var (imageHeightUnit, objectHeightUnit, objectSlopeUnit) = TraceUnitChiefRay();
        if (Math.Abs(imageHeightUnit) <= 1e-15)
        {
            return (0, 0);
        }

        if (ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault()))
        {
            return (
                RadiansToDegrees(Math.Atan(objectSlopeUnit * targetX / imageHeightUnit)),
                RadiansToDegrees(Math.Atan(objectSlopeUnit * targetY / imageHeightUnit)));
        }

        return (
            objectHeightUnit * targetX / imageHeightUnit,
            objectHeightUnit * targetY / imageHeightUnit);
    }

    private (double X, double Y) EvaluateRealImageChief(
        double launchX,
        double launchY,
        bool aimAtStop = false, bool geometricReference = false)
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        var apertureRadius = EntrancePupilRadius();
        var origin = ObjectConjugate.IsInfinite(objectSurface)
            ? AngleFieldOrigin(launchX, launchY, 0, 0, apertureRadius)
            : ObjectHeightOrigin(launchX, launchY);
        Vector3D direction;
        if (_optic.ObjectSpaceTelecentric || _optic.FieldGroupTelecentric)
        {
            ValidateTelecentricField();
            direction = new Vector3D(0, 0, 1);
        }
        else
        {
            var entrancePupil = EntrancePupilGlobalCenter();
            direction = PupilLaunchDirection(entrancePupil - origin);
        }

        var wavelengthNanometers = PrimaryWavelengthMicrometers() * 1000;
        if (aimAtStop)
        {
            (origin, direction) = ObjectConjugate.IsInfinite(objectSurface)
                ? AimInfiniteRayAtStop(origin, direction, 0, 0, wavelengthNanometers)
                : AimFiniteRayAtStop(origin, direction, 0, 0, wavelengthNanometers);
        }

        var ray = new RealRay(origin, direction, wavelengthNanometers);
        var imageSurface = _optic.SurfaceGroup.Items.LastOrDefault();
        // A geometric reference locates the field only. It supplies no pupil power.
        var sample = geometricReference
            ? _optic.SequentialRayTracer.TraceToSurface(ray, _optic.SurfaceGroup.Items.Count - 1)
            : _optic.SequentialRayTracer.Trace(new RealRayBundle(new[] { ray })).RayHistories.Single().LastOrDefault();
        if (imageSurface is null
            || sample is null
            || sample.SurfaceNumber != imageSurface.Number
            || sample.Vignetted
            || sample.Intensity <= 0)
        {
            throw RealImageSolveFailure(double.NaN, double.NaN);
        }

        var localImagePoint = imageSurface.CoordinateSystem.ToLocalPoint(sample.Position);
        return (localImagePoint.X, localImagePoint.Y);
    }

    private bool TryEvaluateRealImageChief(
        double launchX,
        double launchY,
        out (double X, double Y) imagePoint,
        bool aimAtStop = false, bool geometricReference = false)
    {
        try
        {
            imagePoint = EvaluateRealImageChief(launchX, launchY, aimAtStop, geometricReference);
            return true;
        }
        catch (FieldAimingException)
        {
            imagePoint = default;
            return false;
        }
    }

    private (double X, double Y) ImageDerivative(
        (double X, double Y) launch,
        (double X, double Y) currentImage,
        double step,
        bool varyX,
        bool aimAtStop, bool geometricReference)
    {
        var plusLaunch = varyX
            ? (launch.X + step, launch.Y)
            : (launch.X, launch.Y + step);
        var minusLaunch = varyX
            ? (launch.X - step, launch.Y)
            : (launch.X, launch.Y - step);
        var hasPlus = TryEvaluateRealImageChief(
            plusLaunch.Item1,
            plusLaunch.Item2,
            out var plusImage,
            aimAtStop, geometricReference);
        var hasMinus = TryEvaluateRealImageChief(
            minusLaunch.Item1,
            minusLaunch.Item2,
            out var minusImage,
            aimAtStop, geometricReference);
        if (hasPlus && hasMinus)
        {
            return (
                (plusImage.X - minusImage.X) / (2 * step),
                (plusImage.Y - minusImage.Y) / (2 * step));
        }

        if (hasPlus)
        {
            return (
                (plusImage.X - currentImage.X) / step,
                (plusImage.Y - currentImage.Y) / step);
        }

        if (hasMinus)
        {
            return (
                (currentImage.X - minusImage.X) / step,
                (currentImage.Y - minusImage.Y) / step);
        }

        throw RealImageSolveFailure(double.NaN, double.NaN);
    }

    private void ValidateTelecentricField()
    {
        if (_optic.Aperture.Kind != ApertureKind.NumericalAperture)
        {
            throw new InvalidOperationException("Object-space telecentric systems require an object numerical-aperture definition.");
        }

        var sine = _optic.Aperture.Value;
        if (!double.IsFinite(sine) || sine <= 0 || sine > 1)
        {
            throw new InvalidOperationException("Object numerical aperture must be in (0, 1] for a telecentric field.");
        }
    }

    private double LimitLaunchCoordinate(double value)
    {
        return ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items.FirstOrDefault())
            ? Math.Clamp(value, -89.0, 89.0)
            : value;
    }

    private static double DerivativeStep(double value, double target)
    {
        return Math.Max(1e-6, Math.Max(Math.Abs(value), Math.Abs(target)) * 1e-5);
    }

    private static InvalidOperationException RealImageSolveFailure(double targetX, double targetY)
    {
        var suffix = double.IsFinite(targetX) && double.IsFinite(targetY)
            ? $" ({targetX:R}, {targetY:R})"
            : string.Empty;
        return new FieldAimingException($"Cannot find rays to yield requested real image height{suffix}.");
    }

    private static double RadiansToDegrees(double radians)
    {
        return radians * 180.0 / Math.PI;
    }

    private (double FirstSurfaceZ, double Offset) InfiniteObjectStart(double apertureRadius)
    {
        var physicalSurfaces = _optic.SurfaceGroup.Items.Skip(1).SkipLast(1).ToArray();
        var firstSurfaceZ = FirstEntranceZ(physicalSurfaces.FirstOrDefault());
        var clearance = Math.Max(apertureRadius * 2.0, 1e-6);
        // The launch point must precede a virtual entrance pupil as well as the
        // first surface, otherwise pupil-minus-origin reverses propagation.
        return (firstSurfaceZ, Math.Max(clearance, firstSurfaceZ - EntrancePupilGlobalZ() + clearance));
    }

    private Vector3D PupilLaunchDirection(Vector3D displacement)
    {
        // A virtual entrance pupil fixes the same ray line as a real pupil;
        // it does not reverse propagation from a finite object. Orient that
        // line along the object frame's forward axis before stop aiming.
        var direction = Normalize(displacement);
        if (_optic.SurfaceGroup.Items.FirstOrDefault() is { } source && !ObjectConjugate.IsInfinite(source))
        {
            var forward = source.CoordinateSystem.ToGlobalDirection(new Vector3D(0, 0, 1));
            if (direction.X * forward.X + direction.Y * forward.Y + direction.Z * forward.Z < 0)
                direction = -direction;
        }
        return direction;
    }

    private static double FirstEntranceZ(Domain.OpticalSurface? first) =>
        first?.Geometry is Geometries.NonSequentialGroupGeometry group
            ? first.CoordinateSystem.ToGlobalPoint(group.Exit.ToLocalPoint(Vector3D.Zero)).Z
            : first?.CoordinateSystem.Origin.Z ?? 0;

    private Vector3D EntrancePupilGlobalCenter()
    {
        // The formal paraxial pupil location is a scalar along global Z, not a
        // full tilted/decentered pupil solve. Keep that longitudinal convention
        // while moving the transverse launch datum with the object frame.
        // Moving only a lens must not move the source and hide its decenter.
        var datum = _optic.SurfaceGroup.Items.FirstOrDefault();
        var origin = datum?.CoordinateSystem.Origin ?? Vector3D.Zero;
        return new Vector3D(origin.X, origin.Y, EntrancePupilGlobalZ());
    }

    private double EntrancePupilGlobalZ()
    {
        var relativeOrGlobal = _optic.Paraxial.EstimateEntrancePupilLocation();
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (!ObjectConjugate.IsInfinite(objectSurface))
        {
            return relativeOrGlobal;
        }

        var firstSurfaceZ = FirstEntranceZ(_optic.SurfaceGroup.Items.Skip(1).FirstOrDefault());
        return firstSurfaceZ + relativeOrGlobal;
    }

    private (double X, double Y) DefinitionValuesToNormalized(double fieldX, double fieldY)
    {
        var maxField = MaximumField();
        return maxField <= 1e-15 ? (0, 0) : (fieldX / maxField, fieldY / maxField);
    }

    /// <summary>Uses the same field vignetting as normalized-pupil ray generation.</summary>
    public PupilVignetting GetPupilVignetting(double normalizedFieldX, double normalizedFieldY)
    {
        ValidateNormalized(normalizedFieldX, nameof(normalizedFieldX));
        ValidateNormalized(normalizedFieldY, nameof(normalizedFieldY));
        return ResolveVignetting(normalizedFieldX, normalizedFieldY);
    }

    private PupilVignetting ResolveVignetting(double normalizedFieldX, double normalizedFieldY)
    {
        if (_optic.Fields.Count == 0)
        {
            return PupilVignetting.Identity;
        }

        var maxField = MaximumField();
        // Native captures certify squared radial interpolation for one-sided
        // Y tables in either direction. Mixed-sign tables use nearest-row selection,
        // including symmetric opposite rows with different vignetting factors.
        if (maxField > 1e-15 && _optic.Fields.All(field => field.X == 0)
            && (_optic.Fields.All(field => field.Y >= 0) || _optic.Fields.All(field => field.Y <= 0)))
        {
            var ordered = _optic.Fields.OrderBy(field => Math.Abs(field.Y)).ToArray();
            if (ordered.Select(field => field.Y).Distinct().Count() == ordered.Length)
            {
                var radiusSquared = (normalizedFieldX * normalizedFieldX + normalizedFieldY * normalizedFieldY)
                    * maxField * maxField;
                if (radiusSquared <= ordered[0].Y * ordered[0].Y) return PupilVignetting.FromField(ordered[0]);
                for (var i = 1; i < ordered.Length; i++)
                {
                    var upperSquared = ordered[i].Y * ordered[i].Y;
                    if (radiusSquared > upperSquared) continue;
                    var lowerSquared = ordered[i - 1].Y * ordered[i - 1].Y;
                    var fraction = (radiusSquared - lowerSquared) / (upperSquared - lowerSquared);
                    var lower = PupilVignetting.FromField(ordered[i - 1]);
                    var upper = PupilVignetting.FromField(ordered[i]);
                    return new(
                        lower.DecenterX + fraction * (upper.DecenterX - lower.DecenterX),
                        lower.DecenterY + fraction * (upper.DecenterY - lower.DecenterY),
                        lower.CompressionX + fraction * (upper.CompressionX - lower.CompressionX),
                        lower.CompressionY + fraction * (upper.CompressionY - lower.CompressionY),
                        lower.AngleDegrees + fraction * (upper.AngleDegrees - lower.AngleDegrees));
                }
                return PupilVignetting.FromField(ordered[^1]);
            }
        }
        // Compare in field-definition units. Normalizing each row separately
        // can break an exact midpoint tie (e.g. -17.5 between -25 and -10)
        // through rounding and select a different row from native tracing.
        var actualX = maxField <= 1e-15 ? normalizedFieldX : normalizedFieldX * maxField;
        var actualY = maxField <= 1e-15 ? normalizedFieldY : normalizedFieldY * maxField;
        var nearest = _optic.Fields
            .Select((field, index) =>
            {
                var dx = field.X - actualX;
                var dy = field.Y - actualY;
                return (Field: field, Index: index, Distance: (dx * dx) + (dy * dy));
            })
            .OrderBy(candidate => candidate.Distance)
            .ThenBy(candidate => candidate.Index)
            .First().Field;
        return PupilVignetting.FromField(nearest);
    }

    private double MaximumField()
    {
        return ExtendedSourceFieldRadius ?? FieldCoordinates.MaximumRadius(_optic.Fields);
    }

    private double PrimaryWavelengthMicrometers()
    {
        return (_optic.Wavelengths.FirstOrDefault(wavelength => wavelength.IsPrimary)
            ?? _optic.Wavelengths.FirstOrDefault())?.Micrometers ?? 0.5876;
    }

    private static void ValidateNormalized(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value < -1.0 - NormalizedCoordinateTolerance || value > 1.0 + NormalizedCoordinateTolerance)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Normalized coordinates must be finite values in [-1, 1].");
        }
    }
}

public sealed class FieldAimingException : InvalidOperationException
{
    public FieldAimingException(string message) : base(message) { }
}

public sealed class RayAimingException : InvalidOperationException
{
    public RayAimingException(int stopSurfaceNumber, int iterations, double residual)
        : base($"Ray aiming did not converge at stop surface {stopSurfaceNumber} after {iterations} iterations; residual={residual:G6} mm.")
    {
        StopSurfaceNumber = stopSurfaceNumber;
        Iterations = iterations;
        Residual = residual;
    }

    public int StopSurfaceNumber { get; }

    public int Iterations { get; }

    public double Residual { get; }
}
