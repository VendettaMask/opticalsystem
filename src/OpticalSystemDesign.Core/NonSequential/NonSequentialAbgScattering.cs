using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Scattering;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialAbgRow(double AngleDegrees, double A, double B, double G);

/// <summary>Embedded ABg reflection data. The checksum identifies the original catalog, including after editing.</summary>
public sealed class NonSequentialAbgScattering
{
    public string CatalogName { get; }
    public string OriginalCatalogSha256 { get; }
    public string ProfileName { get; }
    public double ReferenceMicrometers { get; }
    public int ScatterRayCount { get; }
    public IReadOnlyList<NonSequentialAbgRow> Rows { get; }
    private readonly double[] projectedAngles;

    [JsonConstructor]
    public NonSequentialAbgScattering(string catalogName, string originalCatalogSha256, string profileName,
        double referenceMicrometers, int scatterRayCount, IReadOnlyList<NonSequentialAbgRow> rows)
    {
        if (string.IsNullOrWhiteSpace(catalogName) || catalogName.Length > 255 || catalogName.Any(char.IsControl)
            || catalogName.IndexOfAny(['/', '\\', ':']) >= 0 || !catalogName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)
            || originalCatalogSha256 is not { Length: 64 } || !originalCatalogSha256.All(Uri.IsHexDigit)
            || string.IsNullOrWhiteSpace(profileName) || profileName.Length > 255 || profileName.Any(char.IsControl)
            || !double.IsFinite(referenceMicrometers) || referenceMicrometers < 0 || scatterRayCount is < 1 or > 300
            || rows is null || rows.Count is < 1 or > 1024 || rows.Any(r => r is null || !double.IsFinite(r.AngleDegrees)
                || r.AngleDegrees is < 0 or > 90 || !double.IsFinite(r.A) || r.A < 0
                || !double.IsFinite(r.B) || r.B <= 0 || r.G is not (0 or 2)))
            throw new InvalidDataException("ABg 反射需要有效的来源、波长、散射线数（1 至 300）和参数表（A ≥ 0、B > 0、g 为 0 或 2）。");
        CatalogName = catalogName;
        OriginalCatalogSha256 = originalCatalogSha256;
        ProfileName = profileName;
        ReferenceMicrometers = referenceMicrometers;
        ScatterRayCount = scatterRayCount;
        Rows = Array.AsReadOnly(rows.OrderBy(r => r.AngleDegrees).ToArray());
        projectedAngles = Rows.Select(r => Math.Sin(r.AngleDegrees * (Math.PI / 180))).ToArray();
        if (projectedAngles.Distinct().Count() != projectedAngles.Length)
            throw new InvalidDataException("ABg 表中的入射角必须互异。");
        for (var i = 0; i < Rows.Count; i++)
            _ = Distribution(projectedAngles[i], 1);
    }

    internal void Validate(NonSequentialObjectDefinition item, NonSequentialTraceSettings settings, bool hasPsf)
    {
        var p = item.Parameters;
        if (p is not (PlaneRectangleParameters or ConicSurfaceParameters or SphereParameters)
            || NonSequentialDocumentTracer.Behavior(item) != NonSequentialSurfaceBehavior.Reflective
            || item.SurfaceBsdf is not null || p.GaussianScattering is not null || p.LambertianSettings is not null
            || p.Grating is not null || p.Slide is not null || p.Waveplate is not null || p.BulkScatter is not null || p.IdealCoatings is not null)
            throw new InvalidDataException("ABg 散射需要单一的矩形、圆锥曲面或球面反射界面。");
        if (settings.TraceSurfaceScattering && (settings.CoherentDetection || hasPsf))
            throw new NotSupportedException("ABg 功率分布未定义相干或 PSF 散射相位。");
    }

    internal AbgDistribution At(double cosine, double wavelengthNanometers, IReadOnlyList<NonSequentialWavelength> wavelengths)
    {
        cosine = Math.Clamp(cosine, 0, 1);
        var projected = Math.Sqrt((1 - cosine) * (1 + cosine));
        if (ReferenceMicrometers == 0) return Distribution(projected, 1);
        var nearest = wavelengths[0].Nanometers;
        for (var i = 1; i < wavelengths.Count; i++)
            if (Math.Abs(wavelengths[i].Nanometers - wavelengthNanometers) < Math.Abs(nearest - wavelengthNanometers))
                nearest = wavelengths[i].Nanometers;
        return Distribution(projected, nearest * .001 / ReferenceMicrometers);
    }

    private AbgDistribution Distribution(double h, double relativeWave)
    {
        // Each row's TIS belongs to its own projected incidence. Interpolate powers
        // in the tangent direction cosine, keeping the lobe centered on this ray.
        var i = 0;
        while (i < projectedAngles.Length - 1 && h >= projectedAngles[i + 1]) i++;
        var j = Math.Min(i + 1, projectedAngles.Length - 1);
        var t = i == j || h <= projectedAngles[i] ? 0 : (h - projectedAngles[i]) / (projectedAngles[j] - projectedAngles[i]);
        var first = Lobe.Create(Rows[i], relativeWave, projectedAngles[i]);
        var second = t == 0 ? default : Lobe.Create(Rows[j], relativeWave, projectedAngles[j]);
        var total = (1 - t) * first.Power + t * second.Power;
        if (!double.IsFinite(total) || total is < 0 or >= 1)
            throw new InvalidDataException("ABg 投影半球积分须小于 1，不能截断或重标功率。");
        return new(first, second, h, total, t);
    }

    internal readonly record struct Lobe(double B, double LogRange, double Power)
    {
        // For g=2 integrate the azimuth analytically on the projected outgoing disk.
        // With x = radius^2, the marginal is pi*A / sqrt((x+B-h^2)^2 + 4*B*h^2).
        internal static Lobe Create(NonSequentialAbgRow row, double relativeWave, double projected)
        {
            if (row.A == 0) return default;
            var scale = row.G == 2 ? relativeWave * relativeWave : 1;
            var b = row.B * scale;
            var a = row.A * scale / Math.Pow(relativeWave, 4);
            if (!double.IsFinite(a) || !double.IsFinite(b) || b <= 0 || a <= 0)
                throw new InvalidDataException("ABg 波长缩放的参数超出有效范围。");
            if (row.G == 0) return new(0, 0, Math.PI * a / (1 + b));
            var logRange = b < 1 ? Math.Log(4 + b) - Math.Log(b) : 2 * Math.Atanh(2 / (b + 2));
            return new(b, logRange, Math.PI * a * DiskIntegral(b, projected * projected));
        }

        internal static double DiskIntegral(double b, double h2)
        {
            var q = (1 - h2) + b;
            var d = double.Hypot(q, 2 * Math.Sqrt(b * h2));
            return b < 1 ? Math.Log((q + d) / 2) - Math.Log(b) : 2 * Math.Atanh(1 / (d + b + h2));
        }

        internal double Quantile(double u)
        {
            if (B == 0) return 2 * Math.Sqrt(u);
            return Math.Sqrt(ScaledExpm1(B, u * LogRange));
        }
    }

    private static double ScaledExpm1(double b, double x) => x > 700 ? Math.Exp(Math.Log(b) + x) - b
        : b * (x < 1e-5 ? 2 * Math.Sinh(.5 * x) * Math.Exp(.5 * x) : Math.Exp(x) - 1);

    internal readonly record struct AbgDistribution(Lobe First, Lobe Second, double H, double Total, double T)
    {
        internal Vector3D Sample(Vector3D specular, Vector3D normal, Random random)
        {
            var p = specular - normal * (normal.X * specular.X + normal.Y * specular.Y + normal.Z * specular.Z);
            if (p.Length < 1e-14)
                p = BsdfContext.Cross(Math.Abs(normal.Z) < .9 ? new(0, 0, 1) : new Vector3D(0, 1, 0), normal);
            var q = BsdfContext.Cross(normal, p);
            q /= q.Length;
            p = BsdfContext.Cross(q, normal);
            if (First.Power > 0 && Second.Power > 0)
            {
                // The separation of two projected directions lies in [0,2].
                // Interpolate radii for the same cumulative probability, then
                // condition on the outgoing unit disk without clipping the lobe.
                for (var attempt = 0; ; attempt++)
                {
                    if ((attempt & 63) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                    var probability = random.NextDouble();
                    var radius = (1 - T) * First.Quantile(probability) + T * Second.Quantile(probability);
                    var (sy, cx) = Math.SinCos(2 * Math.PI * random.NextDouble());
                    var x = H + radius * cx;
                    var y = radius * sy;
                    var squared = x * x + y * y;
                    if (squared <= 1) return p * x + q * y + normal * Math.Sqrt(1 - squared);
                }
            }
            var lobe = First.Power > 0 ? First : Second;
            var u = random.NextDouble();
            var (s, c) = Math.SinCos(Math.PI * random.NextDouble());
            var r2 = u;
            if (lobe.B > 0)
            {
                var z = u * Lobe.DiskIntegral(lobe.B, H * H);
                r2 = Math.Clamp(ScaledExpm1(lobe.B, z) - ScaledExpm1(H * H, -z), 0, 1);
                // Conditional azimuth CDF inverted via the tangent half-angle substitution.
                var r = Math.Sqrt(r2);
                s *= Math.Sqrt(lobe.B + (r - H) * (r - H));
                c *= Math.Sqrt(lobe.B + (r + H) * (r + H));
            }
            return (p * (c * c - s * s) + q * (2 * s * c)) * (Math.Sqrt(r2) / (s * s + c * c))
                + normal * Math.Sqrt(1 - r2);
        }
    }
}
