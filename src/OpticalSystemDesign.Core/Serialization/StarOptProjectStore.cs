using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Serialization;

public sealed record StarOptProjectDocument(
    IReadOnlyList<Optic> Configurations,
    int ActiveConfigurationIndex,
    IReadOnlyList<MultiConfigurationLinkOverride>? BrokenLinks = null,
    NonSequentialDocument? NonSequentialDocument = null,
    IReadOnlyList<MultiConfigurationOperand>? OperandRows = null,
    IReadOnlyList<MultiConfigurationVariable>? OperandVariables = null,
    IReadOnlyList<MultiConfigurationPickup>? OperandPickups = null);

public static class StarOptProjectStore
{
    public const string Extension = ".staropt";
    public const ushort ContainerVersion = 2;
    public const int ProjectFormatVersion = 89;
    private static bool RequiresThermal88(IReadOnlyList<MultiConfigurationOperand>? rows, IReadOnlyList<MultiConfigurationPickup>? pickups) =>
        rows?.Any(r => r is { Kind: MultiConfigurationOperandKind.Temperature or MultiConfigurationOperandKind.Pressure }
            or { IsMountDimension: true }) == true || pickups?.Any(p => p is { Thermal: true }) == true;
    private static bool RequiresFlatLands87(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is OpticalAssemblyParameters { HasFlatLands: true }) == true;
    private static bool RequiresStepOptics86(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is MeshObjectParameters { StepDisplay: not null } m &&
            (o.Enabled || m.Behavior != NonSequentialSurfaceBehavior.Absorbing || m.Material != "Air")) == true;
    private static bool RequiresPhotoluminescence85(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters.BulkScatter?.Photoluminescence is not null ||
            o.Parameters is DetectorRectangleParameters { SpectralRecording: not null }) == true;
    private static bool RequiresStepDisplay84(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is MeshObjectParameters { StepDisplay: not null }) == true
        || document?.MeshAssets.Any(a => a.SourceFormat == NonSequentialStepDisplay.Format) == true;
    private static bool RequiresWavelengthShift83(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is SourceParameters { Physics.BulkScatterMode: not NonSequentialBulkScatterMode.Many }
            || o.Parameters.BulkScatter?.WavelengthShift is not null
            || o.Parameters is BoxParameters { SpectralCoating: not null }) == true;
    private static bool RequiresRayFile82(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Kind == NonSequentialObjectKind.SourceFile) == true;
    private static bool RequiresVoxel81(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is DetectorVolumeParameters
            or CylindricalSurfaceParameters { CurvedAlongX: true }) == true;
    private static bool RequiresFreeform80(NonSequentialDocument? document) =>
        document?.TraceSettings.MaximumTotalSourceRays > 10_000_000
        || document?.Objects.Any(o => o.Kind == NonSequentialObjectKind.FreeformZ
            || o.Parameters is SourceEllipseParameters { HexagonalArray: not null }) == true;
    private static bool RequiresGradientPrism79(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is MeshObjectParameters { Gradient: not null }
            || o.Parameters is StandardLensParameters { Gradient: not null } lens
            && (lens.IdealCoatings is not null || lens.GaussianScattering is not null)) == true;
    private static bool RequiresGradium78(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is StandardLensParameters { Gradium: not null }) == true;
    private static bool RequiresGradientBoxOrFilm77(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is BoxParameters { Gradient: not null }
            or StandardLensParameters { LayeredCoating: not null }) == true;
    private static bool RequiresRadialGradient75(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is StandardLensParameters { Gradient: not null }) == true;
    private static bool RequiresCrystalTransport74(NonSequentialDocument? document) => document?.Objects.Any(o =>
        o.Parameters.Waveplate is { SplitEigenmodes: true } || o.Parameters is OpticalAssemblyParameters { IdealCoatings: not null }) == true;
    public const int MaximumConfigurationCount = 4096;
    public const int MaximumPayloadLength = 256 * 1024 * 1024;

    private const ushort BrotliCompressionFlag = 1;
    private const int HeaderLength = 52;
    private const int AssetHeaderLength = 64;
    private static readonly byte[] Magic = "STAROPT\x1a"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static async Task SaveAsync(
        StarOptProjectDocument document,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ValidateDocument(document);

        var configurations = document.Configurations
            .Select(configuration => configuration.ToSnapshot())
            .ToList();
        foreach (var configuration in configurations)
        {
            OpticSnapshotValidator.Validate(configuration);
        }

        var project = new StarOptProjectSnapshot(
            configurations.Any(c => c.ImportedTolerances is { Count: > 0 }
                || c.Surfaces.Any(s => s.ParaxialSolves is not null)) ? 89
            : RequiresThermal88(document.OperandRows, document.OperandPickups) ? 88
            : RequiresFlatLands87(document.NonSequentialDocument) ? 87
            : RequiresStepOptics86(document.NonSequentialDocument) ? 86
            : RequiresPhotoluminescence85(document.NonSequentialDocument) ? 85
            : RequiresStepDisplay84(document.NonSequentialDocument) ? 84
            : RequiresWavelengthShift83(document.NonSequentialDocument) ? 83
            : RequiresRayFile82(document.NonSequentialDocument) ? 82
            : RequiresVoxel81(document.NonSequentialDocument) ? 81
            : RequiresFreeform80(document.NonSequentialDocument) ? 80
            : RequiresGradientPrism79(document.NonSequentialDocument) ? 79
            : RequiresGradium78(document.NonSequentialDocument) ? 78
            : RequiresGradientBoxOrFilm77(document.NonSequentialDocument) ? 77
            : document.NonSequentialDocument?.OriginalDesign is not null ? 76
            : RequiresRadialGradient75(document.NonSequentialDocument) ? 75
            : RequiresCrystalTransport74(document.NonSequentialDocument) ? 74
            : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is SweptObjectParameters) == true ? 73
            : document.NonSequentialDocument?.TextConfigurations is not null ? 72
            : NonSequentialLambertianSettings.RequiresReflectiveGrating71(document.NonSequentialDocument) ? 71
            : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MirrorScatterRays > 0
                || o.Parameters.ImportanceSampling is not null || o.Parameters.ExportAsTriangles) == true ? 70
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters.AbgScattering is not null) == true ? 69
                : LensArrayParameters.RequiresSharedLensMedium(document.NonSequentialDocument) ? 68
                : configurations.Any(OpticSnapshotValidator.HasParaxialWorkingAperture) ? 67
                : NonSequentialFieldBudget.RequiresPolarizedMirroring66(document.NonSequentialDocument) ? 66
                : (document.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { Polar: not null }
                or SourceParameters { Physics.ZeroJonesDefaultsToY: true }) == true
                || NonSequentialLambertianSettings.RequiresPolarizedTransport65(document.NonSequentialDocument)) ? 65
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters.Slide is not null) == true ? 64
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters.IdealCoatings?.RequiresPolarizedTracing == true) == true ? 63
                : (document.NonSequentialDocument?.TraceSettings.ApplyBulkAbsorption == false
                || document.NonSequentialDocument?.Objects.Any(o => o.Parameters.MirrorSubstrate is not null
                || o.Parameters is SourceParameters { Physics.PositiveTimePhaseConvention: true }) == true) ? 62
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is LensArrayParameters { Ring: not null }) == true ? 61
                : document.NonSequentialDocument?.Objects.Any(o => o.DrawLocalAxes) == true ? 60
                : (document.NonSequentialDocument?.MaterialSnapshots.Count > 0 || NonSequentialRuledGrating.HasIncidentEfficiencies(document.NonSequentialDocument)
                || document.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { UsePixelInterpolation: true }) == true) ? 59
                : BooleanSolidParameters.RequiresAnalyticArray58(document.NonSequentialDocument) ? 58
                : NonSequentialLambertianSettings.RequiresSurfaceTransport57(document.NonSequentialDocument) ? 57
                : BooleanSolidParameters.RequiresSurfaceTransport56(document.NonSequentialDocument) ? 56
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is RectangularLensletArrayParameters) == true ? 55
                : document.Configurations.Any(optic => optic.MeritAnalysisContext?.GeometricImage?.TraceSettings is not null) ? 54
                : RequiresNscSurface53(document.NonSequentialDocument) ? 53
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is StandardLensParameters l && (l.InnerRadiusMillimeters > 0 || l.Behavior != NonSequentialSurfaceBehavior.Refractive || l.MaterialSourceId.HasValue)) == true ? 52
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is BooleanSolidParameters) == true ? 51
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is MemsMirrorParameters or LensArrayParameters) == true ? 50
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters.Grating is not null
                || o.Parameters.BulkScatter is not null || o.Parameters.LambertianSettings is not null || o.Parameters is not MeshObjectParameters && o.Parameters.IdealCoatings is not null) == true ? 49
                : document.Configurations.Any(RequiresMeritApi48) ? 48
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { Mirroring: not NonSequentialDetectorMirroring.None }) == true ? 47
                : document.Configurations.Any(optic => optic.MeritAnalysisContext?.ZplMacros is not null) ? 46
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { PsfWavelengthNumber: > 0 }) == true ? 45
                : document.Configurations.Any(optic => optic.MeritAnalysisContext?.PhysicalOptics is not null) ? 44
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is StandardLensParameters { BackMechanicalRadius: not null }) == true ? 43
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is SourceParameters { Physics.CoherenceLengthMillimeters: > 0 }) == true ? 42
                : RequiresNscGaussianOrRayCounts(document.NonSequentialDocument) ? 41
                : document.Configurations.Any(optic => optic.MeritAnalysisContext is not null) ? 40
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is SourceFilamentParameters) == true ? 39
                : RequiresExtendedSystemRows(document.OperandRows) ? 38
                : RequiresNscFaceCoatings(document.NonSequentialDocument) ? 37
                : RequiresNscEmissionFormat(document.Configurations, document.NonSequentialDocument) ? 36
                : RequiresMixedGroupFormat(document.Configurations, document.NonSequentialDocument) ? 35
                : RequiresNscSourceExtensions(document.NonSequentialDocument) ? 34
                : document.NonSequentialDocument?.ZemaxSource is not null ? 33
                : document.OperandRows?.Any(row => row.IsSystemParameter) == true ? 32
                : RequiresMaterialRowsOrZeroSemiDiameters(document) ? 31
                : RequiresCoordinateReturns(document.Configurations) ? 30
                : configurations.Any(OpticSnapshotValidator.HasDynamicVariables) ? 29
                : document.NonSequentialDocument is { Organization: { } organization }
                && (organization.Folders.Count > 0 || organization.SelectionSets.Count > 0) ? 29
                : RequiresNonSequentialSampling(document.NonSequentialDocument) ? 28
                : RequiresAdditionalSurfaceVariables(document.Configurations) ? 27
                : RequiresNonSequentialColor(document.NonSequentialDocument) ? 26
                : document.Configurations.Any(optic => optic.LensLengthUnit != Domain.LensLengthUnit.Millimeter) ? 25
                : RequiresExtendedVariables(document) ? 24
                : document.Configurations.Any(optic => optic.SurfaceGroup.Items.Any(surface => surface.ShapeVariables.Count > 0))
                || document.BrokenLinks?.Any(link => Services.SurfaceShapeParameters.IsShapeProperty(link.Property)) == true ? 23
                : RequiresNonSequentialPhysics(document.NonSequentialDocument) ? 22
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is OpticalAssemblyParameters { HasExtendedSurfaces: true }) == true ? 21
                : document.NonSequentialDocument?.Objects.Any(o => o.Parameters is OpticalAssemblyParameters or DetectorRectangleParameters { IncidentSurface: not null }) == true ? 20
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.AbsoluteRbfXyzProtocol) == true ? 19
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.LogInterpolationProtocol) == true ? 18
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.PolarSupportProtocol) == true ? 17
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.PositiveXyzProtocol) == true ? 16
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.GamutXyzProtocol) == true ? 15
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpeosRuntimeWhiteProtocol) == true ? 14
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpeosThetaProtocol) == true ? 13
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.EnhancedProtocol) == true ? 12
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpecularProtocol) == true ? 11
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.FixedAxisProtocol) == true ? 10
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf?.Kind == NonSequentialBsdfKind.Measured) == true ? 9
                : document.NonSequentialDocument?.Objects.Any(o => o.SurfaceBsdf is not null) == true ? 8 : 7,
            "Optical System Design",
            document.ActiveConfigurationIndex,
            configurations,
            document.BrokenLinks?.ToList(),
            (document.NonSequentialDocument ?? CreateDefaultNonSequentialDocument(
                document.Configurations[document.ActiveConfigurationIndex])).Clone(),
            document.OperandRows?.ToList(), document.OperandVariables?.ToList(), document.OperandPickups?.ToList());
        var json = JsonSerializer.SerializeToUtf8Bytes(project, JsonOptions);
        if (json.Length > MaximumPayloadLength)
        {
            throw new InvalidDataException(
                "The STAROPT project is too large to be reopened by this application.");
        }

        var compressed = Compress(json);
        if (compressed.Length > MaximumPayloadLength)
        {
            throw new InvalidDataException(
                "The STAROPT compressed project payload is too large to be reopened by this application.");
        }

        var meshAssets = project.NonSequentialDocument?.MeshAssets.ToArray()
            ?? Array.Empty<NonSequentialMeshAsset>();
        if (meshAssets.Any(asset => !asset.HasGeometry))
        {
            throw new InvalidDataException("The STAROPT project contains a mesh asset without embedded geometry.");
        }
        var compressedAssets = meshAssets.Select(asset =>
        {
            var data = asset.CopyCanonicalData();
            return (Asset: asset, Data: data, Compressed: Compress(data));
        }).ToArray();
        if (compressedAssets.Sum(item => (long)item.Data.Length) > NonSequentialDocument.MaximumMeshAssetBytes
            || compressedAssets.Sum(item => (long)item.Compressed.Length) > NonSequentialDocument.MaximumMeshAssetBytes)
        {
            throw new InvalidDataException("The STAROPT embedded mesh assets exceed the 512 MiB project limit.");
        }

        var header = BuildHeader(json, compressed.Length, ContainerVersion);
        var maximumFileLength = HeaderLength + (long)MaximumPayloadLength
            + NonSequentialDocument.MaximumMeshAssetBytes
            + (long)NonSequentialDocument.MaximumMeshAssetCount * AssetHeaderLength;
        await BoundedFile.WriteAtomicAsync(
            path,
            maximumFileLength,
            "STAROPT project",
            async (stream, token) =>
            {
                await stream.WriteAsync(header, token).ConfigureAwait(false);
                await stream.WriteAsync(compressed, token).ConfigureAwait(false);
                foreach (var asset in compressedAssets)
                {
                    token.ThrowIfCancellationRequested();
                    await stream.WriteAsync(
                            BuildAssetHeader(asset.Asset, asset.Data.Length, asset.Compressed.Length),
                            token)
                        .ConfigureAwait(false);
                    await stream.WriteAsync(asset.Compressed, token).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    public static async Task<StarOptProjectDocument> LoadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var maximumFileLength = HeaderLength + (long)MaximumPayloadLength
            + NonSequentialDocument.MaximumMeshAssetBytes
            + (long)NonSequentialDocument.MaximumMeshAssetCount * AssetHeaderLength;
        var bytes = await BoundedFile.ReadAllBytesAsync(
            path,
            maximumFileLength,
            "STAROPT project",
            cancellationToken).ConfigureAwait(false);
        if (bytes.Length < HeaderLength)
        {
            throw new InvalidDataException("The STAROPT project file length is invalid.");
        }
        return Deserialize(bytes);
    }

    public static bool HasMagic(ReadOnlySpan<byte> bytes)
    {
        return bytes.Length >= Magic.Length && bytes[..Magic.Length].SequenceEqual(Magic);
    }

    public static async Task<bool> HasMagicAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: Magic.Length,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var prefix = new byte[Magic.Length];
        var offset = 0;
        while (offset < prefix.Length)
        {
            var read = await stream.ReadAsync(prefix.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return HasMagic(prefix);
    }

    public static StarOptProjectDocument Deserialize(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var span = bytes.AsSpan();
        if (span.Length < HeaderLength || !HasMagic(span))
        {
            throw new InvalidDataException("The selected file is not a STAROPT project.");
        }

        var containerVersion = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(8, 2));
        if (containerVersion is < 1 or > ContainerVersion)
        {
            throw new InvalidDataException(
                $"STAROPT container version {containerVersion} is not supported by this application.");
        }

        var flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(10, 2));
        if (flags != BrotliCompressionFlag)
        {
            throw new InvalidDataException($"STAROPT compression flags 0x{flags:x4} are not supported.");
        }

        var uncompressedLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(12, 4));
        var compressedLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(16, 4));
        if (uncompressedLength <= 0 || uncompressedLength > MaximumPayloadLength ||
            compressedLength <= 0 || HeaderLength + compressedLength > bytes.Length
            || containerVersion == 1 && compressedLength != bytes.Length - HeaderLength)
        {
            throw new InvalidDataException("The STAROPT project payload length is invalid.");
        }

        var expectedHash = span.Slice(20, SHA256.HashSizeInBytes);
        var json = Decompress(bytes, HeaderLength, compressedLength, uncompressedLength);
        var actualHash = SHA256.HashData(json);
        if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
        {
            throw new InvalidDataException("The STAROPT project checksum does not match its contents.");
        }

        StarOptProjectSnapshot project;
        try
        {
            project = JsonSerializer.Deserialize<StarOptProjectSnapshot>(json, JsonOptions)
                ?? throw new InvalidDataException("The STAROPT project payload is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The STAROPT project payload is not valid JSON.", exception);
        }

        if (project.FormatVersion is < 1 or > ProjectFormatVersion)
        {
            throw new InvalidDataException(
                $"STAROPT project format version {project.FormatVersion} is not supported by this application.");
        }

        if (project.Configurations is null ||
            project.Configurations.Count == 0 ||
            project.Configurations.Count > MaximumConfigurationCount ||
            project.Configurations.Any(configuration => configuration is null) ||
            project.ActiveConfigurationIndex < 0 ||
            project.ActiveConfigurationIndex >= project.Configurations.Count)
        {
            throw new InvalidDataException("The STAROPT project configuration table is invalid.");
        }

        var configurations = project.Configurations
            .Select(Optic.FromSnapshot)
            .ToArray();
        if (project.FormatVersion < 89 && configurations.Any(c => c.ImportedTolerances.Count > 0
            || c.SurfaceGroup.Items.Any(s => s.ParaxialSolves is not null)))
            throw new InvalidDataException("Imported tolerances and their paraxial solves require STAROPT version 89.");
        if (project.FormatVersion < 88 && RequiresThermal88(project.OperandRows, project.OperandPickups))
            throw new InvalidDataException("Thermal multi-configuration operands require STAROPT version 88.");
        if (project.FormatVersion < 87 && RequiresFlatLands87(project.NonSequentialDocument))
            throw new InvalidDataException("Optical assemblies with flat lands require STAROPT project version 87.");
        if (project.FormatVersion < 86 && RequiresStepOptics86(project.NonSequentialDocument))
            throw new InvalidDataException("Optical STEP solids require STAROPT project version 86.");
        if (project.FormatVersion < 85 && RequiresPhotoluminescence85(project.NonSequentialDocument))
            throw new InvalidDataException("Photoluminescence and spectral recording require STAROPT project version 85.");
        if (project.FormatVersion < 84 && RequiresStepDisplay84(project.NonSequentialDocument))
            throw new InvalidDataException("STEP display parts require STAROPT project version 84.");
        if (project.FormatVersion < 83 && RequiresWavelengthShift83(project.NonSequentialDocument))
            throw new InvalidDataException("Bulk scatter modes, wavelength shifts or spectral coatings require STAROPT project version 83.");
        if (project.FormatVersion < 82 && RequiresRayFile82(project.NonSequentialDocument))
            throw new InvalidDataException("File sources require STAROPT project version 82.");
        if (project.FormatVersion < 81 && RequiresVoxel81(project.NonSequentialDocument))
            throw new InvalidDataException("Volume detectors or rotated cylindrical surfaces require STAROPT project version 81.");
        if (project.FormatVersion < 80 && RequiresFreeform80(project.NonSequentialDocument))
            throw new InvalidDataException("Freeform Z or source arrays require STAROPT project version 80.");
        if (project.FormatVersion < 79 && RequiresGradientPrism79(project.NonSequentialDocument))
            throw new InvalidDataException("Gradient prisms or coated gradient lenses require STAROPT project version 79.");
        if (project.FormatVersion < 78 && RequiresGradium78(project.NonSequentialDocument))
            throw new InvalidDataException("Axial GRADIUM transport requires STAROPT project version 78.");
        if (project.FormatVersion < 77 && RequiresGradientBoxOrFilm77(project.NonSequentialDocument))
            throw new InvalidDataException("Gradient boxes and layered NSC coatings require STAROPT project version 77.");
        if (project.FormatVersion < 76 && project.NonSequentialDocument?.OriginalDesign is not null)
            throw new InvalidDataException("Zemax original design archives require STAROPT project version 76.");
        if (project.FormatVersion < 75 && RequiresRadialGradient75(project.NonSequentialDocument))
            throw new InvalidDataException("Non-sequential radial GRIN transport requires STAROPT project version 75.");
        if (project.FormatVersion < 74 && RequiresCrystalTransport74(project.NonSequentialDocument))
            throw new InvalidDataException("Crystal splitting and assembly ideal coatings require STAROPT project version 74.");
        if (project.FormatVersion < 73 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is SweptObjectParameters) == true)
            throw new InvalidDataException("Swept objects require STAROPT project version 73.");
        if (project.FormatVersion < 72 && project.NonSequentialDocument?.TextConfigurations is not null)
            throw new InvalidDataException("Non-sequential text configurations require STAROPT project version 72.");
        if (project.FormatVersion < 71 && NonSequentialLambertianSettings.RequiresReflectiveGrating71(project.NonSequentialDocument))
            throw new InvalidDataException("Reflective grating face scattering requires STAROPT project version 71.");
        if (project.FormatVersion < 70 && project.NonSequentialDocument?.Objects.Any(o =>
                o.SurfaceBsdf?.MirrorScatterRays > 0 || o.Parameters.ImportanceSampling is not null || o.Parameters.ExportAsTriangles) == true)
            throw new InvalidDataException("Tabular mirror scattering and targeted scattering require STAROPT project version 70.");
        if (project.FormatVersion < 69 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters.AbgScattering is not null) == true)
            throw new InvalidDataException("Embedded ABg scattering profiles require STAROPT project version 69.");
        if (project.FormatVersion < 68 && LensArrayParameters.RequiresSharedLensMedium(project.NonSequentialDocument))
            throw new InvalidDataException("Shared lens media in ring arrays require STAROPT project version 68.");
        if (project.FormatVersion < 67 && project.Configurations.Any(OpticSnapshotValidator.HasParaxialWorkingAperture))
            throw new InvalidDataException("Paraxial working F-number aperture requires STAROPT project version 67.");
        if (project.FormatVersion < 66 && NonSequentialFieldBudget.RequiresPolarizedMirroring66(project.NonSequentialDocument))
            throw new InvalidDataException("Polarized noncoherent detector mirroring requires STAROPT project version 66.");
        if (project.FormatVersion < 65 && (project.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { Polar: not null }
            or SourceParameters { Physics.ZeroJonesDefaultsToY: true }) == true
            || NonSequentialLambertianSettings.RequiresPolarizedTransport65(project.NonSequentialDocument)))
            throw new InvalidDataException("Polar detectors, native zero Jones inputs or polarized Lambertian scattering require STAROPT project version 65.");
        if (project.FormatVersion < 64 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters.Slide is not null) == true)
            throw new InvalidDataException("Embedded slide transmission requires STAROPT project version 64.");
        if (project.FormatVersion < 63 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters.IdealCoatings?.RequiresPolarizedTracing == true) == true)
            throw new InvalidDataException("Polarization-dependent non-sequential ideal coatings require STAROPT project version 63.");
        if (project.FormatVersion < 62 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters.MirrorSubstrate is not null) == true)
            throw new InvalidDataException("Complex non-sequential mirror substrates require STAROPT project version 62.");
        if (project.FormatVersion < 62 && project.NonSequentialDocument?.TraceSettings.ApplyBulkAbsorption == false)
            throw new InvalidDataException("Independent non-sequential bulk absorption switches require STAROPT project version 62.");
        if (project.FormatVersion < 62 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is SourceParameters { Physics.PositiveTimePhaseConvention: true }) == true)
            throw new InvalidDataException("Positive-time source phase conventions require STAROPT project version 62.");
        if (project.FormatVersion < 61 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is LensArrayParameters { Ring: not null }) == true)
            throw new InvalidDataException("Ring array placements require STAROPT project version 61.");
        if (project.FormatVersion < 60 && project.NonSequentialDocument?.Objects.Any(o => o.DrawLocalAxes) == true)
            throw new InvalidDataException("Object local-axis display requires STAROPT project version 60.");
        if (project.FormatVersion < 59 && project.NonSequentialDocument?.MaterialSnapshots.Count > 0)
            throw new InvalidDataException("Frozen non-sequential material bindings require STAROPT project version 59.");
        if (project.FormatVersion < 59 && NonSequentialRuledGrating.HasIncidentEfficiencies(project.NonSequentialDocument))
            throw new InvalidDataException("Incident-power diffraction efficiencies require STAROPT project version 59.");
        if (project.FormatVersion < 59 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { UsePixelInterpolation: true }) == true)
            throw new InvalidDataException("Detector pixel interpolation requires STAROPT project version 59.");
        if (project.FormatVersion < 58 && BooleanSolidParameters.RequiresAnalyticArray58(project.NonSequentialDocument))
            throw new InvalidDataException("Analytic CAD reconstruction and Boolean array templates require STAROPT project version 58.");
        if (project.FormatVersion < 57 && NonSequentialLambertianSettings.RequiresSurfaceTransport57(project.NonSequentialDocument))
            throw new InvalidDataException("Executable physical-face Lambertian scattering requires STAROPT project version 57.");
        if (project.FormatVersion < 56 && BooleanSolidParameters.RequiresSurfaceTransport56(project.NonSequentialDocument))
            throw new InvalidDataException("Inherited Boolean surface optics and reflective gratings require STAROPT project version 56.");
        if (project.FormatVersion < 55 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is RectangularLensletArrayParameters) == true)
            throw new InvalidDataException("Rectangular conic lenslet arrays require STAROPT project version 55.");
        if (project.FormatVersion < 54 && configurations.Any(optic => optic.MeritAnalysisContext?.GeometricImage?.TraceSettings is not null))
            throw new InvalidDataException("Saved geometric-image physical settings require STAROPT project version 54.");
        if (project.FormatVersion < 48 && configurations.Any(RequiresMeritApi48))
            throw new InvalidDataException("Extended native merit features require STAROPT project version 48.");
        if (project.FormatVersion < 47 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { Mirroring: not NonSequentialDetectorMirroring.None }) == true)
            throw new InvalidDataException("Detector mirroring requires STAROPT project version 47.");
        if (project.FormatVersion < 53 && RequiresNscSurface53(project.NonSequentialDocument))
            throw new InvalidDataException("Cylindrical sheets and tube-source emission require STAROPT project version 53.");
        if (project.FormatVersion < 52 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is StandardLensParameters l && (l.InnerRadiusMillimeters > 0 || l.Behavior != NonSequentialSurfaceBehavior.Refractive || l.MaterialSourceId.HasValue)) == true)
            throw new InvalidDataException("Annular or non-refractive lenses require STAROPT project version 52.");
        if (project.FormatVersion < 51 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is BooleanSolidParameters) == true)
            throw new InvalidDataException("Boolean solids require STAROPT project version 51.");
        if (project.FormatVersion < 50 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is MemsMirrorParameters or LensArrayParameters) == true)
            throw new InvalidDataException("MEMS and lens arrays require STAROPT project version 50.");
        if (project.FormatVersion < 49 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters.Grating is not null
            || o.Parameters.BulkScatter is not null || o.Parameters.LambertianSettings is not null || o.Parameters is not MeshObjectParameters && o.Parameters.IdealCoatings is not null) == true)
            throw new InvalidDataException("NSC diffraction, bulk scattering and lens coatings require STAROPT project version 49.");
        if (project.FormatVersion < 46 && configurations.Any(optic => optic.MeritAnalysisContext?.ZplMacros is not null))
            throw new InvalidDataException("Saved ZPL macros require STAROPT project version 46.");
        if (project.FormatVersion < 45 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is DetectorRectangleParameters { PsfWavelengthNumber: > 0 }) == true)
            throw new InvalidDataException("Scalar Huygens PSF detectors require STAROPT project version 45.");
        if (project.FormatVersion < 44 && configurations.Any(optic => optic.MeritAnalysisContext?.PhysicalOptics is not null))
            throw new InvalidDataException("Physical-optics settings require STAROPT project version 44.");
        if (project.FormatVersion < 43 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is StandardLensParameters { BackMechanicalRadius: not null }) == true)
            throw new InvalidDataException("Independent lens mechanical radii require STAROPT project version 43.");
        if (project.FormatVersion < 42 && project.NonSequentialDocument?.Objects.Any(o =>
            o.Parameters is SourceParameters { Physics.CoherenceLengthMillimeters: > 0 }) == true)
            throw new InvalidDataException("Source coherence lengths require STAROPT project version 42.");
        if (project.FormatVersion < 41 && RequiresNscGaussianOrRayCounts(project.NonSequentialDocument))
            throw new InvalidDataException("NSC Gaussian scattering and explicit ray-source counts require STAROPT project version 41.");
        if (project.FormatVersion < 40 && configurations.Any(optic => optic.MeritAnalysisContext is not null))
            throw new InvalidDataException("Saved merit analysis inputs require STAROPT project version 40.");
        if (project.FormatVersion < 39 && project.NonSequentialDocument?.Objects.Any(o => o.Parameters is SourceFilamentParameters) == true)
            throw new InvalidDataException("Filament sources require STAROPT project version 39.");
        if (project.FormatVersion < 38 && RequiresExtendedSystemRows(project.OperandRows))
            throw new InvalidDataException("Extended configuration system rows require STAROPT project version 38.");
        if (project.FormatVersion < 37 && RequiresNscFaceCoatings(project.NonSequentialDocument))
            throw new InvalidDataException("NSC face coatings and disabled surface scattering require STAROPT project version 37.");
        if (project.FormatVersion < 36 && RequiresNscEmissionFormat(configurations, project.NonSequentialDocument))
            throw new InvalidDataException("NSC emission distributions, detector angle ranges, and reverse port conventions require STAROPT project version 36.");
        if (project.FormatVersion < 35 && RequiresMixedGroupFormat(configurations, project.NonSequentialDocument))
            throw new InvalidDataException("Mixed object groups require STAROPT project version 35.");
        if (project.FormatVersion < 34 && RequiresNscSourceExtensions(project.NonSequentialDocument))
            throw new InvalidDataException("The saved non-sequential geometry, source, pose, or trace settings require STAROPT project version 34.");
        if (project.FormatVersion < 33 && project.NonSequentialDocument?.ZemaxSource is not null)
            throw new InvalidDataException("Embedded NSC source requires STAROPT project version 33.");
        if (project.FormatVersion < 32 && project.OperandRows?.Any(row => row.IsSystemParameter) == true)
            throw new InvalidDataException("Field and wavelength configuration rows require STAROPT project version 32.");
        if (project.FormatVersion < 31 && project.OperandRows?.Any(row => row.Kind == MultiConfigurationOperandKind.Material) == true)
            throw new InvalidDataException("Material configuration rows require STAROPT project version 31.");
        if (project.FormatVersion < 30 && RequiresCoordinateReturns(configurations))
            throw new InvalidDataException("Coordinate frame returns require STAROPT project version 30.");
        if (project.FormatVersion < 29 && project.Configurations.Any(OpticSnapshotValidator.HasDynamicVariables))
            throw new InvalidDataException("Model glasses and dynamic coordinate dependencies require STAROPT project version 29.");
        if (project.FormatVersion < 27 && RequiresAdditionalSurfaceVariables(configurations, includeBoundaryFlags: false))
            throw new InvalidDataException("Additional surface variables and coordinate dependencies require STAROPT project version 27.");
        if (project.FormatVersion < 25 && configurations.Any(optic => optic.LensLengthUnit != Domain.LensLengthUnit.Millimeter))
            throw new InvalidDataException("Prescription units require STAROPT project version 25.");
        if (project.FormatVersion < 24 && RequiresExtendedVariables(new(configurations, project.ActiveConfigurationIndex,
            project.BrokenLinks, OperandRows: project.OperandRows)))
            throw new InvalidDataException("Extended variable bindings and import diagnostics require STAROPT project version 24.");
        if (project.FormatVersion < 23 && (configurations.Any(optic => optic.SurfaceGroup.Items.Any(surface => surface.ShapeVariables.Count > 0))
            || project.BrokenLinks?.Any(link => Services.SurfaceShapeParameters.IsShapeProperty(link.Property)) == true))
            throw new InvalidDataException("Surface shape variables require STAROPT project version 23.");
        ValidateBrokenLinks(project.BrokenLinks, configurations);
        if (project.FormatVersion < 5 && project.OperandRows is { Count: > 0 })
            throw new InvalidDataException("Multi-configuration operand rows require STAROPT project version 5.");
        ValidateOperandRows(project.OperandRows, configurations);
        if (project.FormatVersion < 6 && project.OperandVariables is { Count: > 0 })
            throw new InvalidDataException("Multi-configuration cell variables require STAROPT project version 6.");
        ValidateOperandVariables(project.OperandVariables, project.OperandRows, configurations);
        if (project.FormatVersion < 7 && project.OperandPickups is { Count: > 0 })
            throw new InvalidDataException("Multi-configuration pickups require STAROPT project version 7.");
        ValidateOperandPickups(project.OperandPickups, project.OperandVariables, project.OperandRows, configurations, project.BrokenLinks);
        var nonSequentialDocument = project.NonSequentialDocument
            ?? CreateDefaultNonSequentialDocument(configurations[project.ActiveConfigurationIndex]);
        if (project.FormatVersion < 29 && (nonSequentialDocument.Organization.Folders.Count > 0 || nonSequentialDocument.Organization.SelectionSets.Count > 0))
            throw new InvalidDataException("Scene folders and selection sets require STAROPT project version 29.");
        if (project.FormatVersion < 28 && RequiresNonSequentialSampling(nonSequentialDocument))
            throw new InvalidDataException("Waveplate reflection selection and Sobol source sampling require STAROPT project version 28.");
        if (project.FormatVersion < 26 && RequiresNonSequentialColor(nonSequentialDocument))
            throw new InvalidDataException("NSC waveplates, explicit source spectra, null objects and color analyzers require STAROPT project version 26.");
        if (project.FormatVersion < 8 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf is not null))
            throw new InvalidDataException("Surface BSDF models require STAROPT project version 8.");
        if (project.FormatVersion < 9 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.Kind == NonSequentialBsdfKind.Measured))
            throw new InvalidDataException("Measured BSDF models require STAROPT project version 9.");
        if (project.FormatVersion < 10 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.FixedAxisProtocol))
            throw new InvalidDataException("Commercial/fixed-axis BSDF models require STAROPT project version 10.");
        if (project.FormatVersion < 12 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.EnhancedProtocol))
            throw new InvalidDataException("Enhanced/calibrated XYZ BSDF requires STAROPT project version 12.");
        if (project.FormatVersion < 13 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpeosThetaProtocol))
            throw new InvalidDataException("Theta-linear Speos BSDF requires STAROPT project version 13.");
        if (project.FormatVersion < 14 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpeosRuntimeWhiteProtocol))
            throw new InvalidDataException("Runtime White BSDF requires STAROPT project version 14.");
        if (project.FormatVersion < 15 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.GamutXyzProtocol))
            throw new InvalidDataException("Gamut-constrained XYZ BSDF requires STAROPT project version 15.");
        if (project.FormatVersion < 16 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.PositiveXyzProtocol))
            throw new InvalidDataException("Positive XYZ colour transfer requires STAROPT project version 16.");
        if (project.FormatVersion < 17 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.PolarSupportProtocol))
            throw new InvalidDataException("Measured polar support requires STAROPT project version 17.");
        if (project.FormatVersion < 20 && nonSequentialDocument.Objects.Any(o => o.Parameters is OpticalAssemblyParameters or DetectorRectangleParameters { IncidentSurface: not null }))
            throw new InvalidDataException("Optical assemblies require project version 20.");
        if (project.FormatVersion < 21 && nonSequentialDocument.Objects.Any(o => o.Parameters is OpticalAssemblyParameters { HasExtendedSurfaces: true }))
            throw new InvalidDataException("Aspheric/per-surface optical frames require project version 21.");
        if (project.FormatVersion < 22 && RequiresNonSequentialPhysics(nonSequentialDocument))
            throw new InvalidDataException("NSC polarization/coherent data require project version 22.");
        if (project.FormatVersion < 18 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.LogInterpolationProtocol))
            throw new InvalidDataException("Logarithmic measured BSDF requires STAROPT project version 18.");
        if (project.FormatVersion < 19 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.AbsoluteRbfXyzProtocol))
            throw new InvalidDataException("Absolute XYZ RBF transfer requires STAROPT project version 19.");
        if (project.FormatVersion < 11 && nonSequentialDocument.Objects.Any(o => o.SurfaceBsdf?.MeasuredData?.ComputationProtocol == Scattering.MeasuredBsdfData.SpecularProtocol))
            throw new InvalidDataException("Projected/specular-centred BSDF requires STAROPT project version 11.");
        if (containerVersion == 1 && nonSequentialDocument.MeshAssets.Count > 0)
        {
            throw new InvalidDataException("STAROPT container version 1 cannot contain embedded mesh assets.");
        }
        if (containerVersion == 2)
        {
            AttachMeshAssets(bytes, HeaderLength + compressedLength, nonSequentialDocument);
        }
        nonSequentialDocument.Validate();
        return new StarOptProjectDocument(
            configurations,
            project.ActiveConfigurationIndex,
            project.BrokenLinks,
            nonSequentialDocument, project.OperandRows, project.OperandVariables, project.OperandPickups);
    }

    private static bool RequiresExtendedSystemRows(IReadOnlyList<MultiConfigurationOperand>? rows) =>
        rows?.Any(row => (int)row.Kind >= (int)MultiConfigurationOperandKind.VignetteDecenterX) == true;

    private static bool RequiresMaterialRowsOrZeroSemiDiameters(StarOptProjectDocument document) =>
        document.OperandRows?.Any(row => row.Kind == MultiConfigurationOperandKind.Material) == true
        || document.Configurations.Any(optic => optic.SurfaceGroup.Items.Any(surface => surface.SemiDiameter == 0));

    private static bool RequiresCoordinateReturns(IReadOnlyList<Optic> configurations) => configurations.Any(optic =>
        optic.SurfaceGroup.Items.Any(surface => surface.Placement?.Break?.Return is not null));

    private static bool RequiresAdditionalSurfaceVariables(IReadOnlyList<Optic> configurations, bool includeBoundaryFlags = true) => configurations.Any(optic =>
        optic.SurfaceGroup.Items.Any(surface => surface.Placement is not null || surface.ShapeVariables.Any(Services.SurfaceShapeParameters.IsAdditionalVariableName)
            || includeBoundaryFlags && (surface.Number == 0 && surface.ThicknessVariable || surface.Number == optic.SurfaceGroup.Items.Count - 1 && surface.RadiusVariable)));

    private static bool RequiresExtendedVariables(StarOptProjectDocument document) =>
        document.Configurations.Any(optic => optic.ImportVariableWarnings.Count > 0 || optic.SurfaceGroup.Items.Any(surface => surface.BlockedVariableProperties.Count > 0))
        || document.OperandRows?.Any(row => row.Kind is MultiConfigurationOperandKind.ShapeCoefficient or MultiConfigurationOperandKind.GradientIndexCoefficient) == true
        || document.BrokenLinks?.Any(link => Services.GradientIndexParameters.IsGradientProperty(link.Property)) == true;

    private static bool RequiresMeritApi48(Optic optic) => ExtendedMeritFeatures.RequiresFormat48(optic);

    private static bool RequiresNscEmissionFormat(IReadOnlyList<Optic> optics, NonSequentialDocument? document) =>
        document?.TraceSettings.UseUnpolarizedFresnel == false ||
        document?.Objects.Any(o => o.Parameters is TorusSurfaceParameters { Solid: true } or CylinderParameters { EndPlanes: not null } or SourceDiodeParameters or SourcePointParameters { Photometry: not null }
            or DetectorRectangleParameters { AngularXMinDegrees: not -90 } or DetectorRectangleParameters { AngularXMaxDegrees: not 90 }
            or DetectorRectangleParameters { AngularYMinDegrees: not -90 } or DetectorRectangleParameters { AngularYMaxDegrees: not 90 }) == true ||
        optics.Any(o => o.SurfaceGroup.Items.Any(s => s.Geometry is Geometries.NonSequentialGroupGeometry { ReverseRays: true }));

    private static bool RequiresMixedGroupFormat(IReadOnlyList<Optic> optics, NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is TorusSurfaceParameters or ConicSurfaceParameters { FarRim: true } || o.Parameters is StandardLensParameters lens
            && (lens.FrontClearRadius.HasValue || lens.BackClearRadius.HasValue || lens.Toroid != null || lens.Fresnel != null)) == true || optics.Any(o => o.SurfaceGroup.Items.Any(s =>
        s.MaterialAfter is Materials.GradientIndexMaterial { Profile: Materials.GradiumProfile } || s.Geometry is Geometries.NonSequentialGroupGeometry or Geometries.PolygonGroupGeometry { VolumeMaterials.Count: > 1 }));

    private static bool RequiresNscSourceExtensions(NonSequentialDocument? document) =>
        document?.TraceSettings.MaximumIntersectionsPerRay is not null || document?.ZemaxSource?.AssetContents.Count > 0 || document?.Objects.Any(o => o.LocalCoordinateSystem.IntrinsicXyz || o.DisplayOpacity.HasValue || o.Parameters is ConicSurfaceParameters or ConeShellParameters || o.Parameters is SourceRadialParameters r
            && (r.CubicAngularProfile || r.XHalfWidth != 0 || r.YHalfWidth != 0)) == true;

    private static bool RequiresNonSequentialSampling(NonSequentialDocument? document) => document?.Objects.Any(o =>
        o.Parameters.Waveplate is { TraceReflections: false } || o.Parameters is SourceParameters { Physics.UseSobolSampling: true }) == true;

    private static bool RequiresNonSequentialColor(NonSequentialDocument? document) => document?.Objects.Any(o =>
        o.Parameters.Waveplate is not null || o.Parameters is NullObjectParameters
            or SourceParameters { Physics.Spectrum: not null } or DetectorRectangleParameters { RecordColor: true }
            or DetectorRectangleParameters { PolarizationComponent: not 0 }
            or DetectorRectangleParameters { AngularXMinDegrees: not -90 } or DetectorRectangleParameters { AngularXMaxDegrees: not 90 }
            or DetectorRectangleParameters { AngularYMinDegrees: not -90 } or DetectorRectangleParameters { AngularYMaxDegrees: not 90 }) == true;

    private static bool RequiresNonSequentialPhysics(NonSequentialDocument? document) => document is not null &&
        (document.TraceSettings.UsePolarization || document.TraceSettings.CoherentDetection
        || document.Objects.Any(o => o.Parameters is SourceParameters { Physics: not null } or SourceParameters { WavelengthNumber: 0 } or DetectorRectangleParameters { NormalizeCoherentPower: true }));

    private static bool RequiresNscSurface53(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is CylindricalSurfaceParameters or SourceVolumeCylinderParameters { SurfaceOnly: true } or SourceVolumeCylinderParameters { FrontOrigin: true }) == true;

    private static bool RequiresNscGaussianOrRayCounts(NonSequentialDocument? document) => document?.Objects.Any(o =>
        o.Parameters.GaussianScattering is not null || o.Parameters is SourceParameters { AnalysisRayCount: > 1_000_000 }
        or SourceRayParameters { LayoutRayCount: not 1 }
        or SourceRayParameters { AnalysisRayCount: not 1 }) == true;

    private static bool RequiresNscFaceCoatings(NonSequentialDocument? document) => document is not null
        && (!document.TraceSettings.TraceSurfaceScattering
            || document.Objects.Any(o => o.Parameters is MeshObjectParameters { IdealCoatings: not null }));

    private static byte[] BuildHeader(ReadOnlySpan<byte> json, int compressedLength, ushort containerVersion)
    {
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), containerVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10, 2), BrotliCompressionFlag);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12, 4), json.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16, 4), compressedLength);
        SHA256.HashData(json).CopyTo(header, 20);
        return header;
    }

    private static byte[] BuildAssetHeader(
        NonSequentialMeshAsset asset,
        int uncompressedLength,
        int compressedLength)
    {
        var header = new byte[AssetHeaderLength];
        if (!asset.Id.TryWriteBytes(header.AsSpan(0, 16)))
        {
            throw new InvalidOperationException("Unable to encode the mesh asset id.");
        }
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16, 8), uncompressedLength);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(24, 8), compressedLength);
        Convert.FromHexString(asset.Sha256).CopyTo(header, 32);
        return header;
    }

    private static void AttachMeshAssets(
        byte[] bytes,
        int startOffset,
        NonSequentialDocument document)
    {
        var span = bytes.AsSpan();
        var offset = startOffset;
        long totalUncompressed = 0;
        var seen = new HashSet<Guid>();
        while (offset < bytes.Length)
        {
            if (span.Length - offset < AssetHeaderLength)
            {
                throw new InvalidDataException("The STAROPT mesh asset table is truncated.");
            }
            var id = new Guid(span.Slice(offset, 16));
            var uncompressedLength = BinaryPrimitives.ReadInt64LittleEndian(span.Slice(offset + 16, 8));
            var compressedLength = BinaryPrimitives.ReadInt64LittleEndian(span.Slice(offset + 24, 8));
            var expectedHash = span.Slice(offset + 32, SHA256.HashSizeInBytes);
            offset += AssetHeaderLength;
            if (id == Guid.Empty || !seen.Add(id)
                || uncompressedLength <= 0 || compressedLength <= 0
                || uncompressedLength > NonSequentialDocument.MaximumMeshAssetBytes
                || compressedLength > NonSequentialDocument.MaximumMeshAssetBytes
                || compressedLength > span.Length - offset)
            {
                throw new InvalidDataException("The STAROPT mesh asset header is invalid.");
            }
            totalUncompressed = checked(totalUncompressed + uncompressedLength);
            if (totalUncompressed > NonSequentialDocument.MaximumMeshAssetBytes)
            {
                throw new InvalidDataException("The STAROPT mesh assets expand beyond the 512 MiB limit.");
            }

            var data = Decompress(
                bytes,
                offset,
                checked((int)compressedLength),
                checked((int)uncompressedLength));
            var actualHash = SHA256.HashData(data);
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
            {
                throw new InvalidDataException($"The STAROPT mesh asset '{id}' checksum does not match its contents.");
            }
            document.AttachMeshAssetData(id, data);
            offset += checked((int)compressedLength);
        }

        if (seen.Count != document.MeshAssets.Count
            || document.MeshAssets.Any(asset => !seen.Contains(asset.Id)))
        {
            throw new InvalidDataException("The STAROPT mesh asset manifest and binary asset table do not match.");
        }
    }

    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var compressed = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressed.Write(data);
        }

        return output.ToArray();
    }

    private static byte[] Decompress(
        byte[] data,
        int offset,
        int length,
        int expectedLength)
    {
        try
        {
            using var source = new MemoryStream(
                data,
                offset,
                length,
                writable: false,
                publiclyVisible: false);
            using var compressed = new BrotliStream(source, CompressionMode.Decompress);
            var output = new byte[expectedLength];
            var outputOffset = 0;
            while (outputOffset < output.Length)
            {
                var read = compressed.Read(output, outputOffset, output.Length - outputOffset);
                if (read == 0)
                {
                    throw new InvalidDataException("The STAROPT project payload is truncated.");
                }

                outputOffset += read;
            }

            if (compressed.ReadByte() >= 0)
            {
                throw new InvalidDataException("The STAROPT project expands beyond its declared payload length.");
            }

            return output;
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException("The STAROPT project compressed payload is invalid.", exception);
        }
    }

    private static void ValidateDocument(StarOptProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document.Configurations);
        if (document.Configurations.Count == 0)
        {
            throw new ArgumentException("A STAROPT project must contain at least one configuration.", nameof(document));
        }

        if (document.Configurations.Count > MaximumConfigurationCount)
        {
            throw new ArgumentException(
                $"A STAROPT project cannot contain more than {MaximumConfigurationCount} configurations.",
                nameof(document));
        }

        if (document.Configurations.Any(configuration => configuration is null))
        {
            throw new ArgumentException("A STAROPT project cannot contain a null configuration.", nameof(document));
        }

        if (document.ActiveConfigurationIndex < 0 ||
            document.ActiveConfigurationIndex >= document.Configurations.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(document),
                "The active configuration index is outside the configuration table.");
        }

        ValidateBrokenLinks(document.BrokenLinks, document.Configurations);
        ValidateOperandRows(document.OperandRows, document.Configurations);
        ValidateOperandVariables(document.OperandVariables, document.OperandRows, document.Configurations);
        ValidateOperandPickups(document.OperandPickups, document.OperandVariables, document.OperandRows, document.Configurations, document.BrokenLinks);
        document.NonSequentialDocument?.Validate();
    }

    public static NonSequentialDocument CreateDefaultNonSequentialDocument(Optic optic)
    {
        ArgumentNullException.ThrowIfNull(optic);
        var wavelengths = optic.Wavelengths.Select(wavelength => new NonSequentialWavelength(
            wavelength.Label,
            wavelength.Nanometers,
            wavelength.Weight,
            wavelength.IsPrimary));
        return NonSequentialDocument.CreateDefault($"{optic.Name} 非序列场景", wavelengths);
    }

    private static void ValidateBrokenLinks(
        IReadOnlyList<MultiConfigurationLinkOverride>? links,
        IReadOnlyList<Optic> configurations)
    {
        if (links is null)
        {
            return;
        }

        foreach (var link in links)
        {
            if (link.ConfigurationIndex <= 0 || link.ConfigurationIndex >= configurations.Count
                || string.IsNullOrWhiteSpace(link.Property)
                || (link.Property.Trim().ToLowerInvariant() is not ("radius" or "thickness" or "conic" or "material" or "semidiameter")
                    && !Services.SurfaceShapeParameters.IsShapeProperty(link.Property) && !Services.GradientIndexParameters.IsGradientProperty(link.Property) && !Services.ModelGlassParameters.IsProperty(link.Property))
                || configurations[0].SurfaceGroup.Items.All(
                    surface => surface.Number != link.SurfaceNumber)
                || configurations[link.ConfigurationIndex].SurfaceGroup.Items.All(
                    surface => surface.Number != link.SurfaceNumber))
            {
                throw new InvalidDataException("The STAROPT multi-configuration link table is invalid.");
            }
        }
    }

    private static void ValidateOperandRows(IReadOnlyList<MultiConfigurationOperand>? rows, IReadOnlyList<Optic> configurations)
    {
        try { MultiConfigurationOperand.ValidateRows(rows, configurations); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("The STAROPT multi-configuration operand table is invalid.", exception); }
    }

    private static void ValidateOperandVariables(IReadOnlyList<MultiConfigurationVariable>? variables,
        IReadOnlyList<MultiConfigurationOperand>? rows, IReadOnlyList<Optic> configurations)
    {
        try { MultiConfigurationVariable.Validate(variables, rows ?? [], configurations); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("The STAROPT multi-configuration variable table is invalid.", exception); }
    }

    private static void ValidateOperandPickups(IReadOnlyList<MultiConfigurationPickup>? pickups,
        IReadOnlyList<MultiConfigurationVariable>? variables, IReadOnlyList<MultiConfigurationOperand>? rows,
        IReadOnlyList<Optic> configurations, IReadOnlyList<MultiConfigurationLinkOverride>? links)
    {
        if (pickups is not { Count: > 0 }) return;
        try { _ = new MultiConfiguration(configurations, links, rows, variables, pickups); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or ArithmeticException)
        { throw new InvalidDataException("The STAROPT multi-configuration pickup table is invalid.", exception); }
    }

    private sealed record StarOptProjectSnapshot(
        int FormatVersion,
        string Application,
        int ActiveConfigurationIndex,
        List<OpticSnapshot> Configurations,
        List<MultiConfigurationLinkOverride>? BrokenLinks = null,
        NonSequentialDocument? NonSequentialDocument = null,
        List<MultiConfigurationOperand>? OperandRows = null,
        List<MultiConfigurationVariable>? OperandVariables = null,
        List<MultiConfigurationPickup>? OperandPickups = null);
}
