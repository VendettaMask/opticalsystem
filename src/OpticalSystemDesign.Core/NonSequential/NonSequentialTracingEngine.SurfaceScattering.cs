using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record LambertianPath(Vector3D Direction, double Fraction, bool Reflected, bool Diffuse);
    private sealed record LambertianPathSet(IReadOnlyList<LambertianPath> Rays, double OmittedFraction);

    // Fresnel/coating powers are resolved first. Scatter fractions partition each
    // surviving optical channel; they do not replace the interface or its media.
    private static LambertianPathSet LambertianPaths(NonSequentialLambertianFace face, Vector3D normal,
        Vector3D reflected, Vector3D transmitted, double reflection, double transmission,
        NonSequentialSplittingMode mode, Random random)
    {
        var rays = new List<LambertianPath>();
        double omitted = 0;
        if (mode == NonSequentialSplittingMode.FullFresnel)
        {
            Channel(true, reflection); Channel(false, transmission);
        }
        else if (mode == NonSequentialSplittingMode.SimpleStochastic)
        {
            var survival = reflection + transmission;
            if (survival > 0) Channel(transmission == 0 || reflection > 0 && random.NextDouble() < reflection / survival, survival);
        }
        else
        {
            var reflect = transmission == 0;
            if (!reflect) omitted = reflection;
            Channel(reflect, reflect ? reflection : transmission);
        }
        return new(rays, omitted);

        void Channel(bool reflect, double power)
        {
            if (power <= 0) return;
            var specular = reflect ? reflected : transmitted;
            var hemisphere = reflect ? normal : -normal;
            if (mode == NonSequentialSplittingMode.FullFresnel)
            {
                if (face.Fraction < 1) rays.Add(new(specular, power * (1 - face.Fraction), reflect, false));
                for (var i = 0; i < face.ScatterRayCount; i++)
                    rays.Add(new(SampleLambertian(hemisphere, random), power * face.Fraction / face.ScatterRayCount, reflect, true));
            }
            else
            {
                var scatter = face.Fraction == 1 || random.NextDouble() < face.Fraction;
                rays.Add(new(scatter ? SampleLambertian(hemisphere, random) : specular, power, reflect, scatter));
            }
        }
    }

    private static Vector3D SampleLambertian(Vector3D normal, Random random)
    {
        var tangent = Normalize(BsdfContext.Cross(Math.Abs(normal.Z) < .9 ? new(0, 0, 1) : new Vector3D(0, 1, 0), normal));
        var bitangent = BsdfContext.Cross(normal, tangent);
        var u = random.NextDouble(); var phi = 2 * Math.PI * random.NextDouble();
        var radius = Math.Sqrt(u);
        return Normalize(tangent * (radius * Math.Cos(phi)) + bitangent * (radius * Math.Sin(phi)) + normal * Math.Sqrt(1 - u));
    }
}
