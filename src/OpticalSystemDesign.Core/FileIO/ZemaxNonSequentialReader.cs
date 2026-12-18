using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.FileIO;

public sealed record ZemaxNscRecord(int Line, string Keyword, IReadOnlyList<string> Values, string Original);
public sealed record ZemaxNscObject(int Number, int Surface, string Type, int ReferenceObject, int InsideObject,
    IReadOnlyList<ZemaxNscRecord> Records, NonSequentialObjectDefinition? MappedObject)
{
    internal Interactions.IInteractionModel? FrontDiffraction { get; init; }
    internal CoordinateSystem? GroupPose { get; init; }
}
public sealed record ZemaxNscDiagnostic(int Line, int? ObjectNumber, string Code, string Message, bool Blocking = true);
public sealed record ZemaxNscAsset(string Reference, bool Exists);
public sealed record ZemaxNscImportResult(string FileName, string SourceSha256, string OriginalFileBase64,
    string Mode, IReadOnlyList<ZemaxNscRecord> Records, IReadOnlyList<ZemaxNscObject> Objects,
    IReadOnlyList<ZemaxNscAsset> Assets, IReadOnlyList<ZemaxNscDiagnostic> Diagnostics, NonSequentialDocument? Document)
{
    internal IReadOnlyList<NonSequentialMeshAsset> MappedMeshes { get; init; } = [];
    internal IReadOnlyDictionary<string, string>? AssetContents { get; init; }
    public bool CanApply => Document is not null && !Diagnostics.Any(d => d.Blocking);
    public bool CanOpenSource => Mode is "NSC" or "SEQ" && Objects.Count > 0
        && Objects.All(o => o.Surface >= 0 && o.Type.Length > 0 && o.Records[0].Values.Count >= 3
            && o.Records.Count(r => r.Keyword == "NSOP") == 1
            && o.Records.First(r => r.Keyword == "NSOP").Values.Take(6).Count(v =>
                double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)) == 6)
        && Records.Any(r => r.Keyword == "MODE");

    public NonSequentialDocument OpenDocument()
    {
        if (CanApply) return Document!;
        if (!CanOpenSource) throw new InvalidDataException("文件缺少有效的非序列对象定义。");
        var source = new ZemaxNscSource(FileName, OriginalFileBase64, Diagnostics.Where(d => d.Blocking)
            .DistinctBy(d => (d.Line, d.ObjectNumber, d.Code, d.Message)).ToArray(), AssetContents);
        var primary = Records.LastOrDefault(r => r.Keyword == "PWAV")?.Values[0] ?? "1";
        var active = ZemaxNonSequentialReader.DeclaredWavelengthCount(Mode, Records);
        var waves = Records.Where(r => r.Keyword == "WAVM" && (active is not > 0 ||
            int.Parse(r.Values[0], CultureInfo.InvariantCulture) <= active)).Select(r =>
            new NonSequentialWavelength("λ" + r.Values[0], double.Parse(r.Values[1], CultureInfo.InvariantCulture) * 1000,
                double.Parse(r.Values[2], CultureInfo.InvariantCulture), r.Values[0] == primary)).ToArray();
        var name = Path.GetFileNameWithoutExtension(FileName);
        // Geometry is in the NSC group frame. Never combine separate surface frames or assume millimetres.
        if (Objects.All(o => o.Surface == Objects[0].Surface) && Records.Any(r => r.Keyword == "UNIT"))
        {
            var interactionRows = Objects.SelectMany(o => o.Records)
                .Where(r => r.Keyword == "NSOG" || r.Keyword == "NSCS" &&
                    (r.Values.FirstOrDefault() is "1" or "2" or "6" or "7" or "55"
                     || r.Values is ["4", _, "0", "0", "0", "0", "0", "0", "1", "0", "0"]))
                .Select(r => r.Line).ToHashSet();
            var blocked = Diagnostics.Where(d => d.Blocking && d.ObjectNumber.HasValue
                && d.Code is not ("DetectorModes" or "BirefringentPropagation" or "PolygonVolumeTopology") && !(d.Code == "UnmappedObjectRecord" && interactionRows.Contains(d.Line)))
                .Select(d => d.ObjectNumber!.Value).ToHashSet();
            var preview = new Dictionary<int, NonSequentialObjectDefinition>();
            foreach (var o in Objects)
            {
                if (o.MappedObject is not { } mapped || blocked.Contains(o.Number)) continue;
                if (o.GroupPose is null) continue;
                var parent = preview.GetValueOrDefault(o.ReferenceObject);
                preview.Add(o.Number, mapped with
                {
                    Name = $"#{o.Number} {mapped.Name}",
                    Enabled = false,
                    LocalCoordinateSystem = parent is null ? o.GroupPose : mapped.LocalCoordinateSystem,
                    ReferenceObjectId = parent?.Id,
                    ContainingObjectId = preview.GetValueOrDefault(o.InsideObject)?.Id
                });
            }
            var meshes = preview.Values.Select(o => o.Parameters).OfType<MeshObjectParameters>().Select(p => p.MeshAssetId).ToHashSet();
            try
            {
                return new NonSequentialDocument(name, ZemaxNonSequentialReader.WithSourceSpectra(waves, preview.Values), preview.Values.ToArray(),
                    meshAssets: MappedMeshes.Where(m => meshes.Contains(m.Id)).ToArray(), zemaxSource: source);
            }
            catch (Exception previewError) when (previewError is InvalidDataException or NotSupportedException)
            {
                // One invalid emitter or detector must not suppress valid surfaces elsewhere in the group.
                // Retain the absolute group pose when a reference object has to be omitted.
                var retained = new Dictionary<Guid, NonSequentialObjectDefinition>();
                var order = new Dictionary<Guid, int>();
                var valid = new List<NonSequentialObjectDefinition>();
                var meshById = MappedMeshes.ToDictionary(m => m.Id);
                foreach (var obj in Objects)
                {
                    if (!preview.TryGetValue(obj.Number, out var item)) continue;
                    var standalone = item with { LocalCoordinateSystem = obj.GroupPose!, ReferenceObjectId = null, ContainingObjectId = null };
                    try
                    {
                        // Dependent geometry cannot be certified in isolation. Keep its actual,
                        // already validated template/parent closure, in original object order.
                        var required = new HashSet<Guid>(); var pending = new Stack<Guid>(Dependencies(standalone));
                        while (pending.TryPop(out var id))
                        {
                            ComputationCancellation.ThrowIfCancellationRequested();
                            if (!required.Add(id)) continue;
                            if (!retained.TryGetValue(id, out var dependency)) throw new InvalidDataException("预览几何缺少已验证的依赖对象。");
                            foreach (var dependencyId in Dependencies(dependency)) pending.Push(dependencyId);
                        }
                        var inputs = required.OrderBy(id => order[id]).Select(id => retained[id]).Append(standalone).ToArray();
                        var assets = inputs.Select(o => o.Parameters).OfType<MeshObjectParameters>().Select(m => m.MeshAssetId).Distinct().Select(id => meshById[id]).ToArray();
                        _ = new NonSequentialDocument(name, ZemaxNonSequentialReader.WithSourceSpectra(waves, inputs),
                            inputs, meshAssets: assets, zemaxSource: source);
                    }
                    catch (Exception candidateError) when (candidateError is InvalidDataException or NotSupportedException) { continue; }
                    if (item.ReferenceObjectId is Guid parentId && !retained.ContainsKey(parentId))
                        item = item with { ReferenceObjectId = null, LocalCoordinateSystem = obj.GroupPose! };
                    if (item.ContainingObjectId is Guid medium && !retained.ContainsKey(medium))
                        item = item with { ContainingObjectId = null };
                    valid.Add(item);
                    order.Add(item.Id, valid.Count - 1); retained.Add(item.Id, item);
                }
                if (valid.Count > 0)
                {
                    var used = valid.Select(o => o.Parameters).OfType<MeshObjectParameters>().Select(o => o.MeshAssetId).ToHashSet();
                    try
                    {
                        return new NonSequentialDocument(name, ZemaxNonSequentialReader.WithSourceSpectra(waves, valid), valid,
                            meshAssets: MappedMeshes.Where(m => used.Contains(m.Id)).ToArray(), zemaxSource: source);
                    }
                    catch (Exception combinedError) when (combinedError is InvalidDataException or NotSupportedException) { /* Combined geometry still exceeds the scene limits. */ }
                }

                static IEnumerable<Guid> Dependencies(NonSequentialObjectDefinition item)
                {
                    if (item.ReferenceObjectId is { } reference) yield return reference;
                    if (item.ContainingObjectId is { } containing) yield return containing;
                    if (item.Parameters is LensArrayParameters array) yield return array.TemplateId;
                    if (item.Parameters is SweptObjectParameters sweep) yield return sweep.ParentId;
                    if (item.Parameters is BooleanSolidParameters boolean) foreach (var id in boolean.ParentIds) yield return id;
                    if (item.Parameters is StandardLensParameters { MaterialSourceId: { } material }) yield return material;
                }
            }
        }
        return new NonSequentialDocument(name, waves, zemaxSource: source);
    }

    public byte[] OriginalBytes() => Convert.FromBase64String(OriginalFileBase64);
}

/// <summary>Lossless NSC intake and strict, transactional native mappings. Unknown semantics remain
/// inspectable records and block scene publication; they are never substituted with placeholder solids.</summary>
public static partial class ZemaxNonSequentialReader
{
    public const int MaximumInputBytes = 16 * 1024 * 1024;
    internal static bool IsPureNsc(string text)
    {
        using var lines = new StringReader(text);
        while (lines.ReadLine() is { } line)
        {
            var fields = line.AsSpan().TrimStart();
            var end = fields.IndexOfAny(' ', '\t');
            if (end < 0) continue;
            if (fields[..end].Equals("SURF", StringComparison.OrdinalIgnoreCase)) break;
            if (fields[..end].Equals("MODE", StringComparison.OrdinalIgnoreCase))
                return fields[end..].Trim().Equals("NSC", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public static ZemaxNscImportResult Read(string path, CancellationToken cancellationToken = default)
    {
        var bytes = BoundedFile.ReadAllBytes(path, MaximumInputBytes, "ZMX"); cancellationToken.ThrowIfCancellationRequested();
        var text = ZemaxZmxReader.Decode(bytes);
        if (Path.GetExtension(path).Equals(".zar", StringComparison.OrdinalIgnoreCase) || text.Contains('\0'))
            throw new NotSupportedException("此入口读取文本 ZMX；ZAR/ZOS 二进制归档须先由原软件导出文本及完整外部资产。");
        return Parse(text, Path.GetFileName(path), Path.GetDirectoryName(Path.GetFullPath(path)), bytes, cancellationToken);
    }
    public static ZemaxNscImportResult Parse(string text, string fileName = "import.zmx", string? assetDirectory = null,
        byte[]? originalBytes = null, CancellationToken cancellationToken = default) =>
        ParseCore(text, fileName, assetDirectory, originalBytes, cancellationToken, recordsOnly: false);

    internal static ZemaxNscImportResult ParseCore(string text, string fileName, string? assetDirectory,
        byte[]? originalBytes, CancellationToken cancellationToken, bool recordsOnly, IReadOnlyDictionary<string, string>? embeddedAssets = null)
    {
        ArgumentNullException.ThrowIfNull(text); originalBytes ??= Encoding.UTF8.GetBytes(text);
        if (originalBytes.Length > MaximumInputBytes || text.Length > MaximumInputBytes) throw new InvalidDataException("ZMX 文件超过读取限额。");
        var records = new List<ZemaxNscRecord>(); var objects = new List<ZemaxNscObject>(); var issues = new List<ZemaxNscDiagnostic>();
        var current = new List<ZemaxNscRecord>(); var surface = -1; var objectSurface = -1; var mode = "SEQ"; var unit = "MM";
        var waves = new SortedDictionary<int, (double Wave, double Weight)>(); var primary = 1; var name = Path.GetFileNameWithoutExtension(fileName);
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested(); var raw = lines[i].TrimEnd('\r'); var tokens = Tokens(raw);
            if (tokens.Count == 0) continue;
            var r = new ZemaxNscRecord(i + 1, tokens[0].ToUpperInvariant(), Array.AsReadOnly(tokens.Skip(1).ToArray()), raw); records.Add(r);
            if (records.Count > 200_000) throw new InvalidDataException("ZMX 记录数超过读取限额。");
            if (r.Keyword is "SURF" or "NSOH") Finish();
            if (r.Keyword == "SURF") surface = Integer(r.Values[0]);
            if (r.Keyword == "NSOH") { objectSurface = surface; current.Add(r); continue; }
            else if (current.Count > 0 && (r.Keyword.StartsWith("NSO", StringComparison.Ordinal) || r.Keyword is "NSCS" or "NOID" or "NSBR")) { current.Add(r); continue; }
            else if (current.Count > 0) Finish();
            if (r.Keyword == "MODE") mode = r.Values[0].ToUpperInvariant();
            if (r.Keyword == "UNIT") unit = r.Values[0].ToUpperInvariant();
            if (r.Keyword == "UNIT" && r.Values.Count > 2 && r.Values[2] is not ("W" or "L"))
                issues.Add(new(r.Line, null, "SourceUnits", "源功率单位不是 W，未猜测光度/辐射度转换。"));
            if (r.Keyword == "NAME") name = string.Join(" ", r.Values);
            if (r.Keyword == "PWAV") primary = Integer(r.Values[0]);
            if (r.Keyword == "WAVM") waves[Integer(r.Values[0])] = (Number(r.Values[1]) * 1000, Number(r.Values[2]));
            // Global execution/physics records must be mapped before a file is treated as executable.
            if (r.Keyword == "NSCD" && (r.Values.Count != 15 || r.Values[8] is not ("0" or "1")))
                issues.Add(new(r.Line, null, "UnmappedGlobalPhysics", "非序列追迹设置包含尚未支持的散射或扩展定义。"));
            if (r.Keyword == "TOL" && r.Values.FirstOrDefault() != "TOFF" || r.Keyword == "MCON")
                issues.Add(new(r.Line, null, "ExternalDesignDefinition", $"原文件的 {r.Keyword} 设计定义已保留，不能自动等价迁移。"));
            if (current.Count == 0 && r.Keyword is not ("VERS" or "MODE" or "NAME" or "NOTE" or "UNIT" or "WAVM" or "PWAV"
                or "NSCD" or "POLS" or "TOL" or "MNUM" or "NCOM" or "MOFF" or "MCON" or "SURF" or "TYPE" or "CURV" or "HIDE"
                or "MIRR" or "SLAB" or "DISZ" or "DIAM" or "POPS" or "STOP" or "PARM" or "BLNK"
                or "GCAT" or "COFN") && !NativeGlobalMetadata.Contains(r.Keyword)
                && !(r.Keyword == "CONF" && r.Values.Count == 10 && r.Values[0] == "1" && r.Values.Skip(1).All(v => Number(v) == 0)))
                issues.Add(new(r.Line, null, "UnmappedGlobalRecord", $"全局记录 {r.Keyword} 已保留，尚未核验其完整语义。"));
            if (r.Keyword == "PARM" && r.Values.Count > 1 && Number(r.Values[1]) != 0)
                issues.Add(new(r.Line, null, "GroupTransform", "NSC 组变换/端口参数尚未完整映射。"));
            if (r.Keyword == "ENVD" && (r.Values.Count != 3 || Number(r.Values[0]) != 20 || Number(r.Values[1]) != 1 || Number(r.Values[2]) != 0))
                issues.Add(new(r.Line, null, "Environment", "非标准温度、气压或环境补偿尚未映射，未以默认环境替代。"));
        }
        Finish();
        if (recordsOnly) return new(fileName, "", "", mode, records.AsReadOnly(), objects.AsReadOnly(), [], [], null);
        var meshAssets = new List<NonSequentialMeshAsset>();

        if (objects.Count == 0) issues.Add(new(0, null, "NoNscObjects", "文件未包含 NSOH 对象记录。"));
        if (mode != "NSC") issues.Add(new(0, null, "MixedModePorts", "请使用整机三维光线追迹，组内对象表单独追迹缺少顺序入射和出射端口。"));
        try { _ = ZemaxZmxReader.MillimetersPerUnit(unit); }
        catch (InvalidDataException error) { issues.Add(new(0, null, "Units", error.Message)); }
        // Pure NSC files can serialize all reserved slots. FTYP[3] defines the
        // active prefix. Keep all raw records and retain the tail as provenance.
        var activeCount = DeclaredWavelengthCount(mode, records) ?? waves.Count;
        if (activeCount <= 0 || activeCount > waves.Count || waves.Keys.Where((n, i) => n != i + 1).Any()
            || primary < 1 || primary > activeCount)
            issues.Add(new(0, null, "Wavelengths", "波长表缺失、编号不连续或主波长无效。"));
        var references = objects.SelectMany(o => o.Records).Where(r => r.Keyword == "NSOA"
            || r.Keyword == "NSOB" && r.Values is ["225" or "226" or "228", _]
            || r.Keyword == "NSCS" && r.Values is ["55", _, _, _] &&
               r.Values.Skip(2).Any(v => v.EndsWith(".bsdf", StringComparison.OrdinalIgnoreCase))
            || r.Keyword == "NSOH" && r.Values[0] is "NSC_POBJ" or "NSC_SIES" or "NSC_SLID" or "NSC_SFIL" or "NSC_IMPT" or "NSC_CAD" or "NSC_STL" or "NSC_TFRA" or "NSC_TFTO" or "NSC_TFRR" or "NSC_EXTR")
            .SelectMany(r => r.Keyword == "NSOH" ? new[] { string.Join(" ", r.Values.Skip(3)) } : r.Values).Where(IsAsset).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var contents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var refs = new List<ZemaxNscAsset>();
        var remaining = MaximumInputBytes;
        foreach (var reference in references)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetExtension(reference).ToLowerInvariant() is ".step" or ".stp")
            {
                var sidecar = reference + ".ZMN";
                if (embeddedAssets?.TryGetValue(sidecar, out var faceMap) == true)
                    contents.Add(sidecar, faceMap);
                else if (embeddedAssets is null && FindAsset(assetDirectory, sidecar) is { } mapPath)
                {
                    var map = BoundedFile.ReadAllBytes(mapPath, Math.Min(remaining, 98_304), "STEP surface map");
                    contents.Add(sidecar, Convert.ToBase64String(map));
                    remaining -= map.Length;
                }
            }
            if (embeddedAssets?.TryGetValue(reference, out var encoded) == true)
            {
                contents.Add(reference, encoded);
                refs.Add(new(reference, true));
                continue;
            }
            var path = FindAsset(assetDirectory, reference);
            if (path is null && assetDirectory is not null && Path.GetExtension(reference).Equals(".bsdf", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(reference) == reference && !reference.Any(c => c < 32 || "/\\:<>\"|?*".Contains(c)))
            {
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(documents))
                {
                    var local = Path.Combine(documents, "Zemax", "ScatterData", reference);
                    if (File.Exists(local)) path = local;
                }
            }
            refs.Add(new(reference, path is not null));
            if (path is null || new FileInfo(path).Length > remaining) continue;
            var bytes = BoundedFile.ReadAllBytes(path, remaining, "NSC asset");
            contents.Add(reference, Convert.ToBase64String(bytes));
            remaining -= bytes.Length;
        }
        var opticalRecords = activeCount < waves.Count && activeCount > 0
            ? records.Where(r => r.Keyword != "WAVM" || Integer(r.Values[0]) <= activeCount).ToList() : records;
        MapNativeObjects(objects, opticalRecords, issues, meshAssets, assetDirectory, contents);
        var textConfigurations = ReadTextConfigurations(mode, records, objects, issues);
        if (records.FirstOrDefault(r => r.Keyword == "MODE")?.Values.FirstOrDefault() == "NSC")
            MapImportanceTargets(objects, records, issues);
        // Sources with no auxiliary object records also use the file's phase
        // convention, including phases subsequently edited in the workbench.
        for (var i = 0; i < objects.Count; i++)
            if (objects[i].MappedObject is { Parameters: SourceParameters source } mappedSource)
                objects[i] = objects[i] with
                {
                    MappedObject = mappedSource with
                    {
                        Parameters = source with
                        { Physics = (source.Physics ?? new()) with { PositiveTimePhaseConvention = true } }
                    }
                };
        foreach (var asset in refs.Where(a => !a.Exists)) issues.Add(new(0, null, "MissingAsset", $"缺少外部资产：{asset.Reference}"));
        NonSequentialDocument? document = null;
        // Validate the complete mapped definition even when another record is unsupported.
        // Otherwise each repaired import hides the next independent scene error.
        // A validation candidate is never exposed as an applicable document while blockers remain.
        if (objects.All(o => o.MappedObject is not null))
        {
            try
            {
                var ids = objects.ToDictionary(o => o.Number, o => o.MappedObject!.Id);
                var mapped = objects.Select(o => o.MappedObject! with
                { ReferenceObjectId = o.ReferenceObject == 0 ? null : ids[o.ReferenceObject], ContainingObjectId = o.InsideObject == 0 ? null : ids[o.InsideObject] }).ToArray();
                if (activeCount < waves.Count && mapped.Any(o => o.Parameters is SourceParameters s && s.WavelengthNumber > activeCount
                    || o.Parameters is DetectorRectangleParameters d && d.PsfWavelengthNumber > activeCount))
                    throw new InvalidDataException("光源或探测器引用了未启用的系统波长。");
                var inactive = waves.Skip(activeCount).Select(p =>
                    new NonSequentialWavelength($"λ{p.Key}", p.Value.Wave, p.Value.Weight, false)).ToArray();
                var table = WithSourceSpectra(waves.Take(activeCount).Select(p =>
                    new NonSequentialWavelength($"λ{p.Key}", p.Value.Wave, p.Value.Weight, p.Key == primary)), mapped);
                var execution = records.FirstOrDefault(r => r.Keyword == "NSCD");
                var settings = execution is null ? new NonSequentialTraceSettings() : new NonSequentialTraceSettings(
                    MaximumSegmentsPerRay: Integer(execution.Values[1]), MinimumRelativeIntensity: Number(execution.Values[3]),
                    SplitFresnelRays: execution.Values[7] == "1", UsePolarization: execution.Values[9] == "1",
                    MaximumIntersectionsPerRay: Integer(execution.Values[0]))
                { UseUnpolarizedFresnel = false, ApplyBulkAbsorption = execution.Values[9] == "1", TraceSurfaceScattering = execution.Values[8] == "1" };
                var analysisRays = mapped.Select(o => o.Parameters).OfType<SourceParameters>()
                    .Sum(s => (long)s.AnalysisRayCount * (s is SourceFileParameters file ? checked(file.Columns * file.Rows)
                        : (s as SourceEllipseParameters)?.HexagonalArray?.Count ?? 1));
                if (analysisRays > settings.MaximumTotalSourceRays)
                    settings = settings with { MaximumTotalSourceRays = checked((int)analysisRays) };
                var original = ArchiveDesign(mode, fileName, originalBytes, records, objects, issues);
                var candidate = new NonSequentialDocument(name, table, mapped, traceSettings: settings, meshAssets: meshAssets,
                    textConfigurations: textConfigurations, inactiveSystemWavelengths: inactive, originalDesign: original);
                NonSequentialDocumentTracer.ValidateGradientTransport(candidate, settings, NonSequentialFieldBudget.HasPsf(candidate));
                // Keep the actual declared AGF models. A qualified display name
                // alone can otherwise resolve to an older auxiliary catalog.
                var materialRegistry = new Materials.MaterialRegistry();
                var declaredCatalogs = records.Where(r => r.Keyword == "GCAT").SelectMany(r => r.Values).ToArray();
                var bindings = NonSequentialSceneHasher.ReferencedMaterialNames(candidate)
                    .Where(n => materialRegistry.TryResolveExternalGlass(n, declaredCatalogs, out _))
                    .ToDictionary(n => n, n =>
                    {
                        materialRegistry.TryResolveExternalGlass(n, declaredCatalogs, out var material);
                        return Serialization.ComponentSnapshotFactory.FromMaterial(material);
                    }, StringComparer.OrdinalIgnoreCase);
                if (bindings.Count > 0) candidate = new NonSequentialDocument(name, table, mapped,
                    traceSettings: settings, meshAssets: meshAssets, materialSnapshots: bindings, textConfigurations: textConfigurations,
                    inactiveSystemWavelengths: inactive, originalDesign: original);
                if (!issues.Any(d => d.Blocking)) document = candidate;
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or InvalidOperationException or KeyNotFoundException or OverflowException or NotSupportedException)
            { issues.Add(new(0, null, "SceneValidation", e.Message)); }
        }
        return new(fileName, Convert.ToHexString(SHA256.HashData(originalBytes)), Convert.ToBase64String(originalBytes), mode,
            Array.AsReadOnly(records.ToArray()), Array.AsReadOnly(objects.ToArray()), refs.AsReadOnly(), Array.AsReadOnly(issues.ToArray()), document)
        { MappedMeshes = meshAssets.AsReadOnly(), AssetContents = contents };

        void Finish()
        {
            if (current.Count == 0) return; var rows = current.ToArray(); current.Clear(); var number = objects.Count + 1; var h = rows[0];
            if (number > NonSequentialDocument.MaximumObjectCount) throw new InvalidDataException("NSC 对象数量超过既有限额。");
            var type = h.Values.ElementAtOrDefault(0) ?? ""; int reference = 0, inside = 0; NonSequentialObjectDefinition? mapped = null;
            try
            {
                reference = Integer(h.Values[1]); inside = Integer(h.Values[2]);
                reference = Reference(reference); inside = Reference(inside);
                int Reference(int value)
                {
                    if (value == 0) return 0;
                    var first = number;
                    for (var j = objects.Count - 1; j >= 0 && objects[j].Surface == objectSurface; j--) first--;
                    var target = value < 0 ? number + value : first + value - 1;
                    if (target < first || target >= number) throw new InvalidDataException("参考/包含对象必须为此前已定义的对象。");
                    return target;
                }
            }
            catch (Exception e) when (e is ArgumentException or FormatException or OverflowException or IndexOutOfRangeException or InvalidDataException)
            { issues.Add(new(h.Line, number, "ObjectDefinition", e.Message)); }
            objects.Add(new(number, objectSurface, type, reference, inside, Array.AsReadOnly(rows), mapped));
        }
    }

    private static NonSequentialObjectDefinition? Map(int number, string type, ZemaxNscRecord[] rows, List<ZemaxNscDiagnostic> issues)
    {
        var p = new Dictionary<int, double>(); ZemaxNscRecord? pose = null;
        foreach (var r in rows.Skip(1))
        {
            if (r.Keyword == "NSOP") { if (pose is not null) throw new InvalidDataException("重复 NSOP 位姿。"); pose = r; continue; }
            if (r.Keyword == "NSOD")
            {
                var key = Integer(r.Values[0]); if (!p.TryAdd(key, Number(r.Values[1]))) throw new InvalidDataException("重复 NSOD 参数。");
                if (r.Values.Count > 2 && (r.Values[2] != "0" || r.Values.Count > 6 && r.Values[6] != "0"))
                    issues.Add(new(r.Line, number, "ParameterSolve", "参数求解/拾取关系尚未映射，未只取静态值代替。"));
                continue;
            }
            // Do not infer vendor private property indices from a particular sample's numeric zeros.
            issues.Add(new(r.Line, number, "UnmappedObjectRecord", $"{type} 的 {r.Keyword} 已无损保留，语义尚未完整映射。"));
        }
        if (pose is null || pose.Values.Count < 6) throw new InvalidDataException("NSC 对象缺少完整六自由度 NSOP。");
        var material = pose.Values.ElementAtOrDefault(6) ?? "";
        double P(int n, double? fallback = null) => p.TryGetValue(n, out var v) ? v : fallback ?? throw new InvalidDataException($"缺少参数 {n}。");
        int I(int n, int? fallback = null) => Integer(F(P(n, fallback)));
        var kind = NonSequentialObjectKind.PlaneRectangle; NonSequentialObjectParameters parameters; var max = 0;
        switch (type)
        {
            case "NSC_SHLX":
                max = 8;
                kind = NonSequentialObjectKind.SourceFilament;
                if (material.Length != 0 || P(5, 0) != 0)
                    throw new InvalidDataException("灯丝光源的材料或颜色编号尚未映射。");
                parameters = new SourceFilamentParameters(P(6), P(7), P(8), P(3), I(4), I(1), I(2));
                break;
            case "NSC_SDIO":
                max = 20;
                kind = NonSequentialObjectKind.SourceDiode;
                if (material.Length != 0) throw new InvalidDataException("二极管光源不支持该材料定义。");
                parameters = new SourceDiodeParameters(
                    new(P(7), P(8), I(11), P(13), P(15), P(16), P(17)),
                    new(P(9), P(10), I(12), P(14), P(18), P(19), P(20)),
                    P(6), P(3), I(4), I(1), I(2));
                break;
            case "NSC_SRCP":
                max = 6; kind = NonSequentialObjectKind.SourcePoint;
                parameters = new SourcePointParameters(P(3), I(4), P(6), I(1), I(2));
                if (material.Length != 0) issues.Add(new(pose.Line, number, "SourceMaterial", "非空光源材料尚未映射。"));
                break;
            case "NSC_SRAY":
                max = 9; kind = NonSequentialObjectKind.SourceRay;
                var direction = new Vector3D(P(6), P(7), P(8));
                // Native zero means local +Z. Small nonzero vectors must not
                // be replaced by this default through an epsilon comparison.
                if (direction.X == 0 && direction.Y == 0 && direction.Z == 0) direction = new(0, 0, 1);
                parameters = new SourceRayParameters(P(3), I(4), LocalDirection: direction,
                    LayoutRayCount: I(1), AnalysisRayCount: I(2));
                if (P(9, 0) != 0) issues.Add(new(pose.Line, number, "SourceSeed", "光源的独立随机种子尚未映射。"));
                if (material.Length != 0) issues.Add(new(pose.Line, number, "SourceMaterial", "非空光源材料尚未映射。"));
                break;
            case "NSC_SRAD":
                var count = I(10);
                if (count is < 5 or > 181 || P(5) != 0 || material.Length != 0)
                    throw new InvalidDataException("径向光源的样本数、颜色编号或材料无效。");
                max = 10 + count;
                kind = NonSequentialObjectKind.SourceRadial;
                var start = P(8);
                var end = P(9);
                var samples = Enumerable.Range(0, count).Select(i =>
                    new SourceRadialSample(start + (end - start) * i / (count - 1), P(11 + i))).ToArray();
                parameters = new SourceRadialParameters(samples, P(3), I(4), I(1), I(2), P(6), P(7), CubicAngularProfile: true);
                break;
            case "NSC_SRCR":
            case "NSC_SRCE":
                max = 15; kind = type == "NSC_SRCR" ? NonSequentialObjectKind.SourceRectangle : NonSequentialObjectKind.SourceEllipse;
                var distribution = P(9, 0) != 0 ? NonSequentialSurfaceSourceAngularDistribution.Cosine
                    : P(10, 0) != 0 || P(11, 0) != 0 ? NonSequentialSurfaceSourceAngularDistribution.Gaussian
                    : NonSequentialSurfaceSourceAngularDistribution.VirtualPoint;
                parameters = kind == NonSequentialObjectKind.SourceRectangle
                    ? new SourceRectangleParameters(2 * P(6), 2 * P(7), 0, P(3), I(4), I(1), I(2), distribution, P(8, 0), P(9, 0), P(10, 0), P(11, 0), P(12, 0), P(13, 0), P(14, 0), P(15, 0))
                    : new SourceEllipseParameters(2 * P(6), 2 * P(7), 0, P(3), I(4), I(1), I(2), distribution, P(8, 0), P(9, 0), P(10, 0), P(11, 0), P(12, 0), P(13, 0), P(14, 0), P(15, 0));
                if (material.Length != 0) issues.Add(new(pose.Line, number, "SourceMaterial", "非空光源材料尚未映射。"));
                break;
            case "NSC_RECT":
                max = 2;
                if (material is not ("" or "MIRROR" or "ABSORB")) throw new InvalidDataException("薄矩形的介质边界语义尚未完整映射。");
                parameters = new PlaneRectangleParameters(2 * P(1), 2 * P(2), material == "MIRROR" ? NonSequentialSurfaceBehavior.Reflective
                    : material == "ABSORB" ? NonSequentialSurfaceBehavior.Absorbing : NonSequentialSurfaceBehavior.Refractive);
                break;
            case "NSC_DETE":
                max = 17; kind = NonSequentialObjectKind.DetectorRectangle;
                if (material is not ("" or "ABSORB")) throw new InvalidDataException("反射式探测器材料尚未映射。");
                if (P(17, 0) != Math.Truncate(P(17, 0))) throw new InvalidDataException("探测器镜像模式须为整数。");
                parameters = new DetectorRectangleParameters(2 * P(1), 2 * P(2), I(3), I(4), P(10, 0) != 0, material == "ABSORB")
                {
                    PolarizationComponent = I(16, 0),
                    PsfWavelengthNumber = I(11, 0),
                    Mirroring = (NonSequentialDetectorMirroring)I(17, 0),
                    AngularXMinDegrees = P(12, -90),
                    AngularXMaxDegrees = P(13, 90),
                    AngularYMinDegrees = P(14, -90),
                    AngularYMaxDegrees = P(15, 90)
                };
                break;
            default:
                issues.Add(new(rows[0].Line, number, "ObjectType", $"尚未支持对象类型 {type}；保留全部记录，禁止替代几何。")); return null;
        }
        foreach (var key in p.Keys.Where(k => k < 1 || k > max)) issues.Add(new(rows[0].Line, number, "UnknownParameter", $"未知参数 {key} 已保留，不能忽略。"));
        return new(Guid.NewGuid(), $"{number} {type}", kind, true, true,
            new CoordinateSystem(new(Number(pose.Values[0]), Number(pose.Values[1]), Number(pose.Values[2])),
                Number(pose.Values[3]), Number(pose.Values[4]), Number(pose.Values[5])), null, null, parameters);
    }
    internal static int? DeclaredWavelengthCount(string mode, IReadOnlyList<ZemaxNscRecord> records) =>
        mode == "NSC" && records.LastOrDefault(r => r.Keyword == "FTYP") is { Values.Count: >= 4 } f
            ? Integer(f.Values[3]) : null;

    internal static IReadOnlyList<NonSequentialWavelength> WithSourceSpectra(IEnumerable<NonSequentialWavelength> wavelengths,
        IEnumerable<NonSequentialObjectDefinition> objects)
    {
        var table = wavelengths.ToList();
        foreach (var band in objects.Select(o => o.Parameters).OfType<SourceParameters>().SelectMany(s => s.Physics?.Spectrum ?? []))
            if (!table.Any(w => Math.Abs(w.Nanometers - band.Nanometers) < 1e-9))
                table.Add(new($"λ{table.Count + 1}", band.Nanometers, band.RelativePower, false));
        return table;
    }

    private static List<string> Tokens(string line)
    {
        var result = new List<string>(); var value = new StringBuilder(); var quote = false; var active = false;
        foreach (var c in line)
        {
            if (c == '"') { quote = !quote; active = true; }
            else if (!quote && char.IsWhiteSpace(c)) { if (active) { result.Add(value.ToString()); value.Clear(); active = false; } }
            else { value.Append(c); active = true; }
        }
        if (quote) throw new InvalidDataException("ZMX 中存在未闭合引号。"); if (active) result.Add(value.ToString()); return result;
    }
    private static bool IsAsset(string text) => new[] { ".dll", ".stl", ".step", ".stp", ".iges", ".igs", ".sat", ".pob", ".sdf", ".bsdf", ".brdf", ".spc", ".spcd", ".grd", ".ies", ".bmp", ".png", ".jpg", ".jpeg", ".ray", ".dat", ".uda", ".tob", ".zas", ".zes", ".zqe" }.Any(e => text.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static int Integer(string text) { var d = Number(text); return d == Math.Truncate(d) && d >= int.MinValue && d <= int.MaxValue ? (int)d : throw new FormatException("需要整数值。"); }
    private static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : throw new FormatException("需要有限数值。");
}
