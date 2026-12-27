using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

namespace OpticalSystemDesign.Core.Serialization;

public static partial class ComponentSnapshotFactory
{
    private static readonly JsonSerializerOptions GlassMetadataOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private static readonly JsonSerializerOptions ThermalDataOptions = new() { RespectRequiredConstructorParameters = true };

    private static ComponentSnapshot FromCatalogGlass(CatalogGlassMaterial glass)
    {
        if (glass.PropagationModel is not HomogeneousPropagationModel)
        {
            throw new NotSupportedException("Catalog glass snapshots require a homogeneous propagation model.");
        }

        // Store the resolved dispersion, not a catalog lookup key: different catalogs
        // can contain the same glass name with different coefficients.
        var numbers = new Dictionary<string, double>
        {
            ["minimumWavelengthNanometers"] = glass.MinimumWavelengthNanometers,
            ["maximumWavelengthNanometers"] = glass.MaximumWavelengthNanometers
        };
        Coefficients(glass.Coefficients, numbers);
        Coefficients(glass.RefractiveIndexWavelengthsNanometers, numbers, "nw");
        Coefficients(glass.RefractiveIndices, numbers, "n");
        Coefficients(glass.ExtinctionWavelengthsNanometers, numbers, "kw");
        Coefficients(glass.ExtinctionCoefficients, numbers, "k");
        var text = new Dictionary<string, string>
        {
            ["name"] = glass.Name,
            ["manufacturer"] = glass.Manufacturer,
            ["formula"] = glass.Formula
        };
        if (glass.ZemaxData is not null)
        {
            text["zemaxData"] = JsonSerializer.Serialize(glass.ZemaxData, GlassMetadataOptions);
        }
        if (glass.SupplementalExpansion is { } alpha) numbers["supplementalExpansion"] = alpha;
        if (glass.SupplementalThermalData is { } td)
            text["supplementalTD"] = JsonSerializer.Serialize(td);

        return new ComponentSnapshot("catalog_glass", numbers, text);
    }

    private static CatalogGlassMaterial ToCatalogGlass(ComponentSnapshot snapshot, string name)
    {
        ThermalIndexData? supplemental = null;
        if (snapshot.Text.TryGetValue("supplementalTD", out var td))
        {
            var data = JsonSerializer.Deserialize<ThermalIndexData>(td, ThermalDataOptions);
            if (!Domain.OpticalEnvironment.IsValidTemperature(data.ReferenceCelsius))
                throw new InvalidDataException("Invalid reference temperature in supplemental glass data.");
            supplemental = data;
        }
        return new CatalogGlassMaterial(
            name,
            snapshot.Text["manufacturer"],
            snapshot.Text["formula"],
            snapshot.Numbers["minimumWavelengthNanometers"],
            snapshot.Numbers["maximumWavelengthNanometers"],
            ReadCoefficients(snapshot.Numbers),
            ReadCoefficients(snapshot.Numbers, "nw"),
            ReadCoefficients(snapshot.Numbers, "n"),
            ReadCoefficients(snapshot.Numbers, "kw"),
            ReadCoefficients(snapshot.Numbers, "k"),
            zemaxData: snapshot.Text.TryGetValue("zemaxData", out var metadata)
                ? JsonSerializer.Deserialize<OpticalGlassDefinition>(metadata, GlassMetadataOptions)
                : null)
        {
            SupplementalThermalData = supplemental,
            SupplementalExpansion = snapshot.Numbers.TryGetValue("supplementalExpansion", out var alpha) ? alpha : null
        };
    }
}
