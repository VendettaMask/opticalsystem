using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record SurfaceScatterPath(Vector3D Direction, double Fraction, bool Reflected, bool Diffuse);
    private sealed record SurfaceScatterPathSet(IReadOnlyList<SurfaceScatterPath> Rays, double OmittedFraction);

    // Fresnel/coating powers are resolved first. Scatter fractions partition each
    // surviving optical channel; they do not replace the interface or its media.
    private static SurfaceScatterPathSet SurfaceScatterPaths(double fraction, int count, Vector3D normal,
        Vector3D reflected, Vector3D transmitted, double reflection, double transmission,
        NonSequentialSplittingMode mode, Random random, NonSequentialAbgScattering.AbgDistribution? abg)
    {
        var rays = new List<SurfaceScatterPath>();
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
            Vector3D Scatter() => abg?.Sample(specular, hemisphere, random) ?? SampleLambertian(hemisphere, random);
            if (mode == NonSequentialSplittingMode.FullFresnel)
            {
                if (fraction < 1) rays.Add(new(specular, power * (1 - fraction), reflect, false));
                if (fraction == 0) return;
                for (var i = 0; i < count; i++)
                    rays.Add(new(Scatter(), power * fraction / count, reflect, true));
            }
            else
            {
                var scatter = fraction == 1 || random.NextDouble() < fraction;
                rays.Add(new(scatter ? Scatter() : specular, power, reflect, scatter));
            }
        }
    }

    // A native mirror table specifies the scattered share of the surviving reflected
    // power. The remaining share is absorbed. No extra specular ray is emitted.
    private static SurfaceScatterPathSet TabularReflectionPaths(IBsdf model, BsdfContext context, int scatterRays,
        double power, NonSequentialSplittingMode mode, Random random)
    {
        if (power == 0) return new([], 0);
        var count = mode == NonSequentialSplittingMode.FullFresnel ? scatterRays : 1;
        var rays = new SurfaceScatterPath[count];
        var mirror = model is MeasuredBsdf { Data.Grid: ZemaxBsdfDistribution grid }
            ? new ZemaxBsdfDistribution.MirrorReflection(grid, context) : null;
        for (var i = 0; i < count; i++)
        {
            var sample = mirror is not null
                ? mirror.Sample(random.NextDouble(), random.NextDouble(), random)
                : model.Sample(context, random.NextDouble(), random.NextDouble());
            if (sample.Lobe != BsdfLobe.DiffuseReflection || Dot(sample.Direction, context.SurfaceNormal) <= 0)
                throw new InvalidDataException("表格 BRDF 产生无效反射方向。");
            rays[i] = new(sample.Direction, power / count, true, true);
        }
        return new(rays, 0);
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
