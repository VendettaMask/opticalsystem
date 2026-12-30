using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    public static void ConfigureToleranceWavefront(Optic optic, Tolerancing.Tolerancing study, int sampling, bool separateFields)
        => ConfigureToleranceWavefront(optic, study, sampling, separateFields, removeTilt: true);

    internal static void ConfigureToleranceWavefront(Optic optic, Tolerancing.Tolerancing study, int sampling,
        bool separateFields, bool removeTilt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampling, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampling, 20);
        var pupil = ApertureSampler.GenerateGaussianQuadrature(sampling, 2 * sampling, useChebyshevAzimuths: true);
        var coordinates = pupil.Select(p => (p.X, p.Y)).ToArray();
        var waves = optic.Wavelengths.Where(w => w.Weight > 0).ToArray();
        if (waves.Length == 0) throw new ArgumentException("波前公差至少需要一个正权重波长。");
        var waveWeights = NormalizeWeights(waves.Select(w => w.Weight).ToArray());
        var weights = waveWeights.SelectMany(w => pupil.Select(p => w * p.Weight)).ToArray();
        var fieldWeights = NormalizeWeights(optic.Fields.Select(f => f.Weight).ToArray());
        var evaluators = new List<Func<ToleranceFieldValue>>();
        study.StrictMerit = true;
        for (var field = 0; field < optic.Fields.Count; ++field)
        {
            var number = field + 1;
            var point = optic.Fields[field];
            var normalized = FieldCoordinates.Normalize(optic.Fields, point.X, point.Y);
            var key = new object();
            double[] Trace()
            {
                var batch = ActiveEvaluationBatch.Value;
                var table = batch is null ? null : batch.ToleranceWavefronts ??= new();
                if (table is not null && table.TryGetValue(key, out var cached)) return cached;
                var data = WavefrontResiduals(optic, normalized, waves, coordinates, weights, removeTilt);
                table?.Add(key, data);
                return data;
            }
            if (fieldWeights[field] > 0)
                for (var j = 0; j < weights.Length; ++j)
                {
                    var index = j;
                    study.AddOperand(new Operand("OPDX", 0, weights[index] * fieldWeights[field], () => Trace()[index]));
                }
            if (separateFields)
                evaluators.Add(() => new(number, Math.Sqrt(Trace().Select((v, i) => weights[i] * v * v).Sum())));
        }
        if (separateFields) study.SetFieldEvaluator(() => evaluators.Select(f => f()).ToArray());
    }

    // OPDX is referenced to the primary chief sphere. Each colour has its own
    // piston but the tilt fit is shared across the entire field, in image space.
    private static double[] WavefrontResiduals(Optic optic, (double X, double Y) field, Wavelength[] waves,
        (double X, double Y)[] coordinates, double[] weights, bool removeTilt)
    {
        var primary = optic.Wavelengths[PrimaryWavelengthIndex(optic)];
        var aim = optic.RayAimingEnabled;
        var sphere = optic.ImageSpaceAfocal ? null :
            WavefrontEngine.CreateChiefRayReferenceSphere(optic, field, primary, aim);
        var frame = optic.SurfaceGroup.Items[^1].CoordinateSystem;
        var values = new double[weights.Length];
        var dx = new double[weights.Length];
        var dy = new double[weights.Length];
        var constant = new double[weights.Length];
        Array.Fill(constant, 1.0);
        var next = 0;
        foreach (var wave in waves)
        {
            var result = WavefrontEngine.GenerateChiefRaySamples(optic, field, wave, coordinates, aim,
                referenceSphere: sphere, referenceWavelength: primary);
            var start = next;
            double sum = 0, mass = 0;
            foreach (var sample in result.Samples)
            {
                if (sample.Intensity <= 0 || !double.IsFinite(sample.OpdWaves) || sample.ImageDirection is not { } direction)
                    throw new OptimizationEvaluationException("OPDX", "公差波前需要有效的出瞳光线。");
                var local = frame.ToLocalDirection(direction);
                dx[next] = local.X;
                dy[next] = local.Y;
                values[next] = sample.OpdWaves;
                sum += weights[next] * sample.OpdWaves;
                mass += weights[next++];
            }
            var piston = sum / mass;
            for (var j = start; j < next; ++j) values[j] -= piston;
        }
        if (removeTilt) WavefrontStatistics.RemoveComponents(values, weights, [constant, dx, dy]);
        return values;
    }
}
