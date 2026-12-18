using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Phase;

/// <summary>Portable optically recorded surface hologram. The two complete construction lenses
/// supply both the recording eikonals and CMFV. No external paths or unrelated merit tables.
/// Current substrate is planar; recording systems have one field, one common wavelength and
/// a planar circular stop. Nested recording holograms and volume efficiency are not supported.</summary>
public sealed class ConstructedHologramPhaseProfile : IPhaseProfile
{
    public const int MaximumConstructionJsonLength = 2_000_000;
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, MaxDepth = 128 };
    private readonly ThreadLocal<RecordingBeam> _first, _second;
    public ConstructedHologramPhaseProfile(Optic first, Optic second, int order = 1)
        : this(Encode(first), Encode(second), order) { }
    public ConstructedHologramPhaseProfile(string firstJson, string secondJson, int order)
    {
        if (order is < -1_000_000 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(order));
        var first = Decode(firstJson); var second = Decode(secondJson);
        Validate(first); Validate(second);
        if (first.Wavelengths[0].Nanometers != second.Wavelengths[0].Nanometers)
            throw new ArgumentException("Hologram construction systems require the same wavelength.");
        FirstConstructionJson = firstJson; SecondConstructionJson = secondJson;
        FirstSystemName = first.Name; SecondSystemName = second.Name;
        ConstructionWavelengthNanometers = first.Wavelengths[0].Nanometers; Order = order;
        _first = new(() => new RecordingBeam(Decode(FirstConstructionJson)));
        _second = new(() => new RecordingBeam(Decode(SecondConstructionJson)));
    }
    public string Kind => "constructed_hologram";
    public double Efficiency => 1;
    public int Order { get; }
    public double ConstructionWavelengthNanometers { get; }
    public string FirstConstructionJson { get; }
    public string SecondConstructionJson { get; }
    public string FirstSystemName { get; }
    public string SecondSystemName { get; }
    public Optic CreateConstructionSystem(int number) => Decode(number switch
    { 1 => FirstConstructionJson, 2 => SecondConstructionJson, _ => throw new ArgumentOutOfRangeException(nameof(number)) });
    public ConstructedHologramPhaseProfile WithConstructionSystem(int number, Optic optic) => number switch
    { 1 => new(Encode(optic), SecondConstructionJson, Order), 2 => new(FirstConstructionJson, Encode(optic), Order), _ => throw new ArgumentOutOfRangeException(nameof(number)) };
    private double Factor => Order * 2 * Math.PI / (ConstructionWavelengthNanometers * 1e-6);
    public double Phase(double x, double y, double wavelengthNanometers)
    {
        var a = _first.Value!.At(x, y); var b = _second.Value!.At(x, y);
        return Finite(Factor * (a.RelativeOpticalPath - b.RelativeOpticalPath));
    }
    public (double Dx, double Dy) Gradient(double x, double y, double wavelengthNanometers)
    {
        var a = _first.Value!.At(x, y); var b = _second.Value!.At(x, y);
        return (Finite(Factor * (a.Momentum.X - b.Momentum.X)), Finite(Factor * (a.Momentum.Y - b.Momentum.Y)));
    }
    public double ParaxialGradient(double y, double wavelengthNanometers)
    {
        var center = Gradient(0, 0, wavelengthNanometers); const double h = 1e-4;
        if (Math.Abs(center.Dx) > 1e-8 || Math.Abs(center.Dy) > 1e-8)
            throw new NotSupportedException("Decentered recording beams require nonaxial first-order hologram transport.");
        var plus = Gradient(0, h, wavelengthNanometers).Dy; var minus = Gradient(0, -h, wavelengthNanometers).Dy;
        return Finite(y * (plus - minus) / (2 * h));
    }
    public IPhaseProfile Clone() => this; // immutable source bytes; tracing scratch is per thread
    private static string Encode(Optic optic)
    {
        ArgumentNullException.ThrowIfNull(optic); Validate(optic);
        var text = JsonSerializer.Serialize(optic.ToSnapshot(), Json);
        if (text.Length > MaximumConstructionJsonLength) throw new ArgumentException("Hologram construction system exceeds the portable payload limit.");
        return text;
    }
    private static Optic Decode(string text)
    {
        if (text is null || text.Length > MaximumConstructionJsonLength) throw new InvalidDataException("Invalid hologram construction payload size.");
        var snapshot = JsonSerializer.Deserialize<OpticSnapshot>(text, Json) ?? throw new InvalidDataException("Missing hologram construction system.");
        // Inspect the raw graph BEFORE validation/deserialization creates profiles, so malicious
        // nested payloads cannot recurse through embedded JSON strings.
        static bool Nested(ComponentSnapshot? component) => component is not null && (component.Kind == "constructed_hologram"
            || component.Children?.Values.Any(Nested) == true);
        if (snapshot.Surfaces?.Any(s => Nested(s?.Components?.Interaction)) == true)
            throw new InvalidDataException("Nested construction holograms are not supported.");
        return Optic.FromSnapshot(snapshot);
    }
    private static void Validate(Optic optic)
    {
        if (optic.Fields.Count != 1 || optic.Wavelengths.Count != 1 || optic.SurfaceGroup.Items.Count > 256)
            throw new ArgumentException("A hologram construction system requires one field, one wavelength and at most 256 surfaces.");
        if (optic.Aperture.Kind != ApertureKind.FloatByStopSize)
            throw new ArgumentException("A hologram construction system must float the entrance pupil by its stop size.");
        var field = optic.Fields[0];
        if (field.VignetteFactorX != 0 || field.VignetteFactorY != 0 || field.VignetteDecenterX != 0 || field.VignetteDecenterY != 0 || field.VignetteAngleDegrees != 0)
            throw new ArgumentException("Construction fields cannot have pupil vignetting transforms.");
        var stop = optic.SurfaceGroup.Items.SingleOrDefault(surface => surface.IsStop)
            ?? throw new ArgumentException("A construction system requires exactly one recording stop.");
        if (stop.Number == 0 || stop.SemiDiameter <= 0 || !Planar(stop))
            throw new NotSupportedException("Current construction holograms require a positive-radius planar recording stop.");
        if (optic.SurfaceGroup.Items.Any(s => s.InteractionModel is DiffractivePhaseInteractionModel { Profile: ConstructedHologramPhaseProfile }
            || s.InteractionModel is PhaseInteractionModel { Profile: ConstructedHologramPhaseProfile }))
            throw new NotSupportedException("Nested construction holograms are not supported.");
        if (optic.SurfaceGroup.Items.Skip(1).Any(s => !double.IsFinite(s.Thickness) || s.Thickness < 0))
            throw new NotSupportedException("Construction systems cannot contain virtual or infinite internal propagations.");
    }
    public static bool Planar(OpticalSurface surface) => surface.Geometry is PlaneGeometry
        || surface.Geometry is StandardGeometry g && (g.Radius == 0 || double.IsInfinity(g.Radius));
    private static double Finite(double value) => double.IsFinite(value) ? value : throw new InvalidOperationException("Nonfinite construction hologram phase.");
    private readonly record struct Eikonal(double RelativeOpticalPath, Vector3D Momentum);
    private sealed class RecordingBeam
    {
        private readonly Optic _optic;
        private readonly OpticalSurface _stop;
        private readonly (double X, double Y) _field;
        private readonly double _wavelength, _chiefPath;
        // Phase and gradient request the same interception. Bounded to ONE last point per thread.
        private (double X, double Y, Eikonal Value)? _last;
        public RecordingBeam(Optic optic)
        {
            _optic = optic; var stopIndex = optic.SurfaceGroup.Items.ToList().FindIndex(s => s.IsStop);
            optic.SurfaceGroup.Replace(optic.SurfaceGroup.Items.Take(stopIndex + 1).Select(s => s.Clone()).ToArray());
            _stop = optic.SurfaceGroup.Items[^1];
            var field = optic.Fields[0]; _field = FieldCoordinates.Normalize(optic.Fields, field.X, field.Y);
            _wavelength = optic.Wavelengths[0].Nanometers;
            _chiefPath = Path(Trace(0, 0));
        }
        public Eikonal At(double x, double y)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            if (_last is { } cached && cached.X == x && cached.Y == y) return cached.Value;
            var sample = Trace(x, y); var local = _stop.CoordinateSystem.ToLocalDirection(sample.Direction);
            var index = sample.RefractiveIndexBefore ?? throw new InvalidOperationException("Missing recording medium index.");
            var value = new Eikonal(Path(sample) - _chiefPath, local * index); _last = (x, y, value); return value;
        }
        private RayTraceSample Trace(double x, double y)
        {
            var ray = _optic.SequentialRayTracer.RayGenerator.GenerateGeneric(_field.X, _field.Y,
                x / _stop.SemiDiameter, y / _stop.SemiDiameter, _wavelength * .001, aimAtStop: true).Rays.Single();
            var diagnostic = _optic.SequentialRayTracer.DiagnoseApertures(ray, stopAtIncidentImage: true, ignoreScalarTransmission: true);
            var sample = diagnostic.UnclippedImage;
            if (sample is null || !diagnostic.InsideAllApertures)
                throw new InvalidOperationException("Recording beam did not physically illuminate this hologram point.");
            var position = _stop.CoordinateSystem.ToLocalPoint(sample.Position);
            if (Math.Abs(position.X - x) > 1e-7 || Math.Abs(position.Y - y) > 1e-7)
                throw new InvalidOperationException("Construction ray aiming did not converge to the recording point.");
            return sample;
        }
        private static double Path(RayTraceSample ray) => ray.PhaseInclusiveOpticalPathLength ?? ray.CumulativeOpticalPathLength;
    }
}
