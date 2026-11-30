namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateSkewGaussianBeam(Optic optic, MeritOperandDefinition definition)
    {
        var start = ZemaxIntegerParameter(definition, 0, definition.Surface);
        var end = ZemaxIntegerParameter(definition, 1, definition.Wavelength);
        var wave = IntegerDataParameter(definition, 0, 1);
        var field = IntegerDataParameter(definition, 1, 1);
        var position = FiniteParameter(definition, 2, 0);
        var waist = FiniteParameter(definition, 3, .05);
        var key = (optic, start, end, wave, field, position, waist);
        var batch = ActiveEvaluationBatch.Value;
        var cache = batch is null ? null : batch.SkewGaussianBeams ??= new();
        Services.SkewGaussianBeamData? data = null;
        cache?.TryGetValue(key, out data);
        if (data is null)
        {
            data = Services.SkewGaussianBeamMetrics.Compute(optic, start, end, wave, field, position, waist);
            cache?.Add(key, data);
        }
        return CanonicalType(definition.Type) switch
        {
            "GBSD" => data.SemiDivergenceRadians,
            "GBSP" => data.WaistToSurface,
            "GBSR" => double.IsFinite(data.PhaseRadius) ? data.PhaseRadius
                : throw new InvalidOperationException("The phase radius at the waist is infinite."),
            "GBSS" => data.Size,
            _ => data.Waist
        };
    }

    private static double EvaluateParaxialGaussianBeam(Optic optic, MeritOperandDefinition definition)
    {
        var surface = ZemaxIntegerParameter(definition, 0, definition.Surface);
        var wavelength = RequireWavelength(optic, ZemaxIntegerParameter(definition, 1, definition.Wavelength));
        var useX = IntegerDataParameter(definition, 0, 0) != 0;
        var waist = FiniteParameter(definition, 1, .05);
        var position = FiniteParameter(definition, 2, 0);
        var mSquared = FiniteParameter(definition, 3, 1);
        var data = optic.Paraxial.GaussianBeam(surface, wavelength.Micrometers, waist, position, mSquared, useX);
        return CanonicalType(definition.Type) switch
        {
            "GBPD" => data.SemiDivergenceRadians,
            "GBPP" => data.WaistToSurface,
            "GBPR" => double.IsFinite(data.PhaseRadius) ? data.PhaseRadius
                : throw new InvalidOperationException("束腰处相位曲率半径为无穷，不能作为有限评价函数约束。"),
            "GBPS" => data.Size,
            "GBPW" => data.Waist,
            "GBPZ" => data.RayleighRange,
            _ => throw new NotSupportedException(definition.Type)
        };
    }
}
