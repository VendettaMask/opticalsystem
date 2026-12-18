using System.Numerics;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record DiffractedRay(Vector3D Direction, double Fraction, bool Reflected, double Path,
        NonSequentialFieldState? Field, bool Diffuse);
    private sealed record DiffractionPaths(IReadOnlyList<DiffractedRay> Rays, double AbsorbedFraction, double OmittedFraction, double DeclaredGainFraction);

    private static DiffractionPaths DiffractedPaths(NonSequentialDocument document, OpticalSurfaceHit surface, BranchState state,
        NonSequentialRuledGrating grating, Vector3D normal, double n1, double n2, Vector3D reflected, Vector3D transmitted,
        double reflection, double transmission, NonSequentialFieldState? reflectedField, NonSequentialFieldState? transmittedField,
        NonSequentialSplittingMode splitting, Random random, bool reflective, NonSequentialLambertianFace? scatter,
        Dictionary<int, NonSequentialSobolSource>? gratingStreams, int seed)
    {
        var rays = new List<DiffractedRay>();
        var table = splitting != NonSequentialSplittingMode.None && grating.SplitByTable;
        var incidentEfficiencies = table && grating.EfficienciesIncludeInterfaceLoss;
        var reflectedShare = reflection; var transmittedShare = transmission; var omitted = 0d;
        if (incidentEfficiencies)
        {
            // Imported efficiency tables already include the diffracting face's
            // Fresnel loss. Applying the ordinary interface coefficients here
            // again would remove power and suppress valid reflected orders.
            reflectedShare = 1;
            transmittedShare = reflective ? 0 : 1;
            var r = grating.Orders.Sum(o => o.Reflection); var t = transmittedShare * grating.Orders.Sum(o => o.Transmission);
            if (splitting == NonSequentialSplittingMode.SimpleStochastic && r > 0 && t > 0)
            {
                if (random.NextDouble() < r / (r + t)) { reflectedShare = (r + t) / r; transmittedShare = 0; }
                else { transmittedShare = (r + t) / t; reflectedShare = 0; }
            }
        }
        else if (splitting == NonSequentialSplittingMode.None && transmission > 0)
        { omitted = reflection; reflectedShare = 0; }
        else if (splitting == NonSequentialSplittingMode.SimpleStochastic && reflection > 0 && transmission > 0)
        {
            var total = reflection + transmission;
            if (random.NextDouble() < reflection / total) { reflectedShare = total; transmittedShare = 0; }
            else { transmittedShare = total; reflectedShare = 0; }
        }
        if (table)
        {
            foreach (var order in grating.Orders)
            { Add(order.Order, reflectedShare * order.Reflection, true); Add(order.Order, transmittedShare * order.Transmission, false); }
        }
        else { Add(grating.PrimaryOrder, reflectedShare, true); Add(grating.PrimaryOrder, transmittedShare, false); }
        var outgoing = rays.Sum(r => r.Fraction);
        return new(rays, Math.Max(0, (incidentEfficiencies ? 1 : reflectedShare + transmittedShare) - outgoing), omitted,
            incidentEfficiencies ? Math.Max(0, outgoing - 1) : 0);

        void Add(int order, double fraction, bool reflectionPath)
        {
            if (fraction <= 0) return;
            var (localDirection, path) = grating.Diffract(surface.IncidentDirection(document), surface.LocalDirection(document, normal),
                surface.Point(document).Y, state.Ray.WavelengthNanometers, n1, n2, order, reflectionPath);
            // Evanescent transmission at total internal reflection has no outgoing channel.
            if (!double.IsFinite(localDirection.Z)) return;
            var direction = Normalize(surface.WorldDirection(document, localDirection));
            var field = incidentEfficiencies ? state.Field : reflectionPath ? reflectedField : transmittedField;
            if (field is not null)
            {
                if (incidentEfficiencies)
                {
                    // Tabulated powers refer to the incident field. Each order takes
                    // the normalized transverse projection onto its own wavefront.
                    field = field.ProjectTransverse(direction);
                }
                else
                {
                    var previous = reflectionPath ? reflected : transmitted;
                    var rotationNormal = previous + direction;
                    if (rotationNormal.Length < 1e-12) rotationNormal = normal;
                    field = field.Apply(previous, direction, Normalize(rotationNormal), Complex.One, Complex.One).State;
                }
                // Groove phase is 2π m N(y), independent of the phase-only
                // wavelength used for finite temporal coherence.
                var phase = Complex.FromPolarCoordinates(1, 2 * Math.PI * Math.IEEERemainder(path / (state.Ray.WavelengthNanometers * 1e-6), 1));
                field = field with
                {
                    First = NonSequentialComplexVector.From(field.First.Field * phase),
                    Second = NonSequentialComplexVector.From(field.Second.Field * phase)
                };
            }
            // The order table already provides the split. Each surviving reflected
            // order chooses its own Lambertian direction without splitting a second time.
            var directionRandom = random;
            if (reflectionPath && gratingStreams is not null)
            {
                // Reserve dimensions 4–6 for roulette and the two cosine-law draws.
                // Use the launch index, never hit count or traversal order.
                if (!gratingStreams.TryGetValue(order, out var stream))
                    gratingStreams.Add(order, stream = NonSequentialSobolSource.ForOrder(seed, order));
                stream.BeginRay(state.SobolIndex, 3);
                directionRandom = stream;
            }
            var diffuse = reflectionPath && scatter is { ForceReflection: true }
                && (scatter.Fraction == 1 || directionRandom.NextDouble() < scatter.Fraction);
            if (diffuse)
            {
                direction = SampleLambertian(normal, directionRandom);
                field = field?.ProjectTransverse(direction);
            }
            rays.Add(new(direction, fraction, reflectionPath, path, field, diffuse));
        }
    }
}
