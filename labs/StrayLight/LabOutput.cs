using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.StrayLight;

public static class LabOutput
{
    public static string Calculations(Housing m, IReadOnlyList<ClearanceCheck> checks)
    {
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        return JsonSerializer.Serialize(new
        {
            m.Lens.Name,
            Unit = "mm",
            Origin = "S1",
            m.Settings,
            m.Refit,
            HalfFieldDegrees = m.FieldResolved ? (double?)m.HalfField : null,
            m.EntryZ,
            m.EntryRadius,
            m.SensorZ,
            m.FrontCount,
            Bundle = new { m.BundleRays, m.OutsideStop, m.MissingBundles, m.BundleComplete, m.BundleIssue, m.BlockedRays, m.Obstructions },
            Faces = m.Section.Interfaces.Select((f, i) => new
            {
                f.SourceSurfaceNumber,
                f.IsStop,
                f.VertexZMillimeters,
                OriginalRadius = m.OriginalRadii[i + 1],
                RayRadius = m.BundleRays > 0 ? (double?)m.RayRadii[i + 1] : null,
                ClearRadius = f.SemiDiameterMillimeters,
                CapRadius = f.Profile?.CapRadius,
                BlankRadius = f.MechanicalSemiDiameterMillimeters,
                GlassEdge = m.Section.EdgeAfter(i)
            }),
            InsertionOrder = m.InsertionOrder.Select(k => new { From = k < m.FrontCount ? Loading.Front : Loading.Rear, Group = m.Mounts[k] }),
            m.Gaps,
            m.Diaphragms,
            m.BaffleReferenceRays,
            m.IrisChecks,
            m.IrisFitIssue,
            m.FlareReferenceRays,
            m.FlareRelief,
            m.FlareIssue,
            Parts = m.Parts.Select(p => new { p.Id, p.Support, Meridian = p.Profile.Select(v => new { v.Z, v.R }) }),
            m.ScanIssue,
            DirectChecks = checks
        }, options);
    }

    // Revolve the exact same closed meridians used for tracing. Units are mm.
    public static byte[] Stl(IReadOnlyList<HousingPart> parts)
    {
        const int divisions = 128;
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.ASCII, true);
        writer.Write(Encoding.ASCII.GetBytes("Optical System Design | Stray light lab | mm".PadRight(80)));
        writer.Write(checked(parts.Sum(p => p.Profile.Count - 1) * divisions * 2));
        void Point(Vector3D v) { writer.Write((float)v.X); writer.Write((float)v.Y); writer.Write((float)v.Z); }
        void Triangle(Vector3D a, Vector3D b, Vector3D c)
        {
            var u = b - a; var v = c - a;
            var n = new Vector3D(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
            Point(n / n.Length); Point(a); Point(b); Point(c); writer.Write((ushort)0);
        }
        foreach (var part in parts)
        {
            var profile = part.Profile.ToArray();
            Vector3D P(int j, int i)
            {
                var p = profile[j];
                var angle = Math.Tau * (i % divisions) / divisions;
                return new(p.R * Math.Cos(angle), p.R * Math.Sin(angle), p.Z);
            }
            for (int i = 0; i < divisions; i++)
                for (int j = 0; j < profile.Length - 1; j++)
                {
                    var a = P(j, i); var b = P(j + 1, i); var c = P(j + 1, i + 1); var d = P(j, i + 1);
                    Triangle(a, b, c); Triangle(a, c, d);
                }
        }
        return buffer.ToArray();
    }

    // Reference is an already formed, registered sRGB image of the sensor plane.
    // Add radiometric power in linear light and apply one shared display transfer.
    public static byte Composite(byte srgb, double irradiance, double white)
    {
        if (!(double.IsFinite(white) && white > 0 && double.IsFinite(irradiance) && irradiance >= 0))
            throw new ArgumentOutOfRangeException(nameof(white));
        if (irradiance == 0) return srgb;
        double v = srgb / 255d;
        double linear = v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        double x = Math.Min(1, linear + irradiance / white);
        return (byte)Math.Round(255 * (x <= .0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - .055));
    }
}
