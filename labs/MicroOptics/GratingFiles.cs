using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

public static class GratingFiles
{
    private const string Model = "binary-phase-screen-v1";
    private const int DesignBytes = 64 * 1024;
    private sealed record Document(string Model, GratingDesign Design);
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Constructor defaults are for presets. Saved designs must specify every input.
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { type =>
            {
                if (type.Type == typeof(GratingDesign))
                    foreach (var property in type.Properties) property.IsRequired = true;
            } }
        },
        Converters = { new JsonStringEnumConverter<GratingScan>(allowIntegerValues: false) }
    };

    public static async Task<GratingSimulation> LoadAsync(string path)
    {
        var text = await BoundedApplicationFile.ReadAllTextAsync(path, DesignBytes, "Grating JSON");
        try
        {
            var doc = JsonSerializer.Deserialize<Document>(text, Options);
            if (doc is not { Model: Model, Design: not null }) throw new JsonException();
            return doc.Design.Simulate();
        }
        catch (JsonException ex) { throw new InvalidDataException("光栅设计文件不完整或版本不受支持。", ex); }
    }

    public static Task SaveAsync(string path, GratingDesign design)
    {
        design.Validate();
        return BoundedApplicationFile.WriteAllTextAtomicAsync(path,
            JsonSerializer.Serialize(new Document(Model, design), Options), DesignBytes, "Grating JSON");
    }

    public static Task ExportAsync(string path, GratingSimulation data)
    {
        var d = data.Design;
        var csv = new StringBuilder("model,series,period_um,lines_per_mm,wavelength_nm,incidence_deg,n_in,n_out,reflective,depth_nm,duty_percent,delta_n,order,state,angle_deg,direction_y,direction_z,scalar_efficiency_percent,model_limit\r\n");
        void Append(string series, GratingOrder r)
        {
            csv.Append(FormattableString.Invariant(
                $"{Model},{series},{d.PeriodUm:R},{1000 / d.PeriodUm:R},{r.WavelengthNm:R},{d.IncidenceDeg:R},{d.InputIndex:R},{(d.Reflective ? d.InputIndex : d.OutputIndex):R},{d.Reflective},{r.DepthNm:R},{d.DutyPercent:R},{d.DeltaIndex:R},{r.Order},{r.State},{r.AngleDeg:R},{r.Y:R},{r.Z:R},{r.EfficiencyPercent:R},{r.Limit}\r\n"));
        }
        foreach (var row in data.Orders) Append("Orders", row);
        foreach (var row in data.Sweep) Append(d.Scan.ToString(), row);
        return BoundedApplicationFile.WriteAllTextAtomicAsync(path, csv.ToString(),
            BoundedApplicationFile.MaximumExportBytes, "Grating CSV");
    }
}
