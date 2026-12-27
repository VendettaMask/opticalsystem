using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Services;
using Kind = OpticalSystemDesign.Core.Multiconfig.MultiConfigurationOperandKind;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class DesignAdvisor
{
    private static void Resolve(MultiConfiguration table)
    {
        if (table.OperandPickups.Count > 0) table.ApplyOperandPickups();
        else foreach (var optic in table.Configurations)
        {
            optic.Pickups.ApplyAll();
            optic.SurfaceGroup.Renumber();
        }
        foreach (var optic in table.Configurations) optic.InvalidateRayTraceCache();
    }

    private static Metric Measure(MultiConfiguration table, Metric? baseline, CancellationToken token)
    {
        var valid = new List<int>();
        var focal = new List<double>();
        double delta = 0, sum = 0;
        foreach (var optic in table.Configurations)
        {
            token.ThrowIfCancellationRequested();
            double efl = optic.Paraxial.EstimateEffectiveFocalLength();
            if (!double.IsFinite(efl) || Math.Abs(efl) < 1e-10)
                throw new InvalidOperationException("有效焦距不可用。");
            if (baseline is not null)
                delta = Math.Max(delta, Math.Abs(efl / baseline.Focal[focal.Count] - 1) * 100);
            focal.Add(efl);
            var fields = SpotAnalysisEngine.DefinedFields(optic);
            var weights = optic.Fields.Where(f => f.Weight > 0).Select(f => f.Weight).ToArray();
            var waves = optic.Wavelengths.Where(w => w.Weight > 0).ToArray();
            if (weights.Length == 0 || waves.Length == 0)
                throw new InvalidOperationException("需要正权重的视场和波长。");
            var result = SpotAnalysisEngine.Generate(optic, fields.Where((_, i) => optic.Fields[i].Weight > 0),
                waves, 6, "hexapolar", aimAtStop: optic.RayAimingEnabled, includeSurfaceTransmission: false,
                cancellationToken: token);
            double weighted = 0;
            for (int i = 0; i < result.Fields.Count; i++)
            {
                var field = result.Fields[i];
                foreach (var wave in field.Wavelengths)
                {
                    int rays = wave.Rays.Count;
                    if (rays == 0 || baseline is not null && rays < baseline.Valid[valid.Count])
                        throw new InvalidOperationException("有视场或波长丢失有效光线。");
                    valid.Add(rays);
                }
                double rms = 1000 * SpotAnalysisEngine.RmsRadius(field.WeightedRays.ToArray());
                if (!double.IsFinite(rms)) throw new InvalidOperationException("点列半径不可用。");
                weighted += rms * rms * weights[i];
            }
            sum += weighted / weights.Sum();
        }
        return new(Math.Sqrt(sum / focal.Count), focal.ToArray(), valid.ToArray(), delta);
    }

    private static (double? Before, Metric After) Optimize(MultiConfiguration table, Trial? trial,
        DesignSearch options, Metric baseline, bool refocus, CancellationToken token)
    {
        var optic = table.Configurations[0];
        var surfaces = optic.SurfaceGroup.Items;
        var problem = new OptimizationProblem();
        var setters = new List<Action>();
        void Parameter(string label, double min, double max, double step, Action<double> set)
        {
            double value = 0;
            problem.AddVariable(new DelegateVariable(label, () => value, v => value = v, min, max, step));
            setters.Add(() => set(value));
        }
        void Linked(int n, string property)
        {
            if (table.Configurations.Count > 1 && table.OperandPickups.Count == 0)
                table.PropagateBaseProperty(n, property);
        }
        if (refocus)
        {
            var back = surfaces[^2];
            double gap = back.Thickness;
            double limit = options.RefocusLimitMm;
            Parameter("Image shift (mm)", -Math.Min(gap * .95, limit), limit, limit / 8, v =>
            {
                back.Thickness = gap + v;
                Linked(back.Number, "thickness");
            });
        }
        if (trial is { Glass: null })
        {
            int n = trial.Surface;
            var face = surfaces[n];
            double scale = options.MaxDepartureMicrons / 1000;
            // Search in edge sag (mm), so different clear apertures see the same budget.
            foreach (int order in new[] { 4, 6 })
            {
                double norm = Math.Pow(face.SemiDiameter, order);
                string key = $"c{order / 2 - 1}";
                Parameter($"A{order} edge", -scale, scale, scale / 16, v =>
                {
                    SurfaceShapeParameters.Write(face, key, v / norm);
                    Linked(n, SurfaceShapeParameters.Property(key));
                });
            }
        }
        if (trial?.Glass is not null && options.AdjustCurvatures)
        {
            foreach (int n in new[] { trial.Surface, trial.Surface + 1 })
            {
                if (n >= surfaces.Count - 1 || !Shared(table, n, Kind.Curvature, "radius")
                    || table.Configurations.Any(o => !Physical(o.SurfaceGroup.Items[n])
                        || o.SurfaceGroup.Items[n].Geometry is not StandardGeometry
                        || o.Pickups.RadiusPickups.Any(p => p.TargetSurface == n))) continue;
                var face = surfaces[n];
                double radius = face.Radius;
                if (radius == 0 || !double.IsFinite(radius)) continue;
                Parameter($"S{n} curvature", -.05, .05, .0025, v =>
                {
                    face.Radius = radius / (1 + v);
                    Linked(n, "radius");
                });
            }
        }
        double? before = null;
        try { before = Measure(table, baseline, token).Rms; }
        catch (Exception ex) when (CandidateFailure(ex)) { /* A refocused trial may recover the rays. */ }

        Metric Evaluate()
        {
            foreach (var set in setters) set();
            Resolve(table);
            return Measure(table, baseline, token);
        }
        if (setters.Count > 0)
        {
            problem.AddOperand(new Operand("Polychromatic spot", 0, 1, () =>
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var measured = Evaluate();
                    double drift = measured.MaxFocalChange / options.MaxFocalChangePercent;
                    double penalty = Math.Max(1, baseline.Rms) * (.06 * drift + 10 * Math.Max(0, drift - 1));
                    return Math.Sqrt(measured.Rms * measured.Rms + penalty * penalty);
                }
                catch (Exception e) when (CandidateFailure(e)) { return 1e10; }
            }));
            new CoordinatePatternSearchOptimizer().Optimize(problem, options.Iterations);
        }
        _ = Evaluate();
        foreach (var o in table.Configurations) AutomaticSemiDiameterSolver.Update(o);
        AutomaticSemiDiameterSolver.UpdateMaximum(table.Configurations);
        Resolve(table);
        var final = Measure(table, baseline, token);
        if (final.MaxFocalChange > options.MaxFocalChangePercent)
            throw new InvalidOperationException("焦距变化超过上限。");
        if (trial is not null) CheckClearance(table, trial.Surface, trial.Glass is null ? 0 : 1);
        return (before, final);
    }

    private static void CheckClearance(MultiConfiguration table, int number, int extra)
    {
        foreach (var o in table.Configurations)
        {
            var s = o.SurfaceGroup.Items;
            for (int i = Math.Max(1, number - 1); i <= Math.Min(number + extra, s.Count - 3); i++)
            {
                if (!(s[i].Thickness > 0) || s[i].Placement?.Break is not null || s[i+1].Placement?.Break is not null) continue;
                double aperture = Math.Min(s[i].SemiDiameter, s[i + 1].SemiDiameter);
                for (int j = 1; j <= 32; j++)
                {
                    double r = aperture * j / 32;
                    double gap = s[i].Thickness + s[i + 1].Geometry.Sag(0, r) - s[i].Geometry.Sag(0, r);
                    if (!(gap > 0) || !double.IsFinite(gap)) throw new InvalidOperationException($"S{i} · 净口径内表面相交。");
                }
            }
        }
    }

    private static double Sensitivity(MultiConfiguration optimized, int n, Metric reference, CancellationToken token)
    {
        // Perturb the nominal A4 by ±1 µm of sag at the clear edge. Do not refocus.
        var copy = Copy(optimized, null);
        var s = copy.Configurations[0].SurfaceGroup.Items[n];
        double a4 = SurfaceShapeParameters.Read(s, "c1");
        double worst = 0;
        foreach (int sign in new[] { -1, 1 })
        {
            SurfaceShapeParameters.Write(s, "c1", a4 + sign * .001 / Math.Pow(s.SemiDiameter, 4));
            if (copy.OperandPickups.Count == 0) copy.PropagateBaseProperty(n, SurfaceShapeParameters.Property("c1"));
            Resolve(copy);
            worst = Math.Max(worst, Measure(copy, reference, token).Rms - reference.Rms);
        }
        return worst;
    }
}
