using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialStepDisplay
{
    public const string Format = "STEP Display";
    public const string DisplayOnly = "该 STEP 的曲面或边界不支持光学追迹，仅用于显示。";
    public const string InvalidSource = "STEP 显示零件的参数或源文件无效。";
    public const string BoundaryWarning = "STEP 边界与母面偏差超过文件声明精度，已保留原始边界。";
    public string SourceBase64 { get; }
    public string Sha256 { get; }
    public string? SurfaceMapBase64 { get; }
    public string? SurfaceMapSha256 { get; }
    public string MeshSha256 { get; }
    public int Surfaces { get; }
    public bool BoundaryDeviation { get; }
    public double Scale { get; init; }
    public int VoxelsX { get; }
    public int VoxelsY { get; }
    public int VoxelsZ { get; }

    // A serialized flag, mesh metadata or user-edited hash is not proof. Re-read and
    // validate the original shell after deserialization, once per immutable source.
    private sealed record Proof(NonSequentialMeshAsset? Asset, int Faces, NonSequentialStepReader.Cylinder? Cylinder);
    private static readonly ConditionalWeakTable<string, Proof> CheckedSources = new();
    private static readonly ConditionalWeakTable<NonSequentialStepDisplay, NonSequentialMeshGeometry> Scaled = new();
    private static readonly ConditionalWeakTable<NonSequentialStepDisplay, int[]> FaceMaps = new();
    private static int[] ReadFaces(NonSequentialStepDisplay step)
    {
        if (step.SurfaceMapBase64 is null)
            return step.Surfaces <= 51 ? Enumerable.Range(0, step.Surfaces).ToArray() : [];
        using var bytes = new MemoryStream(Convert.FromBase64String(step.SurfaceMapBase64));
        using var reader = new StreamReader(bytes);
        var entries = reader.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length != 2 + 2 * step.Surfaces || entries[0] != "1" ||
            !int.TryParse(entries[1], out int count) || count != step.Surfaces) return [];
        var result = new int[count];
        for (int i = 0; i < count; i++)
        {
            if (!int.TryParse(entries[2 * i + 2], out int index) || index != i ||
                !int.TryParse(entries[2 * i + 3], out int group) || group is < 0 or > 50) return [];
            result[i] = group;
        }
        return result;
    }

    internal int ReportFace(int faceNumber) => FaceMaps.GetValue(this, ReadFaces)[faceNumber - 1];

    internal void RequireOpticalAsset(NonSequentialMeshAsset mesh)
    {
        if (!CanTrace) throw new InvalidDataException(DisplayOnly);
        var source = CheckedSources.GetValue(SourceBase64, Verify).Asset!;
        // The acceleration structure uses the serialized bounds. Never trust those
        // bounds independently of the CAD bytes used to reconstruct the geometry.
        if (source.BoundsMinimum != mesh.BoundsMinimum || source.BoundsMaximum != mesh.BoundsMaximum ||
            source.VertexCount != mesh.VertexCount || source.TriangleCount != mesh.TriangleCount ||
            source.UnitScaleToMillimeters != mesh.UnitScaleToMillimeters || !mesh.IsClosed ||
            !mesh.IsConnected || !mesh.IsManifold || !mesh.IsOrientable || mesh.HasSelfIntersections)
            throw new InvalidDataException(InvalidSource);
        _ = OpticalGeometry();
    }
    private static Proof Verify(string source)
    {
        var reader = new NonSequentialStepReader(Convert.FromBase64String(source));
        var asset = reader.Build("original.step");
        return ProofFor(reader, asset);
    }

    private static Proof ProofFor(NonSequentialStepReader reader, NonSequentialMeshAsset asset) =>
        (reader.ExactPolyhedron || reader.ExactCylinder is not null) && !reader.HasBoundaryDeviation
            ? new(asset, asset.GetGeometry().Triangles.Select(t => t.FaceNumber).Distinct().Count(), reader.ExactCylinder)
            : new(null, 0, null);

    internal NonSequentialStepReader.Cylinder? AnalyticCylinder => CheckedSources.GetValue(SourceBase64, Verify).Cylinder;

    [JsonIgnore]
    public bool CanTrace => !BoundaryDeviation && CheckedSources.GetValue(SourceBase64, Verify) is { Asset: { } a } proof
        && a.Sha256 == MeshSha256 && proof.Faces == Surfaces && FaceMaps.GetValue(this, ReadFaces).Length == Surfaces;

    internal NonSequentialMeshGeometry OpticalGeometry() => Scaled.GetValue(this, step =>
    {
        if (!step.CanTrace) throw new InvalidDataException(DisplayOnly);
        var original = CheckedSources.GetValue(step.SourceBase64, Verify).Asset!.GetGeometry();
        var scaled = step.Scale == 1 ? original : new NonSequentialMeshGeometry(
            original.Vertices.Select(p => step.Scale * p).ToArray(), original.Triangles);
        if (!NonSequentialStepReader.HasResolvableFacets(scaled)) throw new InvalidDataException(InvalidSource);
        return scaled;
    });

    [JsonConstructor]
    public NonSequentialStepDisplay(string sourceBase64, string sha256, string? surfaceMapBase64,
        string? surfaceMapSha256, string meshSha256, int surfaces, bool boundaryDeviation, double scale,
        int voxelsX, int voxelsY, int voxelsZ)
    {
        if (string.IsNullOrEmpty(sourceBase64) || sourceBase64.Length > 11_184_812 ||
            sha256 != Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(sourceBase64))) ||
            (surfaceMapBase64 is null) != (surfaceMapSha256 is null) ||
            surfaceMapBase64 is not null && (surfaceMapBase64.Length > 131072 ||
                surfaceMapSha256 != Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(surfaceMapBase64)))) ||
            surfaces is < 1 or > 4096 || Math.Min(voxelsX, Math.Min(voxelsY, voxelsZ)) <= 0)
            throw new InvalidDataException(InvalidSource);
        SourceBase64 = sourceBase64;
        Sha256 = sha256;
        SurfaceMapBase64 = surfaceMapBase64;
        SurfaceMapSha256 = surfaceMapSha256;
        MeshSha256 = meshSha256;
        Surfaces = surfaces;
        BoundaryDeviation = boundaryDeviation;
        Scale = scale;
        VoxelsX = voxelsX;
        VoxelsY = voxelsY;
        VoxelsZ = voxelsZ;
    }

    internal static (NonSequentialMeshAsset Asset, NonSequentialStepDisplay Display) Create(
        string name, string source, string? sidecar, double scale, int x, int y, int z)
    {
        if (source.Length > 11_184_812 || sidecar?.Length > 131072) throw new InvalidDataException(InvalidSource);
        var bytes = Convert.FromBase64String(source);
        var reader = new NonSequentialStepReader(bytes);
        var asset = reader.Build(name);
        var mapHash = sidecar is null ? null : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(sidecar)));
        int faces = asset.GetGeometry().Triangles.Select(t => t.FaceNumber).Distinct().Count();
        CheckedSources.GetValue(source, _ => ProofFor(reader, asset));
        return (asset, new(source, Convert.ToHexString(SHA256.HashData(bytes)), sidecar, mapHash,
            asset.Sha256, faces, reader.HasBoundaryDeviation, scale, x, y, z));
    }
}
