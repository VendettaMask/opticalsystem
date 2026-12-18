using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Rectangular mirrors hinged at their centres; packed states use fifteen base-three digits.</summary>
public sealed record MemsMirrorParameters : NonSequentialObjectParameters
{
    public int Columns { get; }
    public int Rows { get; }
    public double Width { get; }
    public double Height { get; }
    public double Angle0 { get; }
    public double Angle1 { get; }
    public double Angle2 { get; }
    public double AxisRotation { get; }
    public int AddressMode { get; }
    public IReadOnlyList<int> PackedStates { get; }

    // Geometry is always right-handed. This optional display convention carries
    // no optical state, so readers that ignore it still trace the same mirrors.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DisplayZemaxAngles { get; init; }

    // Both rotations reverse sign between NSC_DMDT and the local right-handed
    // frame. This conversion is its own inverse, including for a clocked axis.
    public static double ConvertAngle(double degrees, bool zemax) => zemax && degrees != 0 ? -degrees : degrees;
    public double ConvertEditorAngle(double degrees) => ConvertAngle(degrees, DisplayZemaxAngles);

    [JsonConstructor]
    public MemsMirrorParameters(int columns = 1, int rows = 1, double width = 10, double height = 10,
        double angle0 = -10, double angle1 = 0, double angle2 = 10, double axisRotation = 0, int addressMode = 2,
        IReadOnlyList<int>? packedStates = null)
    {
        if (columns < 1 || rows < 1 || (long)columns * rows > 100_000 || addressMode is < 0 or > 2
            || (addressMode == 0 ? rows : addressMode == 1 ? columns : (long)columns * rows) > 3750
            || new[] { width, height, angle0, angle1, angle2, axisRotation }.Any(v => !double.IsFinite(v))
            || width is <= 0 or > 1e6 || height is <= 0 or > 1e6)
            throw new InvalidDataException("MEMS 镜面的数量、尺寸、转轴或寻址模式无效。");
        var states = packedStates?.ToArray() ?? [0];
        var groups = ((addressMode == 0 ? rows : addressMode == 1 ? columns : columns * rows) + 14) / 15;
        if (states.Length != groups || states.Any(s => s is < 0 or >= 14_348_907))
            throw new InvalidDataException("MEMS 每个状态字需要至多十五位三进制像素状态。");
        var count = addressMode == 0 ? rows : addressMode == 1 ? columns : columns * rows;
        if (count % 15 != 0 && states[^1] >= Math.Pow(3, count % 15))
            throw new InvalidDataException("MEMS 状态字包含未定义元素。");
        Columns = columns; Rows = rows; Width = width; Height = height; Angle0 = angle0; Angle1 = angle1; Angle2 = angle2;
        AxisRotation = axisRotation; AddressMode = addressMode; PackedStates = Array.AsReadOnly(states);
    }

    internal (Vector3D Center, Vector3D X, Vector3D Y, Vector3D Normal) Pixel(int column, int row)
    {
        var index = AddressMode == 0 ? row : AddressMode == 1 ? column : row * Columns + column;
        var state = PackedStates[index / 15] / (int)Math.Pow(3, index % 15) % 3;
        var angle = (state == 0 ? Angle0 : state == 1 ? Angle1 : Angle2) * Math.PI / 180;
        var az = AxisRotation * Math.PI / 180; var u = new Vector3D(Math.Cos(az), Math.Sin(az), 0);
        Vector3D Rotate(Vector3D p) => p * Math.Cos(angle) + Cross(u, p) * Math.Sin(angle) + u * Dot(u, p) * (1 - Math.Cos(angle));
        var x = Rotate(new(1, 0, 0)); var y = Rotate(new(0, 1, 0));
        return (new((column + .5) * Width / Columns - Width / 2, (row + .5) * Height / Rows - Height / 2, 0), x, y, Cross(x, y));
    }
    internal Vector3D[][] Faces() => (from row in Enumerable.Range(0, Rows)
                                      from col in Enumerable.Range(0, Columns)
                                      let p = Pixel(col, row)
                                      select new[] {p.Center-p.X*Width/(2*Columns)-p.Y*Height/(2*Rows),
            p.Center+p.X*Width/(2*Columns)-p.Y*Height/(2*Rows),p.Center+p.X*Width/(2*Columns)+p.Y*Height/(2*Rows),
            p.Center-p.X*Width/(2*Columns)+p.Y*Height/(2*Rows)}).ToArray();
    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
