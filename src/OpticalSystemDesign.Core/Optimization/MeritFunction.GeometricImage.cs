using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateGeometricImage(Optic optic, MeritOperandDefinition definition)
    {
        var settings = optic.MeritAnalysisContext?.GeometricImage
            ?? throw new InvalidOperationException("Save geometric image source settings before evaluating IMAE.");
        settings.Validate();
        var surface = ZemaxIntegerParameter(definition, 0, 0); if (surface == 0) surface = settings.SurfaceNumber;
        var wave = ZemaxIntegerParameter(definition, 1, 0); if (wave == 0) wave = settings.WavelengthNumber;
        var field = IntegerDataParameter(definition, 0, 0); if (field == 0) field = settings.FieldNumber;
        var data = IntegerDataParameter(definition, 1, 0);
        var size = FiniteParameter(definition, 2, 0);
        if (size == 0) size = settings.FieldSize;
        else if (optic.FieldDefinition != FieldDefinitionKind.Angle) size *= optic.LensLengthUnit.Millimeters();
        if (data is < 0 or > 5 || surface < 0 || wave < 0 || field < 1 || size <= 0)
            throw new ArgumentOutOfRangeException(nameof(definition), "Invalid IMAE data, reference or source size.");
        var key = (optic, settings, surface, wave, field, size);
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.GeometricImages ??= new() : null;
        GeometricImageMetricsResult? metrics = null; cache?.TryGetValue(key, out metrics);
        if (metrics is null)
        {
            var source = settings.SourceImage; var values = new double[1, source.Height, source.Width];
            for (var y = 0; y < source.Height; y++) for (var x = 0; x < source.Width; x++) values[0, y, x] = source.Value(y, x);
            metrics = new GeometricImageAnalysis(optic, fieldHeight: size, source: new RgbImage(values),
                raysInThousands: settings.RaysInThousands, traceSettings: settings.TraceSettings).GenerateMetrics(field, wave, surface);
            cache?.Add(key, metrics);
        }
        var value = data switch
        {
            0 => metrics.Efficiency,
            1 => metrics.CentroidX,
            2 => metrics.CentroidY,
            3 => metrics.RmsX,
            4 => metrics.RmsY,
            _ => metrics.RmsRadius
        };
        return data == 0 ? value : value / optic.LensLengthUnit.Millimeters();
    }
}
