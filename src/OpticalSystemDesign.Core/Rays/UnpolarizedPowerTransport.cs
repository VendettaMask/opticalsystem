using System.Numerics;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;

namespace OpticalSystemDesign.Core.Rays;

/// <summary>
/// Propagates two mutually incoherent, orthonormal Jones inputs. Averaging is
/// performed after the complete chain, retaining correlations as planes of
/// incidence rotate. Coherent input superpositions use the same transported basis.
/// Scalar source/coating/bulk weights remain in the ray tracer.
/// </summary>
internal sealed class UnpolarizedPowerTransport
{
    private ComplexElectricField _first;
    private ComplexElectricField _second;

    internal UnpolarizedPowerTransport(Vector3D direction)
    {
        var k = Normalize(direction);
        var u = Perpendicular(k);
        _first = ComplexElectricField.FromReal(u);
        _second = ComplexElectricField.FromReal(Cross(k, u));
    }

    internal UnpolarizedPowerTransport(Vector3D first, Vector3D second)
    {
        first = Normalize(first); second = Normalize(second);
        if (Math.Abs(Dot(first, second)) > 1e-12) throw new ArgumentException("Jones input basis must be orthogonal.");
        _first = ComplexElectricField.FromReal(first);
        _second = ComplexElectricField.FromReal(second);
    }

    internal ComplexElectricField Combine(Complex first, Complex second) => _first * first + _second * second;

    internal void ApplyCommonPhase(Complex phase)
    {
        _first *= phase;
        _second *= phase;
        if (SelectedField is { } field) SelectedField = field * phase;
    }

    // On a degenerate crystal axis the selected transverse basis can depend on the
    // incident Jones state. Transport the coherent input and the two incoherent
    // inputs independently from the first such boundary onwards.
    internal ComplexElectricField? SelectedField { get; private set; }

    internal void SelectCrystalMode(Vector3D outgoing, Vector3D axis, Vector3D normal,
        CoordinateSystem frame, bool extraordinary, Complex jx, Complex jy)
    {
        var ordinary = Cross(outgoing, axis);
        if (ordinary.Length <= 1e-12) ordinary = Cross(outgoing, normal);
        if (ordinary.Length > 1e-12)
        {
            var mode = Normalize(extraordinary ? Cross(ordinary, outgoing) : ordinary);
            _first = Project(_first, mode);
            _second = Project(_second, mode);
            if (SelectedField is { } field) SelectedField = Project(field, mode);
            return;
        }

        var xAxis = frame.ToGlobalDirection(new(1, 0, 0));
        var yAxis = frame.ToGlobalDirection(new(0, 1, 0));
        SelectedField = SelectAtNormalIncidence(SelectedField ?? Combine(jx, jy));
        _first = SelectAtNormalIncidence(_first);
        _second = SelectAtNormalIncidence(_second);

        ComplexElectricField SelectAtNormalIncidence(ComplexElectricField field)
        {
            var transverse = Cross(outgoing, field.Dot(yAxis).Magnitude > 0 ? yAxis : xAxis);
            if (transverse.Length <= 1e-12) transverse = Perpendicular(outgoing);
            return Project(field, Normalize(extraordinary ? Cross(transverse, outgoing) : transverse));
        }
        static ComplexElectricField Project(ComplexElectricField field, Vector3D mode) =>
            ComplexElectricField.FromReal(mode) * field.Dot(mode);
    }

    internal double Power => (_first.SquaredNorm + _second.SquaredNorm) / 2;

    internal void Apply(Vector3D incoming, Vector3D outgoing, Vector3D normal,
        Complex sAmplitude, Complex pAmplitude, bool nonCoplanarExit = false)
    {
        incoming = Normalize(incoming);
        outgoing = Normalize(outgoing);
        normal = Normalize(normal);
        var s = Cross(incoming, normal);
        s = s.Length > 1e-12 ? Normalize(s) : Perpendicular(incoming);
        var pIn = Normalize(Cross(s, incoming));
        // A crystal's energy ray can leave the incidence plane. Preserve a
        // transverse orthonormal output basis when carrying interface flux.
        var sOut = nonCoplanarExit ? s - outgoing * Dot(s, outgoing) : s;
        if (nonCoplanarExit)
            sOut = sOut.Length > 1e-12 ? Normalize(sOut) : Perpendicular(outgoing);
        var pOut = Normalize(Cross(sOut, outgoing));
        _first = Transform(_first);
        _second = Transform(_second);
        if (SelectedField is { } coherent) SelectedField = Transform(coherent);
        if (!double.IsFinite(Power) || Power < 0)
            throw new ArithmeticException("Polarization transport produced non-finite power.");

        ComplexElectricField Transform(ComplexElectricField field) =>
            ComplexElectricField.FromReal(sOut) * (field.Dot(s) * sAmplitude)
            + ComplexElectricField.FromReal(pOut) * (field.Dot(pIn) * pAmplitude);
    }

    private static Vector3D Perpendicular(Vector3D direction)
    {
        var reference = Math.Abs(direction.X) < 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        return Normalize(reference - direction * Dot(reference, direction));
    }

    private static Vector3D Normalize(Vector3D value) => double.IsFinite(value.Length) && value.Length > 1e-15
        ? value / value.Length : throw new ArgumentException("Polarization basis direction is degenerate.");
    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(
        a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

}
