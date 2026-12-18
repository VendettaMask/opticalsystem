using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluatePhysicalOptics(Optic optic, MeritOperandDefinition definition)
    {
        var settings = optic.MeritAnalysisContext?.PhysicalOptics
            ?? throw new InvalidOperationException("Save physical-optics propagation settings before evaluating POPD/POPI/FICP.");
        var surface = ZemaxIntegerParameter(definition, 0, 0); var wave = ZemaxIntegerParameter(definition, 1, 0);
        var field = IntegerDataParameter(definition, 0, 0); var data = IntegerDataParameter(definition, 1, 0);
        if (surface < 0 || wave < 0 || field < 0) throw new ArgumentOutOfRangeException(nameof(definition));
        settings = settings with
        {
            EndSurfaceNumber = surface == 0 ? settings.EndSurfaceNumber : surface,
            WavelengthNumber = wave == 0 ? settings.WavelengthNumber : wave,
            FieldNumber = field == 0 ? settings.FieldNumber : field
        };
        var code = CanonicalType(definition.Type);
        if (code == "FICP" && data != 0)
            throw new NotSupportedException("FICP currently supports total power coupling (Data=0); native amplitude normalization is not verified.");
        if (code == "POPD" && (FiniteParameter(definition, 2, 0) != 0 || FiniteParameter(definition, 3, 0) != 0))
            throw new NotSupportedException("POPD currently requires Xtr1=Xtr2=0; principal-axis and extra-data modes are not verified.");
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.PhysicalOpticsResults ??= new() : null;
        PhysicalOpticsResult? result = null; var key = (optic, settings); cache?.TryGetValue(key, out result);
        if (result is null) { result = PhysicalOpticsPropagationEngine.Compute(optic, settings); cache?.Add(key, result); }
        if (code == "FICP") return result.TotalCoupling;
        if (code == "POPI")
        {
            var pixel = IntegerDataParameter(definition, 2, 0);
            if (pixel < 0 || pixel >= result.Sampling * result.Sampling) throw new ArgumentOutOfRangeException(nameof(definition), "Invalid POPI pixel.");
            var value = result.Field(pixel / result.Sampling, pixel % result.Sampling);
            var ex = settings.Component == ScalarBeamComponent.X ? value : Complex.Zero;
            var ey = settings.Component == ScalarBeamComponent.Y ? value : Complex.Zero;
            double Phase(Complex amplitude) => amplitude.Magnitude > 0 ? amplitude.Phase
                : throw new InvalidOperationException("Phase is undefined for a zero-amplitude component.");
            return data switch
            {
                0 => value.Magnitude * value.Magnitude,
                1 => ex.Magnitude * ex.Magnitude,
                2 => ey.Magnitude * ey.Magnitude,
                3 => ex.Real,
                4 => ex.Imaginary,
                5 => ey.Real,
                6 => ey.Imaginary,
                7 => Phase(ex),
                8 => Phase(ey),
                _ => throw new NotSupportedException("POPI supports Data 0..8.")
            };
        }
        var m = result.Metrics; var length = optic.LensLengthUnit.Millimeters();
        return data switch
        {
            0 => result.TotalCoupling,
            1 => result.SystemEfficiency,
            2 => result.ReceiverEfficiency,
            3 => m.TotalPowerWatts,
            4 => m.PeakIrradianceWattsPerSquareMillimeter,
            11 => result.GridOriginInEndSurface.X / length,
            12 => result.GridOriginInEndSurface.Y / length,
            13 => result.GridOriginInEndSurface.Z / length,
            21 => m.CentroidXMillimeters / length,
            22 => m.CentroidYMillimeters / length,
            23 => m.WidthXMillimeters / length,
            24 => m.WidthYMillimeters / length,
            _ => throw new NotSupportedException("POPD currently supports Data 0..4, 11..13 and 21..24; pilot and higher-order modes are not implemented.")
        };
    }
}
