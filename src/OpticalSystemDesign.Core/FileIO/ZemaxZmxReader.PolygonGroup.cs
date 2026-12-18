using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.FileIO;

internal static partial class ZemaxZmxReader
{
    private static Coordinates.CoordinateSystem PortFrame(ZemaxSurface source) =>
        CoordinateFrom(new Vector3D(source.Parameter(0), source.Parameter(1), source.Parameter(2)) * source.LengthScaleToMillimeters,
            RotationMatrix(source.Parameter(3), source.Parameter(4), source.Parameter(5)));

    private static void MapNativePorts(ZemaxDocument document, string text, string? directory, IReadOnlyDictionary<string, string>? assets)
    {
        var read = ZemaxNonSequentialReader.ParseCore(text, "mixed.zmx", directory, null, default, false, assets);
        foreach (var surface in document.Surfaces.Where(s => s.Type == "NONSEQCO" && !s.HasPolygonGroup))
        {
            var group = read.Objects.Where(o => o.Surface == surface.Number).ToArray();
            if (group.Length == 0) continue;
            var rows = group.SelectMany(o => o.Records).ToDictionary(r => r.Line);
            var issue = read.Diagnostics.FirstOrDefault(d => d.Blocking && d.ObjectNumber is int number && group.Any(o => o.Number == number)
                && !(d.Code == "UnmappedObjectRecord" && rows.TryGetValue(d.Line, out var row)
                    && (row.Keyword == "NSCS" && (row.Values is ["4", _, "0", "0", "0", "0", "0", "0", "1", "0", "0"]
                        || row.Values is ["2", _, "0", ..] && row.Values.Count >= 6 && row.Values.Skip(3).Take(2).All(v => double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var n) && n == 0))
                        || row.Keyword == "NSOF" && (row.Values.All(v => v == "0") || row.Values.Count == 2
                            && int.TryParse(row.Values[0], out var slot) && slot is (>= 101 and <= 199) or (>= 201 and <= 299)
                            && double.TryParse(row.Values[1], System.Globalization.CultureInfo.InvariantCulture, out var offset) && offset == 0))));
            if (issue != null || group.Any(o => o.MappedObject is null))
            {
                surface.PortLimitation = issue?.Message ?? "非序列组包含未实现的对象。";
                continue;
            }
            if (surface.Parameter(6) != 0 || read.Records.Any(r => r.Keyword is "NPOS" or "NPRM" or "NPRO" or "NGLS"))
            {
                surface.PortLimitation = "非序列端口逆序旋转或对象的多结构操作尚未实现。";
                continue;
            }
            var ids = group.ToDictionary(o => o.Number, o => o.MappedObject!.Id);
            var items = group.Select(o => o.MappedObject! with
            {
                ReferenceObjectId = o.ReferenceObject == 0 ? null : ids[o.ReferenceObject],
                ContainingObjectId = o.InsideObject == 0 ? null : ids[o.InsideObject]
            }).ToArray();
            if (items.Any(o => o.Parameters is not (NonSequential.NullObjectParameters or NonSequential.PlaneRectangleParameters
                    or NonSequential.TorusSurfaceParameters or NonSequential.ConeShellParameters or NonSequential.ConicSurfaceParameters or NonSequential.SphereParameters
                    or NonSequential.MeshObjectParameters or NonSequential.StandardLensParameters or NonSequential.CylinderParameters or NonSequential.BoxParameters)
                    || o.SurfaceBsdf != null || o.Parameters.Waveplate != null))
            {
                surface.PortLimitation = "组内包含未接入端口追迹的光学交互。";
                continue;
            }
            surface.FrontDiffractions = group.Where(o => o.FrontDiffraction is not null)
                .ToDictionary(o => o.MappedObject!.Id, o => o.FrontDiffraction!);
            foreach (var operand in read.Records.Where(r => r.Keyword == "NPAR" && int.Parse(r.Values[0]) == surface.Number))
            {
                var v = operand.Values;
                if (v.Count < 6 || v[3] != "0" || v[5] != "11" || !int.TryParse(v[4], out var obj) || obj < 1 || obj > group.Length
                    || group[obj - 1].FrontDiffraction is not Interactions.RuledGratingInteractionModel
                    || !double.TryParse(v[2], System.Globalization.CultureInfo.InvariantCulture, out var value)
                    || !double.IsFinite(value) || value != Math.Truncate(value) || Math.Abs(value) > 1_000_000)
                {
                    surface.PortLimitation = "该多结构非序列参数或求解尚未实现。";
                    break;
                }
                int config = int.Parse(v[1]) - 1;
                if (!surface.PortOrders.TryGetValue(config, out var orders)) surface.PortOrders.Add(config, orders = []);
                orders[items[obj - 1].Id] = (int)value;
            }
            if (surface.PortLimitation != null) continue;
            var meshes = items.Select(o => o.Parameters).OfType<NonSequential.MeshObjectParameters>().Select(m => m.MeshAssetId).ToHashSet();
            var execution = read.Records.FirstOrDefault(r => r.Keyword == "NSCD");
            var settings = execution == null ? new NonSequential.NonSequentialTraceSettings() :
                new NonSequential.NonSequentialTraceSettings(MaximumSegmentsPerRay: int.Parse(execution.Values[1]),
                    MaximumIntersectionsPerRay: int.Parse(execution.Values[0]), SplitFresnelRays: false);
            surface.PortGlue = execution == null ? 1e-6 : double.Parse(execution.Values[5], System.Globalization.CultureInfo.InvariantCulture) * surface.LengthScaleToMillimeters;
            var wavelengths = document.Wavelengths.OrderBy(w => w.Index)
                .Take(document.WavelengthCount > 0 ? document.WavelengthCount : int.MaxValue).Select(w => new NonSequential.NonSequentialWavelength(
                $"λ{w.Index}", w.Micrometers * 1000, w.Weight, w.Index == document.PrimaryWavelengthIndex)).ToArray();
            surface.NativePortScene = new NonSequential.NonSequentialDocument($"NSC {surface.Number}",
                wavelengths, items, traceSettings: settings, meshAssets: read.MappedMeshes.Where(m => meshes.Contains(m.Id)).ToArray());
        }
    }

    private static Dictionary<Guid, Interactions.IInteractionModel> ConfiguredDiffractions(ZemaxSurface source, int config)
    {
        var result = new Dictionary<Guid, Interactions.IInteractionModel>(source.FrontDiffractions);
        if (source.PortOrders.TryGetValue(config, out var orders))
            foreach (var (id, order) in orders)
                result[id] = new Interactions.RuledGratingInteractionModel(((Interactions.RuledGratingInteractionModel)result[id]).LinesPerMicrometer, order);
        return result;
    }

    private sealed record PolygonObject(string Type, int Reference, int Inside, string Asset)
    {
        public string? Payload { get; init; }
        public double[] Pose { get; set; } = new double[6];
        public string Material { get; set; } = "Air";
        public bool IsVolume { get; set; }
        public double Scale { get; set; } = 1;
    }

    private static List<PolygonObject> ConfigurePolygonObjects(ZemaxSurface source, string? configuredAsset,
        IReadOnlyDictionary<string, string>? resources)
    {
        if (configuredAsset is null || source.PolygonObjects.Count == 0) return source.PolygonObjects;
        if (source.PolygonObjects is not [{ Type: "NSC_POBJ" } item])
            throw new NotSupportedException("The target object of this NCOM configuration cannot be resolved.");
        return [item with { Asset = configuredAsset, Payload = ReadPolygonAsset(source.AssetDirectory, configuredAsset, resources) }];
    }

    private static string? ReadPolygonAsset(string? directory, string name, IReadOnlyDictionary<string, string>? resources)
    {
        if (Path.GetFileName(name) != name || !name.EndsWith(".pob", StringComparison.OrdinalIgnoreCase)) return null;
        if (resources?.TryGetValue(name, out var encoded) == true)
        {
            if (encoded.Length > 4 * ((1_048_576 + 2) / 3)) throw new InvalidDataException("Polygon object exceeds resource budget.");
            using var reader = new StreamReader(new MemoryStream(Convert.FromBase64String(encoded)));
            return reader.ReadToEnd();
        }
        if (directory is null) return null;
        var current = new DirectoryInfo(directory);
        for (var depth = 0; current is not null && depth < 8; depth++, current = current.Parent)
            foreach (var path in new[] { Path.Combine(current.FullName, name), Path.Combine(current.FullName, "Objects", "Polygon Objects", name) })
                if (File.Exists(path))
                {
                    if (new FileInfo(path).Length > 1_048_576) throw new InvalidDataException("Polygon object exceeds resource budget.");
                    return File.ReadAllText(path);
                }
        return null;
    }

    private static PolygonGroupGeometry CreatePolygonGroup(ZemaxSurface source, Optic optic, IReadOnlyList<string> catalogs)
    {
        if (source.Parameter(6) != 0 || source.Parameter(7) != 0)
            throw new NotSupportedException("This group uses reversed exit port coordinates or propagation.");
        var faces = new List<PolygonGroupGeometry.Face>();
        var materials = new List<Materials.IMaterial>();
        var port = new Vector3D(source.Parameter(0), source.Parameter(1), source.Parameter(2));
        var portRotation = RotationMatrix(source.Parameter(3), source.Parameter(4), source.Parameter(5));
        var frames = new List<(Vector3D Position, Matrix3x3 Rotation)>();
        foreach (var item in source.PolygonObjects)
        {
            if (!item.IsVolume || item.Inside != 0)
                throw new NotSupportedException("The polygon group requires closed volumes with external entrance ports.");
            if (!double.IsFinite(item.Scale) || item.Scale <= 0 || item.Pose.Any(v => !double.IsFinite(v)))
                throw new InvalidDataException("Polygon pose and positive scale must be finite.");
            var pose = item.Pose;
            var objectRotation = RotationMatrix(pose[3], pose[4], pose[5]);
            var objectPosition = new Vector3D(pose[0], pose[1], pose[2]);
            if (item.Reference != 0)
            {
                var parent = item.Reference < 0 ? frames.Count + item.Reference : item.Reference - 1;
                if ((uint)parent >= frames.Count) throw new InvalidDataException("Polygon object has an invalid reference frame.");
                var frame = frames[parent];
                objectPosition = frame.Position + frame.Rotation.Transform(objectPosition);
                objectRotation = frame.Rotation * objectRotation;
            }
            frames.Add((objectPosition, objectRotation));
            AddPolygonFaces(item, materials.Count, faces, port, portRotation, objectPosition, objectRotation);
            materials.Add(ResolveGlass(optic, item.Material, catalogs));
        }
        return new PolygonGroupGeometry(faces, materials);
    }

    private static void AddPolygonFaces(PolygonObject item, int volume, List<PolygonGroupGeometry.Face> faces,
        Vector3D port, Matrix3x3 portRotation, Vector3D objectPosition, Matrix3x3 objectRotation)
    {
        var vertices = new Dictionary<int, Vector3D>();
        foreach (var line in item.Payload!.Split('\n'))
        {
            var t = line.Split('!', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            if (t[0] == "V" && t.Length == 5)
            {
                var v = new Vector3D(RequiredDouble(t, 2, "V"), RequiredDouble(t, 3, "V"), RequiredDouble(t, 4, "V"));
                vertices.Add(RequiredInt(t, 1, "V"), portRotation.Transpose().Transform(objectPosition + objectRotation.Transform(v * item.Scale) - port));
            }
            else if (t[0] is "T" or "R")
            {
                var count = t[0] == "T" ? 3 : 4;
                if (t.Length != count + 2 && t.Length != count + 3) throw new InvalidDataException("Unsupported polygon face record.");
                var type = RequiredInt(t, count + 1, t[0]);
                if (type is < -1 or > 1 || (t.Length == count + 3 && RequiredInt(t, count + 2, t[0]) < 0))
                    throw new InvalidDataException("Invalid polygon interaction flag or face group.");
                faces.Add(new(Enumerable.Range(1, count).Select(i => vertices[RequiredInt(t, i, t[0])]).ToArray(), type < 0, type > 0, volume));
            }
            else if (t[0] is "I" or "C" or "N") continue; // Cosmetic edge/name/group labels.
            else throw new NotSupportedException("Unsupported polygon object record: " + t[0]);
            if (vertices.Count > 16384 || faces.Count > 4096) throw new InvalidDataException("Polygon object exceeds geometry budget.");
        }
    }
}
