using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static readonly HashSet<string> NativeGlobalMetadata = new(StringComparer.Ordinal)
    {
        "AUTH", "IWDP", "PFIL", "LANG", "ENPD", "ENVD", "GFAC", "RAIM", "PUSH", "SDMA", "OMMA", "FTYP", "ROPD", "HYPR", "PICB",
        "XFLN", "YFLN", "FWGN", "VDXN", "VDYN", "VCXN", "VCYN", "VANN", "XAIM", "YAIM", "ZAIM", "GLRS", "GSTD", "LUID", "SSID", "FIMP", "MEMA"
    };

    private static void MapNativeObjects(List<ZemaxNscObject> objects, List<ZemaxNscRecord> records,
        List<ZemaxNscDiagnostic> issues, List<NonSequentialMeshAsset> meshes, string? assetDirectory, IReadOnlyDictionary<string, string> contents)
    {
        var meshByHash = new Dictionary<string, NonSequentialMeshAsset>(StringComparer.OrdinalIgnoreCase);
        Guid RegisterMesh(NonSequentialMeshAsset mesh)
        {
            if (meshByHash.TryGetValue(mesh.Sha256, out var prior))
            {
                if (mesh.UnitScaleToMillimeters != prior.UnitScaleToMillimeters || mesh.IsClosed != prior.IsClosed)
                    throw new InvalidDataException("同一网格内容具有不同的单位或闭合属性。");
                return prior.Id;
            }
            meshByHash.Add(mesh.Sha256, mesh);
            meshes.Add(mesh);
            return mesh.Id;
        }
        var firstByGroup = objects.GroupBy(o => o.Surface).ToDictionary(g => g.Key, g => g.First().Number);
        int PickupObject(int number, string token)
        {
            var source = Integer(token); var first = firstByGroup[objects[number - 1].Surface];
            var target = source < 0 ? number + source : first + source - 1;
            if (source == 0 || target < first || target > objects.Count || objects[target - 1].Surface != objects[number - 1].Surface)
                throw new InvalidDataException("拾取引用了组外对象。");
            return target;
        }
        var unit = records.FirstOrDefault(r => r.Keyword == "UNIT")?.Values.FirstOrDefault() ?? "MM";
        var pureNonSequential = records.FirstOrDefault(r => r.Keyword == "MODE")?.Values.FirstOrDefault() == "NSC";
        var abgCatalog = new Lazy<AbgCatalog>(() => ReadAbgCatalog(records, assetDirectory));
        var coherenceGroup = "nsc-" + Guid.NewGuid().ToString("N");
        var visiting = new HashSet<(int Object, int Column)>();
        var resolved = new Dictionary<(int Object, int Column), double>();
        var catalogs = records.Where(r => r.Keyword == "GCAT").SelectMany(r => r.Values).ToArray();
        var registry = new OpticalSystemDesign.Core.Materials.MaterialRegistry();
        string Material(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Air";
            var material = registry.TryResolveExternalGlass(name, catalogs, out var glassFromCatalog) ? glassFromCatalog : registry.Resolve(name, catalogs);
            if (material is OpticalSystemDesign.Core.Materials.CatalogGlassMaterial glass)
            {
                var qualified = glass.Manufacturer + ":" + glass.CatalogName;
                registry.Register(qualified, glass);
                return qualified;
            }
            return material.Name;
        }
        double Value(int number, int column)
        {
            if (number < 1 || number > objects.Count) throw new InvalidDataException("拾取引用了不存在的对象。");
            var key = (number, column); if (resolved.TryGetValue(key, out var cached)) return cached;
            if (!visiting.Add(key)) throw new InvalidDataException("非序列参数拾取存在循环。");
            try
            {
                var rows = objects[number - 1].Records;
                double result;
                if (column >= 7)
                {
                    var row = rows.Single(r => r.Keyword == "NSOD" && Integer(r.Values[0]) == column - 6);
                    result = Number(row.Values[1]);
                    var solve = row.Values.Count > 2 ? Integer(row.Values[2]) : 0;
                    if (solve == 2)
                    {
                        var sourceColumn = Integer(row.Values[6]);
                        result = Value(PickupObject(number, row.Values[3]), sourceColumn == 0 ? column : sourceColumn) * Number(row.Values[4]) + Number(row.Values[5]);
                    }
                    else if (solve is not (0 or 1)) throw new InvalidDataException("尚未支持该参数求解类型。");
                }
                else
                {
                    if (column is < 1 or > 6) throw new InvalidDataException("拾取列编号无效。");
                    result = Number(rows.Single(r => r.Keyword == "NSOP").Values[column - 1]);
                    var solveRow = rows.FirstOrDefault(r => r.Keyword == "NSOV");
                    var solve = solveRow is null ? 0 : Integer(solveRow.Values[column - 1]);
                    if (solve == 2)
                    {
                        var source = rows.Single(r => r.Keyword == "NSOU"); var parameter = rows.Single(r => r.Keyword == "NSOW");
                        var scale = rows.Single(r => r.Keyword == "NSOS"); var offset = rows.Single(r => r.Keyword == "NSOO");
                        var sourceColumn = Integer(parameter.Values[column - 1]);
                        // Zero selects the same pose column, rather than a nonexistent column zero.
                        result = Value(PickupObject(number, source.Values[column - 1]), sourceColumn == 0 ? column : sourceColumn) * Number(scale.Values[column - 1]) + Number(offset.Values[column - 1]);
                    }
                    else if (solve is not (0 or 1)) throw new InvalidDataException("尚未支持该位姿求解类型。");
                }
                resolved[key] = result; return result;
            }
            finally { visiting.Remove(key); }
        }

        for (var i = 0; i < objects.Count; i++)
        {
            var source = objects[i];
            try
            {
                var rows = source.Records.ToArray(); var header = rows[0];
                var execution = records.FirstOrDefault(r => r.Keyword == "NSCD");
                // Named films are field interactions. Loading a catalogue must not turn a
                // dormant surface into a polarized one in a geometric prescription.
                // ArchiveDesign retains supported dormant rows and rejects unknown ones.
                var namedFilm = pureNonSequential && source.Type is ("NSC_DGRL" or "NSC_SLEN")
                    && execution?.Values.ElementAtOrDefault(9) == "1"
                    ? ReadFilm(rows, records, assetDirectory) : null;
                var axial = pureNonSequential && source.Type == "NSC_SLEN" ? ReadGradium(rows, records, assetDirectory) : null;
                var gradient = pureNonSequential && source.Type is "NSC_CBLK" or "NSC_SLEN" or "NSC_RBLK" or "NSC_POBJ"
                    ? ReadRadialGradient(rows) : null;
                var gaussian = MapGaussianScattering(source.Type, rows, pureNonSequential);
                var abg = MapAbgScattering(source.Type, rows, pureNonSequential, abgCatalog);
                var tabular = MapTabularReflection(source.Type, rows, pureNonSequential, records, contents);
                var diffraction = ReadGratingTable(source.Type, rows);
                var emptyDiffraction = source.Type == "NSC_DGRL" ? [] : EmptyDiffractionProperties(rows);
                var bulk = ReadBulkScatter(rows, ZemaxZmxReader.MillimetersPerUnit(unit),
                    pureNonSequential && source.Type is "NSC_CBLK" or "NSC_SLEN" ? contents : null);
                var spectrumRow = pureNonSequential && source.Type == "NSC_DETC"
                    ? rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["40", "1", _, _, _, "0", "0"]) : null;
                if (!pureNonSequential && bulk.Model?.WavelengthShift is not null)
                    throw new NotSupportedException("混合模式暂不支持体散射波长转换。");
                var spectral = pureNonSequential && source.Type == "NSC_RBLK"
                    ? ReadSpectralCoating(rows, records, assetDirectory) : null;
                var scatterRows = rows.Where(r => r.Keyword == "NSCS" && r.Values.Count >= 3 && r.Values[0] == "2" && r.Values[2] != "0").ToArray();
                var physicalLambertian = pureNonSequential ? scatterRows.Where(r => r.Values is { Count: 10 } v
                    && v[2] == "1" && Number(v[4]) == 0 && (v.Skip(6).All(s => Number(s) == 0)
                        || source.Type == "NSC_DGRL" && v[1] == "1" && ReflectiveLambertianRow(r))
                    && LambertianPhysicalFaces(source.Type, Integer(v[1])) is not null).ToHashSet() : [];
                var savedLambertian = pureNonSequential && execution?.Values[8] == "0"
                    ? scatterRows.Where(r => r.Values is { Count: 10 } v && v[2] == "1" && Number(v[4]) == 0
                        && v.Skip(6).All(s => Number(s) == 0)).ToHashSet() : [];
                if (savedLambertian.Except(physicalLambertian).Any()) physicalLambertian.Clear();
                var diffuse = scatterRows.Length > 0 && source.Type is "NSC_SPHE" or "NSC_SSUR" or "NSC_ANNU" or "NSC_RECT" or "NSC_ELLI"
                    && rows.Single(r => r.Keyword == "NSOP").Values.ElementAtOrDefault(6) == "MIRROR"
                    && scatterRows[0].Values is { Count: 10 } v && v[1] == "0" && v[2] == "1" && Number(v[3]) == 1
                    && Number(v[4]) == 0 && v[5] == "1" && v.Skip(6).All(s => Number(s) == 0)
                    && (scatterRows.Length == 1 || source.Type == "NSC_RECT" && scatterRows.Length == 3
                        && scatterRows.Select(r => r.Values[1]).Distinct().Count() == 3 && scatterRows.All(r =>
                        r.Values.Count == 10 && Integer(r.Values[1]) is >= 0 and <= 2
                        && r.Values.Skip(2).SequenceEqual(v.Skip(2))))
                    && execution is not null && (execution.Values[9] == "0" || execution.Values[8] == "0");
                foreach (var row in rows.Where(r => r.Keyword is not ("NSOH" or "NSOP" or "NSOD")))
                    if (!(diffuse && scatterRows.Contains(row)) && !gaussian.Rows.Contains(row) && !abg.Rows.Contains(row)
                        && !tabular.Rows.Contains(row) && !diffraction.Rows.Contains(row)
                        && !(spectral is not null && row.Keyword == "NSCS" && row.Values is ["1", var side, var label]
                            && Integer(side) == spectral.FaceNumber && label == spectral.Name)
                        && !((gradient is not null || axial is not null) && row.Keyword == "NSOG")
                        && !(namedFilm is not null && row.Keyword == "NSCS" && row.Values is ["1", var filmFace, var filmName]
                            && Integer(filmFace) == namedFilm.FaceNumber && filmName == namedFilm.Name)
                        && !(pureNonSequential && (source.Type == "NSC_CBLK" || source.Type == "NSC_RBLK" && gradient is not null)
                            && IsIdealCoatingRow(row) && row.Values[1] is "1" or "2")
                        && !(gradient is not null && source.Type == "NSC_CBLK" && IsIdealCoatingRow(row) && row.Values[1] == "0")
                        && !(pureNonSequential && row.Keyword == "NSCS" && row.Values.FirstOrDefault() == "24")
                        && !emptyDiffraction.Contains(row) && !bulk.Rows.Contains(row) && !savedLambertian.Contains(row) && !physicalLambertian.Contains(row)
                        && !(source.Type is "NSC_NATB" or "NSC_COMB" && IsNativeBooleanCadRow(row))
                        && !(pureNonSequential && source.Type == "NSC_SWEE" && IsSweepCadRow(row))
                        && !(pureNonSequential && source.Type == "NSC_NATB" && ReflectiveLambertianRow(row))
                        && !(pureNonSequential && source.Type is "NSC_EVAS" or "NSC_OVAS" && IsIdealCoatingRow(row) && row.Values[1] is "1" or "2")
                        && !(pureNonSequential && source.Type is "NSC_POBJ" or "NSC_SLEN" or "NSC_DGRL" or "NSC_LET2" && IsIdealCoatingRow(row)))
                    {
                        if (pureNonSequential && source.Type == "NSC_SRCE" && row.Keyword == "NSCS"
                            && row.Values is ["7", "1", "4", _, "0"] or ["7", "2", _, _]
                            && rows.Any(r => r.Keyword == "NSCS" && r.Values is ["7", "1", "4", _, "0"])) continue;
                        if (source.Type == "NSC_SFIL" && IsRayFileProperty(row)) continue;
                        if (ReferenceEquals(row, spectrumRow)) continue;
                        if (source.Type == "NSC_IMPT" && row.Keyword == "NSCS" &&
                            row.Values is ["37", var tolerance, "2", var angle, "0", "1", var factor, var edge, "0"] &&
                            Number(tolerance) == 0 && Number(angle) == 10 && Number(factor) == 1 && Number(edge) == 0) continue;
                        CheckNativeProperty(row, source.Number, issues);
                    }
                var pose = rows.Single(r => r.Keyword == "NSOP");
                double scale = ZemaxZmxReader.MillimetersPerUnit(unit);
                var poseValues = Enumerable.Range(1, 6).Select(c => F(Value(source.Number, c) * (c <= 3 ? scale : 1))).Concat(pose.Values.Skip(6)).ToArray();
                var local = new Coordinates.CoordinateSystem(new(Number(poseValues[0]), Number(poseValues[1]), Number(poseValues[2])),
                    Number(poseValues[3]), Number(poseValues[4]), Number(poseValues[5]))
                { IntrinsicXyz = rows.FirstOrDefault(r => r.Keyword == "NSCS" && r.Values.Count == 11 && r.Values[0] == "4")?.Values[6] != "1" };
                var parent = source.ReferenceObject == 0 ? Coordinates.CoordinateSystem.Global : objects[source.ReferenceObject - 1].GroupPose;
                source = objects[i] = source with { GroupPose = parent is null ? null : local.MoveWithFrame(Coordinates.CoordinateSystem.Global, parent) };
                if (scale != 1 && source.Type is not ("NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI" or "NSC_CONE" or "NSC_CPIP" or "NSC_NULL" or "NSC_SFIL" or "NSC_SHLX" or "NSC_SRAY" or "NSC_DMDT" or "NSC_STUB" or "NSC_TSUR" or "NSC_VSRR" or "NSC_VSRE" or "NSC_VSRC" or "NSC_ASUR" or "NSC_LET2" or "NSC_EXTR" or "NSC_SLID" or "NSC_DETP" or "NSC_DETV"))
                {
                    issues.Add(new(header.Line, source.Number, "Units", $"该对象类型尚未支持 {unit} 到 mm 的单位换算。"));
                    continue;
                }
                var materialSolve = rows.FirstOrDefault(r => r.Keyword == "NSOV");
                Guid? materialSourceId = null; var materialName = poseValues.ElementAtOrDefault(6) ?? "";
                if (materialSolve?.Values.Count > 6 && Integer(materialSolve.Values[6]) != 0)
                {
                    if (!pureNonSequential || Integer(materialSolve.Values[6]) != 2 || source.Type is not ("NSC_AASL" or "NSC_SLEN"))
                        throw new InvalidDataException("材料求解需要单独映射。");
                    var sourceRow = rows.Single(r => r.Keyword == "NSOU"); var number = PickupObject(source.Number, sourceRow.Values[6]);
                    if (number >= source.Number || objects[number - 1].MappedObject is not { Parameters: StandardLensParameters { Behavior: NonSequentialSurfaceBehavior.Refractive } master } materialObject)
                        throw new InvalidDataException("材料拾取需要此前已映射的折射透镜。");
                    materialSourceId = materialObject.Id; materialName = master.Material;
                }
                if (rows.Any(r => r.Keyword == "NSOD" && r.Values.Count > 2 && r.Values[2] == "1")
                    || rows.Any(r => r.Keyword == "NSOV" && r.Values.Take(6).Contains("1")))
                    issues.Add(new(header.Line, source.Number, "VariableSnapshot", "优化变量按文件当前值导入；原变量标记保存在导入记录中。", false));
                var parameters = rows.Where(r => r.Keyword == "NSOD").ToDictionary(r => Integer(r.Values[0]), r => Value(source.Number, Integer(r.Values[0]) + 6));
                double P(int n) => parameters.TryGetValue(n, out var value) ? value : throw new InvalidDataException($"缺少参数 {n}。");
                if (source.Type is not ("NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI")
                    && rows.Any(r => r.Keyword == "NSOA" && r.Values.FirstOrDefault() != "0"))
                    issues.Add(new(header.Line, source.Number, "ObjectAperture", "该对象的自定义口径尚未映射。"));
                var behavior = materialName switch { "ABSORB" => NonSequentialSurfaceBehavior.Absorbing, "MIRROR" => NonSequentialSurfaceBehavior.Reflective, _ => NonSequentialSurfaceBehavior.Refractive };
                string Medium() => behavior == NonSequentialSurfaceBehavior.Refractive ? Material(materialName) : "Air";
                Interactions.IInteractionModel? frontDiffraction = null;
                NonSequentialObjectDefinition? mapped;
                if (source.Type == "NSC_SLID")
                {
                    if (!pureNonSequential || parameters.Count != 2 || P(1) <= 0 || P(2) <= 0 || materialName.Length != 0)
                        throw new NotSupportedException("Slide import requires its width, pixel aspect and an empty material.");
                    var image = string.Join(" ", header.Values.Skip(3));
                    if (!contents.TryGetValue(image, out var bytes)) throw new InvalidDataException("Slide bitmap is absent.");
                    var slide = new NonSequentialSlideTransmission(image, bytes);
                    mapped = NativeObject(new PlaneRectangleParameters(P(1) * scale,
                        P(1) * scale * slide.PixelsY / slide.PixelsX * P(2), NonSequentialSurfaceBehavior.Refractive)
                    { Slide = slide }, NonSequentialObjectKind.PlaneRectangle);
                }
                else if (source.Type is "NSC_VSRR" or "NSC_VSRE" or "NSC_VSRC")
                {
                    if (!pureNonSequential || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 8)) || P(5) != 0 || materialName.Length != 0
                        || new[] { 1, 2, 4 }.Any(n => P(n) != Math.Truncate(P(n))))
                        throw new InvalidDataException("体光源需要完整的八个参数、整数射线/波长编号和空材料。");
                    var x = P(6) * scale; var y = P(7) * scale; var z = P(8) * scale;
                    var layout = checked((int)P(1)); var analysis = checked((int)P(2)); var wave = checked((int)P(4));
                    mapped = source.Type switch
                    {
                        "NSC_VSRR" => NativeObject(new SourceVolumeRectangleParameters(2 * x, 2 * y, 2 * z, PowerWatts: P(3), WavelengthNumber: wave, LayoutRayCount: layout, AnalysisRayCount: analysis, AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere), NonSequentialObjectKind.SourceVolumeRectangle),
                        "NSC_VSRE" => NativeObject(new SourceVolumeEllipseParameters(x, y, z, PowerWatts: P(3), WavelengthNumber: wave, LayoutRayCount: layout, AnalysisRayCount: analysis, AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere), NonSequentialObjectKind.SourceVolumeEllipse),
                        _ => NativeObject(new SourceVolumeCylinderParameters(x, y, 2 * z, PowerWatts: P(3), WavelengthNumber: wave, LayoutRayCount: layout, AnalysisRayCount: analysis, AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere), NonSequentialObjectKind.SourceVolumeCylinder)
                    };
                }
                else if (source.Type == "NSC_ASUR")
                {
                    if (!pureNonSequential || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 7)) || P(7) != 0
                        || behavior == NonSequentialSurfaceBehavior.Refractive)
                        throw new NotSupportedException("非球面薄壳当前支持零多项式项的反射或吸收圆锥曲面。");
                    mapped = NativeObject(new ConicSurfaceParameters(P(1) * scale, P(2), P(3) * scale, P(3) * scale, P(4) * scale, P(4) * scale, behavior), NonSequentialObjectKind.ConicSurface);
                }
                else if (source.Type == "NSC_LET2")
                {
                    if (!pureNonSequential || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 11)) || behavior != NonSequentialSurfaceBehavior.Refractive
                        || P(10) != Math.Truncate(P(10)) || P(11) != Math.Truncate(P(11)))
                        throw new NotSupportedException("矩形微透镜阵列需要完整的十一参数、整数单元数和均匀折射材料。");
                    mapped = NativeObject(new RectangularLensletArrayParameters(P(1) * scale, P(2) * scale, P(3) * scale, P(6) * scale, P(7), P(8) * scale, P(9), checked((int)P(10)), checked((int)P(11)), Medium()), NonSequentialObjectKind.RectangularLensletArray);
                }
                else if (source.Type == "NSC_STUB")
                {
                    if (!pureNonSequential || parameters.Count != 7 || P(5) != 0 || materialName.Length != 0
                        || new[] { 1, 2, 4 }.Any(n => P(n) != Math.Truncate(P(n))))
                        throw new InvalidDataException("管状光源参数或材料尚未映射。");
                    mapped = NativeObject(new SourceVolumeCylinderParameters(P(7) * scale, P(7) * scale, P(6) * scale,
                        PowerWatts: P(3), WavelengthNumber: checked((int)P(4)), LayoutRayCount: checked((int)P(1)), AnalysisRayCount: checked((int)P(2)),
                        AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere, SurfaceOnly: true, FrontOrigin: true), NonSequentialObjectKind.SourceVolumeCylinder);
                }
                else if (source.Type == "NSC_SPLZ")
                {
                    if (!pureNonSequential || P(1) is < 5 or > 124 || P(1) != Math.Truncate(P(1)) || P(2) is not (0 or 1)
                        || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 2 + 2 * (int)P(1))))
                        throw new NotSupportedException("旋转自由曲面需要完整的轴向控制点和实体标记。");
                    var profile = Enumerable.Range(0, (int)P(1)).Select(i =>
                        new FreeformZPoint(P(3 + 2 * i) * scale, Math.Abs(P(4 + 2 * i)) * scale)).ToArray();
                    mapped = NativeObject(new FreeformZParameters(profile, P(2) == 1, Medium(), behavior), NonSequentialObjectKind.FreeformZ);
                }
                else if (source.Type == "NSC_TSUR")
                {
                    // The documented third/fourth parameters are unused; retain them in provenance.
                    if (!pureNonSequential || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 14)) || P(5) != 0 && (P(6) != 0 || P(7) != 0) || Enumerable.Range(8, 7).Any(n => P(n) != 0)
                        || behavior == NonSequentialSurfaceBehavior.Refractive)
                        throw new NotSupportedException("环面薄壳当前支持单轴弯曲且无多项式项的反射或吸收柱面。");
                    mapped = NativeObject(new CylindricalSurfaceParameters((P(5) != 0 ? P(5) : P(6)) * scale, P(7), P(1) * scale, P(2) * scale, behavior)
                    { CurvedAlongX = P(5) != 0 }, NonSequentialObjectKind.CylindricalSurface);
                }
                else if (source.Type == "NSC_DETV")
                {
                    if (!pureNonSequential || materialName.Length != 0 || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 6))
                        || Enumerable.Range(4, 3).Any(n => P(n) != Math.Truncate(P(n))))
                        throw new NotSupportedException("体素探测器需要透明无材料的矩形体积和整数网格。");
                    mapped = NativeObject(new DetectorVolumeParameters(P(1) * scale, P(2) * scale, P(3) * scale,
                        checked((int)P(4)), checked((int)P(5)), checked((int)P(6))), NonSequentialObjectKind.DetectorVolume);
                }
                else if (source.Type is "NSC_NATB" or "NSC_COMB")
                {
                    var cad = source.Type == "NSC_COMB";
                    if (!pureNonSequential || P(1) != Math.Truncate(P(1)) || P(1) is < 0 or > 6)
                        throw new NotSupportedException("该组合实体定义尚未支持。");
                    if (cad)
                    {
                        if (parameters.Keys.Any(n => n < 1 || n > 22) || P(3) != Math.Truncate(P(3)) || P(3) is < 1 or > 3
                            || new[] { 4, 5, 6 }.Any(n => P(n) < 1 || P(n) > 1_000_000 || P(n) != Math.Truncate(P(n)))
                            || new[] { 2, 7, 8, 9, 10, 11, 12 }.Any(n => parameters.GetValueOrDefault(n) != 0))
                            throw new NotSupportedException("该 CAD 布尔设置不能由精确原生父几何重建。");
                    }
                    else if (!parameters.Keys.Order().SequenceEqual(new[] { 1 }.Concat(Enumerable.Range(5, 10))))
                        throw new NotSupportedException("该组合实体定义尚未支持。");
                    var parents = new List<Guid>(); var ended = false;
                    var firstParent = cad ? 13 : 5;
                    for (var n = firstParent; n < firstParent + 10; n++)
                    {
                        if (P(n) == 0) { ended = true; continue; }
                        if (ended || P(n) != Math.Truncate(P(n))) throw new InvalidDataException("组合实体父对象编号无效。");
                        var number = firstByGroup[source.Surface] + checked((int)P(n)) - 1;
                        if (number < firstByGroup[source.Surface] || number >= source.Number || objects[number - 1].MappedObject is not { } template)
                            throw new InvalidDataException("组合实体需要前面的已映射父对象。");
                        parents.Add(template.Id);
                    }
                    var solid = new BooleanSolidParameters(string.Join(" ", header.Values.Skip(3)), parents, Medium(), behavior, cad);
                    // Native Boolean face entries are regenerated from the contributing parents.
                    // Require an exact match and resolve optics on the actual boundary at trace time.
                    if (!cad && scatterRows.Any(ReflectiveLambertianRow))
                    {
                        var inherited = solid.Expression.Where(char.IsAsciiLetterUpper).Distinct()
                            .Select(letter => objects.First(o => o.MappedObject?.Id == parents[letter - 'A']).MappedObject!.Parameters)
                            .Where(p => p.Grating is not null && p.LambertianSettings?.ReflectiveGrating == true)
                            .Select(p => p.LambertianSettings!.Faces.Single(f => f.ForceReflection)).ToArray();
                        var child = scatterRows.Where(ReflectiveLambertianRow).ToArray();
                        if (child.Select(r => Integer(r.Values[1])).Distinct().Count() != child.Length ||
                            child.Any(r => !inherited.Any(f => f.Fraction == Number(r.Values[3]) && f.ScatterRayCount == Integer(r.Values[5]))))
                            throw new NotSupportedException("布尔结果的反射散射记录与父光栅面的设置不一致。");
                        issues.Add(new(child[0].Line, source.Number, "InheritedGratingScatter",
                            "布尔结果面继承对应父光栅的反射、衍射及逐级朗伯散射设置。", false));
                    }
                    mapped = NativeObject(solid, NonSequentialObjectKind.BooleanSolid);
                    if (cad) issues.Add(new(header.Line, source.Number, "AnalyticBooleanReconstruction",
                        "使用精确的平面／球面原生父几何重建布尔实体；保留 CAD 拟合与加速参数，不调用 NURBS 内核。", false));
                }
                else if (source.Type == "NSC_SWEE")
                {
                    if (!pureNonSequential || !parameters.Keys.Order().SequenceEqual(Enumerable.Range(1, 12).Append(16))
                        || P(1) != Math.Truncate(P(1)) || P(1) < 1 || P(1) >= source.Number
                        || objects[(int)P(1) - 1].MappedObject is not { Parameters: StandardLensParameters } template)
                        throw new InvalidDataException("扫掠体需要完整的截面参数和在前的标准透镜父对象。");
                    if (P(12) != 3 || P(16) != 1)
                        throw new NotSupportedException("当前支持带双端帽的实体扫掠。");
                    var cadRows = rows.Where(IsSweepCadRow).ToArray();
                    if (cadRows.Length > 1)
                        throw new InvalidDataException("扫掠体的 CAD 属性重复。");
                    var cad = cadRows.SingleOrDefault();
                    var sweep = new SweptObjectParameters(template.Id,
                        new(P(2), P(3), P(4)), new(P(5), P(6), P(7)), new(P(8), P(9), P(10)),
                        P(11), Medium(), behavior, cad is null ? 0 : Number(cad.Values[1]));
                    sweep.Validate(template);
                    mapped = NativeObject(sweep, NonSequentialObjectKind.SweptObject);
                }
                else if (source.Type == "NSC_EXTR")
                {
                    if (!pureNonSequential || parameters.Count != 7 || P(2) != P(4) || P(3) != P(5))
                        throw new NotSupportedException("当前拉伸体支持相同前后缩放的直线多边形轮廓。");
                    var reference = rows.FirstOrDefault(r => r.Keyword == "NSOA")?.Values.ElementAtOrDefault(1)
                        ?? string.Join(" ", header.Values.Skip(3));
                    if (!contents.TryGetValue(reference, out var data)) throw new InvalidDataException("拉伸体缺少轮廓文件。");
                    var mesh = ExtrudedPolygonMesh(ReadPolygonAperture(data), P(1) * scale, P(2) * scale, P(3) * scale, P(6) * scale, P(7) * scale);
                    mapped = NativeObject(new MeshObjectParameters(RegisterMesh(mesh), behavior, Medium()));
                }
                else if (source.Type == "NSC_ARRR")
                {
                    if (!pureNonSequential || parameters.Count != 9)
                        throw new NotSupportedException("环形阵列需要九个完整参数。");
                    int Exact(int n) => P(n) == Math.Truncate(P(n)) ? checked((int)P(n))
                        : throw new InvalidDataException("环形阵列模板、模式和个数须为整数。");
                    var parentNumber = firstByGroup[source.Surface] + Exact(1) - 1;
                    if (parentNumber < firstByGroup[source.Surface] || parentNumber >= source.Number
                        || objects[parentNumber - 1].MappedObject is not { } template)
                        throw new InvalidDataException("环形阵列模板必须是前面的已映射对象。");
                    var ring = new RingArrayLayout(Exact(2), P(4), P(5), P(6), P(7), P(8), P(9));
                    mapped = NativeObject(new LensArrayParameters(template.Id, Exact(3), 1, 1, default,
                        new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default, ring: ring).WithNativeRingMedium(template), NonSequentialObjectKind.LensArray);
                }
                else if (source.Type == "NSC_ARRA")
                {
                    if (!pureNonSequential || parameters.Keys.Any(k => k < 1 || k > 33)) throw new NotSupportedException("该阵列定义尚未支持。");
                    int Exact(int n) => P(n) == Math.Truncate(P(n)) ? checked((int)P(n)) : throw new InvalidDataException("阵列模板和数量须为整数。");
                    var parentNumber = firstByGroup[source.Surface] + Exact(1) - 1;
                    if (parentNumber < firstByGroup[source.Surface] || parentNumber >= source.Number || objects[parentNumber - 1].MappedObject is not { } template)
                        throw new InvalidDataException("阵列模板必须是前面的已映射对象。");
                    Vector3D V(int n) => new(P(n), P(n + 1), P(n + 2));
                    double Optional(int n) => parameters.GetValueOrDefault(n);
                    mapped = NativeObject(new LensArrayParameters(template.Id, Exact(2), Exact(3), Exact(4), V(5), V(8), V(11), V(14), V(17),
                        new(Optional(22), Optional(25), Optional(28)), new(Optional(23), Optional(26), Optional(29)),
                        new(Optional(24), Optional(27), Optional(30))), NonSequentialObjectKind.LensArray);
                }
                else if (source.Type == "NSC_DMDT")
                {
                    if (!pureNonSequential || materialName != "MIRROR" || parameters.Count < 10 || parameters.Keys.Any(k => k < 1 || k > 259))
                        throw new InvalidDataException("MEMS 需要镜面材料和完整状态字。");
                    int Exact(int n) => P(n) == Math.Truncate(P(n)) ? checked((int)P(n)) : throw new InvalidDataException("MEMS 数量和状态字须为整数。");
                    double Angle(int n) => MemsMirrorParameters.ConvertAngle(P(n), zemax: true);
                    mapped = NativeObject(new MemsMirrorParameters(Exact(1), Exact(2), P(3) * scale, P(4) * scale, Angle(5), Angle(6), Angle(7), Angle(8), Exact(9),
                        Enumerable.Range(10, parameters.Count - 9).Select(Exact).ToArray())
                    { DisplayZemaxAngles = true }, NonSequentialObjectKind.MemsMirror);
                }
                else if (source.Type == "NSC_CBL2")
                {
                    if (parameters.Count != 6) throw new InvalidDataException("倾斜端面圆柱需要六个参数。");
                    mapped = NativeObject(new CylinderParameters(P(1) * scale, P(2) * scale, Medium(), behavior)
                    { EndPlanes = new(P(5), P(3), P(6), P(4)) }, NonSequentialObjectKind.Cylinder);
                }
                else if (source.Type == "NSC_SFIL")
                {
                    string reference = string.Join(" ", header.Values.Skip(3));
                    if (!pureNonSequential || materialName.Length != 0 || parameters.Keys.Any(k => k < 1 || k > 9)
                        || !Path.GetExtension(reference).Equals(".dat", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("文件光源需要独立非序列模式、空材料和 DAT 文件。");
                    if (!contents.TryGetValue(reference, out var encoded))
                        throw new InvalidDataException($"缺少光线文件 {reference} 或文件超出读取限额。");
                    var emitterData = new RayFileData(reference, encoded);
                    mapped = NativeObject(ReadRayFileSource(emitterData, rows, n => P(n), scale), NonSequentialObjectKind.SourceFile);
                }
                else if (source.Type == "NSC_SIES")
                {
                    var reference = string.Join(" ", header.Values.Skip(3));
                    if (!contents.TryGetValue(reference, out var data)) throw new InvalidDataException($"缺少 IES 配光文件 {reference}。");
                    if (parameters.Count is not (5 or 6) || materialName.Length != 0)
                        throw new InvalidDataException("IES 光源参数或材料无效。");
                    var distribution = new PhotometricSourceDistribution(ZemaxZmxReader.Decode(Convert.FromBase64String(data)));
                    distribution.Validate();
                    mapped = NativeObject(new SourcePointParameters(P(3), (int)P(4), 180, (int)P(1), (int)P(2))
                    { Photometry = distribution }, NonSequentialObjectKind.SourcePoint);
                }
                else if (source.Type is "NSC_CONE" or "NSC_CPIP")
                {
                    if (materialName is not ("" or "MIRROR" or "ABSORB"))
                        throw new InvalidDataException("锥形薄壳不支持该材料。");
                    var shell = source.Type switch
                    {
                        "NSC_CONE" when parameters.Count == 4 => new ConeShellParameters(P(1) * scale, P(2) * scale, P(3) * scale, P(4) * scale, behavior),
                        "NSC_CPIP" when parameters.Count == 3 => new ConeShellParameters(0, P(1) * scale, P(2) * scale, P(3) * scale, behavior),
                        _ => throw new InvalidDataException("锥形薄壳的参数不完整。")
                    };
                    mapped = NativeObject(shell, NonSequentialObjectKind.ConeShell);
                }
                else if (source.Type is "NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI")
                {
                    if (materialName is not ("" or "MIRROR" or "ABSORB"))
                        throw new InvalidDataException("薄曲面的材料定义尚未映射。");
                    var sheet = source.Type switch
                    {
                        "NSC_SSUR" when parameters.Count == 4 => new ConicSurfaceParameters(P(1), P(2), Math.Abs(P(3)), Math.Abs(P(3)), P(4), P(4), behavior, FarRim: P(3) < 0),
                        "NSC_ANNU" when parameters.Count == 4 => new ConicSurfaceParameters(0, 0, P(1), P(2), P(3), P(4), behavior),
                        "NSC_ELLI" when parameters.Count == 2 => new ConicSurfaceParameters(0, 0, P(1), P(2), Behavior: behavior),
                        _ => throw new InvalidDataException("曲面参数不完整。")
                    };
                    var aperture = rows.SingleOrDefault(r => r.Keyword == "NSOA");
                    if (aperture is not null && aperture.Values[0] != "0")
                    {
                        if (aperture.Values.Count != 2 || aperture.Values[0] != "1" || !contents.TryGetValue(aperture.Values[1], out var data))
                            throw new InvalidDataException("曲面缺少自定义口径文件。");
                        sheet = sheet with { Polygon = ReadPolygonAperture(data) };
                    }
                    if (scale != 1) sheet = sheet with
                    {
                        Radius = sheet.Radius * scale,
                        OuterX = sheet.OuterX * scale,
                        OuterY = sheet.OuterY * scale,
                        InnerX = sheet.InnerX * scale,
                        InnerY = sheet.InnerY * scale,
                        Polygon = sheet.Polygon?.Select(v => new NscApertureVertex(v.X * scale, v.Y * scale)).ToArray()
                    };
                    sheet.Validate();
                    mapped = NativeObject(sheet, NonSequentialObjectKind.ConicSurface);
                }
                else if (source.Type == "NSC_RBLK" && (gradient is not null || spectral is not null || bulk.Model?.WavelengthShift is not null))
                {
                    if (parameters.Keys.Any(k => k is < 1 or > 9) || P(1) != P(4) || P(2) != P(5)
                        || Enumerable.Range(6, 4).Any(k => P(k) != 0))
                        throw new NotSupportedException("矩形光学介质要求平行端面和等截面。");
                    mapped = NativeObject(new BoxParameters(2 * P(1), 2 * P(2), P(3), Medium(), behavior)
                    { Gradient = gradient, SpectralCoating = spectral }, NonSequentialObjectKind.Box);
                }
                else if (source.Type is "NSC_RBLK" or "NSC_RPIP")
                {
                    if (parameters.Keys.Any(k => k is < 1 or > 9)) throw new InvalidDataException("矩形体含未知参数。");
                    bool openEnds = source.Type == "NSC_RPIP";
                    if (openEnds && behavior == NonSequentialSurfaceBehavior.Refractive && materialName.Length != 0)
                        throw new InvalidDataException("开放矩形管不能作为折射实体。");
                    var mesh = RectangularVolumeMesh(P(1), P(2), P(3), P(4), P(5), P(6), P(7), P(8), P(9), openEnds);
                    mapped = NativeObject(new MeshObjectParameters(RegisterMesh(mesh), behavior, Medium()));
                }
                else if (source.Type is "NSC_TFHO" or "NSC_TFSO")
                {
                    if (parameters.Count is not (4 or 6) || source.Type == "NSC_TFHO" && materialName is not ("" or "MIRROR" or "ABSORB"))
                        throw new InvalidDataException("圆环薄壳的参数或介质无效。");
                    // Older files retain two unused parameter cells after the four shape parameters.
                    mapped = NativeObject(new TorusSurfaceParameters(P(1) * scale, P(2) * scale, P(3), P(4), behavior)
                    { Solid = source.Type == "NSC_TFSO", Material = Medium() }, NonSequentialObjectKind.TorusSurface);
                }
                else if (source.Type is "NSC_FRES" or "NSC_FRE2" or "NSC_TFRR")
                {
                    if (behavior != NonSequentialSurfaceBehavior.Refractive)
                        throw new InvalidDataException("该菲涅耳实体的边界行为尚未支持。");
                    var profile = ReadFresnelProfile(source.Type, parameters, scale,
                        string.Join(" ", header.Values.Skip(3)), contents);
                    var bounds = profile.Bounds();
                    mapped = NativeObject(new StandardLensParameters(0, 0, 0, 0, bounds.MaxZ - bounds.MinZ,
                        bounds.Y, Medium(), Fresnel: profile), NonSequentialObjectKind.StandardLens);
                }
                else if (source.Type is "NSC_TFRA" or "NSC_TFTO")
                {
                    var name = string.Join(" ", header.Values.Skip(3));
                    if (!contents.TryGetValue(name, out var encoded)) throw new InvalidDataException($"缺少轮廓表 {name}。");
                    var mesh = ReadFacetTable(name, encoded, source.Type == "NSC_TFTO", parameters, behavior);
                    mapped = NativeObject(new MeshObjectParameters(RegisterMesh(mesh), behavior, Medium()));
                }
                else if (source.Type == "NSC_IMPT")
                {
                    string reference = string.Join(" ", header.Values.Skip(3));
                    if (!pureNonSequential)
                        throw new NotSupportedException(NonSequentialStepDisplay.DisplayOnly);
                    bool ignored = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values.FirstOrDefault() == "4")
                        ?.Values is ["4", _, "1", ..];
                    if (!parameters.Keys.Order().SequenceEqual(new[] { 1, 2, 3, 4, 5, 9 }) ||
                        P(1) <= 0 || P(2) != 1 || P(9) != 0 || Enumerable.Range(3, 3).Any(i => !double.IsInteger(P(i))) ||
                        Path.GetExtension(reference).ToLowerInvariant() is not (".step" or ".stp") ||
                        !contents.TryGetValue(reference, out var encoded))
                        throw new InvalidDataException(NonSequentialStepDisplay.InvalidSource);
                    var (mesh, display) = NonSequentialStepDisplay.Create(reference, encoded, contents.GetValueOrDefault(reference + ".ZMN"),
                        P(1), checked((int)P(3)), checked((int)P(4)), checked((int)P(5)));
                    if (display.BoundaryDeviation)
                        issues.Add(new(header.Line, source.Number, "StepBoundaryDeviation", NonSequentialStepDisplay.BoundaryWarning, false));
                    if (!display.CanTrace && (!ignored || materialName.Length != 0))
                        throw new NotSupportedException(NonSequentialStepDisplay.DisplayOnly);
                    mapped = NativeObject(new MeshObjectParameters(RegisterMesh(mesh),
                        display.CanTrace ? behavior : NonSequentialSurfaceBehavior.Absorbing, Medium())
                    { StepDisplay = display });
                }
                else if (source.Type == "NSC_POBJ")
                {
                    if (parameters.Count != 2) throw new InvalidDataException("多边形对象需要缩放和体积标记两个参数。");
                    var reference = string.Join(" ", header.Values.Skip(3));
                    string polygon;
                    if (contents.TryGetValue(reference, out var encoded))
                    {
                        if (encoded.Length > 4 * ((1024 * 1024 + 2) / 3)) throw new InvalidDataException("多边形资源超过大小限制。");
                        using var reader = new StreamReader(new MemoryStream(Convert.FromBase64String(encoded)), new System.Text.UTF8Encoding(false, true));
                        polygon = reader.ReadToEnd();
                    }
                    else
                    {
                        var path = FindAsset(assetDirectory, reference) ?? throw new InvalidDataException($"缺少多边形资源：{reference}");
                        polygon = BoundedFile.ReadAllText(path, 1024 * 1024, "Polygon object");
                    }
                    var (mesh, faceBehavior) = ReadPolygon(polygon, reference, P(1), P(2) != 0, behavior);
                    if (gradient is not null)
                    {
                        if (P(2) != 1 || faceBehavior != NonSequentialSurfaceBehavior.Refractive)
                            throw new NotSupportedException("梯度多边形对象需要闭合折射体。");
                        _ = NonSequentialGradientPolyhedra.Get(mesh);
                    }
                    else if (P(2) != 0 && (!mesh.IsClosed || !mesh.IsManifold || !mesh.IsConnected || !mesh.IsOrientable
                        || mesh.HasSelfIntersections || mesh.SignedVolumeCubicMillimeters <= 0))
                    {
                        issues.Add(new(header.Line, source.Number, "PolygonVolumeTopology",
                            "多边形体的边界未通过闭合体检查；可显示原始多边形，完整体传播不可用。"));
                    }
                    mapped = NativeObject(new MeshObjectParameters(RegisterMesh(mesh), faceBehavior, Medium()) { Gradient = gradient });
                }
                else if (source.Type == "NSC_DETP")
                {
                    if (!pureNonSequential || parameters.Count != 5 || materialName is not ("" or "ABSORB" or "MIRROR"))
                        throw new InvalidDataException("极坐标探测器需要完整五项参数和吸收、透过或反射交互。");
                    var polar = new NonSequentialPolarDetector(P(1), P(2) * scale, materialName == "MIRROR");
                    mapped = NativeObject(new DetectorRectangleParameters(2 * polar.RadiusMillimeters, 2 * polar.RadiusMillimeters,
                        checked((int)P(3)), checked((int)P(4)), false, materialName == "ABSORB")
                    { Polar = polar, RecordColor = true, Mirroring = (NonSequentialDetectorMirroring)checked((int)P(5)) }, NonSequentialObjectKind.DetectorRectangle);
                    if (new[] { 3, 4, 5 }.Any(n => P(n) != Math.Truncate(P(n))))
                        throw new InvalidDataException("极坐标探测器像素数和镜像模式必须为整数。");
                }
                else if (source.Type == "NSC_NULL") mapped = NativeObject(new NullObjectParameters());
                else if (source.Type == "NSC_CBLK")
                {
                    if (parameters.Count != 3)
                        throw new InvalidDataException("圆柱体需要前端半径、长度和后端半径三个参数。");
                    // A plane/plane native lens has the exact cylinder geometry and its origin at the front vertex.
                    mapped = behavior != NonSequentialSurfaceBehavior.Refractive
                        ? P(1) == P(3) ? NativeObject(new CylinderParameters(P(1), P(2), Medium(), behavior) { EndPlanes = new() }, NonSequentialObjectKind.Cylinder)
                            : NativeObject(new StandardLensParameters(0, 0, 0, 0, P(2), P(1), Medium()) { BackMechanicalRadius = P(3), Behavior = behavior }, NonSequentialObjectKind.StandardLens)
                        : P(1) == P(3) ? NativeObject(new StandardLensParameters(0, 0,
                        0, 0, P(2), P(1), Medium())
                        { CylinderBlockFaceNumbers = pureNonSequential }, NonSequentialObjectKind.StandardLens)
                        : NativeObject(RotationalLens(0, 0, 0, 0, P(2), P(1), P(3)), NonSequentialObjectKind.OpticalAssembly);
                }
                else if (source.Type == "NSC_SPHE")
                {
                    if (parameters.Count != 2 || P(2) == 0 && behavior == NonSequentialSurfaceBehavior.Refractive)
                        throw new InvalidDataException("空心球面不支持折射材料。");
                    mapped = NativeObject(new SphereParameters(P(1), Medium(), behavior), NonSequentialObjectKind.Sphere);
                }
                else if (source.Type == "NSC_AASL")
                {
                    if (!pureNonSequential || parameters.Count != 26 || P(1) != P(3) || P(2) != P(4)
                        || Enumerable.Range(9, 8).Concat(Enumerable.Range(19, 8)).Any(n => P(n) != 0))
                        throw new NotSupportedException("环形透镜当前支持相同前后内外径的圆锥曲面；高阶非球面项仍受限。");
                    var front = new Geometries.StandardGeometry(P(17), P(18)); var back = new Geometries.StandardGeometry(P(6), P(7));
                    var thickness = P(8) + front.Sag(P(5), 0) - back.Sag(P(5), 0);
                    mapped = NativeObject(new StandardLensParameters(P(17), P(6), P(18), P(7), thickness, P(2), Medium())
                    { InnerRadiusMillimeters = P(1), Behavior = behavior }, NonSequentialObjectKind.StandardLens);
                }
                else if (source.Type is "NSC_SLEN" or "NSC_DGRL" || (source.Type is "NSC_BIN2"
                    && records.Any(r => r.Keyword == "MODE" && r.Values[0] == "SEQ")))
                {
                    if (source.Type == "NSC_DGRL")
                    {
                        if (P(12) != 0 || P(11) != Math.Truncate(P(11)) || parameters.Any(p => p.Key > 12 && p.Value != 0))
                            throw new InvalidDataException("未实现该刻线频率函数或衍射级次。");
                        frontDiffraction = new Interactions.RuledGratingInteractionModel(P(10), checked((int)P(11)));
                    }
                    else if (source.Type == "NSC_BIN2")
                    {
                        var count = P(12);
                        if (count != Math.Truncate(count) || count is < 0 or > 230 || P(10) != Math.Truncate(P(10)))
                            throw new InvalidDataException("无效的二元相位系数或衍射级次。");
                        frontDiffraction = new Interactions.DiffractivePhaseInteractionModel(
                            new Phase.NormalizedRadialPhaseProfile(P(11), Enumerable.Range(13, (int)count).Select(P).ToArray(), checked((int)P(10))));
                    }
                    // Native mechanical apertures are constrained by the clear
                    // apertures after pickup evaluation. A valid saved solve
                    // may evaluate below that bound (including zero).
                    var frontMechanical = Math.Max(P(3), P(4));
                    var backMechanical = Math.Max(P(8), P(9));
                    if (source.Type == "NSC_SLEN" && parameters.Count != 9 || P(3) <= 0 || P(8) <= 0
                        || behavior != NonSequentialSurfaceBehavior.Refractive && (!pureNonSequential
                            || source.Type != "NSC_SLEN" && !(source.Type == "NSC_DGRL" && behavior == NonSequentialSurfaceBehavior.Reflective)))
                        throw new InvalidDataException("标准透镜的口径无效、超半球或反射/吸收材料尚未映射。");
                    mapped = behavior != NonSequentialSurfaceBehavior.Refractive || frontMechanical == backMechanical || P(3) != frontMechanical || P(8) != backMechanical
                        ? NativeObject(new StandardLensParameters(P(1), P(6), P(2), P(7), P(5), frontMechanical, Medium(),
                            P(3) == frontMechanical ? null : P(3), P(8) == backMechanical ? null : P(8))
                        { BackMechanicalRadius = frontMechanical == backMechanical ? null : backMechanical, Behavior = behavior }, NonSequentialObjectKind.StandardLens)
                        : NativeObject(RotationalLens(P(1), P(6), P(2), P(7), P(5), P(3), P(8)), NonSequentialObjectKind.OpticalAssembly);
                }
                else if (source.Type == "NSC_TLEN")
                {
                    if (parameters.Count != 25 || P(1) <= 0 || P(3) <= 0 || behavior != NonSequentialSurfaceBehavior.Refractive
                        || parameters.Any(p => p.Key is (>= 9 and <= 14) or >= 18 && p.Value != 0))
                        throw new InvalidDataException("环面透镜的高阶非球面项或材料尚未支持。");
                    mapped = NativeObject(new StandardLensParameters(P(7), P(16), P(8), P(17), P(3), P(1), Medium(),
                        Toroid: new(P(2), P(6), P(15))), NonSequentialObjectKind.StandardLens);
                }
                else if (source.Type is "NSC_EVAS" or "NSC_OVAS")
                {
                    var odd = source.Type == "NSC_OVAS"; var count = odd ? 12 : 8;
                    var back = odd ? 19 : 15; var frontEdge = odd ? 33 : 25;
                    if (parameters.Count != (odd ? 35 : 27) || behavior != NonSequentialSurfaceBehavior.Refractive || P(1) <= 0 || P(frontEdge + 1) <= 0)
                        throw new InvalidDataException("非球面透镜的参数或材料不在当前映射范围。");
                    var air = ComponentSnapshotFactory.FromMaterial(registry.Resolve("Air"));
                    var glass = ComponentSnapshotFactory.FromMaterial(registry.Resolve(Medium()));
                    var film = ComponentSnapshotFactory.FromCoating(new NoneCoatingModel());
                    NonSequentialOpticalInterface Face(int face, double z, int radius, int conic, int coefficients, double clear, double edge,
                        ComponentSnapshot before, ComponentSnapshot after) => new(face, z, P(radius), P(conic), clear, edge, before, after, film,
                            surfaceGeometry: new(odd ? "odd_asphere" : "even_asphere", P(radius), P(conic), Enumerable.Range(coefficients, count).Select(P).ToArray()),
                            frame: new(new(0, 0, z), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)));
                    mapped = NativeObject(new OpticalAssemblyParameters([
                        Face(1, 0, 5, 6, 7, P(1), P(frontEdge), air, glass),
                        Face(2, P(2), back, back + 1, back + 2, P(frontEdge + 1), P(frontEdge + 2), glass, air)]), NonSequentialObjectKind.OpticalAssembly);
                }
                else
                {
                    var mapRows = new List<ZemaxNscRecord> { header with { Values = source.Type == "NSC_DETC" ? new[] { "NSC_DETE", "0", "0" } : header.Values }, pose with { Values = poseValues } };
                    foreach (var row in rows.Where(r => r.Keyword == "NSOD"))
                    {
                        var values = row.Values.ToArray(); values[1] = F(P(Integer(values[0])));
                        // Detector Color parameter 11 is documented as unused;
                        // it must not inherit Detector Rectangle's PSF meaning.
                        if (source.Type == "NSC_DETC" && Integer(values[0]) == 11) values[1] = "0";
                        if (source.Type == "NSC_SHLX" && Integer(values[0]) is 6 or 7)
                            values[1] = F(P(Integer(values[0])) * scale);
                        if (values.Length > 2) values[2] = "0"; if (values.Length > 6) values[6] = "0";
                        mapRows.Add(row with { Values = values });
                    }
                    mapped = Map(source.Number, source.Type == "NSC_DETC" ? "NSC_DETE" : source.Type, mapRows.ToArray(), issues);
                    if (mapped?.Parameters is DetectorRectangleParameters detector && source.Type == "NSC_DETC")
                        mapped = mapped with
                        {
                            Parameters = detector with
                            {
                                RecordColor = true,
                                SpectralRecording = spectrumRow is null ? null : new(Integer(spectrumRow.Values[2]),
                                1000 * Number(spectrumRow.Values[3]), 1000 * Number(spectrumRow.Values[4]))
                            }
                        };
                }
                if ((!pureNonSequential || mapped?.Parameters is not SourceParameters)
                    && rows.Any(r => r.Keyword == "NSCS" && r.Values.Count == 12 && r.Values[0] == "6" && r.Values[11] != "0"))
                    throw new NotSupportedException("体散射次数只适用于独立非序列光源。");
                if (mapped is not null && mapped.Parameters is SourceParameters emitter)
                {
                    var pol = rows.FirstOrDefault(r => r.Keyword == "NSCS" && r.Values[0] == "6");
                    var physics = pol is null ? emitter.Physics : new NonSequentialSourcePhysics(Integer(pol.Values[1]) != 0
                        ? new SystemPolarization(true) : new SystemPolarization(false,
                            Number(pol.Values[2]), Number(pol.Values[3]), Number(pol.Values[4]), Number(pol.Values[5])), PhaseDegrees: Number(pol.Values[6]))
                    {
                        PositiveTimePhaseConvention = true,
                        UseSobolSampling = pol.Values[10] == "1",
                        CoherenceLengthMillimeters = Number(pol.Values[7]) * scale,
                        BulkScatterMode = (NonSequentialBulkScatterMode)Integer(pol.Values[11])
                    };
                    physics = (physics ?? new()) with
                    {
                        PositiveTimePhaseConvention = true,
                        ZeroJonesDefaultsToY = physics?.Polarization is { Unpolarized: false, Jx: 0, Jy: 0 }
                    };
                    if (pureNonSequential) physics = physics with { CoherenceGroup = coherenceGroup };
                    if (pureNonSequential && emitter is SourceEllipseParameters ellipse
                        && rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["7", "1", "4", _, "0"]) is { } hex)
                    {
                        var pitch = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["7", "2", _, _]);
                        if (pitch is null || Number(pitch.Values[3]) != 0) throw new InvalidDataException("六角阵列缺少有效单元间距。");
                        emitter = ellipse with { HexagonalArray = new(Integer(hex.Values[3]), Number(pitch.Values[2]) * scale) };
                    }
                    var spectrum = rows.FirstOrDefault(r => r.Keyword == "NSCS" && r.Values[0] == "7" && r.Values.ElementAtOrDefault(1) == "3");
                    if (spectrum is not null && Integer(spectrum.Values[2]) != 0)
                    {
                        var (bands, protocol) = ReadSourceSpectrum(spectrum);
                        physics = (physics ?? new()) with { Spectrum = bands, SpectrumProtocol = protocol };
                        // A selected source color model overrides the saved system wavelength number.
                        emitter = emitter with { WavelengthNumber = 0 };
                        if (protocol == NonSequentialColorimetry.SpectrumFitProtocol)
                            issues.Add(new(spectrum.Line, source.Number, "TristimulusSpectrumFit", "XYZ 颜色已按非负光谱拟合导入，光谱权重随工程保存。", Blocking: false));
                    }
                    if (records.FirstOrDefault(r => r.Keyword == "UNIT")?.Values.ElementAtOrDefault(2) == "L")
                    {
                        var waves = records.Where(r => r.Keyword == "WAVM").ToDictionary(r => Integer(r.Values[0]),
                            r => new NonSequentialSpectralSample(Number(r.Values[1]) * 1000, Number(r.Values[2])));
                        var bands = physics?.Spectrum ?? (emitter.WavelengthNumber == 0 ? waves.OrderBy(p => p.Key).Select(p => p.Value).ToArray()
                            : new[] { waves[emitter.WavelengthNumber] with { RelativePower = 1 } });
                        emitter = emitter with { PowerWatts = emitter.PowerWatts / NonSequentialColorimetry.PhotopicLumensPerWatt(bands) };
                        physics = (physics ?? new()) with { SpectrumProtocol = (physics?.SpectrumProtocol ?? "System wavelengths") + "; CIE1931 photopic Km=683 lm/W" };
                    }
                    mapped = mapped with { Parameters = emitter with { Physics = physics } };
                }
                if (mapped is not null)
                {
                    if (rows.FirstOrDefault(r => r.Keyword == "NSCS" && r.Values.FirstOrDefault() == "4") is { Values.Count: 11 } objectOptions)
                        mapped = mapped with
                        {
                            Enabled = objectOptions.Values[2] != "1",
                            Visible = objectOptions.Values[5] != "1",
                            DrawLocalAxes = objectOptions.Values[7] == "1",
                            Parameters = mapped.Parameters with { ExportAsTriangles = objectOptions.Values[10] == "1" }
                        };
                    if (pureNonSequential && source.Type == "NSC_DETE" && mapped.Parameters is DetectorRectangleParameters rectangle)
                        mapped = mapped with { Parameters = rectangle with { NativeDetectorFaceZero = true } };
                    if (mapped.Parameters is DetectorRectangleParameters nativeDetector
                        && rows.FirstOrDefault(r => r.Keyword == "NSCS" && r.Values.FirstOrDefault() == "22") is { Values.Count: 6 } detectorOptions)
                        mapped = mapped with
                        {
                            Parameters = nativeDetector with
                            {
                                UsePixelInterpolation = detectorOptions.Values[3] == "1",
                                NormalizeCoherentPower = detectorOptions.Values[5] == "1"
                            }
                        };
                    if (pureNonSequential && source.Type == "NSC_CBLK" && rows.Any(IsIdealCoatingRow)
                        && mapped.Parameters is not (StandardLensParameters { Behavior: NonSequentialSurfaceBehavior.Refractive } or OpticalAssemblyParameters))
                        throw new NotSupportedException("圆柱端面理想膜要求折射介质。");
                    if (pureNonSequential && mapped.Parameters is MeshObjectParameters or StandardLensParameters or RectangularLensletArrayParameters or OpticalAssemblyParameters or BoxParameters { Gradient: not null })
                    {
                        var coatings = rows.Where(IsIdealCoatingRow).SelectMany(row =>
                        {
                            var face = Integer(row.Values[1]);
                            var faces = source.Type == "NSC_POBJ" ? new[] { checked(face + 1) }
                                : source.Type == "NSC_CBLK" && face == 0 ? new[] { 3 }
                                : face == 0 ? mapped.Parameters is RectangularLensletArrayParameters ? new[] { 3 } : new[] { 3, 4, 5 } : new[] { face };
                            return faces.Select(id => new NonSequentialIdealFaceCoating(id, Number(row.Values[2][1..])));
                        }).ToArray();
                        if (coatings.Length > 0)
                            mapped = mapped with { Parameters = mapped.Parameters with { IdealCoatings = new(coatings, requiresPolarizedTracing: true) } };
                    }
                    var draw = rows.LastOrDefault(r => r.Keyword == "NSCS" && r.Values.FirstOrDefault() == "8");
                    if (draw is not null && HasMappedOpacity(draw.Values) && Integer(draw.Values[1]) != 0)
                        mapped = mapped with { DisplayOpacity = (10 - Integer(draw.Values[1])) / 10.0 };
                    var comment = string.Join(" ", header.Values.Skip(3));
                    mapped = mapped with { LocalCoordinateSystem = local, Name = string.IsNullOrWhiteSpace(comment) ? $"{source.Number} {source.Type}" : comment };
                }
                var crystal = rows.FirstOrDefault(r => r.Keyword == "NSBR" && r.Values[0] == "0");
                if (mapped is not null && crystal is not null &&
                    (!(Integer(crystal.Values[1]) == 3 || pureNonSequential && Integer(crystal.Values[1]) == 0)
                        || Integer(crystal.Values[2]) is not (0 or 1)))
                {
                    issues.Add(new(crystal.Line, source.Number, "BirefringentPropagation",
                        "该晶体的寻常光与非寻常光传播模式尚未映射。"));
                }
                else if (mapped is not null && crystal is not null)
                {
                    var axis = rows.Single(r => r.Keyword == "NSBR" && r.Values[0] == "1");
                    var vector = new Vector3D(Number(axis.Values[1]), Number(axis.Values[2]), Number(axis.Values[3]));
                    if (vector.Length == 0) vector = new(0, 0, 1);
                    var material = poseValues.ElementAtOrDefault(6) ?? throw new InvalidDataException("晶体缺少材料。");
                    mapped = mapped with
                    {
                        Parameters = mapped.Parameters with
                        {
                            Waveplate = new(Material(material + "-E"), vector / vector.Length)
                            { TraceReflections = Integer(crystal.Values[2]) == 0, SplitEigenmodes = Integer(crystal.Values[1]) == 0 }
                        }
                    };
                }
                if (diffuse && mapped is not null)
                    mapped = mapped with { SurfaceBsdf = new NonSequentialSurfaceBsdf(NonSequentialBsdfKind.LambertianReflection, 1) };
                if (gaussian.Model is not null && mapped is not null)
                    mapped = mapped with { Parameters = mapped.Parameters with { GaussianScattering = gaussian.Model } };
                if (abg.Model is not null && mapped is not null)
                    mapped = mapped with { Parameters = mapped.Parameters with { AbgScattering = abg.Model } };
                if (tabular.Model is not null && mapped is not null)
                    mapped = mapped with { SurfaceBsdf = tabular.Model };
                if (!diffuse && physicalLambertian.Count > 0 && mapped is not null)
                    mapped = mapped with
                    {
                        Parameters = mapped.Parameters with
                        {
                            LambertianSettings = new(physicalLambertian.SelectMany(r =>
                        LambertianPhysicalFaces(source.Type, Integer(r.Values[1]))!.Select(face =>
                            new NonSequentialLambertianFace(face, Number(r.Values[3]), Integer(r.Values[5]), r.Values[8] == "1"))).ToArray(), true)
                        }
                    };
                else if (!diffuse && savedLambertian.Count > 0 && mapped is not null)
                    mapped = mapped with
                    {
                        Parameters = mapped.Parameters with
                        {
                            LambertianSettings = new(savedLambertian.Select(r =>
                        new NonSequentialLambertianFace(Integer(r.Values[1]), Number(r.Values[3]), Integer(r.Values[5]))).ToArray())
                        }
                    };
                if (namedFilm is not null)
                {
                    if (mapped?.Parameters is not StandardLensParameters filmLens)
                        throw new NotSupportedException("该膜层需要标准折射透镜的前后表面。");
                    mapped = mapped with { Parameters = filmLens with { LayeredCoating = namedFilm } };
                }
                if (axial is not null)
                {
                    if (mapped?.Parameters is not StandardLensParameters axialLens)
                        throw new NotSupportedException("该轴向梯度介质需要标准透镜。");
                    mapped = mapped with { Parameters = axialLens with { Gradium = axial } };
                }
                if (gradient is not null && source.Type is not ("NSC_RBLK" or "NSC_POBJ"))
                {
                    if (mapped?.Parameters is not StandardLensParameters lensWithGradient)
                        throw new NotSupportedException("该梯度介质需要等径平端圆柱。");
                    mapped = mapped with { Parameters = lensWithGradient with { Gradient = gradient } };
                }
                if (mapped is not null && bulk.Model is not null)
                    mapped = mapped with { Parameters = mapped.Parameters with { BulkScatter = bulk.Model } };
                if (pureNonSequential && mapped is not null && frontDiffraction is Interactions.RuledGratingInteractionModel grating)
                    mapped = mapped with
                    {
                        Parameters = mapped.Parameters with
                        {
                            Grating = new(grating.LinesPerMicrometer, grating.Order, diffraction.Enabled, diffraction.Orders,
                            efficienciesIncludeInterfaceLoss: true)
                        }
                    };
                if (mapped is not null && materialName == "MIRROR"
                    && NonSequentialDocumentTracer.Behavior(mapped) == NonSequentialSurfaceBehavior.Reflective)
                    mapped = mapped with { Parameters = mapped.Parameters with { MirrorSubstrate = new(.7, 7) } };
                if (materialSourceId is not null)
                {
                    if (mapped?.Parameters is not StandardLensParameters lens) throw new InvalidDataException("该几何类型尚不能保留材料拾取。");
                    mapped = mapped with { Parameters = lens with { MaterialSourceId = materialSourceId } };
                }
                objects[i] = source with { MappedObject = mapped, FrontDiffraction = frontDiffraction };

                NonSequentialObjectDefinition NativeObject(NonSequentialObjectParameters p, NonSequentialObjectKind? kind = null) => new(Guid.NewGuid(), $"{source.Number} {source.Type}",
                    kind ?? (p is NullObjectParameters ? NonSequentialObjectKind.Null : NonSequentialObjectKind.Mesh), true, true,
                    new(new(Number(poseValues[0]), Number(poseValues[1]), Number(poseValues[2])), Number(poseValues[3]), Number(poseValues[4]), Number(poseValues[5])), null, null, p);
                OpticalAssemblyParameters RotationalLens(double frontRadius, double backRadius, double frontConic, double backConic,
                    double length, double frontEdge, double backEdge)
                {
                    var air = ComponentSnapshotFactory.FromMaterial(registry.Resolve("Air"));
                    var glass = ComponentSnapshotFactory.FromMaterial(registry.Resolve(Medium()));
                    var film = ComponentSnapshotFactory.FromCoating(new NoneCoatingModel());
                    return new([
                        new(1, 0, frontRadius, frontConic, frontEdge, frontEdge, air, glass, film),
                        new(2, length, backRadius, backConic, backEdge, backEdge, glass, air, film)]);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or InvalidDataException or FormatException or OverflowException or IndexOutOfRangeException or KeyNotFoundException or NotSupportedException)
            { issues.Add(new(source.Records[0].Line, source.Number, "ObjectDefinition", e.Message)); }
        }
    }

    private static bool IsIdealCoatingRow(ZemaxNscRecord row) => row.Keyword == "NSCS"
        && row.Values is ["1", var face, var name] && Integer(face) >= 0
        && name.StartsWith("I.", StringComparison.OrdinalIgnoreCase)
        && double.TryParse(name[1..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
            out var transmission) && double.IsFinite(transmission) && transmission is > 0 and < 1;

    private static bool HasMappedOpacity(IReadOnlyList<string> v) => v.Count == 5 &&
        Integer(v[1]) is >= 0 and <= 10 && Integer(v[2]) is >= 0 and <= 255 && Number(v[3]) == 1 && v[4] == "0";

    // CAD fitting/tessellation has no role in Native Boolean physical ray intersections.
    // Retain the complete record in provenance; accept only this verified inactive optical-property form.
    private static bool IsNativeBooleanCadRow(ZemaxNscRecord row) => row.Keyword == "NSCS"
        && row.Values is ["37", var chord, "2", var angle, "0", "1", var unity, var zero, "0"]
        && Number(chord) >= 0 && Number(angle) == 10 && Number(unity) == 1 && Number(zero) == 0;

    private static bool IsSweepCadRow(ZemaxNscRecord row) => row.Keyword == "NSCS"
        && row.Values is ["37", var chord, "2", var angle, "0", "1", var unity, var zero, "0"]
        && Number(chord) >= 0 && Number(angle) == 0 && Number(unity) == 1 && Number(zero) == 0;

    // Match the data schema only. Never resolve a supplied filename or invoke a native library.
    private static NonSequentialGradium? ReadGradium(ZemaxNscRecord[] rows, List<ZemaxNscRecord> records, string? directory)
    {
        var data = rows.Where(r => r.Keyword == "NSOG").ToArray();
        if (data.Length != 13) return null;
        var values = new double[13];
        var seen = new bool[13];
        foreach (var row in data)
        {
            if (row.Values.Count < 2) return null;
            var id = Integer(row.Values[0]);
            if (id is < 0 or > 12 || seen[id] || row.Values.Count != (id == 0 ? 3 : 2)
                || id == 0 && !row.Values[2].Equals("GRADIUM.dll", StringComparison.OrdinalIgnoreCase)) return null;
            seen[id] = true;
            values[id] = Number(row.Values[1]);
            if (!double.IsFinite(values[id]) || id > 2 && values[id] != 0) return null;
        }
        var number = (int)values[1];
        if (number != values[1] || Materials.GradiumProfile.StockAt(number) is not { } stock) return null;
        // Row numbers are meaningful only with the matching profile catalog.
        // Never substitute the standard table for a custom name or a local override.
        var files = records.LastOrDefault(r => r.Keyword == "COFN")?.Values;
        var profile = files?.ElementAtOrDefault(files.FirstOrDefault() == "QF" ? 4 : 3);
        if (profile is not null && !profile.Equals("PROFILE.GRD", StringComparison.OrdinalIgnoreCase)) return null;
        if (directory is not null && File.Exists(Path.Combine(directory, "PROFILE.GRD"))) return null;
        return new(stock, values[2], values[0]);
    }

    private static NonSequentialRadialGradient? ReadRadialGradient(ZemaxNscRecord[] rows)
    {
        var data = rows.Where(r => r.Keyword == "NSOG").ToArray();
        if (data.Length != 13) return null;
        var values = new double[13];
        var seen = new bool[13];
        foreach (var row in data)
        {
            if (row.Values.Count < 2) return null;
            var id = Integer(row.Values[0]);
            if (id is < 0 or > 12 || seen[id] || row.Values.Count != (id == 0 ? 3 : 2)
                || id == 0 && !string.Equals(row.Values[2], "GRIN1.DLL", StringComparison.OrdinalIgnoreCase))
                return null;
            seen[id] = true;
            values[id] = Number(row.Values[1]);
            if (!double.IsFinite(values[id]) || id > 5 && values[id] != 0) return null;
        }
        return new(values[0], values[1], values[2], values[3], values[4], values[5]);
    }

    private static void CheckNativeProperty(ZemaxNscRecord row, int number, List<ZemaxNscDiagnostic> issues)
    {
        if (row.Keyword is "NOID" or "NSOA" or "NSOV" or "NSOU" or "NSOW" or "NSOS" or "NSOO" or "NSOQ" or "NSBR") return;
        // Drawing tessellation is retained as provenance; Core uses its own exact intersections.
        if (row.Keyword == "NSCS" && row.Values.Count == 5 && row.Values[0] == "11"
            && Integer(row.Values[1]) is >= 0 and <= 4 && row.Values.Skip(2).All(v => Number(v) >= 0)) return;
        if (row.Keyword == "NSCS")
        {
            var v = row.Values;
            var known = v.FirstOrDefault() switch
            {
                "1" => v.Count == 3 && v[2] is "_NONE_" or "",
                // Model zero is None even when the native file retains the previous width.
                "2" => v.Count >= 6 && v[2] == "0" && Number(v[3]) is >= 0 and <= 1 && Number(v[4]) >= 0
                    && Integer(v[5]) is >= 0 and <= 1_000_000 && v.Skip(6).All(s => Number(s) == 0),
                "4" => v.Count == 11 && v[2] is "0" or "1" && v[3] == "0" && v[4] is "0" or "2" && v[5] is "0" or "1" && v[6] is "0" or "1" && v[7] is "0" or "1" && v[8] == "1" && v[9] == "0" && v[10] is "0" or "1",
                "6" => v.Count == 12 && Number(v[7]) >= 0 && v.Skip(8).Take(2).All(s => Number(s) == 0)
                    && v[10] is "0" or "1" && v[11] is "0" or "1" or "2",
                "7" => v.Count >= 2 && v[1] switch
                {
                    "1" => v.SequenceEqual(new[] { "7", "1", "0", "1", "1" }),
                    "2" => v.Count == 4 && Number(v[2]) == 0 && Number(v[3]) == 0,
                    "3" => v.Count == 10 && Integer(v[2]) is 0 or 1 or 2 or 4 or 5 or 6 or 7 or 9,
                    _ => false
                },
                "8" => HasMappedOpacity(v),
                "10" => v.Count == 3 && v[2] == "",
                "11" => v.SequenceEqual(new[] { "11", "1", "0", "0", "0" }),
                "20" or "23" => v.Count == 1,
                "21" => v.Skip(1).All(s => Number(s) == 0),
                "22" => v.Count == 6 && v[1] == "0" && v[2] == "1" && v[3] is "0" or "1" && v[4] == "0" && v[5] is "0" or "1",
                "24" => v.Count is 2 or 3 && v.Skip(1).All(s => Number(s) == 0) || v.Count == 5 && v[2] == "0" && Number(v[3]) == 0 && Number(v[4]) == 1,
                "40" => v.Count is 6 or 7 && v[1] == "0" && v.Skip(5).All(s => Number(s) == 0),
                _ => false
            };
            if (known) return;
        }
        issues.Add(new(row.Line, number, "UnmappedObjectRecord", $"对象属性 {row.Keyword} {string.Join(' ', row.Values.Take(3))} 的有效设置尚未映射。"));
    }

    private static NonSequentialMeshAsset RectangularVolumeMesh(double xf, double yf, double length, double xb, double yb, double fx, double fy, double bx, double by, bool openEnds)
    {
        if (new[] { xf, yf, length, xb, yb }.Any(v => v <= 0) || new[] { fx, fy, bx, by }.Any(v => Math.Abs(v) >= 85)) throw new InvalidDataException("矩形体尺寸/倾角无效。");
        if (xf != xb && (fy != 0 || by != 0) || yf != yb && (fx != 0 || bx != 0)) throw new InvalidDataException("非共面侧面的矩形体需要显式曲面划分定义。");
        double Tan(double angle) => Math.Tan(angle * Math.PI / 180);
        var vertices = new List<Vector3D>();
        foreach (var rear in new[] { false, true })
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                var x = sx * (rear ? xb : xf); var y = sy * (rear ? yb : yf);
                vertices.Add(new(x, y, (rear ? length : 0) + x * Tan(rear ? bx : fx) + y * Tan(rear ? by : fy)));
            }
        if (Enumerable.Range(0, 4).Any(i => vertices[i + 4].Z <= vertices[i].Z)) throw new InvalidDataException("矩形体前后面相交。");
        var triangles = new[] { new NonSequentialMeshTriangle(0, 2, 1, 1), new(0, 3, 2, 1), new(4, 5, 6, 2), new(4, 6, 7, 2),
            // Native face zero (all sides) maps to the mesh engine's positive side-face identity 3.
            new(0, 1, 5, 3), new(0, 5, 4, 3), new(1, 2, 6, 3), new(1, 6, 5, 3), new(2, 3, 7, 3), new(2, 7, 6, 3), new(3, 0, 4, 3), new(3, 4, 7, 3) };
        return openEnds
            ? NonSequentialStlImporter.FromGeometry(vertices, triangles[4..], "NSC rectangular pipe", "NSC_RPIP/planar-faces")
            : NonSequentialStlImporter.FromGeometry(vertices, triangles, "NSC rectangular volume", "NSC_RBLK/planar-faces");
    }
}
