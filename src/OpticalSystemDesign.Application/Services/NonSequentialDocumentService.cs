using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using CoreBoxParameters = OpticalSystemDesign.Core.NonSequential.BoxParameters;
using CoreCylinderParameters = OpticalSystemDesign.Core.NonSequential.CylinderParameters;
using CoreDetectorRectangleParameters = OpticalSystemDesign.Core.NonSequential.DetectorRectangleParameters;
using CoreDocument = OpticalSystemDesign.Core.NonSequential.NonSequentialDocument;
using CoreMeshObjectParameters = OpticalSystemDesign.Core.NonSequential.MeshObjectParameters;
using CoreMeshUnit = OpticalSystemDesign.Core.NonSequential.NonSequentialMeshUnit;
using CoreObjectDefinition = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectDefinition;
using CoreObjectKind = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectKind;
using CoreObjectParameters = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectParameters;
using CorePlaneRectangleParameters = OpticalSystemDesign.Core.NonSequential.PlaneRectangleParameters;
using CorePrism = OpticalSystemDesign.Core.NonSequential.NonSequentialPrism;
using CoreSourceDiodeParameters = OpticalSystemDesign.Core.NonSequential.SourceDiodeParameters;
using CoreSourceEllipseParameters = OpticalSystemDesign.Core.NonSequential.SourceEllipseParameters;
using CoreSourceGaussianParameters = OpticalSystemDesign.Core.NonSequential.SourceGaussianParameters;
using CoreSourceParameters = OpticalSystemDesign.Core.NonSequential.SourceParameters;
using CoreSourcePointParameters = OpticalSystemDesign.Core.NonSequential.SourcePointParameters;
using CoreSourceRadialParameters = OpticalSystemDesign.Core.NonSequential.SourceRadialParameters;
using CoreSourceRadialSample = OpticalSystemDesign.Core.NonSequential.SourceRadialSample;
using CoreSourceRayParameters = OpticalSystemDesign.Core.NonSequential.SourceRayParameters;
using CoreSourceRectangleParameters = OpticalSystemDesign.Core.NonSequential.SourceRectangleParameters;
using CoreSourceTwoAngleParameters = OpticalSystemDesign.Core.NonSequential.SourceTwoAngleParameters;
using CoreSourceVolumeCylinderParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeCylinderParameters;
using CoreSourceVolumeEllipseParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeEllipseParameters;
using CoreSourceVolumeRectangleParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeRectangleParameters;
using CoreSphereParameters = OpticalSystemDesign.Core.NonSequential.SphereParameters;
using CoreStandardLensParameters = OpticalSystemDesign.Core.NonSequential.StandardLensParameters;
using CoreStlImporter = OpticalSystemDesign.Core.NonSequential.NonSequentialStlImporter;
using CoreSurfaceBehavior = OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceBehavior;
using CoreSurfaceSourceAngularDistribution = OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceSourceAngularDistribution;
using CoreTraceSettings = OpticalSystemDesign.Core.NonSequential.NonSequentialTraceSettings;
using CoreVolumeSourceAngularDistribution = OpticalSystemDesign.Core.NonSequential.NonSequentialVolumeSourceAngularDistribution;
using CoreWavelength = OpticalSystemDesign.Core.NonSequential.NonSequentialWavelength;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class NonSequentialDocumentService : WorkbenchServiceBase, INonSequentialDocumentService
{
    private readonly INonSequentialAnalysisService _analysisService;

    public NonSequentialDocumentService(
        WorkspaceCoordinator workspace,
        INonSequentialAnalysisService analysisService) : base(workspace)
    {
        _analysisService = analysisService ?? throw new ArgumentNullException(nameof(analysisService));
    }

    public Core.Optic CaptureStrayLightLens()
    {
        lock (Gate) return Runtime.CurrentOptic.Clone();
    }

    public NonSequentialDocumentDto GetDocument()
    {
        lock (Gate)
        {
            var document = Runtime.CurrentNonSequentialDocument;
            return new NonSequentialDocumentDto(
                document.Name,
                document.AmbientMaterial,
                document.Wavelengths.Select((item, index) => new NonSequentialWavelengthDto(
                    index,
                    item.Label,
                    item.Nanometers,
                    item.Weight,
                    item.IsPrimary)).ToArray(),
                document.Objects.Select((item, index) => ToRow(document, item, index)).ToArray(),
                ToDto(document.TraceSettings), document.Organization, document.ZemaxSource)
            {
                OriginalDesign = document.OriginalDesign,
                TextConfigurationCount = document.TextConfigurations?.Count ?? 1,
                ActiveTextConfigurationIndex = document.TextConfigurations?.ActiveIndex ?? 0
            };
        }
    }

    public void SelectTextConfiguration(int index) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            document.SelectTextConfiguration(index);
            Runtime.ReplaceNonSequentialDocument(document, $"已切换至非序列配置 {index + 1}。");
        });

    public IReadOnlyList<NonSequentialObjectKind> GetObjectKinds() =>
        Enum.GetValues<NonSequentialObjectKind>().Where(item => item is not (NonSequentialObjectKind.Mesh or NonSequentialObjectKind.OpticalAssembly
            or NonSequentialObjectKind.LensArray or NonSequentialObjectKind.BooleanSolid or NonSequentialObjectKind.SweptObject)).ToArray();

    public NonSequentialObjectParameters GetDefaultParameters(NonSequentialObjectKind kind) =>
        ToDto(CoreObjectDefinition.DefaultParameters(ToCore(kind)));

    public IReadOnlyList<string> GetMaterialNames()
    {
        lock (Gate)
        {
            return Runtime.CurrentOptic.Materials.Names
                .Append("Air")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public Guid AddObject(NonSequentialObjectKind kind, int? insertionIndex = null) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var item = CoreObjectDefinition.Create(ToCore(kind));
            document.Insert(insertionIndex ?? document.Objects.Count, item);
            ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, $"已添加非序列对象“{item.Name}”。");
            return item.Id;
        });

    public Guid AddPrism(CorePrism design, string material, double z = 0, int? insertionIndex = null) =>
        InsertPrisms([new(design, Z: z)], insertionIndex, material);

    public Guid AddPrisms(IReadOnlyList<PrismPlacement> parts, int? insertionIndex = null) =>
        InsertPrisms(parts, insertionIndex, null);

    private Guid InsertPrisms(IReadOnlyList<PrismPlacement> parts, int? insertionIndex, string? explicitMaterial) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            if (parts.Count is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(parts));
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var first = Guid.NewGuid();
            var index = Math.Clamp(insertionIndex ?? document.Objects.Count, 0, document.Objects.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var assetId = document.AddMeshAsset(p.Design.BuildAsset());
                var name = parts.Count == 1 ? "棱镜" : i == 0 ? "RTIR A" : "RTIR B";
                document.Insert(index + i, new CoreObjectDefinition(i == 0 ? first : Guid.NewGuid(), name,
                    CoreObjectKind.Mesh, true, true, new CoordinateSystem(new(p.X, p.Y, p.Z), 0, 0, 0), null, null,
                    new CoreMeshObjectParameters(assetId, CoreSurfaceBehavior.Refractive, explicitMaterial ?? document.AmbientMaterial)));
            }
            ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, "已添加棱镜。");
            return first;
        });

    public Guid DuplicateObject(Guid id) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var sourceIndex = document.Objects.ToList().FindIndex(item => item.Id == id);
            if (sourceIndex < 0)
            {
                throw new KeyNotFoundException($"Non-sequential object '{id}' was not found.");
            }

            var source = document.Objects[sourceIndex];
            var copy = source with { Id = Guid.NewGuid(), Name = $"{source.Name} 副本" };
            document.Insert(sourceIndex + 1, copy);
            Runtime.ReplaceNonSequentialDocument(document, $"已复制非序列对象“{source.Name}”。");
            return copy.Id;
        });

    public Guid PasteObject(NonSequentialObjectUpdateDto template, int insertionIndex) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var pasted = new CoreObjectDefinition(
                Guid.NewGuid(),
                $"{template.Name} 副本",
                ToCore(template.Kind),
                template.Enabled,
                template.Visible,
                new CoordinateSystem(
                    new(template.X, template.Y, template.Z),
                    template.TiltXDegrees,
                    template.TiltYDegrees,
                    template.TiltZDegrees)
                { IntrinsicXyz = template.IntrinsicXyz },
                template.ReferenceObjectId,
                template.ContainingObjectId,
                ToCore(template.Parameters),
                ToCore(template.SurfaceBsdf))
            { DisplayOpacity = template.DisplayOpacity, DrawLocalAxes = template.DrawLocalAxes };
            document.Insert(insertionIndex, pasted);
            ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, $"已粘贴非序列对象“{pasted.Name}”。");
            return pasted.Id;
        });

    public void DeleteObject(Guid id) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var name = document.Objects.FirstOrDefault(item => item.Id == id)?.Name
                ?? throw new KeyNotFoundException($"Non-sequential object '{id}' was not found.");
            document.Remove(id);
            Runtime.ReplaceNonSequentialDocument(document, $"已删除非序列对象“{name}”。");
        });

    public void MoveObject(Guid id, int destinationIndex) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            document.Move(id, destinationIndex);
            Runtime.ReplaceNonSequentialDocument(document, "已调整非序列对象顺序。");
        });

    public void DeleteObjects(IReadOnlyList<Guid> ids) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential, () =>
        {
            if (ids.Count == 0) throw new ArgumentException("No objects selected.", nameof(ids));
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            document.RemoveObjects(ids.ToHashSet());
            Runtime.ReplaceNonSequentialDocument(document, "已删除所选非序列对象。");
        });

    public Core.Backend.Vector3D GetWorldOrigin(Guid id)
    {
        lock (Gate) return Runtime.CurrentNonSequentialDocument.ToWorldPoint(id, Core.Backend.Vector3D.Zero);
    }

    public Core.Backend.Matrix3x3 GetWorldBasis(Guid id)
    {
        lock (Gate) return Core.NonSequential.NonSequentialTransform.WorldBasis(Runtime.CurrentNonSequentialDocument, id);
    }

    public void TransformObjects(IReadOnlyList<Guid> ids, Core.NonSequential.NonSequentialTransform transform) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            transform.Apply(document, ids);
            Runtime.ReplaceNonSequentialDocument(document, "已更新非序列对象的位置与倾角。");
        });

    public void UpdateObject(NonSequentialObjectUpdateDto update) => UpdateObjects([update]);

    public IReadOnlyList<int> CoincidentSphericalSheets(Guid id)
    {
        lock (Gate)
        {
            var document = Runtime.CurrentNonSequentialDocument;
            var matches = document.CoincidentSphericalSheets(id).Select(item => item.Id).ToHashSet();
            return document.Objects.Select((item, index) => matches.Contains(item.Id) ? index + 1 : 0)
                .Where(number => number > 0).ToArray();
        }
    }

    public void UpdateWithCoincidentSheets(NonSequentialObjectUpdateDto update) => UpdateObjects([update], true);

    public void UpdateOrganization(Core.NonSequential.NonSequentialOrganization organization) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            document.ReplaceOrganization(organization);
            Runtime.ReplaceNonSequentialDocument(document, "已更新场景分组与选择集。");
        });

    public void UpdateObjects(IReadOnlyList<NonSequentialObjectUpdateDto> updates) => UpdateObjects(updates, false);

    private void UpdateObjects(IReadOnlyList<NonSequentialObjectUpdateDto> updates, bool moveSheets) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            if (updates.Count == 0) throw new ArgumentException("No objects selected.", nameof(updates));
            var replacements = updates.Select(update =>
            {
                var existing = document.FindObject(update.Id);
                var coreKind = ToCore(update.Kind);
                // The editor shows effective origin and direction for rays with implicit
                // defaults. Preserve the original representation on display-only edits.
                var parameters = existing.Kind != coreKind ? CoreObjectDefinition.DefaultParameters(coreKind)
                    : existing.Parameters is CoreSourceRayParameters && update.Parameters == ToDto(existing.Parameters)
                        ? existing.Parameters
                        : ToCore(update.Parameters);
                if (parameters is CoreMeshObjectParameters mesh && update.Parameters is MeshObjectParameters { Prism: { } prism })
                {
                    if (existing.Parameters is not CoreMeshObjectParameters original || original.MeshAssetId != mesh.MeshAssetId ||
                        CorePrism.FromAsset(document.FindMeshAsset(mesh.MeshAssetId)) is not { } current)
                        throw new InvalidOperationException("棱镜几何已更改，请重新打开对象属性。");
                    if (current != prism)
                        parameters = mesh with { MeshAssetId = document.AddMeshAsset(prism.BuildAsset()) };
                }
                return new CoreObjectDefinition(
                    existing.Id,
                    update.Name,
                    coreKind,
                    update.Enabled,
                    update.Visible,
                    new CoordinateSystem(
                        new(update.X, update.Y, update.Z),
                        update.TiltXDegrees,
                        update.TiltYDegrees,
                        update.TiltZDegrees)
                    { IntrinsicXyz = existing.LocalCoordinateSystem.IntrinsicXyz },
                    update.ReferenceObjectId,
                    update.ContainingObjectId,
                    parameters,
                    ToCore(update.SurfaceBsdf))
                { DisplayOpacity = existing.DisplayOpacity, DrawLocalAxes = update.DrawLocalAxes };
            }).ToArray();
            if (moveSheets) document.ReplaceWithCoincidentSheets(replacements.Single());
            else document.ReplaceObjects(replacements);
            ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, "已更新非序列对象属性。");
        });

    public void UpdateWavelengths(IReadOnlyList<NonSequentialWavelengthDto> wavelengths) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            document.ReplaceWavelengths(wavelengths.Select(item => new CoreWavelength(
                item.Label,
                item.Nanometers,
                item.Weight,
                item.IsPrimary)));
            Runtime.ReplaceNonSequentialDocument(document, "已更新非序列波长表。");
        });

    public NonSequentialConversionResultDto ConvertFromSequential() => ConvertFromSequential(Workspace.Revision);

    public NonSequentialConversionResultDto ConvertFromSequential(long expectedRevision) => MutateTransactional(
        WorkspaceChangeCategory.NonSequential,
        () =>
        {
            if (Workspace.Revision != expectedRevision)
                throw new InvalidOperationException("镜头或非序列场景已更改，请重新转换。");
            // Build and validate the whole replacement before publishing any scene state.
            var converted = Core.NonSequential.SequentialOpticalAssemblyConverter.Convert(
                Runtime.CurrentOptic, Runtime.CurrentNonSequentialDocument.TraceSettings);
            ValidateMaterials(converted);
            Runtime.ReplaceNonSequentialDocument(converted, "已生成光学组件和像面探测器。追迹前请添加与物方介质匹配的光源。");
            return new NonSequentialConversionResultDto(converted.Objects.Count,
                ["转换不会推断光源；请添加与物方介质一致的光源后再追迹。"]);
        });

    public async Task<NonSequentialMeshImportResultDto> ImportStlAsync(
        string path,
        NonSequentialMeshImportOptionsDto options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(options);
        var imported = await Task.Run(
            () => CoreStlImporter.Import(path, (CoreMeshUnit)(int)options.Unit, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var assetId = document.AddMeshAsset(imported);
            var asset = document.FindMeshAsset(assetId);
            var item = new CoreObjectDefinition(
                Guid.NewGuid(),
                Path.GetFileNameWithoutExtension(path),
                CoreObjectKind.Mesh,
                true,
                true,
                CoordinateSystem.Global,
                null,
                null,
                new CoreMeshObjectParameters(
                    assetId,
                    ToCore(options.Behavior),
                    options.Material,
                    options.TwoSided));
            document.Insert(options.InsertionIndex ?? document.Objects.Count, item);
            ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, $"已导入 STL 网格“{item.Name}”，{asset.TriangleCount} 个三角形。");
            return new NonSequentialMeshImportResultDto(
                item.Id,
                asset.Id,
                item.Name,
                asset.VertexCount,
                asset.TriangleCount,
                asset.IsClosed,
                asset.IsManifold,
                asset.SignedVolumeCubicMillimeters,
                asset.Warnings ?? Array.Empty<string>());
        });
    }

    public async Task<NonSequentialTraceRunResultDto> TraceAsync(
        NonSequentialTraceRunRequestDto request,
        CancellationToken cancellationToken = default)
        => await _analysisService.TraceAsync(request, cancellationToken).ConfigureAwait(false);

    public NonSequentialRayDatabaseDto OpenRayDatabase(string path, string? pathFilterExpression = null)
        => _analysisService.OpenRayDatabase(path, pathFilterExpression);

    public async Task<NonSequentialSurfaceBsdf> ImportMeasuredBsdfAsync(Guid objectId, string path, CancellationToken cancellationToken = default, BsdfImportOptions? options = null)
    {
        long generation, revision;
        lock (Gate) { generation = Workspace.DocumentGeneration; revision = Workspace.Revision; }
        var data = await Task.Run(() =>
        {
            using var scope = Core.Services.ComputationCancellation.Push(cancellationToken);
            return Core.Scattering.BsdfFileImporter.Read(path, options is null ? null : new((Core.Scattering.BsdfImportSides)(int)options.Sides,
                options.ZemaxWavelengthNanometers, options.ZemaxRadiometric, options.IncidentIndex, options.TransmittedIndex, options.ZemaxXyzCalibrationPath, options.SpeosPeak, options.AstmWavelengthNanometers, options.AstmIncidentThetaDegrees, options.AstmLogInterpolationScalePerSteradian), cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != Workspace.DocumentGeneration || revision != Workspace.Revision)
                throw new OperationCanceledException("BSDF 导入期间工程已改变，原对象保持不变。", cancellationToken);
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var original = document.Objects.Single(o => o.Id == objectId);
            var model = new Core.NonSequential.NonSequentialSurfaceBsdf(Core.NonSequential.NonSequentialBsdfKind.Measured, 0, data,
                data.Coordinates == Core.Scattering.BsdfCoordinates.FixedMaterialAxes ? original.SurfaceBsdf?.MaterialAxis ?? new() : null);
            document.Replace(objectId, original with { SurfaceBsdf = model }); ValidateMaterials(document);
            Runtime.ReplaceNonSequentialDocument(document, $"已导入实测 BSDF：{data.Name}");
            return NonSequentialBsdfMapper.ToDto(model)!;
        });
    }

    private void ValidateMaterials(CoreDocument document)
    {
        if (!document.Objects.Any(o => o.Parameters is Core.NonSequential.OpticalAssemblyParameters g && g.Interfaces[0].MaterialBefore.Text.GetValueOrDefault("name", "Air") == document.AmbientMaterial))
            _ = Runtime.CurrentOptic.Materials.Resolve(document.AmbientMaterial);
        foreach (var material in document.Objects.SelectMany(MaterialNames).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            _ = Runtime.CurrentOptic.Materials.Resolve(material);
        }
        foreach (var material in document.Objects.Where(o => o.Parameters.Waveplate is not null).Select(o => o.Parameters.Waveplate!.ExtraordinaryMaterial))
            _ = Runtime.CurrentOptic.Materials.Resolve(material);
    }

    private static IEnumerable<string> MaterialNames(CoreObjectDefinition item) => item.Parameters switch
    {
        Core.NonSequential.BooleanSolidParameters boolean => new[] { boolean.Material },
        Core.NonSequential.SweptObjectParameters sweep => new[] { sweep.Material },
        Core.NonSequential.FreeformZParameters { Behavior: CoreSurfaceBehavior.Refractive } profile => new[] { profile.Material },
        CorePlaneRectangleParameters plane => new[] { plane.MaterialBefore, plane.MaterialAfter },
        CoreSphereParameters sphere => new[] { sphere.Material },
        Core.NonSequential.TorusSurfaceParameters { Solid: true } torus => new[] { torus.Material },
        CoreCylinderParameters cylinder => new[] { cylinder.Material },
        CoreBoxParameters box => new[] { box.Material },
        CoreStandardLensParameters lens => new[] { lens.Material },
        Core.NonSequential.RectangularLensletArrayParameters lenslets => new[] { lenslets.Material },
        CoreMeshObjectParameters mesh => new[] { mesh.Material },
        _ => Array.Empty<string>()
    };

    private static NonSequentialObjectRowDto ToRow(CoreDocument document, CoreObjectDefinition item, int index) => new(
        item.Id,
        index + 1,
        item.Enabled,
        item.Visible,
        ToDto(item.Kind),
        item.Name,
        Role(item.Kind),
        item.ReferenceObjectId,
        item.ContainingObjectId,
        item.LocalCoordinateSystem.Origin.X,
        item.LocalCoordinateSystem.Origin.Y,
        item.LocalCoordinateSystem.Origin.Z,
        item.LocalCoordinateSystem.RotationXDegrees,
        item.LocalCoordinateSystem.RotationYDegrees,
        item.LocalCoordinateSystem.RotationZDegrees,
        item.Parameters is Core.NonSequential.OpticalAssemblyParameters group
            ? string.Join(" / ", group.Interfaces.SelectMany(f => new[] { f.MaterialBeforeName, f.MaterialAfterName }).Distinct())
            : item.Parameters is Core.NonSequential.MemsMirrorParameters ? "MIRROR"
            : item.Parameters is Core.NonSequential.FreeformZParameters { Behavior: CoreSurfaceBehavior.Reflective } ? "MIRROR"
            : item.Parameters is Core.NonSequential.FreeformZParameters { Behavior: CoreSurfaceBehavior.Absorbing } ? "ABSORB"
            : item.Parameters is Core.NonSequential.LensArrayParameters array ? array.Material(document)
            : item.Parameters is Core.NonSequential.SweptObjectParameters sweep ? sweep.Material
            : item.Parameters is Core.NonSequential.RectangularLensletArrayParameters lenslets ? lenslets.Material
            : item.Parameters is CoreStandardLensParameters lens ? document.ResolveLensMaterial(lens)
            : MaterialNames(item).FirstOrDefault() ?? string.Empty,
        ToDto(item.Parameters, document),
        Summary(item.Parameters, document) + (item.SurfaceBsdf is { } bsdf ? bsdf.MeasuredData is { } d ? $" · BSDF {d.Name}" : $" · Lambertian ρ={bsdf.Reflectance:G5}" : ""),
        NonSequentialBsdfMapper.ToDto(item.SurfaceBsdf), item.DisplayOpacity, item.LocalCoordinateSystem.IntrinsicXyz, item.DrawLocalAxes);

    private static OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceBsdf? ToCore(NonSequentialSurfaceBsdf? bsdf) =>
        NonSequentialBsdfMapper.ToCore(bsdf);

    private static string Role(CoreObjectKind kind) => kind switch
    {
        _ when ToDto(kind).IsSource() => "光源",
        CoreObjectKind.DetectorRectangle or CoreObjectKind.DetectorVolume => "探测器",
        CoreObjectKind.Null => "坐标参考",
        _ => "几何对象"
    };

    private static string Summary(CoreObjectParameters parameters, CoreDocument document) => parameters switch
    {
        Core.NonSequential.DetectorVolumeParameters volume => $"{volume.PixelsX} × {volume.PixelsY} × {volume.PixelsZ}",
        Core.NonSequential.FreeformZParameters profile => $"Z 0–{profile.Points[^1].Z:G6} mm · {profile.Points.Count} × (Z, R)",
        CoreSourceEllipseParameters { HexagonalArray: { } array } source =>
            $"{1 + 3L * array.Rings * (array.Rings - 1)} × {source.PowerWatts:G6} W · λ{source.WavelengthNumber} · {array.PitchMillimeters:G6} mm",
        Core.NonSequential.NullObjectParameters => "空物体",
        Core.NonSequential.MemsMirrorParameters m => $"{m.Columns} × {m.Rows} MEMS · {m.Width:0.###} × {m.Height:0.###} mm",
        Core.NonSequential.LensArrayParameters a => $"{a.CountX} × {a.CountY} × {a.CountZ}",
        Core.NonSequential.RectangularLensletArrayParameters a => $"{a.CountX} × {a.CountY}，CT {a.Thickness:0.###} mm",
        Core.NonSequential.BooleanSolidParameters b => b.Expression,
        Core.NonSequential.SweptObjectParameters sweep => $"扫角 {sweep.AngleDegrees:0.###}°，{sweep.Material}",
        CoreSourceParameters source => $"{source.PowerWatts:0.###} W，λ{source.WavelengthNumber}，{source.AnalysisRayCount} 条",
        CorePlaneRectangleParameters plane => $"{plane.WidthMillimeters:0.###} × {plane.HeightMillimeters:0.###} mm，{plane.Behavior}",
        CoreSphereParameters sphere => $"R {sphere.RadiusMillimeters:0.###} mm",
        CoreCylinderParameters cylinder => $"R {cylinder.RadiusMillimeters:0.###} × {cylinder.LengthMillimeters:0.###} mm",
        CoreBoxParameters box => $"{box.WidthMillimeters:0.###} × {box.HeightMillimeters:0.###} × {box.LengthMillimeters:0.###} mm",
        Core.NonSequential.OpticalAssemblyParameters group => $"{group.Interfaces.Count} 个原始界面 · 独立口径/介质/镀膜" + (group.HasExtendedSurfaces ? " · 非球面/独立坐标" : ""),
        CoreStandardLensParameters lens => $"CT {lens.CenterThicknessMillimeters:0.###}，SD {lens.SemiDiameterMillimeters:0.###} mm",
        CoreMeshObjectParameters { StepDisplay: { } step } => $"STEP × {step.Scale:G8}",
        CoreMeshObjectParameters mesh when CorePrism.FromAsset(document.FindMeshAsset(mesh.MeshAssetId)) is { } prism =>
            prism.Corners is not null ? $"XZ × 4 · Y {prism.Depth:G6} mm" :
            $"{prism.BaseWidth:G6} × {prism.Depth:G6} mm · {prism.LeftAngle:G6}° / {prism.RightAngle:G6}°" +
            (prism.TopWidth > 0 ? $" · {prism.TopWidth:G6} mm" : ""),
        CoreMeshObjectParameters mesh => $"STL 资产 {mesh.MeshAssetId:N}，{mesh.Behavior}",
        CoreDetectorRectangleParameters { Polar: { } polar } detector => $"R {polar.RadiusMillimeters:0.###} mm，0–{polar.MaximumAngleDegrees:0.###}°，{detector.PixelsX} × {detector.PixelsY}",
        CoreDetectorRectangleParameters detector => $"{detector.WidthMillimeters:0.###} × {detector.HeightMillimeters:0.###} mm，{detector.PixelsX} × {detector.PixelsY}",
        _ => parameters.GetType().Name
    };

    private static NonSequentialTraceSettings ToDto(CoreTraceSettings value) => new(
        value.LayoutRaysPerSource,
        value.AnalysisRaysPerSource,
        value.MaximumTotalSourceRays,
        value.MaximumSegmentsPerRay,
        value.MaximumActiveBranches,
        value.MinimumRelativeIntensity,
        value.RandomSeed,
        value.SplitFresnelRays, value.UsePolarization, value.CoherentDetection, value.MaximumIntersectionsPerRay)
    { ApplyBulkAbsorption = value.ApplyBulkAbsorption, UseUnpolarizedFresnel = value.UseUnpolarizedFresnel, TraceSurfaceScattering = value.TraceSurfaceScattering };

    private static NonSequentialObjectKind ToDto(CoreObjectKind value) =>
        (NonSequentialObjectKind)(int)value;

    private static CoreObjectKind ToCore(NonSequentialObjectKind value) =>
        (CoreObjectKind)(int)value;

    private static NonSequentialSurfaceBehavior ToDto(CoreSurfaceBehavior value) =>
        (NonSequentialSurfaceBehavior)(int)value;

    private static CoreSurfaceBehavior ToCore(NonSequentialSurfaceBehavior value) =>
        (CoreSurfaceBehavior)(int)value;

    private static NonSequentialVector3 ToDto(OpticalSystemDesign.Core.Backend.Vector3D value) =>
        new(value.X, value.Y, value.Z);

    private static OpticalSystemDesign.Core.Backend.Vector3D ToCore(NonSequentialVector3 value) =>
        new(value.X, value.Y, value.Z);

    private static NonSequentialObjectParameters ToDto(CoreObjectParameters value, CoreDocument? document = null)
    {
        var mapped = MapToDto(value, document);
        mapped = mapped is SourceParameters source && value is CoreSourceParameters original ? source with { Physics = original.Physics } : mapped;
        return mapped with { Slide = value.Slide, MirrorSubstrate = value.MirrorSubstrate, Waveplate = value.Waveplate, GaussianScattering = value.GaussianScattering, AbgScattering = value.AbgScattering, ImportanceSampling = value.ImportanceSampling, ExportAsTriangles = value.ExportAsTriangles, Grating = value.Grating, IdealCoatings = value.IdealCoatings, LambertianSettings = value.LambertianSettings, BulkScatter = value.BulkScatter };
    }

    private static NonSequentialObjectParameters MapToDto(CoreObjectParameters value, CoreDocument? document) => value switch
    {
        Core.NonSequential.NullObjectParameters => new NullObjectParameters(),
        CoreSourceRayParameters source => new SourceRayParameters(
            source.PowerWatts, source.WavelengthNumber, ToDto(source.Origin), ToDto(source.Direction),
            source.LayoutRayCount, source.AnalysisRayCount),
        CoreSourcePointParameters source => new SourcePointParameters(
            source.PowerWatts, source.WavelengthNumber, source.ConeHalfAngleDegrees,
            source.LayoutRayCount, source.AnalysisRayCount)
        { Photometry = source.Photometry },
        CoreSourceRectangleParameters source => new SourceRectangleParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.AngularHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            (NonSequentialSurfaceSourceAngularDistribution)(int)source.AngularDistribution,
            source.SourceDistanceMillimeters, source.CosineExponent, source.GaussianX, source.GaussianY,
            source.SourceX, source.SourceY, source.MinimumXHalfWidthMillimeters, source.MinimumYHalfWidthMillimeters),
        CoreSourceGaussianParameters source => new SourceGaussianParameters(
            source.WaistXMillimeters, source.WaistYMillimeters, source.DivergenceHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        CoreSourceEllipseParameters source => new SourceEllipseParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.AngularHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            (NonSequentialSurfaceSourceAngularDistribution)(int)source.AngularDistribution,
            source.SourceDistanceMillimeters, source.CosineExponent, source.GaussianX, source.GaussianY,
            source.SourceX, source.SourceY, source.MinimumXHalfWidthMillimeters, source.MinimumYHalfWidthMillimeters)
        { HexagonalArray = source.HexagonalArray },
        CoreSourceDiodeParameters source => new SourceDiodeParameters(source.X, source.Y, source.Astigmatism,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        Core.NonSequential.SourceFileParameters file => new SourceFileParameters(file.Data, file.Randomize, file.PowerWatts,
            file.WavelengthNumber, file.LayoutRayCount, file.AnalysisRayCount, file.PrePropagation, file.Columns, file.Rows, file.PitchX, file.PitchY),
        Core.NonSequential.SourceFilamentParameters source => new SourceFilamentParameters(source.LengthMillimeters,
            source.RadiusMillimeters, source.Turns, source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        CoreSourceTwoAngleParameters source => new SourceTwoAngleParameters(
            source.WidthMillimeters, source.HeightMillimeters,
            (NonSequentialSourceApertureShape)(int)source.Shape,
            source.AngularHalfAngleXDegrees, source.AngularHalfAngleYDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        CoreSourceRadialParameters source => new SourceRadialParameters(
            source.Distribution.Select(sample => new SourceRadialSample(
                sample.AngleDegrees, sample.RelativeIntensity)).ToArray(),
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            source.XHalfWidth, source.YHalfWidth, source.CubicAngularProfile),
        CoreSourceVolumeRectangleParameters source => new SourceVolumeRectangleParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.DepthMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (NonSequentialVolumeSourceAngularDistribution)(int)source.AngularDistribution),
        CoreSourceVolumeEllipseParameters source => new SourceVolumeEllipseParameters(
            source.SemiAxisXMillimeters, source.SemiAxisYMillimeters, source.SemiAxisZMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (NonSequentialVolumeSourceAngularDistribution)(int)source.AngularDistribution),
        CoreSourceVolumeCylinderParameters source => new SourceVolumeCylinderParameters(
            source.RadiusXMillimeters, source.RadiusYMillimeters, source.LengthMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (NonSequentialVolumeSourceAngularDistribution)(int)source.AngularDistribution, source.SurfaceOnly, source.FrontOrigin),
        Core.NonSequential.TorusSurfaceParameters torus => new TorusSurfaceParameters(torus),
        Core.NonSequential.SweptObjectParameters sweep => new SweptObjectParameters(sweep),
        Core.NonSequential.ConeShellParameters shell => new ConeShellParameters(shell),
        Core.NonSequential.MemsMirrorParameters mems => new MemsMirrorParameters(mems),
        Core.NonSequential.LensArrayParameters array => new LensArrayParameters(array),
        Core.NonSequential.BooleanSolidParameters boolean => new BooleanSolidParameters(boolean),
        Core.NonSequential.ConicSurfaceParameters sheet => new ConicSurfaceParameters(sheet),
        Core.NonSequential.CylindricalSurfaceParameters sheet => new CylindricalSurfaceParameters(sheet),
        Core.NonSequential.FreeformZParameters profile => new FreeformZParameters(profile),
        Core.NonSequential.DetectorVolumeParameters volume => new DetectorVolumeParameters(volume),
        Core.NonSequential.RectangularLensletArrayParameters lenslets => new RectangularLensletArrayParameters(lenslets),
        CorePlaneRectangleParameters plane => new PlaneRectangleParameters(
            plane.WidthMillimeters, plane.HeightMillimeters, ToDto(plane.Behavior),
            plane.MaterialBefore, plane.MaterialAfter),
        CoreSphereParameters sphere => new SphereParameters(
            sphere.RadiusMillimeters, sphere.Material, ToDto(sphere.Behavior)),
        CoreCylinderParameters cylinder => new CylinderParameters(
            cylinder.RadiusMillimeters, cylinder.LengthMillimeters, cylinder.Material, ToDto(cylinder.Behavior))
        { EndPlanes = cylinder.EndPlanes },
        CoreBoxParameters box => new BoxParameters(
            box.WidthMillimeters, box.HeightMillimeters, box.LengthMillimeters, box.Material, ToDto(box.Behavior))
        { Gradient = box.Gradient, SpectralCoating = box.SpectralCoating },
        Core.NonSequential.OpticalAssemblyParameters group => new OpticalAssemblyParameters(group),
        CoreStandardLensParameters lens => new StandardLensParameters(
            lens.FrontRadiusMillimeters, lens.BackRadiusMillimeters, lens.FrontConic, lens.BackConic,
            lens.CenterThicknessMillimeters, lens.SemiDiameterMillimeters, document?.ResolveLensMaterial(lens) ?? lens.Material, lens.FrontClearRadius, lens.BackClearRadius, lens.Toroid, lens.Fresnel)
        {
            BackMechanicalRadius = lens.BackMechanicalRadius,
            InnerRadiusMillimeters = lens.InnerRadiusMillimeters,
            Behavior = (NonSequentialSurfaceBehavior)lens.Behavior,
            MaterialSourceId = lens.MaterialSourceId,
            Gradient = lens.Gradient,
            Gradium = lens.Gradium,
            CylinderBlockFaceNumbers = lens.CylinderBlockFaceNumbers,
            LayeredCoating = lens.LayeredCoating
        },
        CoreMeshObjectParameters mesh when document is not null => ToMeshDto(document.FindMeshAsset(mesh.MeshAssetId), mesh),
        CoreDetectorRectangleParameters detector => new DetectorRectangleParameters(
            detector.WidthMillimeters, detector.HeightMillimeters, detector.PixelsX, detector.PixelsY,
            detector.FrontOnly, detector.Absorb, detector.IncidentSurface, detector.NormalizeCoherentPower)
        {
            NativeDetectorFaceZero = detector.NativeDetectorFaceZero,
            Polar = detector.Polar,
            UsePixelInterpolation = detector.UsePixelInterpolation,
            RecordColor = detector.RecordColor,
            SpectralRecording = detector.SpectralRecording,
            PolarizationComponent = detector.PolarizationComponent,
            PsfWavelengthNumber = detector.PsfWavelengthNumber,
            Mirroring = detector.Mirroring,
            AngularXMinDegrees = detector.AngularXMinDegrees,
            AngularXMaxDegrees = detector.AngularXMaxDegrees,
            AngularYMinDegrees = detector.AngularYMinDegrees,
            AngularYMaxDegrees = detector.AngularYMaxDegrees
        },
        _ => throw new InvalidDataException($"Unsupported non-sequential parameter type '{value.GetType().Name}'.")
    };

    private static CoreObjectParameters ToCore(NonSequentialObjectParameters value)
    {
        var mapped = MapToCore(value);
        mapped = mapped is CoreSourceParameters source && value is SourceParameters original ? source with { Physics = original.Physics } : mapped;
        return mapped with { Slide = value.Slide, MirrorSubstrate = value.MirrorSubstrate, Waveplate = value.Waveplate, GaussianScattering = value.GaussianScattering, AbgScattering = value.AbgScattering, ImportanceSampling = value.ImportanceSampling, ExportAsTriangles = value.ExportAsTriangles, Grating = value.Grating, IdealCoatings = value.IdealCoatings, LambertianSettings = value.LambertianSettings, BulkScatter = value.BulkScatter };
    }

    private static CoreObjectParameters MapToCore(NonSequentialObjectParameters value) => value switch
    {
        NullObjectParameters => new Core.NonSequential.NullObjectParameters(),
        SourceRayParameters source => new CoreSourceRayParameters(
            source.PowerWatts, source.WavelengthNumber, ToCore(source.Origin), ToCore(source.Direction),
            source.LayoutRayCount, source.AnalysisRayCount),
        SourcePointParameters source => new CoreSourcePointParameters(
            source.PowerWatts, source.WavelengthNumber, source.ConeHalfAngleDegrees,
            source.LayoutRayCount, source.AnalysisRayCount)
        { Photometry = source.Photometry },
        SourceRectangleParameters source => new CoreSourceRectangleParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.AngularHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            (CoreSurfaceSourceAngularDistribution)(int)source.AngularDistribution,
            source.SourceDistanceMillimeters, source.CosineExponent, source.GaussianX, source.GaussianY,
            source.SourceX, source.SourceY, source.MinimumXHalfWidthMillimeters, source.MinimumYHalfWidthMillimeters),
        SourceGaussianParameters source => new CoreSourceGaussianParameters(
            source.WaistXMillimeters, source.WaistYMillimeters, source.DivergenceHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        SourceEllipseParameters source => new CoreSourceEllipseParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.AngularHalfAngleDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            (CoreSurfaceSourceAngularDistribution)(int)source.AngularDistribution,
            source.SourceDistanceMillimeters, source.CosineExponent, source.GaussianX, source.GaussianY,
            source.SourceX, source.SourceY, source.MinimumXHalfWidthMillimeters, source.MinimumYHalfWidthMillimeters)
        { HexagonalArray = source.HexagonalArray },
        SourceDiodeParameters source => new CoreSourceDiodeParameters(source.X, source.Y, source.Astigmatism,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        SourceFileParameters file => new Core.NonSequential.SourceFileParameters(file.Data, file.Randomize, file.PowerWatts,
            file.WavelengthNumber, file.LayoutRayCount, file.AnalysisRayCount, file.PrePropagation, file.Columns, file.Rows, file.PitchX, file.PitchY),
        SourceFilamentParameters source => new Core.NonSequential.SourceFilamentParameters(source.LengthMillimeters,
            source.RadiusMillimeters, source.Turns, source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        SourceTwoAngleParameters source => new CoreSourceTwoAngleParameters(
            source.WidthMillimeters, source.HeightMillimeters,
            (OpticalSystemDesign.Core.NonSequential.NonSequentialSourceApertureShape)(int)source.Shape,
            source.AngularHalfAngleXDegrees, source.AngularHalfAngleYDegrees,
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount),
        SourceRadialParameters source => new CoreSourceRadialParameters(
            source.Samples.Select(sample => new CoreSourceRadialSample(
                sample.AngleDegrees, sample.RelativeIntensity)).ToArray(),
            source.PowerWatts, source.WavelengthNumber, source.LayoutRayCount, source.AnalysisRayCount,
            source.XHalfWidth, source.YHalfWidth, source.CubicAngularProfile),
        SourceVolumeRectangleParameters source => new CoreSourceVolumeRectangleParameters(
            source.WidthMillimeters, source.HeightMillimeters, source.DepthMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (CoreVolumeSourceAngularDistribution)(int)source.AngularDistribution),
        SourceVolumeEllipseParameters source => new CoreSourceVolumeEllipseParameters(
            source.SemiAxisXMillimeters, source.SemiAxisYMillimeters, source.SemiAxisZMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (CoreVolumeSourceAngularDistribution)(int)source.AngularDistribution),
        SourceVolumeCylinderParameters source => new CoreSourceVolumeCylinderParameters(
            source.RadiusXMillimeters, source.RadiusYMillimeters, source.LengthMillimeters,
            source.AngularHalfAngleDegrees, source.PowerWatts, source.WavelengthNumber,
            source.LayoutRayCount, source.AnalysisRayCount,
            (CoreVolumeSourceAngularDistribution)(int)source.AngularDistribution, source.SurfaceOnly, source.FrontOrigin),
        TorusSurfaceParameters torus => torus.Surface,
        SweptObjectParameters sweep => sweep.Sweep,
        ConeShellParameters shell => shell.Shell,
        MemsMirrorParameters mems => mems.Mirrors,
        LensArrayParameters array => array.Array,
        BooleanSolidParameters boolean => boolean.Solid,
        ConicSurfaceParameters sheet => sheet.Surface,
        CylindricalSurfaceParameters sheet => sheet.Surface,
        FreeformZParameters profile => profile.Profile,
        DetectorVolumeParameters volume => volume.Volume,
        RectangularLensletArrayParameters lenslets => lenslets.Array,
        PlaneRectangleParameters plane => new CorePlaneRectangleParameters(
            plane.WidthMillimeters, plane.HeightMillimeters, ToCore(plane.Behavior),
            plane.MaterialBefore, plane.MaterialAfter),
        SphereParameters sphere => new CoreSphereParameters(
            sphere.RadiusMillimeters, sphere.Material, ToCore(sphere.Behavior)),
        CylinderParameters cylinder => new CoreCylinderParameters(
            cylinder.RadiusMillimeters, cylinder.LengthMillimeters, cylinder.Material, ToCore(cylinder.Behavior))
        { EndPlanes = cylinder.EndPlanes },
        BoxParameters box => new CoreBoxParameters(
            box.WidthMillimeters, box.HeightMillimeters, box.LengthMillimeters, box.Material, ToCore(box.Behavior))
        { Gradient = box.Gradient, SpectralCoating = box.SpectralCoating },
        OpticalAssemblyParameters group => group.Assembly,
        StandardLensParameters lens => new CoreStandardLensParameters(
            lens.FrontRadiusMillimeters, lens.BackRadiusMillimeters, lens.FrontConic, lens.BackConic,
            lens.CenterThicknessMillimeters, lens.SemiDiameterMillimeters, lens.Material, lens.FrontClearRadius, lens.BackClearRadius, lens.Toroid, lens.Fresnel)
        {
            BackMechanicalRadius = lens.BackMechanicalRadius,
            InnerRadiusMillimeters = lens.InnerRadiusMillimeters,
            Behavior = (Core.NonSequential.NonSequentialSurfaceBehavior)lens.Behavior,
            MaterialSourceId = lens.MaterialSourceId,
            Gradient = lens.Gradient,
            Gradium = lens.Gradium,
            CylinderBlockFaceNumbers = lens.CylinderBlockFaceNumbers,
            LayeredCoating = lens.LayeredCoating
        },
        MeshObjectParameters mesh => new CoreMeshObjectParameters(
            mesh.MeshAssetId, ToCore(mesh.Behavior), mesh.Material, mesh.TwoSided)
        { IdealCoatings = mesh.IdealCoatings, Gradient = mesh.Gradient, StepDisplay = mesh.StepDisplay },
        DetectorRectangleParameters detector => new CoreDetectorRectangleParameters(
            detector.WidthMillimeters, detector.HeightMillimeters, detector.PixelsX, detector.PixelsY,
            detector.FrontOnly, detector.Absorb, detector.IncidentSurface, detector.NormalizeCoherentPower)
        {
            NativeDetectorFaceZero = detector.NativeDetectorFaceZero,
            Polar = detector.Polar,
            UsePixelInterpolation = detector.UsePixelInterpolation,
            RecordColor = detector.RecordColor,
            SpectralRecording = detector.SpectralRecording,
            PolarizationComponent = detector.PolarizationComponent,
            PsfWavelengthNumber = detector.PsfWavelengthNumber,
            Mirroring = detector.Mirroring,
            AngularXMinDegrees = detector.AngularXMinDegrees,
            AngularXMaxDegrees = detector.AngularXMaxDegrees,
            AngularYMinDegrees = detector.AngularYMinDegrees,
            AngularYMaxDegrees = detector.AngularYMaxDegrees
        },
        _ => throw new InvalidDataException($"Unsupported non-sequential parameter DTO '{value.GetType().Name}'.")
    };

    private static bool IsAmbient(string material) =>
        material.Equals("Air", StringComparison.OrdinalIgnoreCase)
        || material.Equals("Vacuum", StringComparison.OrdinalIgnoreCase);

    private static bool Aligned(CoordinateSystem front, CoordinateSystem back) =>
        Math.Abs(front.Origin.X - back.Origin.X) <= 1e-9
        && Math.Abs(front.Origin.Y - back.Origin.Y) <= 1e-9
        && Math.Abs(front.RotationXDegrees - back.RotationXDegrees) <= 1e-9
        && Math.Abs(front.RotationYDegrees - back.RotationYDegrees) <= 1e-9
        && Math.Abs(front.RotationZDegrees - back.RotationZDegrees) <= 1e-9;

    private static MeshObjectParameters ToMeshDto(
        OpticalSystemDesign.Core.NonSequential.NonSequentialMeshAsset asset,
        CoreMeshObjectParameters parameters) => new(
            asset.Id,
            ToDto(parameters.Behavior),
            parameters.Material,
            parameters.TwoSided,
            asset.OriginalFileName,
            asset.Sha256,
            asset.VertexCount,
            asset.TriangleCount,
            asset.IsClosed,
            asset.Warnings ?? Array.Empty<string>())
        {
            IdealCoatings = parameters.IdealCoatings,
            Gradient = parameters.Gradient,
            StepDisplay = parameters.StepDisplay,
            Prism = CorePrism.FromAsset(asset)
        };

    private sealed class CancellationTraceSink(
        OpticalSystemDesign.Core.NonSequential.INonSequentialTraceSink inner,
        CancellationToken cancellationToken)
        : OpticalSystemDesign.Core.NonSequential.INonSequentialTraceSink
    {
        public void OnBranch(OpticalSystemDesign.Core.NonSequential.NonSequentialRayBranch branch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inner.OnBranch(branch);
        }
    }
}
