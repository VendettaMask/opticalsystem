using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.Services;

public sealed record ParaxialTrace(
    IReadOnlyList<IReadOnlyList<double>> Heights,
    IReadOnlyList<IReadOnlyList<double>> Slopes);

public sealed record CardinalPointEstimate(
    double EffectiveFocalLength,
    double FrontFocalPosition,
    double BackFocalPosition,
    double FrontPrincipalPlanePosition,
    double BackPrincipalPlanePosition,
    double FrontNodalPlanePosition,
    double BackNodalPlanePosition,
    double FirstReferencePosition,
    double LastReferencePosition);

public sealed partial class Paraxial
{
    private readonly Optic _optic;

    public Paraxial(Optic optic)
    {
        _optic = optic;
    }

    public double EstimateEffectiveFocalLength()
    {
        EnsureComputable();
        var matrix = TraceMatrix(0, _optic.SurfaceGroup.Items.Count,
            PrimaryWavelengthNanometers(), out var determinant, gridFocalConvention: true);
        return FocalLength(matrix, determinant);
    }

    /// <summary>Reciprocal effective focal length from matrix C, finite at an exact plane system.</summary>
    public double EstimateOpticalPower()
    {
        EnsureComputable();
        var matrix = TraceMatrix(0, _optic.SurfaceGroup.Items.Count,
            PrimaryWavelengthNanometers(), out var determinant, gridFocalConvention: true);
        return -Math.CopySign(1, determinant) * matrix.C;
    }

    internal (double EquivalentLength, double ImageSpaceLength, double OpticalPower) EstimateFirstOrderFocalLengths()
    {
        EnsureComputable();
        var matrix = TraceMatrix(0, _optic.SurfaceGroup.Items.Count,
            PrimaryWavelengthNanometers(), out var determinant, gridFocalConvention: true);
        // The transfer matrix uses image-space slopes. The determinant's
        // magnitude is 1/n' for this air-referenced system, so f' = n' * f.
        var inverseImageIndex = Math.Abs(determinant);
        var power = -Math.CopySign(1, determinant) * matrix.C / inverseImageIndex;
        var imageSpaceLength = power == 0 ? double.PositiveInfinity : FocalLength(matrix, determinant);
        return (imageSpaceLength * inverseImageIndex, imageSpaceLength, power);
    }

    internal double ParaxialImageHeightObjectSlope(double imageHeight)
    {
        EnsureComputable();
        if (_optic.SurfaceGroup.Items.Count < 2)
            throw new InvalidOperationException("Paraxial image-height fields require an optical surface.");
        // At the primary paraxial focal plane, h = -det(M) * u / C.
        // Start after the object plane: its material is the incident medium,
        // not another refracting interface from an assumed unit index.
        var matrix = TraceMatrix(1, _optic.SurfaceGroup.Items.Count,
            PrimaryWavelengthNanometers(), out var determinant);
        if (!double.IsFinite(matrix.C) || Math.Abs(matrix.C) <= 1e-15
            || !double.IsFinite(determinant) || determinant == 0)
            throw new InvalidOperationException("Paraxial image-height fields require finite optical power and conjugate mapping.");
        return imageHeight * -matrix.C / determinant;
    }

    public double EstimateEffectiveFocalLengthBetweenSurfaces(int startSurface, int endSurface)
    {
        EnsureComputable();
        var surfaces = _optic.SurfaceGroup.Items;
        if (surfaces.Count == 0)
        {
            throw new InvalidOperationException("The optical system has no surfaces.");
        }

        var startIndex = startSurface <= 0
            ? 0
            : surfaces.ToList().FindIndex(surface => surface.Number == startSurface);
        if (startIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startSurface), startSurface, "Start surface was not found.");
        }

        var endIndex = endSurface <= 0
            ? surfaces.Count - 1
            : surfaces.ToList().FindIndex(surface => surface.Number == endSurface);
        if (endIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(endSurface), endSurface, "End surface was not found.");
        }

        if (endIndex < startIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(endSurface), endSurface, "End surface must be at or after start surface.");
        }

        var matrix = TraceMatrix(startIndex, endIndex + 1,
            PrimaryWavelengthNanometers(), out var determinant, gridFocalConvention: true);
        return FocalLength(matrix, determinant);
    }

    public double EstimateFNumber()
    {
        EnsureComputable();
        var focalLength = Math.Abs(EstimateEffectiveFocalLength());
        var apertureDiameter = EstimateEntrancePupilDiameter();
        return apertureDiameter <= 0 || focalLength <= 0 ? 0 : focalLength / apertureDiameter;
    }

    public double EstimateEntrancePupilDiameter()
    {
        EnsureComputable(validateGradient: false);
        var fallbackDiameter = _optic.SurfaceGroup.ApertureRadius() * 2.0;
        return _optic.Aperture.Kind switch
        {
            ApertureKind.FNumber => Math.Abs(EstimateEffectiveFocalLength()) / Math.Max(1e-12, _optic.Aperture.Value),
            ApertureKind.ParaxialWorkingFNumber => EntrancePupilDiameterFromWorkingFNumber(),
            ApertureKind.NumericalAperture => EntrancePupilDiameterFromObjectNumericalAperture(),
            ApertureKind.ObjectConeAngle => EntrancePupilDiameterFromObjectCone(),
            ApertureKind.FloatByStopSize => EntrancePupilDiameterFromStop(fallbackDiameter),
            _ => _optic.Aperture.Diameter(fallbackDiameter)
        };
    }

    private double EntrancePupilDiameterFromWorkingFNumber()
    {
        var surfaces = _optic.SurfaceGroup.Items;
        var fNumber = _optic.Aperture.Value;
        if (surfaces.Count < 3 || !double.IsFinite(fNumber) || fNumber <= 0)
            throw new InvalidOperationException("A positive paraxial working F-number and an optical surface are required.");
        if (HasNonaxialPupil)
            throw new NotSupportedException("Paraxial working F-number requires an axial pupil.");
        if (HasGradientIndex) ValidateGradientIndexSystem();

        // W = 1 / (2 n' |u'|) at the actual conjugates. Stop before refraction
        // by the image row. The matrix starts with an air-referenced object
        // slope, so |det(M)| = 1/n' also for an immersed image or a fold.
        var wave = PrimaryWavelengthNanometers();
        var system = TraceMatrix(0, surfaces.Count - 1, wave, out var determinant);
        var slopePerRadius = system.C;
        if (!ObjectConjugate.IsInfinite(surfaces[0]))
        {
            // For the on-axis point y0 = 0. A unit input slope gives
            // y(pupil) = Bstop / Astop, and output slope = Dsystem.
            var stop = surfaces.ToList().FindIndex(surface => surface.IsStop);
            if (stop <= 0 || stop >= surfaces.Count - 1)
                throw new InvalidOperationException("Paraxial working F-number requires a physical stop.");
            var pupil = TraceMatrix(0, stop, wave);
            if (Math.Abs(pupil.A) < 1e-12 || Math.Abs(pupil.B) <= 1e-15)
                throw new InvalidOperationException("The object must have a finite nonzero entrance-pupil distance.");
            slopePerRadius = system.D * pupil.A / pupil.B;
        }

        var diameter = Math.Abs(determinant / slopePerRadius) / fNumber;
        if (!double.IsFinite(diameter) || diameter <= 0)
            throw new InvalidOperationException("The paraxial marginal ray has no finite working F-number.");
        return diameter;
    }

    private double EntrancePupilDiameterFromObjectCone()
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (objectSurface is null || ObjectConjugate.IsInfinite(objectSurface))
            throw new InvalidOperationException("Object cone angle requires a finite object surface.");
        var distance = EstimateEntrancePupilLocation() - objectSurface.CoordinateSystem.Origin.Z;
        if (!(distance > 0) || _optic.Aperture.Value is <= 0 or > 180)
            throw new InvalidOperationException("Object cone angle requires a real entrance pupil and a half-angle in (0, 180] degrees.");

        // EPDI is the magnitude of the marginal-ray intercept on the paraxial
        // pupil plane. This scalar is separate from the angular launch domain.
        return 2 * distance * Math.Abs(Math.Tan(_optic.Aperture.Value * Math.PI / 180));
    }

    private double EntrancePupilDiameterFromStop(double stopDiameter)
    {
        var stopIndex = _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex < 0)
        {
            throw new InvalidOperationException("Float by stop size requires an aperture stop.");
        }
        if (HasGradientIndex) ValidateGradientIndexSystem(stopIndex);

        // y(stop) = A*y(object) + B*u(object). At the entrance pupil B/A
        // from the object, the transverse magnification to the stop is A.
        var magnification = TraceMatrix(0, stopIndex, PrimaryWavelengthNanometers()).A;
        if (!double.IsFinite(magnification) || Math.Abs(magnification) <= 1e-15)
        {
            throw new InvalidOperationException("The aperture stop has no finite entrance pupil diameter.");
        }

        return stopDiameter / Math.Abs(magnification);
    }

    private double EntrancePupilDiameterFromObjectNumericalAperture()
    {
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (objectSurface is null || ObjectConjugate.IsInfinite(objectSurface))
        {
            throw new InvalidOperationException("Object numerical aperture requires a finite object surface.");
        }

        var wavelength = PrimaryWavelengthNanometers();
        var objectIndex = objectSurface.MaterialAfter.RefractiveIndex(wavelength);
        var sine = _optic.Aperture.Value / objectIndex;
        if (!double.IsFinite(sine) || sine <= 0 || sine > 1)
        {
            throw new InvalidOperationException("Object numerical aperture divided by object-space index must be in (0, 1].");
        }

        var objectPosition = objectSurface.CoordinateSystem.Origin.Z;
        var distance = EstimateEntrancePupilLocation() - objectPosition;
        return 2 * distance * Math.Tan(Math.Asin(sine));
    }

    public double EstimateEntrancePupilLocation()
    {
        return EstimateEntrancePupilLocation(PrimaryWavelengthNanometers() / 1000.0);
    }

    public double EstimateEntrancePupilLocation(double wavelengthMicrometers)
    {
        EnsureComputable(validateGradient: false);
        if (!double.IsFinite(wavelengthMicrometers) || wavelengthMicrometers <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(wavelengthMicrometers),
                wavelengthMicrometers,
                "Wavelength must be finite and positive.");
        }

        var wavelengthNanometers = wavelengthMicrometers * 1000.0;
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        var stopIndex = _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        var endSurfaceExclusive = stopIndex < 0 ? _optic.SurfaceGroup.Items.Count : stopIndex;
        if (HasGradientIndex) ValidateGradientIndexSystem(endSurfaceExclusive);
        var matrix = TraceMatrix(0, endSurfaceExclusive, wavelengthNanometers);

        if (Math.Abs(matrix.A) < 1e-12)
        {
            return 0;
        }

        // TraceMatrix(0, ...) includes the virtual Object row's unit-index
        // incident convention. The pupil position is measured inside the actual
        // object medium: undo its 1/n angular factor before converting B/A into
        // a physical distance. Unit-index paths keep their exact old value.
        var objectIndex = objectSurface?.MaterialAfter.RefractiveIndex(wavelengthNanometers) ?? 1;
        var relativeLocation = objectIndex * (matrix.B / matrix.A);
        return ObjectConjugate.IsInfinite(objectSurface)
            ? relativeLocation
            : (objectSurface?.CoordinateSystem.Origin.Z ?? 0) + relativeLocation;
    }

    public CardinalPointEstimate EstimateCardinalPoints()
    {
        EnsureComputable();
        var positions = SurfacePositions();
        if (positions.Count == 0)
        {
            return new CardinalPointEstimate(0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        var matrix = TraceMatrix(0, _optic.SurfaceGroup.Items.Count,
            PrimaryWavelengthNanometers(), out var determinant, gridFocalConvention: true);
        var effectiveFocalLength = FocalLength(matrix, determinant);
        var axialFocalLength = Math.Abs(matrix.C) < 1e-12 ? 0 : -1.0 / matrix.C;
        var matrixStart = positions[0];
        var matrixEnd = matrixStart + _optic.SurfaceGroup.TotalTrack;
        var firstReference = positions.Count > 1 ? positions[1] : positions[0];
        var lastReference = positions[^1];
        var frontFocalPosition = Math.Abs(matrix.C) < 1e-12
            ? firstReference
            : matrixStart + (matrix.D / matrix.C);
        var backFocalPosition = Math.Abs(matrix.C) < 1e-12
            ? lastReference
            : matrixEnd - (matrix.A / matrix.C);
        // Positions remain in the original axial frame; focal length is signed
        // along outgoing propagation. The determinant also retains n/object:n/image.
        var frontPrincipalPlane = frontFocalPosition + determinant * axialFocalLength;
        var backPrincipalPlane = backFocalPosition - axialFocalLength;
        var frontNodalPlane = frontFocalPosition + effectiveFocalLength;
        var backNodalPlane = backFocalPosition - Math.Abs(determinant) * axialFocalLength;
        return new CardinalPointEstimate(
            effectiveFocalLength,
            frontFocalPosition,
            backFocalPosition,
            frontPrincipalPlane,
            backPrincipalPlane,
            frontNodalPlane,
            backNodalPlane,
            firstReference,
            lastReference);
    }

    public double EstimateExitPupilLocation() => EstimateExitPupilLocation(out _);

    internal double EstimateExitPupilLocation(out bool isAtInfinity) =>
        EstimateExitPupilLocation(PrimaryWavelengthNanometers() / 1000.0, out isAtInfinity);

    public double EstimateExitPupilLocation(double wavelengthMicrometers) =>
        EstimateExitPupilLocation(wavelengthMicrometers, out _);

    internal double EstimateExitPupilLocation(double wavelengthMicrometers, out bool isAtInfinity)
    {
        EnsureComputable();
        isAtInfinity = false;
        if (HasGridGradientPupil)
            return GridGradientPupil(wavelengthMicrometers).ImageAxialDistanceMillimeters;
        if (HasNonaxialPupil)
            return OpticalSystemDesign.Core.Analysis.ParabasalPupilEngine.Compute(_optic,
                new Wavelength { Nanometers = wavelengthMicrometers * 1000 }).ImageAxialDistanceMillimeters;
        var stopIndex = _optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        if (stopIndex < 0 || stopIndex >= _optic.SurfaceGroup.Items.Count - 1)
        {
            return 0;
        }

        var positions = SurfacePositions();
        var trace = TraceGeneric(
            new[] { 0.0 },
            new[] { 0.1 },
            positions[stopIndex],
            wavelengthMicrometers,
            stopIndex + 1);
        var finalHeight = trace.Heights[^1][0];
        var finalSlope = trace.Slopes[^1][0];
        if (!(Math.Abs(finalSlope) <= 1e-12)) return -finalHeight / finalSlope;
        isAtInfinity = double.IsFinite(finalHeight) && Math.Abs(finalHeight) > 1e-12;
        return 0;
    }

    public double EstimateExitPupilDiameter()
    {
        EnsureComputable();
        return EstimateExitPupilDiameter(PrimaryWavelengthNanometers() / 1000.0);
    }

    internal double ExitPupilFNumber()
    {
        var distance = EstimateExitPupilLocation(out var atInfinity);
        var diameter = EstimateExitPupilDiameter();
        var value = Math.Abs(distance / diameter);
        if (atInfinity || !double.IsFinite(value) || value <= 0)
            throw new OpticalSystemDesign.Core.Analysis.AnalysisDataUnavailableException("Working F-number",
                "the exit-pupil method requires a finite nonzero pupil distance and diameter");
        return value;
    }

    public double EstimateExitPupilDiameter(double wavelengthMicrometers)
    {
        EnsureComputable();
        if (HasGridGradientPupil)
            return GridGradientPupil(wavelengthMicrometers).DiameterMillimeters;
        if (HasNonaxialPupil)
            return OpticalSystemDesign.Core.Analysis.ParabasalPupilEngine.Compute(_optic,
                new Wavelength { Nanometers = wavelengthMicrometers * 1000 }).DiameterMillimeters;
        var marginal = MarginalRay(wavelengthMicrometers);
        var imageHeight = marginal.Heights[^1][0];
        var imageSlope = marginal.Slopes[^1][0];
        var pupilDistance = EstimateExitPupilLocation(wavelengthMicrometers, out var atInfinity);
        var shift = imageSlope * pupilDistance;
        var radius = imageHeight + shift;
        // When projection back to the pupil cancels at least half the
        // significant bits, evaluate the identical transverse magnification
        // using the known determinant of the stop-to-image transfer instead.
        var scale = Math.Abs(imageHeight) + Math.Abs(shift);
        if (!atInfinity && !HasGradientIndex && double.IsFinite(scale)
            && Math.Abs(radius) < Math.ScaleB(scale, -26))
        {
            var surfaces = _optic.SurfaceGroup.Items;
            var stop = surfaces.ToList().FindIndex(s => s.IsStop);
            if (stop > 0 && stop < surfaces.Count - 1)
            {
                // At z = -B/D the stop slope drops out of y + z*u.
                // Use the signed index ratio rather than A*D - B*C.
                var m = TraceMatrix(stop, surfaces.Count, wavelengthMicrometers * 1000,
                    out var determinant, includeTrailingTranslation: false);
                var z = -m.B / m.D;
                if (double.IsFinite(z) && double.IsFinite(m.D)
                    && Math.Abs(z - pupilDistance) <= Math.ScaleB(Math.Abs(pupilDistance), -44))
                {
                    var stable = 2 * marginal.Heights[stop][0] * determinant / m.D;
                    if (double.IsFinite(stable)) return stable;
                }
            }
        }
        return 2 * radius;
    }

    internal bool HasGridGradientPupil => _optic.SurfaceGroup.Items.Any(s =>
        s.MaterialAfter is GradientIndexMaterial { Profile: GridGradientIndexProfile })
        && _optic.SurfaceGroup.Items.Skip(1).Take(_optic.SurfaceGroup.Items.Count - 2).Any(s => s.IsStop);

    private OpticalSystemDesign.Core.Analysis.ParabasalPupilResult GridGradientPupil(double wavelengthMicrometers)
    {
        ValidateGradientIndexSystem();
        return OpticalSystemDesign.Core.Analysis.ParabasalPupilEngine.Compute(_optic,
            new Wavelength { Nanometers = wavelengthMicrometers * 1000 });
    }

    public ParaxialTrace TraceNormalizedPupil(
        double normalizedFieldY,
        IReadOnlyList<double> normalizedPupilY,
        double wavelengthMicrometers)
    {
        EnsureComputable();
        var positions = SurfacePositions();
        var firstSurfacePosition = positions.Count > 1 ? positions[1] : 0;
        var entrancePupilLocation = EstimateEntrancePupilLocation(wavelengthMicrometers);
        var entrancePupilRadius = EstimateEntrancePupilDiameter() / 2;
        var fieldY = normalizedFieldY * FieldCoordinates.MaximumRadius(_optic.Fields);
        var pupilHeights = normalizedPupilY.Select(pupil => pupil * entrancePupilRadius).ToArray();
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        var objectAtInfinity = ObjectConjugate.IsInfinite(objectSurface);
        double objectHeight;
        double objectPosition;
        double? infiniteFieldSlope = null;

        switch (_optic.FieldDefinition)
        {
            case FieldDefinitionKind.ObjectHeight:
                if (objectAtInfinity)
                {
                    throw new InvalidOperationException("Object-height fields require a finite object surface.");
                }

                objectHeight = -fieldY;
                objectPosition = objectSurface?.CoordinateSystem.Origin.Z ?? 0;
                break;
            case FieldDefinitionKind.ParaxialImageHeight:
            case FieldDefinitionKind.RealImageHeight:
                // A paraxial report uses the specified image height in its linear
                // conjugate mapping; real-ray aiming includes higher-order distortion.
                (objectHeight, objectPosition, var imageFieldSlope) = ParaxialImageObjectPosition(
                    fieldY,
                    entrancePupilLocation,
                    firstSurfacePosition,
                    objectSurface,
                    objectAtInfinity);
                infiniteFieldSlope = imageFieldSlope;
                break;
            default:
                var angleSlope = Math.Tan(fieldY * Math.PI / 180.0);
                objectPosition = objectAtInfinity
                    ? firstSurfacePosition
                    : objectSurface?.CoordinateSystem.Origin.Z ?? 0;
                objectHeight = -angleSlope * (entrancePupilLocation - objectPosition);
                infiniteFieldSlope = angleSlope;
                break;
        }

        var heights = pupilHeights.Select(pupilHeight => objectAtInfinity
            ? pupilHeight + objectHeight
            : objectHeight).ToArray();
        var slopes = pupilHeights.Select((pupilHeight, index) =>
        {
            if (objectAtInfinity && infiniteFieldSlope is { } fieldSlope)
                return fieldSlope;
            var denominator = entrancePupilLocation - objectPosition;
            return Math.Abs(denominator) <= 1e-15
                ? 0
                : (pupilHeight - heights[index]) / denominator;
        }).ToArray();
        return TraceGeneric(heights, slopes, objectPosition, wavelengthMicrometers);
    }

    public ParaxialTrace MarginalRay(double wavelengthMicrometers)
    {
        EnsureComputable();
        var positions = SurfacePositions();
        var firstSurfacePosition = positions.Count > 1 ? positions[1] : 0;
        var objectSurface = _optic.SurfaceGroup.Items.FirstOrDefault();
        if (ObjectConjugate.IsInfinite(objectSurface))
        {
            return TraceGeneric(
                new[] { EstimateEntrancePupilDiameter() / 2 },
                new[] { 0.0 },
                firstSurfacePosition - 10,
                wavelengthMicrometers);
        }

        var objectPosition = objectSurface?.CoordinateSystem.Origin.Z ?? 0;
        var pupilDistance = EstimateEntrancePupilLocation(wavelengthMicrometers) - objectPosition;
        var slope = Math.Abs(pupilDistance) <= 1e-15
            ? 0
            : EstimateEntrancePupilDiameter() / (2 * pupilDistance);
        return TraceGeneric(new[] { 0.0 }, new[] { slope }, objectPosition, wavelengthMicrometers);
    }

    public ParaxialTrace ChiefRay(double wavelengthMicrometers)
    {
        EnsureComputable();
        var maximumRadius = FieldCoordinates.MaximumRadius(_optic.Fields);
        var maximumField = _optic.Fields
            .OrderByDescending(field => (field.X * field.X) + (field.Y * field.Y))
            .FirstOrDefault();
        // Scalar paraxial rays describe the meridional plane of the radial field.
        var sign = maximumField is null ? 1 : Math.Sign(maximumField.Y != 0 ? maximumField.Y : maximumField.X);
        var normalizedY = maximumRadius <= 1e-15 ? 0 : sign;
        return TraceNormalizedPupil(normalizedY, new[] { 0.0 }, wavelengthMicrometers);
    }

    private (double Height, double Position, double Slope) ParaxialImageObjectPosition(
        double imageHeight,
        double entrancePupilLocation,
        double firstSurfacePosition,
        OpticalSurface? objectSurface,
        bool objectAtInfinity)
    {
        var objectPosition = objectAtInfinity ? firstSurfacePosition : objectSurface?.CoordinateSystem.Origin.Z ?? 0;
        var objectHeightUnit = -(entrancePupilLocation - objectPosition);
        if (objectAtInfinity && _optic.FieldDefinition == FieldDefinitionKind.ParaxialImageHeight)
        {
            var slope = ParaxialImageHeightObjectSlope(imageHeight);
            return (objectHeightUnit * slope, firstSurfacePosition, slope);
        }
        var trace = TraceGeneric(new[] { objectHeightUnit }, new[] { 1.0 }, objectPosition,
            PrimaryWavelengthNanometers() / 1000.0);
        var imageHeightUnit = trace.Heights[^1][0];
        if (Math.Abs(imageHeightUnit) <= 1e-15)
        {
            throw new InvalidOperationException("The paraxial image height cannot be resolved for this optical system.");
        }

        if (objectAtInfinity)
        {
            return (objectHeightUnit * imageHeight / imageHeightUnit, firstSurfacePosition, imageHeight / imageHeightUnit);
        }

        return (
            objectHeightUnit * imageHeight / imageHeightUnit,
            objectSurface?.CoordinateSystem.Origin.Z ?? 0,
            imageHeight / imageHeightUnit);
    }

    public ParaxialTrace TraceGeneric(
        IReadOnlyList<double> initialHeights,
        IReadOnlyList<double> initialSlopes,
        double initialZ,
        double wavelengthMicrometers,
        int startSurfaceIndex = 0)
    {
        EnsureComputable();
        return TraceGenericCore(
            initialHeights,
            initialSlopes,
            initialZ,
            wavelengthMicrometers,
            startSurfaceIndex,
            reverse: false);
    }

    public ParaxialTrace TraceGenericReverse(
        IReadOnlyList<double> initialHeights,
        IReadOnlyList<double> initialSlopes,
        double initialZ,
        double wavelengthMicrometers,
        int skipSurfaceCount = 0)
    {
        EnsureComputable();
        return TraceGenericCore(
            initialHeights,
            initialSlopes,
            initialZ,
            wavelengthMicrometers,
            skipSurfaceCount,
            reverse: true);
    }

    private ParaxialTrace TraceGenericCore(
        IReadOnlyList<double> initialHeights,
        IReadOnlyList<double> initialSlopes,
        double initialZ,
        double wavelengthMicrometers,
        int skipSurfaceCount,
        bool reverse)
    {
        if (HasGradientIndex)
            return TraceGradientGeneric(initialHeights, initialSlopes, initialZ, wavelengthMicrometers, skipSurfaceCount, reverse);
        if (initialHeights.Count != initialSlopes.Count)
        {
            throw new ArgumentException("Paraxial height and slope arrays must have equal length.");
        }

        var wavelengthNanometers = wavelengthMicrometers * 1000;
        var surfaces = _optic.SurfaceGroup.Items.ToArray();
        var positions = SurfacePositions().ToArray();
        var radii = surfaces
            .Select(ParaxialRadius)
            .ToArray();
        var indices = surfaces
            .Select(surface => surface.MaterialAfter.RefractiveIndex(wavelengthNanometers))
            .ToArray();
        if (reverse)
        {
            var imagePosition = positions[^1];
            surfaces = surfaces.Reverse().ToArray();
            positions = positions.Reverse().Select(position => imagePosition - position).ToArray();
            radii = radii.Reverse().Select(radius => -radius).ToArray();
            indices = indices
                .Select((_, index) => indices[(index + indices.Length - 1) % indices.Length])
                .Reverse()
                .ToArray();
        }

        var y = initialHeights.ToArray();
        var u = initialSlopes.ToArray();
        var z = initialZ;
        var heights = new List<IReadOnlyList<double>>(surfaces.Length);
        var slopes = new List<IReadOnlyList<double>>(surfaces.Length);

        for (var surfaceIndex = Math.Clamp(skipSurfaceCount, 0, surfaces.Length); surfaceIndex < surfaces.Length; surfaceIndex++)
        {
            var surface = surfaces[surfaceIndex];
            if (ReferenceEquals(surface, _optic.SurfaceGroup.Items[0]))
            {
                heights.Add(y.ToArray());
                slopes.Add(u.ToArray());
                continue;
            }

            var distance = positions[surfaceIndex] - z;
            for (var rayIndex = 0; rayIndex < y.Length; rayIndex++)
            {
                y[rayIndex] += distance * u[rayIndex];
            }

            z = positions[surfaceIndex];
            var indexBefore = indices[(surfaceIndex + indices.Length - 1) % indices.Length];
            var indexAfter = indices[surfaceIndex];
            var power = double.IsInfinity(radii[surfaceIndex])
                ? 0
                : (indexAfter - indexBefore) / radii[surfaceIndex];
            var reflective = surface.IsReflective
                || surface.InteractionModel is RefractiveReflectiveInteractionModel { IsReflective: true }
                || surface.InteractionModel is ThinLensInteractionModel { IsReflective: true };
            for (var rayIndex = 0; rayIndex < u.Length; rayIndex++)
            {
                u[rayIndex] = surface.InteractionModel switch
                {
                    ParaxialLensInteractionModel lens => (indexBefore * u[rayIndex] - y[rayIndex] * lens.PowerY) / indexAfter,
                    ThinLensInteractionModel thinLens when reflective =>
                        -u[rayIndex] + (y[rayIndex] / (indexBefore * thinLens.FocalLength)),
                    ThinLensInteractionModel thinLens =>
                        ((indexBefore * u[rayIndex]) - (y[rayIndex] / thinLens.FocalLength)) / indexAfter,
                    _ when reflective => -u[rayIndex] - (2 * y[rayIndex] / radii[surfaceIndex]),
                    _ => ((indexBefore * u[rayIndex]) - (y[rayIndex] * power)) / indexAfter
                };
                if (surface.InteractionModel is DiffractivePhaseInteractionModel phase)
                    u[rayIndex] += PhaseFirstOrderSlope(phase, wavelengthNanometers) * y[rayIndex]
                        / (reflective ? -indexBefore : indexAfter);
            }

            heights.Add(y.ToArray());
            slopes.Add(u.ToArray());
        }

        return new ParaxialTrace(heights, slopes);
    }

    private IReadOnlyList<double> SurfacePositions()
    {
        var surfaces = _optic.SurfaceGroup.Items;
        if (surfaces.Any(surface => Math.Abs(surface.CoordinateSystem.RotationXDegrees) > 1e-12
            || Math.Abs(surface.CoordinateSystem.RotationYDegrees) > 1e-12))
        {
            // Scalar paraxial coordinates follow the ordered prescription,
            // including signed thickness after a fold. World Z can be constant
            // along an entire arm and is not a propagation distance.
            var positions = new double[surfaces.Count];
            if (positions.Length > 0) positions[0] = surfaces[0].CoordinateSystem.Origin.Z;
            if (positions.Length > 1) positions[1] = surfaces[1].CoordinateSystem.Origin.Z;
            for (var index = 2; index < positions.Length; index++)
                positions[index] = positions[index - 1] + surfaces[index - 1].Thickness;
            return positions;
        }
        return surfaces
            .Select(surface => surface.CoordinateSystem.Origin.Z)
            .ToArray();
    }

    internal bool HasNonaxialPupil => _optic.SurfaceGroup.Items.Any(surface =>
        Math.Abs(surface.CoordinateSystem.RotationXDegrees) > 1e-12
        || Math.Abs(surface.CoordinateSystem.RotationYDegrees) > 1e-12
        || surface.Geometry is TiltedPlaneGeometry plane
            && (Math.Abs(plane.TangentX) > 1e-12 || Math.Abs(plane.TangentY) > 1e-12));

    private static double FocalLength(RayMatrix matrix, double determinant)
    {
        // Matrix slopes use the original +Z axis. Each reflection reverses
        // propagation, so -1/C alone reports the wrong sign after an odd count.
        return Math.Abs(matrix.C) < 1e-12 ? 0 : -Math.CopySign(1, determinant) / matrix.C;
    }

    internal static double ParaxialRadius(OpticalSurface surface)
    {
        if (surface.Geometry is NormalizedPolynomialGeometry polynomial)
        {
            var polynomialCurvature = polynomial.VertexMeridionalCurvature;
            return polynomialCurvature == 0 ? double.PositiveInfinity : 1 / polynomialCurvature;
        }
        if (surface.Geometry is GridSagGeometry grid)
        {
            var gridCurvature = grid.VertexMeridionalCurvature;
            return gridCurvature == 0 ? double.PositiveInfinity : 1 / gridCurvature;
        }
        if (surface.Geometry is ChebyshevSagGeometry chebyshev)
        {
            var chebyshevCurvature = chebyshev.VertexMeridionalCurvature;
            return chebyshevCurvature == 0 ? double.PositiveInfinity : 1 / chebyshevCurvature;
        }
        var radius = surface.IsPlane ? double.PositiveInfinity : surface.Radius;
        var geometry = Tolerancing.SurfaceFormPerturbation.ParaxialBase(surface.Geometry, out var formPower);
        var a2 = geometry switch
        {
            EvenAsphereGeometry even => even.Coefficients.ElementAtOrDefault(0),
            OddAsphereGeometry odd => odd.Coefficients.ElementAtOrDefault(1),
            ForbesQGeometry forbes => forbes.QuadraticSag,
            ForbesNormalSlopeGeometry forbes => forbes.QuadraticSag,
            ConcentricZoneGeometry zones => zones.Inner.Coefficients.ElementAtOrDefault(0),
            FringeSagGeometry fringe => fringe.Base.Coefficients.ElementAtOrDefault(0),
            _ => 0
        };
        a2 += formPower;
        if (a2 == 0) return radius;
        // z = c*r²/2 + A2*r² + O(r⁴). A plane base can still have
        // paraxial power; the higher asphere terms do not change that power.
        var curvature = (double.IsInfinity(radius) ? 0 : 1 / radius) + 2 * a2;
        return curvature == 0 ? double.PositiveInfinity : 1 / curvature;
    }

    private RayMatrix TraceMatrix(
        int startSurfaceInclusive,
        int endSurfaceExclusive,
        double wavelengthNanometers,
        bool includeTrailingTranslation = true)
        => TraceMatrix(startSurfaceInclusive, endSurfaceExclusive, wavelengthNanometers,
            out _, includeTrailingTranslation);

    private RayMatrix TraceMatrix(
        int startSurfaceInclusive,
        int endSurfaceExclusive,
        double wavelengthNanometers,
        out double determinant,
        bool includeTrailingTranslation = true,
        bool gridFocalConvention = false)
    {
        if (HasGradientIndex)
            return TraceGradientMatrix(startSurfaceInclusive, endSurfaceExclusive, wavelengthNanometers,
                includeTrailingTranslation, gridFocalConvention, out determinant);
        var matrix = RayMatrix.Identity;
        var currentIndex = startSurfaceInclusive <= 0
            ? 1.0
            : _optic.SurfaceGroup.Items[startSurfaceInclusive - 1]
                .MaterialAfter
                .RefractiveIndex(wavelengthNanometers);
        var initialIndex = currentIndex;
        var orientation = 1;

        for (var index = startSurfaceInclusive; index < endSurfaceExclusive; index++)
        {
            var surface = _optic.SurfaceGroup.Items[index];
            var radius = ParaxialRadius(surface);
            var nextIndex = surface.MaterialAfter.RefractiveIndex(wavelengthNanometers);
            var reflective = surface.IsReflective
                || surface.InteractionModel is RefractiveReflectiveInteractionModel { IsReflective: true }
                || surface.InteractionModel is ThinLensInteractionModel { IsReflective: true }
                || surface.InteractionModel is DiffractiveInteractionModel { IsReflective: true }
                || surface.InteractionModel is PhaseInteractionModel { IsReflective: true };
            matrix = surface.InteractionModel switch
            {
                ParaxialLensInteractionModel lens => PlanePower(matrix, lens.PowerY, currentIndex, nextIndex),
                ThinLensInteractionModel thinLens => ThinLens(
                    matrix,
                    thinLens.FocalLength,
                    currentIndex,
                    nextIndex,
                    reflective),
                _ when reflective => Reflect(matrix, radius),
                _ => Refract(matrix, radius, currentIndex, nextIndex)
            };
            if (surface.InteractionModel is DiffractivePhaseInteractionModel phase)
            {
                var slope = PhaseFirstOrderSlope(phase, wavelengthNanometers) / (reflective ? -currentIndex : nextIndex);
                matrix = matrix with { C = matrix.C + slope * matrix.A, D = matrix.D + slope * matrix.B };
            }
            if ((index != 0 || !ObjectConjugate.IsInfinite(surface))
                && (includeTrailingTranslation || index + 1 < endSurfaceExclusive))
            {
                matrix = Translate(matrix, surface.Thickness);
            }
            if (!reflective)
            {
                currentIndex = nextIndex;
            }
            else
            {
                orientation = -orientation;
            }
        }

        // Use the index ratio rather than A*D-B*C, which loses precision at
        // large defocus. Unit-index, even-reflection paths retain exactly 1.
        determinant = orientation * initialIndex / currentIndex;
        return matrix;
    }

    private double PrimaryWavelengthNanometers()
    {
        return (_optic.Wavelengths.FirstOrDefault(item => item.IsPrimary) ?? _optic.Wavelengths.FirstOrDefault())?.Nanometers
            ?? 587.6;
    }

    private void EnsureComputable(bool validateGradient = true)
    {
        OpticCapabilityPreflight.EnsureSupported(
            _optic,
            OpticCapabilityOperation.Analysis,
            "Paraxial / First Order");
        if (validateGradient && HasGradientIndex) ValidateGradientIndexSystem();
    }

    private static RayMatrix Refract(RayMatrix matrix, double radius, double indexBefore, double indexAfter)
    {
        if (Math.Abs(radius) < 1e-12 || double.IsInfinity(radius))
        {
            return matrix with
            {
                C = (indexBefore / indexAfter) * matrix.C,
                D = (indexBefore / indexAfter) * matrix.D
            };
        }

        var c = -(indexAfter - indexBefore) / (indexAfter * radius);
        var d = indexBefore / indexAfter;
        return new RayMatrix(
            matrix.A,
            matrix.B,
            (c * matrix.A) + (d * matrix.C),
            (c * matrix.B) + (d * matrix.D));
    }

    private static RayMatrix Reflect(RayMatrix matrix, double radius)
    {
        var c = Math.Abs(radius) < 1e-12 || double.IsInfinity(radius) ? 0 : -2 / radius;
        const double d = -1;
        return new RayMatrix(
            matrix.A,
            matrix.B,
            (c * matrix.A) + (d * matrix.C),
            (c * matrix.B) + (d * matrix.D));
    }

    private static RayMatrix ThinLens(
        RayMatrix matrix,
        double focalLength,
        double indexBefore,
        double indexAfter,
        bool reflective)
    {
        if (!double.IsFinite(focalLength) || Math.Abs(focalLength) < 1e-12)
        {
            throw new InvalidOperationException("Thin-lens focal length must be finite and non-zero.");
        }

        var c = reflective ? 1 / (indexBefore * focalLength) : -1 / (indexAfter * focalLength);
        var d = reflective ? -1 : indexBefore / indexAfter;
        return new RayMatrix(
            matrix.A,
            matrix.B,
            (c * matrix.A) + (d * matrix.C),
            (c * matrix.B) + (d * matrix.D));
    }

    private static RayMatrix PlanePower(RayMatrix matrix, double power, double before, double after) => new(
        matrix.A, matrix.B, (before * matrix.C - power * matrix.A) / after,
        (before * matrix.D - power * matrix.B) / after);

    private static double PhaseFirstOrderSlope(DiffractivePhaseInteractionModel phase, double wavelengthNanometers) =>
        phase.Profile.ParaxialGradient(1, wavelengthNanometers) * wavelengthNanometers * 1e-6 / (2 * Math.PI);

    private static RayMatrix Translate(RayMatrix matrix, double distance)
    {
        return new RayMatrix(
            matrix.A + (distance * matrix.C),
            matrix.B + (distance * matrix.D),
            matrix.C,
            matrix.D);
    }

    private sealed record RayMatrix(double A, double B, double C, double D)
    {
        public static RayMatrix Identity { get; } = new(1, 0, 0, 1);
    }
}
