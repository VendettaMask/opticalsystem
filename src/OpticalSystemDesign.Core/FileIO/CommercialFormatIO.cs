using System.Globalization;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.FileIO;

public interface IOpticalFormatImporter
{
    string FormatName { get; }

    string[] Extensions { get; }

    Optic Import(string text);
}

public interface IOpticalFormatExporter
{
    string FormatName { get; }

    string[] Extensions { get; }

    string Export(Optic optic);
}

public sealed record SequentialSurfaceRecord(
    int Number,
    string Label,
    double Radius,
    double Thickness,
    string Material,
    string Coating,
    double SemiDiameter,
    double Conic,
    bool IsStop,
    bool IsReflective);

public sealed record SequentialLensDocument(string Name, IReadOnlyList<SequentialSurfaceRecord> Surfaces)
{
    public static SequentialLensDocument FromOptic(Optic optic, bool retainExtendedGeometry = false)
    {
        if (optic.MeritAnalysisContext is not null)
            throw new NotSupportedException("此文本格式不能保留评价函数的分析光源、参考图和公差方案；请保存 STAROPT 或原生光学快照。");
        if (optic.MeritFunctionOperands.Any(operand => !operand.CompatibilityOnly
            && Optimization.MeritFunctionCatalog.CanonicalType(operand.Type) is "GBSD" or "GBSP" or "GBSR" or "GBSS" or "GBSW"
                or "BIOC" or "BIOD" or "GPRT" or "GPRX" or "GPRY" or "GAOI" or "GPSX" or "GPSY" or "GPIM" or "RGLA" or "DISC" or "POWF" or "POWP" or "POPD" or "POPI" or "FICP" or "FICL" or "LPTD" or "CMFV" or "OSCD" or "ZPLM" or "UDOC"))
            throw new NotSupportedException("这些评价函数的外部参数列尚未核实；请保存 STAROPT 或原生光学快照，避免丢失本地计算定义。");
        if (optic.SurfaceGroup.Items.Any(surface => surface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.ConstructedHologramPhaseProfile }))
            throw new NotSupportedException("全息构建光路必须保存为 STAROPT 或原生光学快照。");
        if (optic.HasImportedSurfaceTiltDecenter)
            throw new NotSupportedException("此文本导出尚未映射逐面偏心和倾斜（SCBD）。请保存 STAROPT 以保留各面的实际姿态。");
        if (!retainExtendedGeometry && (optic.Environment.TemperatureCelsius != 20 || optic.Environment.PressureAtmospheres != 1))
            throw new NotSupportedException("此文本格式不能保存系统温度和气压，请保存 STAROPT 或 ZMX。");
        if (!retainExtendedGeometry && optic.SurfaceGroup.Items.Any(surface =>
                surface.MaterialBefore is Materials.AirMaterial { LocalPressure: not null }
                || surface.MaterialAfter is Materials.AirMaterial { LocalPressure: not null }))
            throw new NotSupportedException("此文本格式尚未映射分段气压，请保存 STAROPT 或 ZMX。");
        if (!retainExtendedGeometry && optic.SurfaceGroup.Items.Any(surface =>
                surface.Geometry is Geometries.TiltedPlaneGeometry or Geometries.FringeSagGeometry or Geometries.ChebyshevSagGeometry or Geometries.TernaryMirrorArrayGeometry or Geometries.IrregularGeometry or Geometries.GridSagGeometry or Geometries.ConcentricZoneGeometry
                    or Geometries.NormalizedPolynomialGeometry or Geometries.BiconicGeometry
                    || surface.InteractionModel is Interactions.ParaxialLensInteractionModel or Interactions.RuledGratingInteractionModel or Interactions.DiffractivePhaseInteractionModel or Interactions.BirefringentInteractionModel
                    || surface.MaterialAfter is Materials.UniaxialMaterial || surface.MaterialBefore is Materials.UniaxialMaterial))
            throw new NotSupportedException("此文本格式尚未映射该面的完整几何；请保存 STAROPT 或 ZMX，避免丢失斜率和多项式系数。");
        if (optic.SurfaceGroup.Items.Any(surface => surface.MaterialAfter is Materials.GradientIndexMaterial
            || surface.MaterialBefore is Materials.GradientIndexMaterial))
            throw new NotSupportedException("GRIN 分布的外部处方映射尚未核实；请保存 STAROPT，避免丢失空间折射率。");
        if (optic.SurfaceGroup.Items.Any(surface => surface.ChipZone != 0))
            throw new NotSupportedException("非零延伸区的外部处方列尚未验证，请保存 STAROPT 工程，避免导出丢失加工边界。");
        if (optic.SurfaceGroup.Items.Any(surface => surface.CoatingModel is Coatings.CoherentMultilayerCoating))
            throw new NotSupportedException("物理膜层及调整参数的文本映射尚未接入；请保存 STAROPT，避免丢失膜层定义。");
        if (optic.MeritFunctionOperands.Any(operand => !operand.CompatibilityOnly
            && Optimization.MeritFunctionCatalog.CanonicalType(operand.Type) is "MCOV" or "MCOG" or "MCOL" or "CONF" or "ZTHI" or "SVIG"))
            throw new NotSupportedException("本地多配置或自动渐晕操作数的文本列尚未核实；请保存 STAROPT，避免丢失评价函数或配置引用。");
        return new SequentialLensDocument(
            optic.Name,
            optic.SurfaceGroup.Items.Select(surface => new SequentialSurfaceRecord(
                surface.Number,
                surface.Label,
                surface.Radius,
                surface.Thickness,
                surface.Material,
                surface.Coating,
                surface.SemiDiameter,
                surface.Conic,
                surface.IsStop,
                surface.IsReflective)).ToArray());
    }

    public Optic ToOptic()
    {
        var optic = new Optic(Name);
        optic.SurfaceGroup.ImportLegacySurfaces(Surfaces.Select(surface => new OpticalSurface
        {
            Number = surface.Number,
            Label = surface.Label,
            Radius = surface.Radius,
            Thickness = surface.Thickness,
            Material = surface.Material,
            Coating = surface.Coating,
            SemiDiameter = surface.SemiDiameter,
            Conic = surface.Conic,
            IsStop = surface.IsStop,
            IsReflective = surface.IsReflective
        }));
        var stop = optic.SurfaceGroup.Items.FirstOrDefault(surface => surface.IsStop);
        var pupilReference = stop?.SemiDiameter
            ?? optic.SurfaceGroup.Items.Skip(1).SkipLast(1).Select(surface => surface.SemiDiameter).DefaultIfEmpty(5).Min();
        optic.Aperture.Kind = ApertureKind.EntrancePupilDiameter;
        optic.Aperture.Value = Math.Max(0.2, pupilReference * 2.0);
        optic.Fields.Add(new FieldPoint { Label = "On axis", Weight = 1 });
        optic.Wavelengths.Add(new Wavelength
        {
            Label = "d",
            Nanometers = 587.5618,
            Weight = 1,
            IsPrimary = true
        });
        return optic;
    }
}

public static class OpticalFormatCatalog
{
    public static IReadOnlyList<IOpticalFormatImporter> Importers { get; } = new IOpticalFormatImporter[]
    {
        new ZemaxZmxImporter(),
        new CodeVSeqImporter(),
        new OsloLenImporter(),
        new SequentialLensTextImporter()
    };

    public static IReadOnlyList<IOpticalFormatExporter> Exporters { get; } = new IOpticalFormatExporter[]
    {
        new ZemaxZmxExporter(),
        new CodeVSeqExporter(),
        new OsloLenExporter(),
        new SequentialLensTextExporter()
    };

    public static Optic Import(string text, string extension)
    {
        return FindImporter(extension).Import(text);
    }

    public static string Export(Optic optic, string extension)
    {
        OpticCapabilityPreflight.EnsureSupported(
            optic,
            OpticCapabilityOperation.Export,
            extension);
        return FindExporter(extension).Export(optic);
    }

    public static IOpticalFormatImporter FindImporter(string extension)
    {
        return Importers.FirstOrDefault(importer => MatchesExtension(importer.Extensions, extension))
            ?? Importers[^1];
    }

    public static IOpticalFormatExporter FindExporter(string extension)
    {
        return Exporters.FirstOrDefault(exporter => MatchesExtension(exporter.Extensions, extension))
            ?? Exporters[^1];
    }

    private static bool MatchesExtension(IEnumerable<string> supportedExtensions, string extension)
    {
        var normalized = NormalizeExtension(extension);
        return supportedExtensions.Any(item => NormalizeExtension(item).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeExtension(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return string.Empty;
        }

        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
    }
}

public sealed class SequentialLensTextImporter : IOpticalFormatImporter
{
    public string FormatName => "common-sequential-lens";

    public string[] Extensions { get; } = { ".txt", ".lens", ".dat" };

    public Optic Import(string text)
    {
        return SequentialLensParser.ParseCommon(text, FormatName).ToOptic();
    }
}

public sealed class SequentialLensTextExporter : IOpticalFormatExporter
{
    public string FormatName => "common-sequential-lens";

    public string[] Extensions { get; } = { ".txt", ".lens", ".dat" };

    public string Export(Optic optic)
    {
        if (optic.Polarization != new OpticalSystemDesign.Core.Rays.SystemPolarization())
            throw new NotSupportedException("此文本格式尚未映射系统偏振设置；请保存 STAROPT，避免丢失 Jones 输入与参考轴。");
        OpticCapabilityPreflight.EnsureSupported(
            optic,
            OpticCapabilityOperation.Export,
            FormatName);
        return string.Join(Environment.NewLine, SequentialLensDocument.FromOptic(optic).Surfaces.Select(surface =>
            string.Join(" ", new[]
            {
                FormatDouble(surface.Radius),
                FormatDouble(surface.Thickness),
                surface.Material,
                FormatDouble(surface.SemiDiameter),
                FormatDouble(surface.Conic),
                surface.IsStop ? "STOP" : "SURF"
            })));
    }

    private static string FormatDouble(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);
}

public sealed class ZemaxZmxImporter : IOpticalFormatImporter
{
    public string FormatName => "zemax-zmx";

    public string[] Extensions { get; } = { ".zmx" };

    public Optic Import(string text)
    {
        return ZemaxZmxReader.Import(text);
    }

    public ZemaxZmxImportResult ImportConfigurationSet(string text)
    {
        return ZemaxZmxReader.ImportConfigurationSet(text);
    }

    public async Task<IReadOnlyList<ImportedToleranceRow>> ReadToleranceTableAsync(string path, Optic optic,
        CancellationToken cancellationToken = default)
    {
        var data = await BoundedFile.ReadAllBytesAsync(path, BoundedFile.MaximumSettingsBytes, "Zemax TOL", cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ZemaxZmxReader.ReadToleranceTable(data, optic, Path.GetDirectoryName(Path.GetFullPath(path)));
    }

    public async Task<IReadOnlyList<MeritOperandSnapshot>> ReadMeritTableAsync(string path, int surfaceCount,
        CancellationToken cancellationToken = default)
    {
        var bytes = await BoundedFile.ReadAllBytesAsync(path, BoundedFile.MaximumSettingsBytes, "ZMX merit table", cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ZemaxZmxReader.ReadMeritTable(ZemaxZmxReader.Decode(bytes), surfaceCount,
            Path.GetExtension(path).Equals(".mf", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<Optic> ImportFileAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var bytes = await BoundedFile.ReadAllBytesAsync(
            path,
            BoundedFile.MaximumOpticalDocumentBytes,
            "ZMX document",
            cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ZemaxZmxReader.ImportConfigurationSet(ZemaxZmxReader.Decode(bytes), Path.GetDirectoryName(Path.GetFullPath(path))).ActiveOptic;
    }

    public async Task<ZemaxZmxImportResult> ImportConfigurationSetFileAsync(
        string path,
        CancellationToken cancellationToken = default, bool openNonSequential = false)
    {
        var bytes = await BoundedFile.ReadAllBytesAsync(
            path,
            BoundedFile.MaximumOpticalDocumentBytes,
            "ZMX document",
            cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var text = ZemaxZmxReader.Decode(bytes);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (openNonSequential && ZemaxNonSequentialReader.IsPureNsc(text))
            return OpenNsc();
        try
        {
            var result = ZemaxZmxReader.ImportConfigurationSet(text, directory);
            if (openNonSequential && result.Configurations.Any(o => o.SurfaceGroup.Items.Any(s =>
                    s.Geometry is Geometries.INonComputableGeometry { OriginalType: "Zemax TYPE NONSEQCO" })))
                return OpenNsc();
            if (openNonSequential && result.Configurations.Any(o => o.SurfaceGroup.Items.Any(s => s.Geometry is Geometries.MixedGroupGeometry)))
                return result with { NonSequentialDocument = ReadNsc() };
            return result;
        }
        catch (Exception e) when (openNonSequential && e is (NotSupportedException or InvalidDataException or FormatException or ArgumentException or InvalidOperationException)
            && text.Contains("NSOH", StringComparison.OrdinalIgnoreCase))
        {
            return OpenNsc();
        }

        NonSequential.NonSequentialDocument ReadNsc() =>
            ZemaxNonSequentialReader.Parse(text, Path.GetFileName(path), directory, bytes, cancellationToken).OpenDocument();

        ZemaxZmxImportResult OpenNsc()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nsc = ReadNsc();
            var optic = Optic.CreateBlank(nsc.Name);
            return new(optic, [optic], 0) { NonSequentialDocument = nsc };
        }
    }
}

public sealed record ZemaxZmxImportResult(
    Optic ActiveOptic,
    IReadOnlyList<Optic> Configurations,
    int ActiveConfigurationIndex)
{
    public NonSequential.NonSequentialDocument? NonSequentialDocument { get; init; }
    /// <summary>The source ZMX number for each imported surface, in each configuration's order.</summary>
    public IReadOnlyList<IReadOnlyList<int>> SourceSurfaceNumbers { get; init; } = [];
    public IReadOnlyList<MultiConfigurationOperand> OperandRows { get; init; } = [];
    public IReadOnlyList<MultiConfigurationVariable> OperandVariables { get; init; } = [];
    public IReadOnlyList<MultiConfigurationLinkOverride> BrokenLinks { get; init; } = [];
    public IReadOnlyList<MultiConfigurationPickup> OperandPickups { get; init; } = [];
}

public sealed class ZemaxZmxExporter : IOpticalFormatExporter
{
    public string FormatName => "zemax-zmx";

    public string[] Extensions { get; } = { ".zmx" };

    public string Export(Optic optic)
    {
        if (optic.SurfaceGroup.Items.Any(surface => surface.Placement is not null))
            throw new NotSupportedException("此文本导出尚不能保留坐标变量的完整依赖链；请保存 STAROPT 或原生光学快照。");
        if (optic.ImportVariableWarnings.Count > 0)
            throw new NotSupportedException("ZMX 导出无法保留未映射的变量标记；请保存 STAROPT 工程以保留这些诊断。");
        if (optic.Polarization != new OpticalSystemDesign.Core.Rays.SystemPolarization())
            throw new NotSupportedException("此文本格式尚未映射系统偏振设置；请保存 STAROPT，避免丢失 Jones 输入与参考轴。");
        OpticCapabilityPreflight.EnsureSupported(
            optic,
            OpticCapabilityOperation.Export,
            FormatName);
        var lines = new List<string>
        {
            "! OpticalSystemDesign Zemax ZMX sequential export",
            "MODE SEQ",
            "UNIT MM",
            $"NAME {optic.Name}",
            ApertureLine(optic),
            ApodizationLine(optic),
            $"RAIM 0 {(optic.RayAimingEnabled ? 1 : 0)} 1 1 0 0 0 0 0 1",
            $"FTYP {FieldTypeCode(optic.FieldDefinition)} {(optic.ObjectSpaceTelecentric ? 1 : 0)} {optic.Fields.Count} {optic.Wavelengths.Count} 0 0 {(optic.ImageSpaceAfocal ? 1 : 0)}",
            $"ROPD {(int)optic.ReferenceOpd}",
            $"GLRS {optic.GlobalReferenceSurfaceNumber} {(optic.UseExitPupilFNumber ? 1 : 0)}",
            $"XFLN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.X)))}",
            $"YFLN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.Y)))}",
            $"FWGN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.Weight)))}",
            $"VCXN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.VignetteFactorX)))}",
            $"VCYN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.VignetteFactorY)))}",
            $"VDXN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.VignetteDecenterX)))}",
            $"VDYN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.VignetteDecenterY)))}",
            $"VANN {string.Join(" ", optic.Fields.Select(field => FormatDouble(field.VignetteAngleDegrees)))}"
        };

        var glassCatalogs = optic.GlassCatalogs
            .Concat(optic.SurfaceGroup.Items
                .SelectMany(surface => surface.MaterialAfter is Materials.UniaxialMaterial crystal
                    ? new[] { crystal.Ordinary, crystal.Extraordinary } : new[] { surface.MaterialAfter })
                .OfType<Materials.CatalogGlassMaterial>()
                .Select(material => material.Manufacturer))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (glassCatalogs.Length > 0)
        {
            lines.Insert(3, $"GCAT {string.Join(" ", glassCatalogs)}");
        }

        for (var index = 0; index < optic.Wavelengths.Count; index++)
        {
            var wavelength = optic.Wavelengths[index];
            lines.Add($"WAVM {index + 1} {FormatDouble(wavelength.Micrometers)} {FormatDouble(wavelength.Weight)}");
        }

        var primaryIndex = optic.Wavelengths.ToList().FindIndex(wavelength => wavelength.IsPrimary);
        lines.Add($"PWAV {Math.Max(0, primaryIndex) + 1}");

        var pressureGroups = optic.SurfaceGroup.Items
            .Where(surface => !surface.IsReflective && surface.MaterialAfter is Materials.AirMaterial { LocalPressure: not null })
            .GroupBy(surface => ((Materials.AirMaterial)surface.MaterialAfter).PressureAtmospheres)
            .ToArray();
        var environment = optic.Environment;
        lines.Add($"ENVD {FormatDouble(environment.TemperatureCelsius)} {FormatDouble(environment.PressureAtmospheres)} {(environment.MatchRefractiveIndexData ? 1 : 0)}");

        foreach (var surface in SequentialLensDocument.FromOptic(optic, retainExtendedGeometry: true).Surfaces)
        {
            var opticSurface = optic.SurfaceGroup.Items[surface.Number];
            var surfaceLineStart = lines.Count;
            lines.Add($"SURF {surface.Number}");
            lines.Add($"  TYPE {(opticSurface.InteractionModel is Interactions.ParaxialLensInteractionModel { } ideal ? ideal.PowerX == ideal.PowerY ? "PARAXIAL" : "PARAX_XY"
                : opticSurface.InteractionModel is Interactions.BirefringentInteractionModel crystalInterface ? crystalInterface.IsExit ? "BIRE_OUT" : "BIRE__IN"
                : opticSurface.InteractionModel is Interactions.RuledGratingInteractionModel ? "DGRATING"
                : opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.NormalizedRadialPhaseProfile } ? "BINARY_2"
                : opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.DualZoneRadialPhaseProfile } ? "BINARY_3"
                : opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.TwoPointHologramPhaseProfile } ? "HOLOGRM2"
                : opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel ? throw new NotSupportedException("此相位模型的 ZMX 参数尚未映射。")
                : SurfaceType(opticSurface.Geometry))}");
            lines.Add($"  COMM {surface.Label}");
            var solves = opticSurface.ParaxialSolves;
            var curvatureSuffix = opticSurface.RadiusVariable ? " 1"
                : solves?.FNumber is { } fNumber ? $" 11 {FormatDouble(fNumber)}"
                : solves?.MarginalSlope is { } slope ? $" 2 {FormatDouble(slope)}" : "";
            lines.Add($"  CURV {FormatDouble(RadiusToCurvature(surface.Radius))}" + curvatureSuffix);
            if (opticSurface.ThermalExpansionPpmPerC is { } tce && !surface.IsReflective && opticSurface.MaterialAfter is Materials.AirMaterial)
                lines.Add($"  TCED {FormatDouble(tce)} 0 0");
            lines.Add($"  DISZ {FormatDistance(surface.Thickness)}");
            if (opticSurface.ThicknessVariable) lines.Add("  VDSZ 0 0");
            else if (solves?.MarginalHeight is { } height)
                lines.Add($"  MAZH {FormatDouble(height)} {FormatDouble(solves.PupilZone)}");
            lines.Add(GlassLine(opticSurface));
            var semiDiameterPickup = optic.Pickups.SemiDiameterPickups
                .LastOrDefault(pickup => pickup.TargetSurface == opticSurface.Number);
            lines.Add(semiDiameterPickup is null
                ? $"  DIAM {FormatDouble(ZemaxSemiDiameter(opticSurface))} " +
                  $"{(opticSurface.SemiDiameterMaximum ? 3 : opticSurface.SemiDiameterFixed ? 1 : 0)} 0 0 1 \"\""
                : $"  DIAM {FormatDouble(ZemaxSemiDiameter(opticSurface))} 2 " +
                  $"{semiDiameterPickup.SourceSurface} 0 {FormatDouble(semiDiameterPickup.Scale)} \"\"");
            if (opticSurface.ChipZone > 0)
                lines.Add($"  OEMA {FormatDouble(opticSurface.ChipZone)} 0 0 0 1 \"\"");
            lines.Add(
                $"  MEMA {FormatDouble(opticSurface.MechanicalSemiDiameter)} " +
                $"{opticSurface.MechanicalSemiDiameterSolveCode} 0 0 1 \"\"");
            lines.Add($"  CONI {FormatDouble(surface.Conic)}");
            WriteSurfaceAperture(lines, opticSurface, optic.Aperture.Kind == ApertureKind.ObjectConeAngle);
            WriteSurfaceParameters(lines, opticSurface.Geometry, opticSurface.SemiDiameter);
            if (opticSurface.MaterialAfter is Materials.UniaxialMaterial && opticSurface.InteractionModel is not Interactions.BirefringentInteractionModel { IsExit: false })
                throw new NotSupportedException("Crystal material requires a declared entry surface for ZMX export.");
            if (opticSurface.InteractionModel is Interactions.BirefringentInteractionModel birefringent)
            {
                if (opticSurface.Geometry is not (Geometries.PlaneGeometry or Geometries.StandardGeometry))
                    throw new NotSupportedException("Only standard crystal substrate shapes have been verified.");
                lines.Add("  PARM 6 0");
                if (!birefringent.IsExit)
                {
                    if (opticSurface.MaterialAfter is not Materials.UniaxialMaterial crystal) throw new NotSupportedException("Missing crystal material.");
                    lines.Add($"  PARM 0 {FormatDouble(birefringent.AxisDisplayLength)}");
                    lines.Add($"  PARM 1 {(crystal.TraceExtraordinary ? 1 : 0)}");
                    lines.Add($"  PARM 2 {FormatDouble(crystal.Axis.X)}"); lines.Add($"  PARM 3 {FormatDouble(crystal.Axis.Y)}");
                    lines.Add($"  PARM 4 {FormatDouble(crystal.Axis.Z)}"); lines.Add($"  PARM 5 {(crystal.ParaxialIgnore ? 1 : 0)}");
                    lines.Add("  XDAT 1 0");
                }
            }
            if (opticSurface.InteractionModel is Interactions.ParaxialLensInteractionModel lens)
            {
                if (opticSurface.Geometry is not Geometries.PlaneGeometry)
                    throw new NotSupportedException("近轴作用只能导出为平面。");
                if (lens.PowerX == lens.PowerY)
                {
                    lines.Add($"  PARM 1 {FormatDouble(lens.PowerX == 0 ? 0 : 1 / lens.PowerX)}");
                    lines.Add($"  PARM 2 {lens.OpdMode}");
                }
                else
                {
                    lines.Add($"  PARM 1 {FormatDouble(lens.PowerX)}");
                    lines.Add($"  PARM 2 {FormatDouble(lens.PowerY)}");
                }
            }
            if (opticSurface.InteractionModel is Interactions.RuledGratingInteractionModel grating)
            {
                if (opticSurface.Geometry is not (Geometries.PlaneGeometry or Geometries.StandardGeometry))
                    throw new NotSupportedException("刻槽光栅只能无损导出平面或圆锥基底。");
                lines.Add($"  PARM 1 {FormatDouble(grating.LinesPerMicrometer)}");
                lines.Add($"  PARM 2 {grating.Order}");
            }
            if (opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.NormalizedRadialPhaseProfile binary })
            {
                if (opticSurface.Geometry is not Geometries.EvenAsphereGeometry)
                    throw new NotSupportedException("Binary 2 只能导出偶次非球面基底。");
                lines.Add($"  PARM 0 {binary.Order}");
                lines.Add($"  XDAT 1 {binary.Coefficients.Count}");
                lines.Add($"  XDAT 2 {FormatDouble(binary.NormalizationRadius)}");
                for (var i = 0; i < binary.Coefficients.Count; i++) lines.Add($"  XDAT {i + 3} {FormatDouble(binary.Coefficients[i])}");
            }
            if (opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.TwoPointHologramPhaseProfile hologram })
            {
                if (opticSurface.Geometry is not Geometries.PlaneGeometry) throw new NotSupportedException("全息 2 的曲面构建规则尚未验证。");
                var values = new[] { hologram.First.X, hologram.First.Y, hologram.First.Z, hologram.Second.X, hologram.Second.Y,
                    hologram.Second.Z, hologram.ConstructionWavelengthNanometers / 1000, hologram.Order };
                for (var i = 0; i < values.Length; i++) lines.Add($"  PARM {i + 1} {FormatDouble(values[i])}");
            }
            if (opticSurface.InteractionModel is Interactions.DiffractivePhaseInteractionModel { Profile: Phase.DualZoneRadialPhaseProfile dual })
            {
                if (opticSurface.Geometry is not Geometries.ConcentricZoneGeometry zones || zones.BoundaryRadius != dual.Inner.NormalizationRadius)
                    throw new NotSupportedException("Binary 3 requires matching geometry and phase boundaries.");
                var values = new[] { zones.Outer.Base.Radius, zones.Outer.Base.Conic, zones.BoundaryRadius, dual.Outer.NormalizationRadius,
                    dual.Inner.Order, dual.Outer.Order, Math.Sin(dual.PhaseOffset), zones.BreakSag ? 1d : 0 };
                for (var i = 0; i < values.Length; i++) lines.Add($"  PARM {i + 1} {FormatDouble(values[i])}");
                var count = new[] { zones.Inner.Coefficients.Count, zones.Outer.Coefficients.Count, dual.Inner.Coefficients.Count, dual.Outer.Coefficients.Count }.Max();
                lines.Add($"  XDAT 1 {count}");
                var coefficients = new[] { zones.Inner.Coefficients, dual.Inner.Coefficients, zones.Outer.Coefficients, dual.Outer.Coefficients };
                for (var i = 0; i < count; i++) for (var j = 0; j < 4; j++)
                    lines.Add($"  XDAT {2 + 4 * i + j} {FormatDouble(i < coefficients[j].Count ? coefficients[j][i] : 0)}");
            }
            foreach (var parameter in opticSurface.ShapeVariables)
            {
                if (parameter == "conic") { lines.Add("  VCON"); continue; }
                var field = Services.SurfaceShapeParameters.ZemaxVariableField(opticSurface, parameter);
                if (!field.ExtraData) { lines.Add($"  VPAR {field.Number}"); continue; }
                var prefix = $"  XDAT {field.Number} ";
                var lineIndex = lines.FindLastIndex(line => line.StartsWith(prefix, StringComparison.Ordinal));
                if (lineIndex < surfaceLineStart) throw new NotSupportedException("Missing XDAT value for a marked coefficient.");
                lines[lineIndex] += " 1 0 1 0 0 \"\"";
            }
            if (surface.IsStop)
            {
                lines.Add("  STOP");
            }

            if (surface.IsReflective)
            {
                lines.Add("  MIRR");
            }
        }

        foreach (var tolerance in optic.ImportedTolerances)
        {
            if (tolerance.UnmappedSource is not null || !tolerance.Code.All(char.IsAsciiLetterOrDigit))
                throw new NotSupportedException("Unmapped tolerance records require STAROPT to retain the original data.");
            // This writer declares UNIT MM. Imported length limits are already in millimetres.
            lines.Add(FormattableString.Invariant($"TOL {tolerance.Code} {tolerance.First} {tolerance.Second} {tolerance.Minimum:R} {tolerance.Maximum:R} {tolerance.Third} 0 0 0 0"));
            if (!string.IsNullOrWhiteSpace(tolerance.Comment))
            {
                if (tolerance.Comment.Any(c => c is '\r' or '\n' or '\0')) throw new InvalidDataException("Invalid TCMM text.");
                lines.Add($"TCMM {tolerance.Comment}");
            }
        }

        if (pressureGroups.Length != 0)
        {
            lines.Add("MNUM 1 1");
            foreach (var group in pressureGroups)
            {
                lines.Add($"PRES 0 1 {FormatDouble(group.Key)} 0 0 0 1 1 1 0 0 \"\" 0");
                foreach (var surface in group)
                    lines.Add($"GLSS {surface.Number} 1 \"\" 0 0 0 1 1 0 0.0 \"\" 0");
            }
            lines.Add($"PRES 0 1 {FormatDouble(environment.PressureAtmospheres)} 0 0 0 1 1 1 0 0 \"\" 0");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string ApodizationLine(Optic optic) => optic.Apodization switch
    {
        null or UniformApodization => "GFAC 0 0",
        ZemaxApodization value => $"GFAC {value.Factor.ToString("R", CultureInfo.InvariantCulture)} {(int)value.Type}",
        GaussianApodization value => $"GFAC {(1 / (4 * value.Sigma * value.Sigma)).ToString("R", CultureInfo.InvariantCulture)} 1",
        _ => throw new NotSupportedException($"ZMX export cannot represent apodization '{optic.Apodization.Kind}'.")
    };

    private static double RadiusToCurvature(double radius) => Math.Abs(radius) < 1e-12 ? 0 : 1.0 / radius;

    private static string ApertureLine(Optic optic) => optic.Aperture.Kind switch
    {
        ApertureKind.FNumber => $"FNUM {FormatDouble(optic.Aperture.Value)} 0",
        ApertureKind.ParaxialWorkingFNumber => $"FNUM {FormatDouble(optic.Aperture.Value)} 1",
        ApertureKind.NumericalAperture => $"OBNA {FormatDouble(optic.Aperture.Value)} 0",
        ApertureKind.ObjectConeAngle => $"OBNA {FormatDouble(optic.Aperture.Value)} 1",
        ApertureKind.FloatByStopSize => "FLOA",
        _ => $"ENPD {FormatDouble(optic.Aperture.Value)}"
    };

    private static int FieldTypeCode(FieldDefinitionKind definition) => definition switch
    {
        FieldDefinitionKind.ObjectHeight => 1,
        FieldDefinitionKind.ParaxialImageHeight => 2,
        FieldDefinitionKind.RealImageHeight => 3,
        _ => 0
    };

    private static string SurfaceType(Geometries.IGeometry geometry) => geometry switch
    {
        Geometries.PlaneGeometry => "STANDARD",
        Geometries.TiltedPlaneGeometry => "TILTSURF",
        Geometries.IrregularGeometry => "IRREGULA",
        Geometries.GridSagGeometry => "GRID_SAG",
        Geometries.ConcentricZoneGeometry => throw new NotSupportedException("Two-zone export requires a matching Binary 3 phase interaction."),
        Geometries.FringeSagGeometry => "FZERNSAG",
        Geometries.ChebyshevSagGeometry => "CHEBYSHV",
        Geometries.TernaryMirrorArrayGeometry => "USERSURF US_MEMS.DLL",
        Geometries.StandardGeometry => "STANDARD",
        Geometries.EvenAsphereGeometry => "EVENASPH",
        Geometries.OddAsphereGeometry => "ODDASPHE",
        Geometries.BiconicGeometry => "BICONICX",
        Geometries.NormalizedPolynomialGeometry polynomial => polynomial.Basis switch
        {
            Geometries.SagPolynomialBasis.EvenRadial => "XASPHERE",
            Geometries.SagPolynomialBasis.Radial => "XOSPHERE",
            _ => "XPOLYNOM"
        },
        Geometries.ToroidalGeometry => "TOROIDAL",
        Geometries.ForbesNormalSlopeGeometry => "QED_TYPE",
        _ => throw new NotSupportedException(
            $"Zemax ZMX export cannot losslessly map geometry '{geometry.Kind}' to a supported TYPE.")
    };

    private static double ZemaxSemiDiameter(OpticalSurface surface) => surface.PhysicalAperture switch
    {
        null => surface.SemiDiameter,
        CircularAperture circular => circular.Radius,
        AnnularAperture annular => annular.OuterRadius,
        OffsetRadialAperture offset => surface.SemiDiameterDefinesPhysicalAperture ? offset.OuterRadius : surface.SemiDiameter,
        RectangularAperture => surface.SemiDiameter,
        CircularObscurationAperture => surface.SemiDiameter,
        SpiderObscurationAperture => surface.SemiDiameter,
        _ => throw new NotSupportedException(
            $"Zemax ZMX export cannot losslessly map physical aperture '{surface.PhysicalAperture.Kind}'.")
    };

    private static void WriteSurfaceAperture(List<string> lines, OpticalSurface surface, bool objectCone)
    {
        if (surface.PhysicalAperture is OffsetRadialAperture offset)
        {
            lines.Add(surface.SemiDiameterDefinesPhysicalAperture && offset.InnerRadius == 0
                ? $"  FLAP 0 {FormatDouble(offset.OuterRadius)} 0"
                : $"  CLAP {FormatDouble(offset.InnerRadius)} {FormatDouble(offset.OuterRadius)} 0");
            lines.Add($"  OBDC {FormatDouble(offset.OffsetX)} {FormatDouble(offset.OffsetY)}");
        }
        if (surface.PhysicalAperture is RectangularAperture rectangle)
        {
            lines.Add($"  SQAP {FormatDouble(rectangle.HalfWidth)} {FormatDouble(rectangle.HalfHeight)} 0");
            if (rectangle.CenterX != 0 || rectangle.CenterY != 0)
                lines.Add($"  OBDC {FormatDouble(rectangle.CenterX)} {FormatDouble(rectangle.CenterY)}");
        }
        if (surface.PhysicalAperture is CircularObscurationAperture obscuration)
        {
            lines.Add($"  OBSC {FormatDouble(obscuration.InnerRadius)} {FormatDouble(obscuration.OuterRadius)} 0");
            if (obscuration.OffsetX != 0 || obscuration.OffsetY != 0)
                lines.Add($"  OBDC {FormatDouble(obscuration.OffsetX)} {FormatDouble(obscuration.OffsetY)}");
        }
        if (surface.PhysicalAperture is SpiderObscurationAperture spider)
        {
            lines.Add($"  SPID {FormatDouble(spider.ArmWidth)} {spider.ArmCount} 0");
            if (spider.OffsetX != 0 || spider.OffsetY != 0)
                lines.Add($"  OBDC {FormatDouble(spider.OffsetX)} {FormatDouble(spider.OffsetY)}");
        }
        if (surface.PhysicalAperture is CircularAperture)
        {
            var type = objectCone && !surface.SemiDiameterDefinesPhysicalAperture ? "CLAP" : "FLAP";
            lines.Add($"  {type} 0 {FormatDouble(ZemaxSemiDiameter(surface))} 0");
        }
        if (surface.PhysicalAperture is AnnularAperture annular)
        {
            lines.Add($"  CLAP {FormatDouble(annular.InnerRadius)} {FormatDouble(annular.OuterRadius)} 0");
            lines.Add($"  APMN {FormatDouble(annular.InnerRadius)}");
        }
    }

    private static void WriteSurfaceParameters(List<string> lines, Geometries.IGeometry geometry, double semiDiameter)
    {
        switch (geometry)
        {
            case Geometries.BiconicGeometry biconic:
                lines.Add($"  PARM 1 {FormatDouble(double.IsInfinity(biconic.RadiusX) ? 0 : biconic.RadiusX)}");
                lines.Add($"  PARM 2 {FormatDouble(biconic.ConicX)}");
                break;
            case Geometries.NormalizedPolynomialGeometry polynomial:
                lines.Add($"  XDAT 1 {polynomial.TermCount}");
                lines.Add($"  XDAT 2 {FormatDouble(polynomial.NormalizationRadius)}");
                for (var index = 0; index < polynomial.Coefficients.Count; index++)
                    lines.Add($"  XDAT {index + 3} {FormatDouble(polynomial.Coefficients[index])}");
                break;
            case Geometries.TernaryMirrorArrayGeometry array:
                WriteCoefficients(lines, [array.PixelsX, array.PixelsY, array.WidthX, array.WidthY,
                    array.TiltRadians[0] * 180 / Math.PI, array.TiltRadians[1] * 180 / Math.PI,
                    array.TiltRadians[2] * 180 / Math.PI, array.AzimuthRadians * 180 / Math.PI], 1);
                lines.Add($"  XDAT 1 {array.AddressingMode}");
                for (var i = 0; i < array.PackedStates.Count; i++) lines.Add($"  XDAT {i + 2} {array.PackedStates[i]}");
                break;
            case Geometries.ChebyshevSagGeometry cheb:
                lines.Add($"  PARM 1 {cheb.MaximumXOrder}"); lines.Add($"  PARM 2 {cheb.MaximumYOrder}");
                lines.Add($"  PARM 3 {FormatDouble(cheb.NormalizationX)}"); lines.Add($"  PARM 4 {FormatDouble(cheb.NormalizationY)}");
                for (var i = 0; i < cheb.NormalizedCoefficients.Count; i++)
                    lines.Add($"  XDAT {i + 1} {FormatDouble(cheb.NormalizedCoefficients[i])}");
                break;
            case Geometries.FringeSagGeometry fringe:
                lines.Add($"  PARM 0 {(fringe.Extrapolate ? 1 : 0)}");
                WriteCoefficients(lines, fringe.Base.Coefficients, 1);
                lines.Add($"  PARM 9 {FormatDouble(fringe.DecenterX)}");
                lines.Add($"  PARM 10 {FormatDouble(fringe.DecenterY)}");
                lines.Add($"  XDAT 1 {fringe.FringeCoefficients.Count}");
                lines.Add($"  XDAT 2 {FormatDouble(fringe.NormalizationRadius)}");
                for (var i = 0; i < fringe.FringeCoefficients.Count; i++)
                    lines.Add($"  XDAT {i + 3} {FormatDouble(fringe.FringeCoefficients[i])}");
                break;
            case Geometries.TiltedPlaneGeometry tilted:
                lines.Add($"  PARM 1 {FormatDouble(tilted.TangentX)}");
                lines.Add($"  PARM 2 {FormatDouble(tilted.TangentY)}");
                break;
            case Geometries.IrregularGeometry irregular:
                var scale = semiDiameter / irregular.NormalizationRadius;
                WriteCoefficients(lines, [irregular.Coordinates.Origin.X, irregular.Coordinates.Origin.Y,
                    irregular.TiltXDegrees, irregular.TiltYDegrees,
                    irregular.Spherical * Math.Pow(scale, 4), irregular.Astigmatism * scale * scale,
                    irregular.Coma * scale * scale * scale, irregular.AngleDegrees], 1);
                break;
            case Geometries.GridSagGeometry grid:
                lines.Add($"  PARM 0 {(grid.Linear ? 1 : 0)}"); WriteCoefficients(lines, grid.Base.Coefficients, 1);
                lines.Add("  XDAT 1 0"); lines.Add("  XDAT 2 100");
                lines.Add($"  GDAT {grid.Columns} {grid.Rows} {FormatDouble(grid.SpacingX)} {FormatDouble(grid.SpacingY)} "
                    + $"{FormatDouble(grid.DecenterX)} {FormatDouble(grid.DecenterY)} {(grid.Linear ? 1 : 0)} 0 0 1");
                for (var i = 0; i < grid.Points.Count; i++)
                {
                    var p = grid.Points[i]; lines.Add($"  GARR {i} {FormatDouble(p.Sag)} {FormatDouble(p.Dx)} {FormatDouble(p.Dy)} "
                        + $"{FormatDouble(p.Dxy)} {(p.NoData ? 1 : 0)}");
                }
                break;
            case Geometries.EvenAsphereGeometry evenAsphere:
                WriteCoefficients(lines, evenAsphere.Coefficients, startIndex: 1);
                break;
            case Geometries.OddAsphereGeometry oddAsphere:
                WriteCoefficients(lines, oddAsphere.Coefficients, startIndex: 1);
                break;
            case Geometries.ToroidalGeometry toroidal:
                lines.Add($"  PARM 1 {FormatDouble(double.IsInfinity(toroidal.SagittalRadius) ? 0 : toroidal.SagittalRadius)}");
                WriteCoefficients(lines, toroidal.Coefficients, 2);
                break;
            case Geometries.ForbesNormalSlopeGeometry forbes:
                lines.Add("  XDAT 1 0");
                lines.Add($"  XDAT 2 {forbes.Coefficients.Count}");
                lines.Add($"  XDAT 3 {FormatDouble(forbes.NormalizationRadius)}");
                for (var index = 0; index < forbes.Coefficients.Count; index++)
                    lines.Add($"  XDAT {index + 4} {FormatDouble(forbes.Coefficients[index])}");
                break;
        }
    }

    private static void WriteCoefficients(List<string> lines, IReadOnlyList<double> coefficients, int startIndex)
    {
        for (var index = 0; index < coefficients.Count; index++)
        {
            lines.Add($"  PARM {startIndex + index} {FormatDouble(coefficients[index])}");
        }
    }

    private static string NormalizeAir(string material) => material.Equals("Air", StringComparison.OrdinalIgnoreCase) ? "AIR" : material;

    private static string GlassLine(OpticalSurface surface)
    {
        if (surface.IsReflective)
        {
            return "  GLAS MIRROR";
        }

        return surface.MaterialAfter switch
        {
            Materials.ModelGlassMaterial model => $"  GLAS {model.Name} 1 0 {FormatDouble(model.Nd)} {FormatDouble(model.Vd)} {FormatDouble(model.DPgF)} {(model.VaryNd ? 1 : 0)} {(model.VaryVd ? 1 : 0)} {(model.VaryDPgF ? 1 : 0)} 0 0",
            Materials.UniaxialMaterial crystal when crystal.Ordinary is Materials.CatalogGlassMaterial ordinary
                && crystal.Extraordinary is Materials.CatalogGlassMaterial extraordinary
                && ordinary.Manufacturer.Equals(extraordinary.Manufacturer, StringComparison.OrdinalIgnoreCase)
                && extraordinary.CatalogName.Equals(ordinary.CatalogName + "-E", StringComparison.OrdinalIgnoreCase)
                => $"  GLAS {ordinary.CatalogName}",
            Materials.UniaxialMaterial => throw new NotSupportedException("Crystal ZMX export requires the exact paired ordinary/extraordinary catalog records; save STAROPT for custom curves."),
            Materials.AirMaterial => "  GLAS AIR",
            Materials.CatalogGlassMaterial catalog => $"  GLAS {catalog.CatalogName}",
            Materials.AbbeMaterial abbe =>
                $"  GLAS {abbe.Name} 0 0 {FormatDouble(abbe.Nd)} {FormatDouble(abbe.Vd)}",
            var material => GlassLineWithCalculatedAbbe(material)
        };
    }

    private static string GlassLineWithCalculatedAbbe(Materials.IMaterial material)
    {
        const double dLine = 587.5618;
        const double fLine = 486.1327;
        const double cLine = 656.2725;
        var nd = material.RefractiveIndex(dLine);
        var denominator = material.RefractiveIndex(fLine) - material.RefractiveIndex(cLine);
        var vd = Math.Abs(denominator) < 1e-15 ? 0 : (nd - 1.0) / denominator;
        return $"  GLAS {NormalizeAir(material.Name)} 0 0 {FormatDouble(nd)} {FormatDouble(vd)}";
    }

    private static string FormatDistance(double value) => double.IsPositiveInfinity(value)
        ? "INFINITY"
        : FormatDouble(value);

    private static string FormatDouble(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}

public sealed class CodeVSeqImporter : IOpticalFormatImporter
{
    public string FormatName => "codev-seq-subset";

    public string[] Extensions { get; } = { ".seq" };

    public Optic Import(string text)
    {
        return SequentialLensParser.ParseCodeV(text).ToOptic();
    }
}

public sealed class CodeVSeqExporter : IOpticalFormatExporter
{
    public string FormatName => "codev-seq-subset";

    public string[] Extensions { get; } = { ".seq" };

    public string Export(Optic optic) =>
        SequentialSubsetTextWriter.Write(optic, FormatName, SequentialSubsetTextWriter.CodeV);

}

public sealed class OsloLenImporter : IOpticalFormatImporter
{
    public string FormatName => "oslo-len-subset";

    public string[] Extensions { get; } = { ".len" };

    public Optic Import(string text)
    {
        return SequentialLensParser.ParseOslo(text).ToOptic();
    }
}

public sealed class OsloLenExporter : IOpticalFormatExporter
{
    public string FormatName => "oslo-len-subset";

    public string[] Extensions { get; } = { ".len" };

    public string Export(Optic optic) =>
        SequentialSubsetTextWriter.Write(optic, FormatName, SequentialSubsetTextWriter.Oslo);

}

internal static class SequentialLensParser
{
    public static SequentialLensDocument ParseCommon(string text, string name)
    {
        var builders = new List<SequentialSurfaceBuilder>();
        foreach (var line in Lines(text))
        {
            var tokens = Tokenize(line);
            if (tokens.Length < 3)
            {
                continue;
            }

            if (!TryParseDouble(tokens[0], out var radius) || !TryParseDouble(tokens[1], out var thickness))
            {
                continue;
            }

            var builder = new SequentialSurfaceBuilder(builders.Count)
            {
                Radius = radius,
                Thickness = thickness,
                Material = NormalizeMaterial(tokens[2])
            };

            if (tokens.Length > 3 && TryParseDouble(tokens[3], out var semiDiameter))
            {
                builder.SemiDiameter = semiDiameter;
            }

            if (tokens.Length > 4 && TryParseDouble(tokens[4], out var conic))
            {
                builder.Conic = conic;
            }

            if (tokens.Any(token => token.Equals("STOP", StringComparison.OrdinalIgnoreCase) || token.Equals("STO", StringComparison.OrdinalIgnoreCase)))
            {
                builder.IsStop = true;
            }

            builders.Add(builder);
        }

        return BuildDocument(name, builders);
    }

    public static SequentialLensDocument ParseCodeV(string text)
    {
        return ParseSectioned(
            text,
            "Imported CODE V SEQ",
            beginCommands: new[] { "S", "SO", "SRF", "SUR" },
            radiusCommands: new[] { "RDY", "RDX", "RD", "RADIUS" },
            curvatureCommands: new[] { "CV", "CURV" },
            thicknessCommands: new[] { "THI", "TH", "THICKNESS" },
            materialCommands: new[] { "GLA", "GLASS" },
            semiDiameterCommands: new[] { "SDIA", "AP", "APER" },
            conicCommands: new[] { "CON", "CC", "CONIC" },
            labelCommands: new[] { "COM", "COMM", "NOTE" });
    }

    public static SequentialLensDocument ParseOslo(string text)
    {
        return ParseSectioned(
            text,
            "Imported OSLO LEN",
            beginCommands: new[] { "SRF", "SURF", "S" },
            radiusCommands: new[] { "RD", "RADIUS" },
            curvatureCommands: new[] { "CV", "CURV" },
            thicknessCommands: new[] { "TH", "THI", "THICK" },
            materialCommands: new[] { "GLA", "GLASS" },
            semiDiameterCommands: new[] { "AP", "SDIA", "APER" },
            conicCommands: new[] { "CC", "CON", "CONIC" },
            labelCommands: new[] { "NOTE", "COM", "COMM" });
    }

    private static SequentialLensDocument ParseSectioned(
        string text,
        string name,
        IReadOnlyCollection<string> beginCommands,
        IReadOnlyCollection<string> radiusCommands,
        IReadOnlyCollection<string> curvatureCommands,
        IReadOnlyCollection<string> thicknessCommands,
        IReadOnlyCollection<string> materialCommands,
        IReadOnlyCollection<string> semiDiameterCommands,
        IReadOnlyCollection<string> conicCommands,
        IReadOnlyCollection<string> labelCommands)
    {
        var builders = new List<SequentialSurfaceBuilder>();
        SequentialSurfaceBuilder? current = null;

        foreach (var line in Lines(text))
        {
            var tokens = Tokenize(line);
            if (tokens.Length == 0)
            {
                continue;
            }

            var command = NormalizeCommand(tokens[0]);
            if (command is "NAME" or "TITLE" or "TIT")
            {
                name = line[(line.IndexOfAny([' ', '\t']) + 1)..].Trim().Trim('"');
                continue;
            }
            if (beginCommands.Contains(command, StringComparer.OrdinalIgnoreCase))
            {
                if (current is not null)
                {
                    builders.Add(current);
                }

                current = new SequentialSurfaceBuilder(ParseSurfaceNumber(tokens, builders.Count));
                ApplyCommandTokens(current, tokens.Skip(2).ToArray(), radiusCommands, curvatureCommands, thicknessCommands, materialCommands, semiDiameterCommands, conicCommands, labelCommands);
                continue;
            }

            current ??= new SequentialSurfaceBuilder(builders.Count);
            ApplyCommandTokens(current, tokens, radiusCommands, curvatureCommands, thicknessCommands, materialCommands, semiDiameterCommands, conicCommands, labelCommands);
        }

        if (current is not null)
        {
            builders.Add(current);
        }

        return BuildDocument(name, builders);
    }

    private static void ApplyCommandTokens(
        SequentialSurfaceBuilder builder,
        IReadOnlyList<string> tokens,
        IReadOnlyCollection<string> radiusCommands,
        IReadOnlyCollection<string> curvatureCommands,
        IReadOnlyCollection<string> thicknessCommands,
        IReadOnlyCollection<string> materialCommands,
        IReadOnlyCollection<string> semiDiameterCommands,
        IReadOnlyCollection<string> conicCommands,
        IReadOnlyCollection<string> labelCommands)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            var command = NormalizeCommand(tokens[index]);
            if (Matches(command, radiusCommands) && TryReadDouble(tokens, index + 1, out var radius))
            {
                builder.Radius = radius;
                index++;
            }
            else if (Matches(command, curvatureCommands) && TryReadDouble(tokens, index + 1, out var curvature))
            {
                builder.Radius = Math.Abs(curvature) < 1e-12 ? 0 : 1.0 / curvature;
                index++;
            }
            else if (Matches(command, thicknessCommands) && TryReadDouble(tokens, index + 1, out var thickness))
            {
                builder.Thickness = thickness;
                index++;
            }
            else if (Matches(command, materialCommands) && index + 1 < tokens.Count)
            {
                builder.Material = NormalizeMaterial(tokens[index + 1]);
                index++;
            }
            else if (Matches(command, semiDiameterCommands) && TryReadDouble(tokens, index + 1, out var semiDiameter))
            {
                builder.SemiDiameter = semiDiameter;
                index++;
            }
            else if (Matches(command, conicCommands) && TryReadDouble(tokens, index + 1, out var conic))
            {
                builder.Conic = conic;
                index++;
            }
            else if (Matches(command, labelCommands) && index + 1 < tokens.Count)
            {
                builder.Label = string.Join(" ", tokens.Skip(index + 1));
                break;
            }
            else if (command is "STOP" or "STO")
            {
                builder.IsStop = true;
            }
            else if (command is "MIRR" or "REFL" or "REFLECT")
            {
                builder.IsReflective = true;
            }
        }
    }

    private static SequentialLensDocument BuildDocument(string name, IReadOnlyList<SequentialSurfaceBuilder> builders)
    {
        return new SequentialLensDocument(name, builders.Select((builder, index) => builder.ToRecord(index)).ToArray());
    }

    private static IEnumerable<string> Lines(string text)
    {
        foreach (var rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = rawLine.Trim();
            var command = trimmed.Split([' ', '\t'], 2)[0].ToUpperInvariant();
            var line = command is "NAME" or "TITLE" or "TIT" or "COM" or "COMM" or "NOTE"
                ? trimmed : StripComment(rawLine).Trim();
            if (!string.IsNullOrWhiteSpace(line))
            {
                yield return line;
            }
        }
    }

    private static string StripComment(string line)
    {
        foreach (var marker in new[] { "!", "#", "//" })
        {
            var index = line.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0)
            {
                return line[..index];
            }
        }

        return line;
    }

    private static string[] Tokenize(string line)
    {
        return line.Split(new[] { ' ', '\t', ',', '=' }, StringSplitOptions.RemoveEmptyEntries);
    }

    private static int ParseSurfaceNumber(IReadOnlyList<string> tokens, int fallback)
    {
        return tokens.Count > 1 && int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : fallback;
    }

    private static bool Matches(string command, IReadOnlyCollection<string> commands)
    {
        return commands.Contains(command, StringComparer.OrdinalIgnoreCase);
    }

    private static bool TryReadDouble(IReadOnlyList<string> tokens, int index, out double value)
    {
        value = 0;
        return index < tokens.Count && TryParseDouble(tokens[index], out value);
    }

    private static bool TryParseDouble(string token, out double value)
    {
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string NormalizeCommand(string token)
    {
        return token.Trim().ToUpperInvariant();
    }

    private static string NormalizeMaterial(string material)
    {
        if (string.IsNullOrWhiteSpace(material) || material is "0" or "-" || material.Equals("AIR", StringComparison.OrdinalIgnoreCase))
        {
            return "Air";
        }

        return material.Trim();
    }

    private sealed class SequentialSurfaceBuilder
    {
        public SequentialSurfaceBuilder(int number)
        {
            Number = number;
            Label = $"Surface {number}";
        }

        public int Number { get; }

        public string Label { get; set; }

        public double Radius { get; set; }

        public double Thickness { get; set; }

        public string Material { get; set; } = "Air";

        public string Coating { get; set; } = "None";

        public double SemiDiameter { get; set; } = 10;

        public double Conic { get; set; }

        public bool IsStop { get; set; }

        public bool IsReflective { get; set; }

        public SequentialSurfaceRecord ToRecord(int fallbackNumber)
        {
            var number = Number < 0 ? fallbackNumber : Number;
            return new SequentialSurfaceRecord(
                number,
                string.IsNullOrWhiteSpace(Label) ? $"Surface {number}" : Label,
                Radius,
                Thickness,
                NormalizeMaterial(Material),
                string.IsNullOrWhiteSpace(Coating) ? "None" : Coating,
                Math.Max(0, SemiDiameter),
                Conic,
                IsStop,
                IsReflective);
        }
    }
}
