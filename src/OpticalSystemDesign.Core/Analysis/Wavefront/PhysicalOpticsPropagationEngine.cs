using System.Numerics;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed record PhysicalOpticsBeamMetrics(double TotalPowerWatts, double PeakIrradianceWattsPerSquareMillimeter,
    double CentroidXMillimeters, double CentroidYMillimeters, double WidthXMillimeters, double WidthYMillimeters);

public sealed class PhysicalOpticsResult
{
    private readonly Complex[,] _field;
    internal PhysicalOpticsResult(Complex[,] field, PhysicalOpticsSettings settings, PhysicalOpticsBeamMetrics metrics,
        Vector3D gridOriginInEndSurface, Complex? receiverOverlap)
    { _field = field; Settings = settings; Metrics = metrics; GridOriginInEndSurface = gridOriginInEndSurface; ReceiverOverlap = receiverOverlap; }
    public PhysicalOpticsSettings Settings { get; }
    public PhysicalOpticsBeamMetrics Metrics { get; }
    public Vector3D GridOriginInEndSurface { get; }
    /// <summary>Integral of normalized receiver conjugate times the power-normalized output scalar field.</summary>
    public Complex? ReceiverOverlap { get; }
    public int Sampling => Settings.Sampling;
    public double PitchMillimeters => 2 * Settings.HalfWidthMillimeters / Sampling;
    public double Coordinate(int pixel) => (pixel + .5 - Sampling * .5) * PitchMillimeters;
    public Complex Field(int row, int column) => _field[row, column];
    public double SystemEfficiency => Metrics.TotalPowerWatts / Settings.SourcePowerWatts;
    public double TotalCoupling => ReceiverOverlap is { } amplitude ? amplitude.Magnitude * amplitude.Magnitude / Settings.SourcePowerWatts
        : throw new InvalidOperationException("Save a receiver mode before evaluating coupling.");
    public double ReceiverEfficiency => Metrics.TotalPowerWatts > 0 && ReceiverOverlap is { } amplitude
        ? amplitude.Magnitude * amplitude.Magnitude / Metrics.TotalPowerWatts
        : throw new InvalidOperationException("Receiver efficiency needs a configured mode and nonzero received power.");
}

/// <summary>Coherent scalar angular-spectrum propagation over actual parallel planes in one medium.
/// Handles physical aperture masks and the shared axial mode-2 lens phase. Other interfaces are rejected.</summary>
public static class PhysicalOpticsPropagationEngine
{
    public static PhysicalOpticsResult Compute(Optic optic, PhysicalOpticsSettings settings)
    {
        settings.Validate();
        var surfaces = optic.SurfaceGroup.Items;
        var start = surfaces.ToList().FindIndex(surface => surface.Number == settings.StartSurfaceNumber);
        var end = settings.EndSurfaceNumber == 0 ? surfaces.Count - 1
            : surfaces.ToList().FindIndex(surface => surface.Number == settings.EndSurfaceNumber);
        if (start < 1 || end < start || settings.WavelengthNumber > optic.Wavelengths.Count || settings.FieldNumber > optic.Fields.Count)
            throw new ArgumentOutOfRangeException(nameof(settings), "Physical-optics references do not exist in this optic.");
        var fieldPoint = optic.Fields[settings.FieldNumber - 1];
        if (fieldPoint.X != 0 || fieldPoint.Y != 0)
            throw new NotSupportedException("This plane solver currently requires an axial field.");
        var wavelengthNm = optic.Wavelengths[settings.WavelengthNumber - 1].Nanometers;
        var wavelength = wavelengthNm / 1_000_000;
        if (!double.IsFinite(wavelength) || wavelength <= 0) throw new ArgumentException("The selected wavelength must be finite and positive.");
        var medium = surfaces[start].MaterialBefore;
        if (medium.PropagationModel is not HomogeneousPropagationModel)
            throw new NotSupportedException("Physical plane propagation needs a homogeneous medium.");
        var n = medium.RefractiveIndex(wavelengthNm); var kappa = medium.ExtinctionCoefficient(wavelengthNm);
        if (!double.IsFinite(n) || n <= 0 || !double.IsFinite(kappa) || kappa < 0)
            throw new NotSupportedException("Physical plane propagation needs a passive finite medium index.");
        var index = new Complex(n, kappa);
        var frame = surfaces[start].CoordinateSystem;
        var axis = frame.ToGlobalDirection(new(0, 0, 1));
        var side = settings.Sampling; var pitch = 2 * settings.HalfWidthMillimeters / side;
        ValidateGaussianPhase(settings.SourceMode);
        if (settings.Receiver is { } receiverMode) ValidateGaussianPhase(receiverMode);
        // A represented angular component cannot cross the entire box between boundary checks.
        var transverseMaximum = Math.Sqrt(2) * wavelength / (2 * pitch * n);
        if (transverseMaximum >= .95)
            throw new NotSupportedException("This scalar grid requires propagating spatial frequencies; increase pixel pitch.");
        var maximumSlope = transverseMaximum / Math.Sqrt(1 - transverseMaximum * transverseMaximum);
        var maximumStep = .5 * settings.HalfWidthMillimeters / maximumSlope;
        var grid = new Complex[side, side];
        for (var row = 0; row < side; row++) for (var column = 0; column < side; column++)
            grid[row, column] = Gaussian(settings.SourceMode, Coordinate(column), Coordinate(row), wavelength, n)
                * Math.Sqrt(settings.SourcePowerWatts);
        ValidateBoundary(grid);
        var position = 0d; long gridWork = 0;
        for (var surfaceIndex = start; surfaceIndex <= end; surfaceIndex++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var surface = surfaces[surfaceIndex];
            ValidateSurface(surface);
            var localOrigin = frame.ToLocalPoint(surface.CoordinateSystem.Origin);
            var distance = localOrigin.Z - position;
            if (distance < -1e-10) throw new NotSupportedException("Backward physical plane propagation is not supported.");
            var requestedSteps = Math.Max(1, Math.Ceiling(Math.Max(0, distance) / maximumStep));
            if (!double.IsFinite(requestedSteps) || requestedSteps > 256)
                throw new ArgumentOutOfRangeException(nameof(settings), "Propagation exceeds the shared bounded grid-work budget.");
            var steps = (int)requestedSteps;
            if ((gridWork += (long)steps * side * side) > AnalysisResourceLimits.MaximumAnalysisRayWork)
                throw new ArgumentOutOfRangeException(nameof(settings), "Propagation exceeds the shared bounded grid-work budget.");
            if (distance > 0)
                for (var step = 0; step < steps; step++)
                {
                    grid = AngularSpectrumEngine.PropagateScalar(grid, pitch, pitch, wavelength, index, distance / steps);
                    ValidateBoundary(grid);
                }
            position = localOrigin.Z;
            for (var row = 0; row < side; row++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (var column = 0; column < side; column++)
                {
                    var point = surface.CoordinateSystem.ToLocalPoint(frame.ToGlobalPoint(new(Coordinate(column), Coordinate(row), position)));
                    if (surface.PhysicalAperture?.Contains(point) == false) { grid[row, column] = Complex.Zero; continue; }
                    if (surface.InteractionModel is ParaxialLensInteractionModel lens)
                    {
                        var path = lens.AxialPlaneWavePhaseMillimeters(point.X, point.Y, n);
                        if (grid[row, column].Magnitude * grid[row, column].Magnitude > settings.SourcePowerWatts * 1e-12)
                        {
                            var dx = lens.AxialPlaneWavePhaseMillimeters(point.X + pitch, point.Y, n) - path;
                            var dy = lens.AxialPlaneWavePhaseMillimeters(point.X, point.Y + pitch, n) - path;
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) > wavelength / 4)
                                throw new InvalidOperationException("The lens phase is undersampled; increase sampling.");
                        }
                        grid[row, column] *= Complex.FromPolarCoordinates(1, Math.Tau * Math.IEEERemainder(path / wavelength, 1));
                    }
                }
            }
        }
        var metrics = Moments(grid, pitch);
        var endCoordinates = surfaces[end].CoordinateSystem;
        var arrayOrigin = frame.ToGlobalPoint(new(0, 0, position));
        Complex? overlap = null;
        if (settings.Receiver is { } receiver)
        {
            Complex integral = 0; double norm = 0;
            for (var row = 0; row < side; row++) for (var column = 0; column < side; column++)
            {
                var point = endCoordinates.ToLocalPoint(frame.ToGlobalPoint(new(Coordinate(column), Coordinate(row), position)));
                var mode = Gaussian(receiver, point.X, point.Y, wavelength, n);
                integral += Complex.Conjugate(mode) * grid[row, column] * pitch * pitch;
                norm += mode.Magnitude * mode.Magnitude * pitch * pitch;
            }
            if (Math.Abs(norm - 1) > 1e-6) throw new InvalidOperationException("The receiver mode is unresolved or clipped by the calculation grid.");
            overlap = integral;
        }
        return new(grid, settings, metrics, endCoordinates.ToLocalPoint(arrayOrigin), overlap);

        double Coordinate(int pixel) => (pixel + .5 - side * .5) * pitch;
        void ValidateGaussianPhase(GaussianFieldMode mode)
        {
            foreach (var (radius, curvature) in new[] { (mode.RadiusXMillimeters, mode.CurvatureXMillimeters), (mode.RadiusYMillimeters, mode.CurvatureYMillimeters) })
                if (curvature != 0 && n * (8 * radius * pitch + pitch * pitch) / (2 * Math.Abs(curvature)) > wavelength / 4)
                    throw new InvalidOperationException("The Gaussian mode curvature is undersampled; increase sampling.");
        }
        void ValidateSurface(OpticalSurface surface)
        {
            var z = surface.CoordinateSystem.ToGlobalDirection(new(0, 0, 1));
            var origin = frame.ToLocalPoint(surface.CoordinateSystem.Origin);
            if ((z - axis).Length > 1e-10 || Math.Abs(origin.X) > 1e-10 || Math.Abs(origin.Y) > 1e-10
                || surface.Geometry is not PlaneGeometry && !(surface.Geometry is StandardGeometry standard && double.IsInfinity(standard.Radius))
                || surface.IsReflective || surface.ScatteringModel is not null || surface.CoatingModel is not NoneCoatingModel || surface.ReferencedCoating is not null
                || surface.InteractionModel is not (RefractiveReflectiveInteractionModel or ParaxialLensInteractionModel)
                || surface.InteractionModel is ParaxialLensInteractionModel { OpdMode: not 2 })
                throw new NotSupportedException("Physical plane propagation currently supports centered parallel planes, physical apertures and axial plane-wave phase lenses (mode 2).");
            foreach (var material in new[] { surface.MaterialBefore, surface.MaterialAfter })
                if (material.PropagationModel is not HomogeneousPropagationModel
                    || material.RefractiveIndex(wavelengthNm) != n || material.ExtinctionCoefficient(wavelengthNm) != kappa)
                    throw new NotSupportedException("Index-changing interfaces require a physical field boundary operator; they are not replaced by a phase approximation.");
        }
        void ValidateBoundary(Complex[,] values)
        {
            double total = 0, edge = 0; var border = Math.Max(2, side / 32);
            for (var row = 0; row < side; row++) for (var column = 0; column < side; column++)
            {
                var power = values[row, column].Magnitude * values[row, column].Magnitude;
                if (!double.IsFinite(power)) throw new ArithmeticException("Nonfinite physical-optics field power.");
                total += power;
                if (row < border || column < border || row >= side - border || column >= side - border) edge += power;
            }
            if (total > 0 && edge / total > 1e-6)
                throw new InvalidOperationException("The propagated beam reaches the finite grid boundary; increase width and sampling.");
        }
    }

    private static Complex Gaussian(GaussianFieldMode mode, double x, double y, double wavelength, double index)
    {
        x -= mode.CenterXMillimeters; y -= mode.CenterYMillimeters;
        var amplitude = Math.Sqrt(2 / (Math.PI * mode.RadiusXMillimeters * mode.RadiusYMillimeters))
            * Math.Exp(-x * x / (mode.RadiusXMillimeters * mode.RadiusXMillimeters) - y * y / (mode.RadiusYMillimeters * mode.RadiusYMillimeters));
        var phase = Math.PI * index / wavelength * ((mode.CurvatureXMillimeters == 0 ? 0 : x * x / mode.CurvatureXMillimeters)
            + (mode.CurvatureYMillimeters == 0 ? 0 : y * y / mode.CurvatureYMillimeters));
        return Complex.FromPolarCoordinates(amplitude, Math.IEEERemainder(phase, Math.Tau));
    }

    private static PhysicalOpticsBeamMetrics Moments(Complex[,] field, double pitch)
    {
        double weight = 0, cx = 0, cy = 0, mx = 0, my = 0, peak = 0; var side = field.GetLength(0);
        for (var row = 0; row < side; row++) for (var column = 0; column < side; column++)
        {
            var power = field[row, column].Magnitude * field[row, column].Magnitude;
            peak = Math.Max(peak, power); if (power == 0) continue;
            var x = (column + .5 - side * .5) * pitch; var y = (row + .5 - side * .5) * pitch;
            var next = weight + power; var dx = x - cx; var dy = y - cy;
            cx += power * dx / next; cy += power * dy / next;
            mx += power * dx * (x - cx); my += power * dy * (y - cy); weight = next;
        }
        return new(weight * pitch * pitch, peak, weight > 0 ? cx : double.NaN, weight > 0 ? cy : double.NaN,
            weight > 0 ? 2 * Math.Sqrt(Math.Max(0, mx / weight)) : double.NaN,
            weight > 0 ? 2 * Math.Sqrt(Math.Max(0, my / weight)) : double.NaN);
    }
}
