using System.Globalization;
using System.Text;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Reads one explicit millimetre AP203 manifold. No assembly transforms or external references.</summary>
internal sealed partial class NonSequentialStepReader
{
    private sealed record Node(string Tag, Node[] Args)
    {
        public Node this[int index] => index >= 0 && index < Args.Length ? Args[index] : throw Invalid();
        public Node Require(string expected) => Tag == expected ? this : throw Invalid();
        public Node Part(string type) => Args.SingleOrDefault(n => n.Tag == type) ?? throw Invalid();
        public double Value => double.TryParse(Tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.IsFinite(n) ? n : throw Invalid();
        public bool Flag => Tag switch { ".T." => true, ".F." => false, _ => throw Invalid() };
        public int Reference => Tag.StartsWith('#') && int.TryParse(Tag.AsSpan(1), CultureInfo.InvariantCulture, out int id)
            && id > 0 ? id : throw Invalid();
    }

    private readonly Dictionary<int, Node> entities = [];
    private static InvalidDataException Invalid() => new("STEP 几何或边界无效，或包含未支持的曲面。");
    private Node Resolve(Node reference) => entities.TryGetValue(reference.Reference, out var value) ? value : throw Invalid();

    // Numeric records and lists are read directly. Strings and comments cannot inject records.
    public NonSequentialStepReader(byte[] bytes)
    {
        if (bytes.Length is 0 or > 8_388_608) throw Invalid();
        string text = Encoding.ASCII.GetString(bytes);
        int position = 0, tokens = 0;
        Skip();
        Expect("ISO-10303-21;");
        Expect("HEADER;");
        bool ap203 = false;
        while (!Take("ENDSEC;"))
        {
            var header = Read(0);
            if (header.Tag == "FILE_SCHEMA")
                ap203 = header[0].Args is [{ Tag: "'CONFIG_CONTROL_DESIGN'" }];
            Expect(";");
        }
        if (!ap203) throw Invalid();
        Expect("DATA;");
        while (!Take("ENDSEC;"))
        {
            int id = Read(0).Reference;
            Expect("=");
            if (entities.Count >= 100_000 || !entities.TryAdd(id, Read(0))) throw Invalid();
            Expect(";");
        }
        Expect("END-ISO-10303-21;");
        if (position != text.Length) throw Invalid();

        void Skip()
        {
            while (position < text.Length)
            {
                if (char.IsWhiteSpace(text[position])) { position++; continue; }
                if (!text.AsSpan(position).StartsWith("/*", StringComparison.Ordinal)) return;
                int end = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                if (end < 0) throw Invalid();
                position = end + 2;
            }
        }
        bool Take(string literal)
        {
            if (!text.AsSpan(position).StartsWith(literal, StringComparison.Ordinal)) return false;
            position += literal.Length; Skip(); return true;
        }
        void Expect(string literal) { if (!Take(literal)) throw Invalid(); }
        Node Read(int depth)
        {
            if (depth > 16 || ++tokens > 500_000 || position >= text.Length) throw Invalid();
            int start = position;
            char first = text[start];
            if (first == '\'')
            {
                do
                {
                    int end = text.IndexOf('\'', position + 1);
                    if (end < 0) throw Invalid();
                    position = end + 1;
                } while (position < text.Length && text[position] == '\'');
            }
            else
            {
                while (position < text.Length && !char.IsWhiteSpace(text[position]) && !"(),=;/".Contains(text[position]))
                    position++;
                if (position == start && first != '(') throw Invalid();
            }
            string tag = text[start..position];
            Skip();
            if (first != '(' && !char.IsAsciiLetter(first)) return new(tag, []);
            Expect("(");
            var children = new List<Node>();
            if (!Take(")"))
            {
                bool complex = first == '(' && position < text.Length && char.IsAsciiLetter(text[position]);
                while (true)
                {
                    children.Add(Read(depth + 1));
                    if (Take(")")) break;
                    if (!complex) Expect(",");
                }
            }
            return new(tag, children.ToArray());
        }
    }

    private Node[] Faces()
    {
        var rep = entities.Values.SingleOrDefault(n => n.Tag == "ADVANCED_BREP_SHAPE_REPRESENTATION") ?? throw Invalid();
        if (entities.Values.Count(n => n.Tag == "MANIFOLD_SOLID_BREP") != 1 ||
            entities.Values.Any(n => n.Tag is "SHAPE_REPRESENTATION_RELATIONSHIP" or "MAPPED_ITEM"
                or "CONTEXT_DEPENDENT_SHAPE_REPRESENTATION" or "BREP_WITH_VOIDS" or "SHAPE_REPRESENTATION")) throw Invalid();
        var items = rep[1].Args.Select(Resolve).ToArray();
        var units = Resolve(rep[2]).Part("GLOBAL_UNIT_ASSIGNED_CONTEXT")[0].Args.Select(Resolve).ToArray();
        if (!units.Any(n => n.Args.Any(c => c.Tag == "LENGTH_UNIT") && n.Part("SI_UNIT").Args is
                [{ Tag: ".MILLI." }, { Tag: ".METRE." }]) ||
            !units.Any(n => n.Args.Any(c => c.Tag == "PLANE_ANGLE_UNIT") && n.Part("SI_UNIT")[1].Tag == ".RADIAN.") ||
            items.Any(n => n.Tag is not ("MANIFOLD_SOLID_BREP" or "AXIS2_PLACEMENT_3D"))) throw Invalid();
        var context = Resolve(rep[2]).Part("GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT");
        uncertainty = Resolve(context[0][0]).Require("UNCERTAINTY_MEASURE_WITH_UNIT")[0].Require("LENGTH_MEASURE")[0].Value;
        var solid = items.SingleOrDefault(n => n.Tag == "MANIFOLD_SOLID_BREP") ?? throw Invalid();
        var faces = Resolve(solid[1]).Require("CLOSED_SHELL")[1].Args;
        if (uncertainty <= 0 || faces.Length is 0 or > 4096 || faces.Select(r => r.Reference).Distinct().Count() != faces.Length ||
            entities.Values.Count(n => n.Tag == "ADVANCED_FACE") != faces.Length) throw Invalid();
        return faces;
    }

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static Vector3D Unit(Vector3D a) => a.Length > 0 && double.IsFinite(a.Length) ? a / a.Length : throw Invalid();
    private Vector3D Point(Node reference, string type = "CARTESIAN_POINT")
    {
        var p = Resolve(reference).Require(type)[1];
        if (p.Args.Length != 3) throw Invalid();
        var v = new Vector3D(p[0].Value, p[1].Value, p[2].Value);
        return v.Length <= 1e9 ? v : throw Invalid();
    }
    private (Vector3D Origin, Vector3D X, Vector3D Y, Vector3D Z) Frame(Node reference)
    {
        var axis = Resolve(reference).Require("AXIS2_PLACEMENT_3D");
        var z = Unit(Point(axis[2], "DIRECTION"));
        var y = Unit(Cross(z, Point(axis[3], "DIRECTION")));
        return (Point(axis[1]), Cross(y, z), y, z);
    }

    // Homogeneous de Boor evaluation. The display parameter counts knot spans, not control points.
    private sealed record Spline(Vector3D[] P, double[] W, int Degree, double[] Knots, int[] Spans)
    {
        public int Count => Spans.Length;
        public Vector3D Eval(double t)
        {
            int i = Math.Clamp((int)t, 0, Count - 1);
            int k = Spans[i];
            double u = Knots[k] + (t - i) * (Knots[k + 1] - Knots[k]);
            Span<Vector3D> p = stackalloc Vector3D[4];
            Span<double> w = stackalloc double[4];
            for (int j = 0; j <= Degree; j++)
            {
                int index = k - Degree + j;
                w[j] = W[index]; p[j] = w[j] * P[index];
            }
            for (int r = 1; r <= Degree; r++)
                for (int j = Degree; j >= r; j--)
                {
                    int index = k - Degree + j;
                    double a = (u - Knots[index]) / (Knots[k + j - r + 1] - Knots[index]);
                    p[j] = (1 - a) * p[j - 1] + a * p[j]; w[j] = (1 - a) * w[j - 1] + a * w[j];
                }
            return p[Degree] / w[Degree];
        }
    }
    private Spline ReadSpline(Node controls, double degree, Node mult, Node knots, Node? weights)
    {
        if (degree is not (2 or 3) || knots.Args.Length is < 2 or > 256 ||
            mult.Args.Length != knots.Args.Length) throw Invalid();
        var expanded = new List<double>();
        var spans = new List<int>();
        for (int i = 0; i < knots.Args.Length; i++)
        {
            double m = mult[i].Value;
            if (!double.IsInteger(m) || m < 1 || (i == 0 || i == knots.Args.Length - 1 ? m != degree + 1 : m > degree) ||
                i > 0 && knots[i].Value <= knots[i - 1].Value) throw Invalid();
            if (i > 0) spans.Add(expanded.Count - 1);
            expanded.AddRange(Enumerable.Repeat(knots[i].Value, (int)m));
        }
        if (expanded.Count != controls.Args.Length + degree + 1) throw Invalid();
        var p = controls.Args.Select(r => Point(r)).ToArray();
        var w = weights?.Args.Select(x => x.Value).ToArray() ?? Enumerable.Repeat(1d, p.Length).ToArray();
        if (w.Length != p.Length || w.Any(v => v <= 0)) throw Invalid();
        return new(p, w, (int)degree, expanded.ToArray(), spans.ToArray());
    }
}
