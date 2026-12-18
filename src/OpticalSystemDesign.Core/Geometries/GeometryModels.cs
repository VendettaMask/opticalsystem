using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Geometries;

public sealed class PlaneGeometry(Vector3D? referenceIncidenceNormal = null) : IGeometry
{
    public string Kind => "plane";
    /// <summary>Incoming reference-frame normal for a retained coordinate break's report angle; intersection normal remains the local Z axis.</summary>
    public Vector3D? ReferenceIncidenceNormal { get; } = referenceIncidenceNormal;

    public double Sag(double x, double y) => 0;

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        // A coordinate break can start on the ray's launch plane even when
        // the transformed plane is tangent to the ray. Retain its zero step.
        if (ReferenceIncidenceNormal is not null && origin.Z == 0 && Math.Abs(direction.Z) < 1e-12
            && GeometryIntersectionSolver.IsFinite(origin) && GeometryIntersectionSolver.IsFiniteNonZero(direction))
            return new(IntersectionStatus.Tangent, 0, origin, new(0, 0, 1), 0, 0, double.PositiveInfinity);
        return default(RotationalSurfaceEquation).Intersect(origin, direction);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => new(0, 0, 1);

    public IGeometry Clone() => new PlaneGeometry(ReferenceIncidenceNormal);
}

public sealed class PlaneGratingGeometry : IGratingGeometry
{
    private readonly PlaneGeometry _plane = new();

    public PlaneGratingGeometry(int gratingOrder, double gratingPeriodMicrometers, double grooveOrientationAngleRadians)
    {
        if (double.IsNaN(gratingPeriodMicrometers) || gratingPeriodMicrometers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gratingPeriodMicrometers));
        }

        GratingOrder = gratingOrder;
        GratingPeriodMicrometers = gratingPeriodMicrometers;
        GrooveOrientationAngleRadians = grooveOrientationAngleRadians;
    }

    public string Kind => "plane_grating";

    public int GratingOrder { get; }

    public double GratingPeriodMicrometers { get; }

    public double GrooveOrientationAngleRadians { get; }

    public double ParaxialRadius => double.PositiveInfinity;

    public double Sag(double x, double y) => _plane.Sag(x, y);

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction) =>
        _plane.DistanceToIntersection(origin, direction);

    public Vector3D SurfaceNormal(Vector3D localPoint) => _plane.SurfaceNormal(localPoint);

    public Vector3D GratingVector(Vector3D localPoint) => new(
        -Math.Sin(GrooveOrientationAngleRadians),
        Math.Cos(GrooveOrientationAngleRadians),
        0);

    public IGeometry Clone() => new PlaneGratingGeometry(
        GratingOrder,
        GratingPeriodMicrometers,
        GrooveOrientationAngleRadians);
}

public sealed class StandardGratingGeometry : IGratingGeometry
{
    public StandardGratingGeometry(
        double radius,
        double conic,
        int gratingOrder,
        double gratingPeriodMicrometers,
        double grooveOrientationAngleRadians)
    {
        if (double.IsNaN(gratingPeriodMicrometers) || gratingPeriodMicrometers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gratingPeriodMicrometers));
        }

        Base = new StandardGeometry(radius, conic);
        GratingOrder = gratingOrder;
        GratingPeriodMicrometers = gratingPeriodMicrometers;
        GrooveOrientationAngleRadians = grooveOrientationAngleRadians;
    }

    public string Kind => "standard_grating";

    public StandardGeometry Base { get; }

    public int GratingOrder { get; }

    public double GratingPeriodMicrometers { get; }

    public double GrooveOrientationAngleRadians { get; }

    public double ParaxialRadius => Base.Radius;

    public double Sag(double x, double y) => Base.Sag(x, y);

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction) =>
        Base.DistanceToIntersection(origin, direction);

    public Vector3D SurfaceNormal(Vector3D localPoint) => Base.SurfaceNormal(localPoint);

    public Vector3D GratingVector(Vector3D localPoint)
    {
        var radius = Base.Radius;
        var radialSquared = (localPoint.X * localPoint.X) + (localPoint.Y * localPoint.Y);
        var root = Math.Sqrt(1 - ((1 + Base.Conic) * radialSquared / (radius * radius)));
        var denominator = radius * root;
        var rawNormal = Normalize(new Vector3D(
            localPoint.X / denominator,
            localPoint.Y / denominator,
            -1));
        var cosine = Math.Cos(GrooveOrientationAngleRadians);
        var sine = Math.Sin(GrooveOrientationAngleRadians);
        var tangent = Normalize(new Vector3D(
            cosine,
            sine,
            ((localPoint.X * cosine) + (localPoint.Y * sine)) / denominator));
        return -Normalize(Cross(rawNormal, tangent));
    }

    public IGeometry Clone() => new StandardGratingGeometry(
        Base.Radius,
        Base.Conic,
        GratingOrder,
        GratingPeriodMicrometers,
        GrooveOrientationAngleRadians);

    private static Vector3D Cross(Vector3D left, Vector3D right) => new(
        (left.Y * right.Z) - (left.Z * right.Y),
        (left.Z * right.X) - (left.X * right.Z),
        (left.X * right.Y) - (left.Y * right.X));

    private static Vector3D Normalize(Vector3D vector)
    {
        var length = vector.Length;
        return length <= 1e-15 ? new Vector3D(double.NaN, double.NaN, double.NaN) : vector / length;
    }
}

public sealed partial class StandardGeometry : NotifyObject, IGeometry
{
    internal const double ConicDomainTolerance = 1e-12;
    private double _radius;
    private double _conic;

    public StandardGeometry(double radius, double conic = 0)
    {
        Radius = radius;
        Conic = conic;
    }

    public string Kind => "standard";

    public double Radius
    {
        get => _radius;
        set => SetProperty(ref _radius, NumericParameterGuard.RequireNotNaN(value, nameof(Radius)));
    }

    public double Conic
    {
        get => _conic;
        set => SetProperty(ref _conic, NumericParameterGuard.RequireFinite(value, nameof(Conic)));
    }

    public double Sag(double x, double y)
    {
        return RotationalSurfaceEquation.StandardSag(Radius, Conic, x, y);
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return new RotationalSurfaceEquation { Kind = 1, Radius = Radius, Conic = Conic }.Intersect(origin, direction);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint)
    {
        return RotationalSurfaceEquation.StandardNormal(Radius, Conic, localPoint);
    }

    internal IntersectionResult IntersectFromObjectCone(Vector3D origin, Vector3D direction)
    {
        var k = 1 + Conic;
        if (!(k > 0) || Math.Abs(Radius) < 1e-12 || !double.IsFinite(Radius))
            return DistanceToIntersection(origin, direction);

        // A launch inside a closed conic has one forward exit. The exit can be
        // beyond the equator where the vertex sag is on the other branch.
        var c = ImplicitConic(origin);
        if (!(c < 0)) return DistanceToIntersection(origin, direction);
        var a = direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z;
        var b = origin.X * direction.X + origin.Y * direction.Y + (k * origin.Z - Radius) * direction.Z;
        var root = Math.Sqrt(b * b - a * c);
        var distance = b >= 0 ? -c / (b + root) : (root - b) / a;
        if (!double.IsFinite(distance)) return IntersectionResult.Failure(IntersectionStatus.InvalidInput);
        var point = origin + direction * distance;
        var normal = SurfaceNormal(point);
        if (!GeometryIntersectionSolver.IsFiniteNonZero(normal))
            return IntersectionResult.Failure(IntersectionStatus.InvalidNormal);
        var residual = point.X * point.X + point.Y * point.Y + point.Z * (k * point.Z - 2 * Radius);
        var incidence = Math.Abs(normal.X * direction.X + normal.Y * direction.Y + normal.Z * direction.Z);
        return new IntersectionResult(IntersectionStatus.Success, distance, point, normal,
            Math.Abs(residual), 0, 1 / incidence);
    }

    internal bool IsInsideClosedConic(Vector3D point) =>
        Conic > -1 && double.IsFinite(Radius) && Math.Abs(Radius) >= 1e-12 && ImplicitConic(point) < 0;

    private double ImplicitConic(Vector3D point) =>
        point.X * point.X + point.Y * point.Y + point.Z * ((1 + Conic) * point.Z - 2 * Radius);

    public IGeometry Clone() => new StandardGeometry(Radius, Conic);

    internal static IntersectionResult NewtonSolveDistance(
        Vector3D origin,
        Vector3D direction,
        Func<double, double, double> sag,
        Func<Vector3D, Vector3D> normal) =>
        GeometryIntersectionSolver.Solve(origin, direction, sag, normal);
}

public sealed class EvenAsphereGeometry : IGeometry
{
    public EvenAsphereGeometry(double radius, double conic, IReadOnlyList<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Base = new StandardGeometry(radius, conic);
        Coefficients = Array.AsReadOnly(coefficients.ToArray());
    }

    public string Kind => "even_asphere";

    public StandardGeometry Base { get; }

    public IReadOnlyList<double> Coefficients { get; }

    public double Sag(double x, double y)
    {
        if (Coefficients.Count <= 10) return RotationalSurfaceEquation.From(this).Sag(x, y);
        var r2 = x * x + y * y; var sag = Base.Sag(x, y); var power = r2;
        foreach (var coefficient in Coefficients) { sag += coefficient * power; power *= r2; }
        return sag;
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return Coefficients.Count <= 10 ? RotationalSurfaceEquation.From(this).Intersect(origin, direction)
            : StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint)
    {
        if (Coefficients.Count <= 10) return RotationalSurfaceEquation.From(this).Normal(localPoint);
        var r2 = localPoint.X * localPoint.X + localPoint.Y * localPoint.Y;
        var curvature = Math.Abs(Base.Radius) < 1e-12 || double.IsInfinity(Base.Radius) ? 0 : 1 / Base.Radius;
        var rootArgument = 1 - (1 + Base.Conic) * curvature * curvature * r2;
        if (rootArgument < -StandardGeometry.ConicDomainTolerance)
            return new Vector3D(double.NaN, double.NaN, double.NaN);
        var root = Math.Sqrt(Math.Max(0, rootArgument));
        var polynomialDerivative = 0d;
        var power = 1d;
        for (var i = 0; i < Coefficients.Count; i++)
        {
            polynomialDerivative += 2 * (i + 1) * Coefficients[i] * power;
            power *= r2;
        }
        // Differentiate the exact sag rather than subtracting nearby sag
        // values. Retain a finite limiting normal at the conic domain rim.
        var slope = root == 0 ? curvature : curvature / root + polynomialDerivative;
        var normal = new Vector3D(-localPoint.X * slope, -localPoint.Y * slope, root == 0 ? 0 : 1);
        return normal / normal.Length;
    }

    public IGeometry Clone() => new EvenAsphereGeometry(Base.Radius, Base.Conic, Coefficients);
}

public sealed class OddAsphereGeometry : IGeometry
{
    public OddAsphereGeometry(double radius, double conic, IReadOnlyList<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Base = new StandardGeometry(radius, conic);
        Coefficients = Array.AsReadOnly(coefficients.ToArray());
    }

    public string Kind => "odd_asphere";

    public StandardGeometry Base { get; }

    public IReadOnlyList<double> Coefficients { get; }

    public double Sag(double x, double y)
    {
        var r = Math.Sqrt((x * x) + (y * y));
        var sag = Base.Sag(x, y);
        var power = r;
        foreach (var coefficient in Coefficients)
        {
            sag += coefficient * power;
            power *= r;
        }

        return sag;
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint)
    {
        return GeometryMath.FiniteDifferenceNormal(Sag, localPoint);
    }

    public IGeometry Clone() => new OddAsphereGeometry(Base.Radius, Base.Conic, Coefficients);
}

public sealed class BiconicGeometry : IGeometry
{
    public BiconicGeometry(double radiusX, double radiusY, double conicX = 0, double conicY = 0)
    {
        RadiusX = radiusX;
        RadiusY = radiusY;
        ConicX = conicX;
        ConicY = conicY;
    }

    public string Kind => "biconic";

    public double RadiusX { get; }

    public double RadiusY { get; }

    public double ConicX { get; }

    public double ConicY { get; }

    public double Sag(double x, double y)
    {
        var curvatureX = Curvature(RadiusX);
        var curvatureY = Curvature(RadiusY);
        var numerator = (curvatureX * x * x) + (curvatureY * y * y);
        if (Math.Abs(numerator) <= 1e-30)
        {
            return 0;
        }

        var rootArgument = 1.0
            - ((1.0 + ConicX) * curvatureX * curvatureX * x * x)
            - ((1.0 + ConicY) * curvatureY * curvatureY * y * y);
        if (rootArgument < -StandardGeometry.ConicDomainTolerance)
        {
            return double.NaN;
        }

        return numerator / (1.0 + Math.Sqrt(Math.Max(0, rootArgument)));
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new BiconicGeometry(RadiusX, RadiusY, ConicX, ConicY);

    private static double Curvature(double radius) => Math.Abs(radius) < 1e-12 || double.IsInfinity(radius)
        ? 0
        : 1.0 / radius;
}

public sealed class SeparableBiconicGeometry : IGeometry
{
    public SeparableBiconicGeometry(double radiusX, double radiusY, double conicX = 0, double conicY = 0)
    {
        RadiusX = radiusX;
        RadiusY = radiusY;
        ConicX = conicX;
        ConicY = conicY;
    }

    public string Kind => "separable_biconic";

    public double RadiusX { get; }

    public double RadiusY { get; }

    public double ConicX { get; }

    public double ConicY { get; }

    public double Sag(double x, double y)
    {
        return new StandardGeometry(RadiusX, ConicX).Sag(x, 0)
            + new StandardGeometry(RadiusY, ConicY).Sag(0, y);
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new SeparableBiconicGeometry(RadiusX, RadiusY, ConicX, ConicY);
}

public sealed class ToroidalGeometry : IGeometry
{
    public ToroidalGeometry(double tangentialRadius, double sagittalRadius, double conic = 0,
        IReadOnlyList<double>? coefficients = null)
    {
        TangentialRadius = tangentialRadius;
        SagittalRadius = sagittalRadius;
        Conic = conic;
        Coefficients = Array.AsReadOnly(coefficients?.ToArray() ?? Array.Empty<double>());
    }

    public string Kind => "toroidal";

    public double TangentialRadius { get; }

    public double SagittalRadius { get; }

    public double Conic { get; }

    public IReadOnlyList<double> Coefficients { get; }

    public double Sag(double x, double y)
    {
        const double epsilon = 1e-14;
        var yzSag = 0.0;
        if (!double.IsInfinity(TangentialRadius) && Math.Abs(TangentialRadius) > epsilon)
        {
            var curvature = 1.0 / TangentialRadius;
            var root = 1.0 - ((1 + Conic) * curvature * curvature * y * y);
            if (root < 0) return double.NaN;
            yzSag = (curvature * y * y) / (1.0 + Math.Sqrt(root));
        }

        var ySquared = y * y;
        var power = ySquared;
        foreach (var coefficient in Coefficients)
        {
            yzSag += coefficient * power;
            power *= ySquared;
        }

        if (double.IsInfinity(SagittalRadius) || Math.Abs(SagittalRadius) <= epsilon)
        {
            return yzSag;
        }

        var offset = SagittalRadius - yzSag;
        var radicand = (offset * offset) - (x * x);
        if (radicand < 0)
        {
            return double.NaN;
        }

        if (x == 0) return yzSag;
        // Rationalize the radius subtraction: a nearly cylindrical toroid may
        // have a rotation radius many orders larger than its actual sag.
        return yzSag + x * x / (offset + Math.CopySign(Math.Sqrt(radicand), offset));
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint)
    {
        if (Conic != 0 || Coefficients.Count > 0)
            return GeometryMath.FiniteDifferenceNormal(Sag, localPoint);
        var curvature = double.IsInfinity(TangentialRadius) || Math.Abs(TangentialRadius) <= 1e-14
            ? 0 : 1 / TangentialRadius;
        var ySlopeNumerator = curvature * localPoint.Y;
        var profileRoot = Math.Sqrt(1 - ySlopeNumerator * ySlopeNumerator);
        if (double.IsInfinity(SagittalRadius) || Math.Abs(SagittalRadius) <= 1e-14)
            return new Vector3D(0, -ySlopeNumerator, profileRoot);
        var profileSag = curvature * localPoint.Y * localPoint.Y / (1 + profileRoot);
        var offset = SagittalRadius - profileSag;
        var rotationRoot = Math.Sqrt(offset * offset - localPoint.X * localPoint.X);
        var normal = new Vector3D(-Math.CopySign(1, offset) * localPoint.X * profileRoot,
            -Math.Abs(offset) * ySlopeNumerator, rotationRoot * profileRoot);
        return normal / normal.Length;
    }

    public IGeometry Clone() => new ToroidalGeometry(TangentialRadius, SagittalRadius, Conic, Coefficients);
}

public sealed class PolynomialGeometry : IGeometry
{
    public PolynomialGeometry(IReadOnlyDictionary<(int X, int Y), double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Coefficients =
            new System.Collections.ObjectModel.ReadOnlyDictionary<(int X, int Y), double>(
                new Dictionary<(int X, int Y), double>(coefficients));
    }

    public string Kind => "polynomial";

    public IReadOnlyDictionary<(int X, int Y), double> Coefficients { get; }

    public double Sag(double x, double y)
    {
        return Coefficients.Sum(term => term.Value * Math.Pow(x, term.Key.X) * Math.Pow(y, term.Key.Y));
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new PolynomialGeometry(Coefficients);
}

public sealed class ChebyshevGeometry : IGeometry
{
    public ChebyshevGeometry(IReadOnlyDictionary<(int XOrder, int YOrder), double> coefficients, double normalizationX = 1, double normalizationY = 1)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Coefficients =
            new System.Collections.ObjectModel.ReadOnlyDictionary<(int XOrder, int YOrder), double>(
                new Dictionary<(int XOrder, int YOrder), double>(coefficients));
        NormalizationX = Math.Max(1e-12, Math.Abs(normalizationX));
        NormalizationY = Math.Max(1e-12, Math.Abs(normalizationY));
    }

    public string Kind => "chebyshev";

    public IReadOnlyDictionary<(int XOrder, int YOrder), double> Coefficients { get; }

    public double NormalizationX { get; }

    public double NormalizationY { get; }

    public double Sag(double x, double y)
    {
        var xn = x / NormalizationX;
        var yn = y / NormalizationY;
        return Coefficients.Sum(term =>
            term.Value
            * GeometryMath.Chebyshev(term.Key.XOrder, xn)
            * GeometryMath.Chebyshev(term.Key.YOrder, yn));
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new ChebyshevGeometry(Coefficients, NormalizationX, NormalizationY);
}

public sealed class ZernikeGeometry : IGeometry
{
    public ZernikeGeometry(IReadOnlyDictionary<(int RadialOrder, int AzimuthalFrequency), double> coefficients, double pupilRadius = 1)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Coefficients =
            new System.Collections.ObjectModel.ReadOnlyDictionary<(int RadialOrder, int AzimuthalFrequency), double>(
                new Dictionary<(int RadialOrder, int AzimuthalFrequency), double>(coefficients));
        PupilRadius = Math.Max(1e-12, Math.Abs(pupilRadius));
    }

    public string Kind => "zernike";

    public IReadOnlyDictionary<(int RadialOrder, int AzimuthalFrequency), double> Coefficients { get; }

    public double PupilRadius { get; }

    public double Sag(double x, double y)
    {
        return Coefficients.Sum(term => term.Value * GeometryMath.Zernike(term.Key.RadialOrder, term.Key.AzimuthalFrequency, x, y, PupilRadius));
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new ZernikeGeometry(Coefficients, PupilRadius);
}

public sealed class ForbesQGeometry : IGeometry
{
    public ForbesQGeometry(double radius, double conic, double normalizationRadius, IReadOnlyList<double> qCoefficients)
    {
        ArgumentNullException.ThrowIfNull(qCoefficients);
        Base = new StandardGeometry(radius, conic);
        NormalizationRadius = Math.Max(1e-12, Math.Abs(normalizationRadius));
        QCoefficients = Array.AsReadOnly(qCoefficients.ToArray());
    }

    public string Kind => "forbes_q";

    public StandardGeometry Base { get; }

    public double NormalizationRadius { get; }

    public IReadOnlyList<double> QCoefficients { get; }

    // t = (r/R)². The correction starts with (1 - t)(q0 t + q1 t² + ...).
    internal double QuadraticSag => QCoefficients.ElementAtOrDefault(0) / NormalizationRadius / NormalizationRadius;
    internal double QuarticSag => (QCoefficients.ElementAtOrDefault(1) - QCoefficients.ElementAtOrDefault(0))
        / Math.Pow(NormalizationRadius, 4);

    public double Sag(double x, double y)
    {
        var rho = Math.Sqrt((x * x) + (y * y)) / NormalizationRadius;
        var rho2 = rho * rho;
        var correction = 0.0;
        for (var index = 0; index < QCoefficients.Count; index++)
        {
            var order = index + 1;
            var qBasis = Math.Pow(rho2, order) * (1.0 - rho2);
            correction += QCoefficients[index] * qBasis;
        }

        return Base.Sag(x, y) + correction;
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        return StandardGeometry.NewtonSolveDistance(origin, direction, Sag, SurfaceNormal);
    }

    public Vector3D SurfaceNormal(Vector3D localPoint) => GeometryMath.FiniteDifferenceNormal(Sag, localPoint);

    public IGeometry Clone() => new ForbesQGeometry(Base.Radius, Base.Conic, NormalizationRadius, QCoefficients);
}

public interface INonComputableGeometry
{
    string OriginalType { get; }

    string BlockingReason { get; }
}

public sealed class OpaqueGeometryPayload : IGeometry, INonComputableGeometry
{
    private readonly Serialization.ComponentSnapshot _payload;

    public OpaqueGeometryPayload(Serialization.ComponentSnapshot payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (string.IsNullOrWhiteSpace(payload.Kind))
        {
            throw new ArgumentException("Opaque geometry type cannot be empty.", nameof(payload));
        }

        _payload = ClonePayload(payload);
    }

    public string Kind => _payload.Kind;

    public string OriginalType => _payload.Kind;

    public string BlockingReason => _payload.Text.TryGetValue("opticalsystemdesign.blockingReason", out var reason)
        && !string.IsNullOrWhiteSpace(reason)
            ? reason
            : "当前版本不支持该几何；原始数据仅作为不可计算的 opaque payload 保存。";

    public Serialization.ComponentSnapshot Payload => ClonePayload(_payload);

    public double Sag(double x, double y) => throw CannotCompute("Sag");

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction) =>
        throw CannotCompute("光线交点");

    public Vector3D SurfaceNormal(Vector3D localPoint) => throw CannotCompute("表面法线");

    public IGeometry Clone() => new OpaqueGeometryPayload(_payload);

    private InvalidOperationException CannotCompute(string quantity) => new(
        $"不可计算几何“{OriginalType}”不能求取{quantity}。{BlockingReason}");

    private static Serialization.ComponentSnapshot ClonePayload(Serialization.ComponentSnapshot source) => new(
        source.Kind,
        new Dictionary<string, double>(source.Numbers, StringComparer.Ordinal),
        new Dictionary<string, string>(source.Text, StringComparer.Ordinal),
        source.Children?.ToDictionary(
            item => item.Key,
            item => ClonePayload(item.Value),
            StringComparer.Ordinal));
}

internal static class GeometryMath
{
    public static Vector3D FiniteDifferenceNormal(Func<double, double, double> sag, Vector3D localPoint)
    {
        const double step = 1e-5;
        var dzdx = (sag(localPoint.X + step, localPoint.Y) - sag(localPoint.X - step, localPoint.Y)) / (2 * step);
        var dzdy = (sag(localPoint.X, localPoint.Y + step) - sag(localPoint.X, localPoint.Y - step)) / (2 * step);
        var normal = new Vector3D(-dzdx, -dzdy, 1);
        return normal / normal.Length;
    }

    public static double Chebyshev(int order, double value)
    {
        if (order < 0)
        {
            return 0;
        }

        if (order == 0)
        {
            return 1;
        }

        if (order == 1)
        {
            return value;
        }

        var previous = 1.0;
        var current = value;
        for (var index = 2; index <= order; index++)
        {
            var next = (2 * value * current) - previous;
            previous = current;
            current = next;
        }

        return current;
    }

    public static double Zernike(int radialOrder, int azimuthalFrequency, double x, double y, double pupilRadius)
    {
        if (radialOrder < 0)
        {
            return 0;
        }

        var m = Math.Abs(azimuthalFrequency);
        if (m > radialOrder || ((radialOrder - m) % 2) != 0)
        {
            return 0;
        }

        var rho = Math.Sqrt((x * x) + (y * y)) / Math.Max(1e-12, pupilRadius);
        var theta = Math.Atan2(y, x);
        var radial = ZernikeRadial(radialOrder, m, rho);
        if (m == 0)
        {
            return radial;
        }

        return azimuthalFrequency >= 0
            ? radial * Math.Cos(m * theta)
            : radial * Math.Sin(m * theta);
    }

    private static double ZernikeRadial(int n, int m, double rho)
    {
        var value = 0.0;
        var max = (n - m) / 2;
        for (var k = 0; k <= max; k++)
        {
            var sign = (k % 2) == 0 ? 1.0 : -1.0;
            var numerator = Factorial(n - k);
            var denominator = Factorial(k) * Factorial((n + m) / 2 - k) * Factorial((n - m) / 2 - k);
            value += sign * numerator / denominator * Math.Pow(rho, n - (2 * k));
        }

        return value;
    }

    private static double Factorial(int value)
    {
        var result = 1.0;
        for (var index = 2; index <= value; index++)
        {
            result *= index;
        }

        return result;
    }
}
