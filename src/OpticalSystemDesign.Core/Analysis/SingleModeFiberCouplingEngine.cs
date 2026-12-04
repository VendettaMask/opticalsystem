using System.Numerics;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed record SingleModeFiberCouplingSettings(int Sampling = 32, int WavelengthNumber = 1,
    int FieldNumber = 1, bool IgnoreSource = true, double SourceNumericalAperture = .1,
    double ReceiverNumericalAperture = .1, bool Huygens = false);

public sealed record SingleModeFiberCouplingResult(Complex Amplitude, double SystemEfficiency)
{
    public double TheoreticalMaximumCoupling { get; init; }
    public double TotalCoupling => Amplitude.Magnitude * Amplitude.Magnitude;
    public double ReceiverEfficiency => SystemEfficiency > 0 ? TotalCoupling / SystemEfficiency
        : throw new InvalidOperationException("Receiver efficiency is undefined without transmitted power.");
}

/// <summary>Scalar, single-mode Gaussian angular-spectrum overlap, using real ray mapping and
/// phase-inclusive optical paths. The fast projection is analytic; Huygens projects the coherent
/// image field onto the receiver mode by converged quadrature. No intensity/spot proxy is used.
/// Current domain: axial point source, planar image, homogeneous endpoint media, NA/n &lt;= .25,
/// one-to-one nonsingular pupil mapping, and no polarization. Absolute carrier phase is chief referenced.</summary>
public static class SingleModeFiberCouplingEngine
{
    public static SingleModeFiberCouplingResult Compute(Optic source, SingleModeFiberCouplingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(settings);
        ComputationCancellation.ThrowIfCancellationRequested();
        if (settings.Sampling is < 32 or > 512 || (settings.Sampling & (settings.Sampling - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "Fiber pupil sampling must be 32, 64, 128, 256 or 512.");
        if (source.ImageSpaceAfocal) throw new NotSupportedException("Single-mode coupling requires a finite image plane.");
        if (settings.WavelengthNumber < 1 || settings.WavelengthNumber > source.Wavelengths.Count
            || settings.FieldNumber < 1 || settings.FieldNumber > source.Fields.Count)
            throw new ArgumentOutOfRangeException(nameof(settings), "Fiber wavelength/field does not exist.");
        var field = source.Fields[settings.FieldNumber - 1];
        if (field.X != 0 || field.Y != 0)
            throw new NotSupportedException("Fiber coupling currently supports the axial field; off-axis fiber alignment must be specified explicitly.");
        var optic = settings.IgnoreSource ? source : source.Clone();
        if (!settings.IgnoreSource) optic.Apodization = new UniformApodization();
        var surfaces = optic.SurfaceGroup.Items;
        var image = surfaces[^1];
        if (image.Geometry is not PlaneGeometry && !(image.Geometry is StandardGeometry g && (g.Radius == 0 || double.IsInfinity(g.Radius))))
            throw new NotSupportedException("Fiber coupling requires a planar image surface.");
        if (!settings.IgnoreSource && ObjectConjugate.IsInfinite(surfaces[0]))
            throw new NotSupportedException("A source fiber requires a finite object conjugate.");
        var wave = optic.Wavelengths[settings.WavelengthNumber - 1];
        var sourceIndex = surfaces[0].MaterialAfter.RefractiveIndex(wave.Nanometers);
        // The image surface's assigned medium is not the incident receiver medium.
        var imageIndex = image.MaterialBefore.RefractiveIndex(wave.Nanometers);
        static void Aperture(double na, double index)
        {
            if (!double.IsFinite(index) || index <= 0 || !double.IsFinite(na) || na <= 0 || na > .25 * index)
                throw new NotSupportedException("Scalar fiber modes require finite positive NA with NA/n <= .25.");
        }
        Aperture(settings.ReceiverNumericalAperture, imageIndex);
        if (!settings.IgnoreSource) Aperture(settings.SourceNumericalAperture, sourceIndex);
        var objectFrame = surfaces[0].CoordinateSystem; var imageFrame = image.CoordinateSystem;
        var generator = optic.SequentialRayTracer.RayGenerator;
        RealRay Launch(double x, double y) => generator.GenerateGeneric(0, 0, x, y, wave.Micrometers, aimAtStop: true).Rays.Single();
        RayTraceSample Image(RealRay launch, out bool transmitted)
        {
            var diagnostic = optic.SequentialRayTracer.DiagnoseApertures(launch, stopAtIncidentImage: true,
                ignoreScalarTransmission: true);
            transmitted = diagnostic.InsideAllApertures;
            return diagnostic.UnclippedImage ?? throw new InvalidOperationException("Fiber pupil ray failed geometric propagation.");
        }
        (double U, double V) SourceAngles(RealRay ray)
        { var d = objectFrame.ToLocalDirection(ray.Direction); return (sourceIndex * d.X, sourceIndex * d.Y); }
        (double U, double V) ImageAngles(RayTraceSample ray)
        {
            var d = imageFrame.ToLocalDirection(ray.Direction);
            if (Math.Abs(d.Z) < .5) throw new NotSupportedException("Fiber pupil contains grazing or backward image rays.");
            return (imageIndex * d.X, imageIndex * d.Y);
        }
        var chief = Image(Launch(0, 0), out _);
        var chiefDirection = imageFrame.ToLocalDirection(chief.Direction);
        var center = imageFrame.ToLocalPoint(chief.Position);
        if (Math.Abs(chiefDirection.X) > 1e-10 || Math.Abs(chiefDirection.Y) > 1e-10
            || Math.Abs(center.X) > 1e-9 || Math.Abs(center.Y) > 1e-9)
            throw new NotSupportedException("Current fiber alignment requires an axial chief ray at the image vertex.");
        static double Path(RayTraceSample ray) => ray.PhaseInclusiveOpticalPathLength ?? ray.CumulativeOpticalPathLength;
        var chiefPath = Path(chief); var wavelength = wave.Nanometers * 1e-6;
        var k = 2 * Math.PI / wavelength;
        double Determinant(double x, double y, double step, bool sourceAngles)
        {
            (double U, double V) Angles(double px, double py)
            { var launch = Launch(px, py); return sourceAngles ? SourceAngles(launch) : ImageAngles(Image(launch, out _)); }
            var a = Angles(x + step, y); var b = Angles(x - step, y);
            var c = Angles(x, y + step); var d = Angles(x, y - step);
            return ((a.U - b.U) * (c.V - d.V) - (a.V - b.V) * (c.U - d.U)) / (4 * step * step);
        }
        int? mappingSign = null;
        double Jacobian(double x, double y, bool sourceAngles)
        {
            var coarse = Determinant(x, y, 2e-4, sourceAngles);
            var fine = Determinant(x, y, 1e-4, sourceAngles);
            if (!double.IsFinite(fine) || Math.Abs(fine) < 1e-18 || Math.Abs(coarse - fine) > 1e-4 * Math.Abs(fine))
                throw new InvalidOperationException("Fiber pupil mapping is singular or its differential has not converged.");
            if (!sourceAngles)
            {
                if (mappingSign is { } sign && sign != Math.Sign(fine))
                    throw new NotSupportedException("Folded fiber pupil mapping requires a multi-branch diffraction calculation.");
                mappingSign = Math.Sign(fine);
            }
            return Math.Abs(fine);
        }
        double input = 0, transmittedPower = 0, unaberratedAmplitude = 0; var amplitude = Complex.Zero;
        var receiverNa = settings.ReceiverNumericalAperture;
        var receiverConstant = Math.Sqrt(2 / Math.PI) / receiverNa;
        var pupils = ApertureSampler.GenerateHuygensGaussianQuadrature(settings.Sampling);
        ComputationProgress.Report(ComputationStage.RayTracing, 0, pupils.Count);
        for (var pupilIndex = 0; pupilIndex < pupils.Count; pupilIndex++)
        {
            var pupil = pupils[pupilIndex];
            ComputationCancellation.ThrowIfCancellationRequested();
            var x = pupil.X; var y = pupil.Y; var area = Math.PI * pupil.Weight;
            var launch = Launch(x, y);
            var density = launch.Intensity;
            if (!settings.IgnoreSource)
            {
                var (u, v) = SourceAngles(launch); var na = settings.SourceNumericalAperture;
                density = 2 / (Math.PI * na * na) * Math.Exp(-2 * (u * u + v * v) / (na * na)) * Jacobian(x, y, true);
            }
            if (!double.IsFinite(density) || density < 0) throw new InvalidOperationException("Invalid fiber source power.");
            input += density * area;
            var ray = Image(launch, out var inside);
            if (!inside || density == 0)
            { ComputationProgress.Report(ComputationStage.RayTracing, pupilIndex + 1, pupils.Count); continue; }
            transmittedPower += density * area;
            var (ru, rv) = ImageAngles(ray);
            var projection = settings.Huygens ? GaussianProjection(ru / receiverNa) * GaussianProjection(rv / receiverNa)
                : Math.Exp(-(ru * ru + rv * rv) / (receiverNa * receiverNa));
            // A wavelet is continued to the receiver plane through its local eikonal. Subtract
            // the chief path before multiplying k to retain precision for long finite conjugates.
            var delta = chief.Position - ray.Position;
            var phasePath = (Path(ray) - chiefPath) + imageIndex * Dot(delta, ray.Direction);
            var (sin, cos) = Math.SinCos(k * phasePath);
            var overlap = Math.Sqrt(density * Jacobian(x, y, false)) * area * receiverConstant * projection;
            amplitude += new Complex(cos, sin) * overlap;
            unaberratedAmplitude += overlap;
            ComputationProgress.Report(ComputationStage.RayTracing, pupilIndex + 1, pupils.Count);
        }
        var normalization = settings.IgnoreSource ? input : 1;
        if (!double.IsFinite(input) || input <= 0 || !double.IsFinite(normalization) || normalization <= 0)
            throw new InvalidOperationException("No resolved positive fiber input power; increase sampling if the source mode is narrower than the pupil nodes.");
        amplitude /= Math.Sqrt(normalization);
        var result = new SingleModeFiberCouplingResult(amplitude, transmittedPower / normalization)
        { TheoreticalMaximumCoupling = unaberratedAmplitude * unaberratedAmplitude / normalization };
        if (!double.IsFinite(result.TotalCoupling) || result.TotalCoupling > result.SystemEfficiency * 1.01 + 1e-12)
            throw new InvalidOperationException("Fiber overlap exceeds transmitted power; increase pupil sampling or check pupil-map eligibility.");
        if (!double.IsFinite(result.TheoreticalMaximumCoupling) || result.TheoreticalMaximumCoupling > result.SystemEfficiency * 1.01 + 1e-12)
            throw new InvalidOperationException("Theoretical fiber overlap exceeds transmitted power; increase pupil sampling or check pupil-map eligibility.");
        return result;
    }

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    // Fourier projection of the real-space Gaussian receiver over +/-8 waist radii.
    // Reuse the shared Gauss rule, with separate orders as an actual convergence check.
    private static readonly (double T, double W)[][] GaussianRules = new[] { 16, 32, 64, 128, 256 }
        .Select(order => ApertureSampler.GenerateHuygensGaussianQuadrature(order, 4, 0)
            .Where((_, index) => index % 4 == 0).Select(p => (16 * p.X * p.X - 8, 16 * p.Weight * 4)).ToArray()).ToArray();
    private static double GaussianProjection(double angularRatio)
    {
        double previous = double.NaN;
        foreach (var rule in GaussianRules)
        {
            double value = 0;
            foreach (var (t, w) in rule) value += w * Math.Exp(-t * t) * Math.Cos(2 * angularRatio * t) / Math.Sqrt(Math.PI);
            if (double.IsFinite(previous) && Math.Abs(value - previous) <= 2e-11) return value;
            previous = value;
        }
        throw new InvalidOperationException("Huygens fiber-mode projection has not converged.");
    }
}
