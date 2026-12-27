using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Serialization;

internal static class OpticSnapshotMigration
{
    public static OpticSnapshot Upgrade(OpticSnapshot snapshot)
    {
        if (snapshot.SchemaVersion < 18 && (snapshot.ImportedTolerances is { Count: > 0 }
            || snapshot.Surfaces?.Any(s => s?.ParaxialSolves is not null) == true))
            throw new InvalidDataException("Imported tolerances and their paraxial solves require snapshot schema 18.");
        if (snapshot.SchemaVersion < 17 && OpticSnapshotValidator.HasParaxialWorkingAperture(snapshot))
            throw new InvalidDataException("Paraxial working F-number aperture requires snapshot schema 17.");
        if (snapshot.SchemaVersion < 16 && snapshot.MeritAnalysisContext?.GeometricImage?.TraceSettings is not null)
            throw new InvalidDataException("Geometric-image physical settings require snapshot schema 16.");
        if (snapshot.SchemaVersion < 15 && ExtendedMeritFeatures.RequiresSchema15(snapshot))
            throw new InvalidDataException("Extended native merit features require snapshot schema 15.");
        if (snapshot.SchemaVersion < 15 && snapshot.MeritAnalysisContext?.RequiresExtendedZplLanguage == true)
            throw new InvalidDataException("Extended ZPL language requires snapshot schema 15.");
        if (snapshot.SchemaVersion < 14 && snapshot.MeritAnalysisContext?.ZplMacros is not null)
            throw new InvalidDataException("Saved ZPL macros require snapshot schema 14.");
        if (snapshot.SchemaVersion < 13 && snapshot.MeritAnalysisContext?.PhysicalOptics is not null)
            throw new InvalidDataException("Physical-optics settings require snapshot schema 13.");
        if (snapshot.SchemaVersion < 12 && snapshot.MeritAnalysisContext is not null)
            throw new InvalidDataException("Saved merit analysis inputs require snapshot schema 12.");
        if (snapshot.SchemaVersion < 11 && snapshot.Surfaces?.Any(s => s?.Placement?.Break?.Return is not null) == true)
            throw new InvalidDataException("Coordinate frame returns require snapshot schema 11.");
        if (snapshot.SchemaVersion < 11 && OpticSnapshotValidator.HasDynamicVariables(snapshot))
            throw new InvalidDataException("Dynamic coordinate solves and model glasses cannot be carried in a legacy snapshot.");
        if (snapshot.SchemaVersion is < OpticSnapshotValidator.MinimumSupportedSchemaVersion
            or > OpticSnapshotValidator.CurrentSchemaVersion)
        {
            return snapshot;
        }

        var migrateLegacySchema = snapshot.SchemaVersion < 11;
        var surfaces = migrateLegacySchema
            ? snapshot.Surfaces?.Select((surface, index) =>
            {
                if (surface is null)
                {
                    return null!;
                }

                var migrated = surface;
                if (!double.IsFinite(migrated.SemiDiameter) || migrated.SemiDiameter < 0)
                {
                    migrated = migrated with { SemiDiameter = 10 };
                }

                if (index == 0
                    && migrated.CoordinateSystem is { } coordinate
                    && double.IsNegativeInfinity(coordinate.OriginZ))
                {
                    migrated = migrated with
                    {
                        CoordinateSystem = coordinate with { OriginZ = 0 }
                    };
                }

                return SurfaceSnapshotCompatibility.NormalizeLegacyFromComponents(migrated);
            }).ToList()
            : snapshot.Surfaces;

        var surfaceNumbers = surfaces?
            .Where(surface => surface is not null)
            .Select(surface => surface.Number)
            .ToHashSet() ?? new HashSet<int>();
        var fieldCount = snapshot.Fields?.Count ?? 0;
        var wavelengthCount = snapshot.Wavelengths?.Count ?? 0;
        var radiusPickups = migrateLegacySchema
            ? snapshot.RadiusPickups?
                .Where(pickup =>
                    pickup is not null
                    && surfaceNumbers.Contains(pickup.SourceSurface)
                    && surfaceNumbers.Contains(pickup.TargetSurface))
                .ToList()
            : snapshot.RadiusPickups;
        var thicknessPickups = FilterPickups(snapshot.ThicknessPickups, surfaceNumbers, migrateLegacySchema);
        var semiDiameterPickups = FilterPickups(snapshot.SemiDiameterPickups, surfaceNumbers, migrateLegacySchema);
        var meritOperands = NormalizeMeritOperands(
            snapshot.MeritOperands,
            surfaceNumbers,
            fieldCount,
            wavelengthCount,
            migrateLegacySchema);

        return snapshot with
        {
            SchemaVersion = OpticSnapshotValidator.CurrentSchemaVersion,
            Surfaces = surfaces!,
            RadiusPickups = radiusPickups,
            ThicknessPickups = thicknessPickups,
            SemiDiameterPickups = semiDiameterPickups,
            MeritOperands = meritOperands
        };
    }

    private static List<SurfaceValuePickupSnapshot>? FilterPickups(
        List<SurfaceValuePickupSnapshot>? pickups,
        IReadOnlySet<int> surfaceNumbers,
        bool migrateLegacySchema) =>
        !migrateLegacySchema
            ? pickups
            : pickups?
                .Where(pickup =>
                    pickup is not null
                    && surfaceNumbers.Contains(pickup.SourceSurface)
                    && surfaceNumbers.Contains(pickup.TargetSurface))
                .ToList();

    private static List<MeritOperandSnapshot>? NormalizeMeritOperands(
        List<MeritOperandSnapshot>? operands,
        IReadOnlySet<int> surfaceNumbers,
        int fieldCount,
        int wavelengthCount,
        bool migrateLegacySchema)
    {
        if (operands is null)
        {
            return null;
        }

        var normalized = new List<MeritOperandSnapshot>(operands.Count);
        foreach (var operand in operands)
        {
            if (operand is null)
            {
                continue;
            }

            var migrated = ShouldPreserveAsLegacyZemaxCompatibility(operand, migrateLegacySchema)
                ? operand with { CompatibilityOnly = true }
                : operand;

            if (migrateLegacySchema
                && !IsLegacyMeritOperandValid(migrated, surfaceNumbers, fieldCount, wavelengthCount))
            {
                continue;
            }

            normalized.Add(migrated);
        }

        return normalized;
    }

    private static bool ShouldPreserveAsLegacyZemaxCompatibility(
        MeritOperandSnapshot operand,
        bool migrateLegacySchema)
    {
        if (operand.CompatibilityOnly || operand.Enabled)
        {
            return false;
        }

        var code = (operand.Type ?? string.Empty).Trim().ToUpperInvariant();
        if (!ZemaxOperandRegistry.TryGet(code, out _))
        {
            return false;
        }

        if (MeritFunctionCatalog.HasOpaqueZemaxParameters(code))
        {
            return true;
        }

        return migrateLegacySchema || IsLegacyZemaxReadOnlyComment(operand.Comment);
    }

    private static bool IsLegacyZemaxReadOnlyComment(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            return false;
        }

        return comment.StartsWith("Zemax 只读记录", StringComparison.Ordinal)
            || comment.StartsWith("Zemax read-only record", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLegacyMeritOperandValid(
        MeritOperandSnapshot operand,
        IReadOnlySet<int> surfaceNumbers,
        int fieldCount,
        int wavelengthCount)
    {
        if (operand.CompatibilityOnly || MeritFunctionCatalog.HasOpaqueZemaxParameters(operand.Type))
        {
            return true;
        }

        return operand.Surface >= 0
            && (operand.Surface == 0 || surfaceNumbers.Contains(operand.Surface))
            && operand.Field >= 0
            && operand.Field <= fieldCount
            && operand.Wavelength >= 0
            && operand.Wavelength <= wavelengthCount
            && (operand.Type is not ("RADI" or "THIC")
                || surfaceNumbers.Contains(operand.Surface));
    }
}
