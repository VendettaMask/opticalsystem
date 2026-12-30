using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    private static ToleranceSampling Sampling(ToleranceDistribution distribution, int sigmaSpan = 2,
        UserDefinedDistribution? table = null) => distribution switch
    {
        ToleranceDistribution.Normal => ToleranceSampling.Normal(sigmaSpan),
        ToleranceDistribution.Uniform => ToleranceSampling.Uniform,
        ToleranceDistribution.Parabolic => ToleranceSampling.Parabolic,
        ToleranceDistribution.UserDefined when table is not null => ToleranceSampling.UserDefined(table),
        _ => throw new ArgumentOutOfRangeException(nameof(distribution))
    };

    private static bool? IsoBPrecedesC(IReadOnlyList<ToleranceOperandDto> operands, int surface)
    {
        bool? first = null;
        foreach (var row in operands)
        {
            if (!row.Enabled || row.SurfaceNumber != surface ||
                row.Kind is not (ToleranceOperandKind.IsoIrregularityPv or ToleranceOperandKind.IsoRotationalIrregularityPv))
                continue;
            if (first.HasValue) return first;
            first = row.Kind == ToleranceOperandKind.IsoIrregularityPv;
        }
        return null;
    }

    private Tolerancing BuildConfiguredTolerancingWorker(
        Optic optic,
        IReadOnlyList<ToleranceOperandDto> operands,
        ToleranceCriterion criterion,
        ToleranceMtfSettingsDto? mtfSettings = null,
        ToleranceCompensationAlgorithm algorithm = ToleranceCompensationAlgorithm.DampedLeastSquares,
        IReadOnlyList<ToleranceCompensatorDto>? additionalCompensators = null,
        IReadOnlyList<MeritOperandDefinition>? meritDefinitions = null)
    {
        if (ToleranceGlass.AbbeErrors(optic, operands).FirstOrDefault() is { } error)
            throw new ArgumentException(error);
        var tolerancing = optic.CreateTolerancing();
        var frozen = operands.Where(row => row.Enabled && row.FreezeSolve).ToArray();
        var paraxial = algorithm == ToleranceCompensationAlgorithm.ParaxialFocus;
        tolerancing.BindPrescriptionSolves(optic, paraxial ? [optic.SurfaceGroup.Items[^2].Number] : operands
            .Where(row => row.Enabled && row.IsGapCompensator())
            .Select(row => row.SurfaceNumber)
                .Concat((additionalCompensators ?? []).Where(item => item.Kind == ToleranceCompensatorKind.Thickness).Select(item => item.SurfaceNumber)),
            frozenRadii: frozen.Where(r => r.Kind is ToleranceOperandKind.Radius or ToleranceOperandKind.Curvature or ToleranceOperandKind.FringePower
                or ToleranceOperandKind.IsoPower).Select(r => r.SurfaceNumber).ToHashSet(),
            compensatedRadii: operands.Where(r => r.Enabled && r.Kind == ToleranceOperandKind.Compensator && r.ParameterIndex == 1)
                .Select(r => r.SurfaceNumber)
                .Concat((additionalCompensators ?? []).Where(item => item.Kind == ToleranceCompensatorKind.Curvature)
                    .Select(item => item.SurfaceNumber)).ToHashSet(),
            frozenGaps: frozen.Where(r => r.Kind == ToleranceOperandKind.Thickness)
                .SelectMany(r => new[] { r.SurfaceNumber, r.EndSurfaceNumber }).Where(i => i >= 0).ToHashSet());
        ConfigureToleranceCriterionWorker(optic, tolerancing, criterion, mtfSettings, meritDefinitions);
        ConfigureAdditionalCompensators(optic, tolerancing, algorithm, additionalCompensators);
        foreach (var operand in operands.Where(item => item.Enabled))
        {
            if (operand.Kind.IsCompensator())
            {
                if (!paraxial) tolerancing.AddCompensator(CreateToleranceVariableWorker(optic, operand), ImageCompensationStage(additionalCompensators));
            }
            else if (operand.Kind.IsElementRange() || operand.Kind == ToleranceOperandKind.SurfaceRadialDecenter)
            {
                tolerancing.AddPerturbation(new ElementAlignmentPerturbation(ToleranceOperandName(operand),
                    operand.SurfaceNumber, operand.Kind.IsElementRange() ? operand.EndSurfaceNumber : operand.SurfaceNumber,
                    operand.Kind.AlignmentAxis(), operand.Minimum, operand.Maximum,
                    Sampling(operand.Distribution, operand.NormalSigmaSpan, operand.DistributionTable),
                    operand.MechanicalPivot, operand.Kind.IsRoll() ? operand.ParameterIndex : 0));
            }
            else if (operand.Kind is ToleranceOperandKind.FringePower or ToleranceOperandKind.FringeIrregularity)
            {
                tolerancing.AddPerturbation(new SurfaceFringePerturbation(
                    ToleranceOperandName(operand), operand.SurfaceNumber,
                    operand.Kind == ToleranceOperandKind.FringePower ? SurfaceFringeMode.Power : SurfaceFringeMode.Irregularity,
                    operand.TestWavelengthMicrometers ?? SurfaceFringePerturbation.DefaultTestWavelengthMicrometers,
                    operand.Minimum, operand.Maximum, Sampling(operand.Distribution, operand.NormalSigmaSpan, operand.DistributionTable)));
            }
            else if (operand.Kind.SurfaceFormModeFor() is { } formMode)
            {
                tolerancing.AddPerturbation(new SurfaceFormPerturbation(
                    ToleranceOperandName(operand), operand.SurfaceNumber, formMode,
                    operand.Maximum, Sampling(operand.Distribution, operand.NormalSigmaSpan, operand.DistributionTable),
                    operand.MinimumZernikeTerm, operand.MaximumZernikeTerm, operand.IsoUnit,
                    operand.TestWavelengthMicrometers ?? SurfaceFringePerturbation.DefaultTestWavelengthMicrometers,
                    operand.IsoStatistics, SurfaceFormConvention.OpticStudio)
                {
                    IsoBPrecedesC = formMode is SurfaceFormMode.IsoIrregularityPv or SurfaceFormMode.IsoRotationalIrregularityPv
                        ? IsoBPrecedesC(operands, operand.SurfaceNumber) : null
                });
            }
            else
            {
                tolerancing.AddPerturbation(new VariableRangePerturbation(
                    ToleranceOperandName(operand),
                    CreateToleranceVariableWorker(optic, operand),
                    operand.Minimum,
                    operand.Maximum,
                    Sampling(operand.Distribution, operand.NormalSigmaSpan, operand.DistributionTable)));
            }
            if (!operand.Kind.IsCompensator() && operand.SamplingSeed is int seed)
                tolerancing.BindSamplingSeed(tolerancing.Perturbations[^1], operand.SeedBlock, seed);
        }

        var surfaces = optic.SurfaceGroup.Items;
        tolerancing.RadialImageCompensation = criterion is ToleranceCriterion.RmsSpotRadius or ToleranceCriterion.Mtf
            && surfaces.Count > 1 && surfaces[^1].Geometry is OpticalSystemDesign.Core.Geometries.PlaneGeometry
            && operands.Any(row => row.Enabled && row.IsGapCompensator()
                && row.SurfaceNumber == surfaces[^2].Number);
        return tolerancing;
    }

    private Tolerancing BuildDefaultTolerancingWorker(
        Optic optic,
        int surfaceNumber,
        double radiusSigma,
        double thicknessSigma,
        int compensationIterations,
        ToleranceCriterion criterion,
        ToleranceMtfSettingsDto? mtfSettings = null,
        ToleranceCompensationAlgorithm algorithm = ToleranceCompensationAlgorithm.DampedLeastSquares,
        IReadOnlyList<ToleranceCompensatorDto>? additionalCompensators = null,
        IReadOnlyList<MeritOperandDefinition>? meritDefinitions = null)
    {
        var tolerancing = optic.CreateTolerancing();
        tolerancing.BindPrescriptionSolves(optic, compensationIterations > 0 && optic.SurfaceGroup.Items.Count > 1
            ? [optic.SurfaceGroup.Items[^2].Number] : []);
        ConfigureToleranceCriterionWorker(optic, tolerancing, criterion, mtfSettings, meritDefinitions);
        ConfigureAdditionalCompensators(optic, tolerancing, algorithm, additionalCompensators);
        var target = FindSurface(optic, surfaceNumber);
        if (Math.Abs(radiusSigma) > 1e-12)
        {
            var span = Math.Max(Math.Abs(target.Radius) * 3, Math.Abs(radiusSigma) * 10);
            tolerancing.AddPerturbation(new VariablePerturbation(
                $"surface {surfaceNumber} radius",
                new DelegateVariable(
                    $"surface {surfaceNumber} radius",
                    () => FindSurface(optic, surfaceNumber).Radius,
                    value => SetSurfaceRadius(FindSurface(optic, surfaceNumber), value),
                    -Math.Max(1, span),
                    Math.Max(1, span),
                    Math.Max(1e-6, Math.Abs(radiusSigma))),
                new NormalSampler(0, Math.Abs(radiusSigma))));
        }

        if (Math.Abs(thicknessSigma) > 1e-12)
        {
            tolerancing.AddPerturbation(new VariablePerturbation(
                $"surface {surfaceNumber} thickness",
                new DelegateVariable(
                    $"surface {surfaceNumber} thickness",
                    () => FindSurface(optic, surfaceNumber).Thickness,
                    value => SetToleranceThickness(optic, surfaceNumber, value),
                    0,
                    Math.Max(1, target.Thickness * 4),
                    Math.Max(1e-6, Math.Abs(thicknessSigma))),
                new NormalSampler(0, Math.Abs(thicknessSigma))));
        }

        if (algorithm != ToleranceCompensationAlgorithm.ParaxialFocus && compensationIterations > 0 && optic.SurfaceGroup.Items.Count > 1)
        {
            var spacingSurface = optic.SurfaceGroup.Items[^2];
            var surfaceId = spacingSurface.Number;
            tolerancing.AddCompensator(new DelegateVariable(
                $"surface {surfaceId} image spacing",
                () => FindSurface(optic, surfaceId).Thickness,
                value => SetToleranceThickness(optic, surfaceId, value),
                0,
                Math.Max(1, spacingSurface.Thickness + 100),
                0.5), ImageCompensationStage(additionalCompensators));
        }

        return tolerancing;
    }

    internal ToleranceEvaluationSettingsDto ToleranceSettings { get; init; } = new();

    private void ConfigureStageObjectives(Tolerancing study, Optic optic,
        IReadOnlyList<ToleranceStageObjectiveDto>? objectives)
    {
        var buffer = new ScriptBuffer();
        foreach (var definition in objectives ?? [])
        {
            study.SetStageObjective(definition.Stage, BuildStageObjective(optic, definition), definition.Cycles,
                definition.Algorithm is { } algorithm ? OptimizerName(algorithm) : null);
            ConfigureScriptActions(study, optic, definition, buffer);
        }
    }

    private Tolerancing BuildStageObjective(Optic optic, ToleranceStageObjectiveDto definition,
        IReadOnlyList<MeritOperandDefinition>? meritDefinitions = null)
    {
        var objective = optic.CreateTolerancing();
        ConfigureToleranceCriterionWorker(optic, objective, definition.Criterion, definition.MtfSettings,
            ResolveMeritDefinitions(definition.MeritTable, meritDefinitions));
        return objective;
    }

    private static IReadOnlyList<MeritOperandDefinition>? ResolveMeritDefinitions(ToleranceMeritTableDto? table,
        IReadOnlyList<MeritOperandDefinition>? fallback = null) =>
        table?.Rows.Select(row => row.ToDefinition()).ToArray() ?? fallback;

    private void ConfigureToleranceCriterionWorker(
        Optic optic,
        Tolerancing tolerancing,
        ToleranceCriterion criterion, ToleranceMtfSettingsDto? mtfSettings = null,
        IReadOnlyList<MeritOperandDefinition>? meritDefinitions = null)
    {
        if (criterion == ToleranceCriterion.SystemMerit)
        {
            var residuals = MeritFunctionCatalog.CreateToleranceResiduals(optic,
                meritDefinitions ?? optic.MeritFunctionOperands.Select(row => row.Clone()).ToArray());
            var weight = residuals.Sum(row => Math.Abs(row.Weight));
            foreach (var residual in residuals) tolerancing.AddOperand(residual);
            tolerancing.StrictMerit = true;
            tolerancing.SetCriterionEvaluator(() => Math.Sqrt(tolerancing.Merit() / weight));
            return;
        }
        if (criterion == ToleranceCriterion.Mtf)
        {
            var settings = mtfSettings ?? new ToleranceMtfSettingsDto();
            new MtfToleranceMetric(optic,
                settings.Method == ToleranceMtfMethod.Geometric ? Core.Services.MtfMetricKind.Geometric : Core.Services.MtfMetricKind.Fourier,
                (Core.Tolerancing.ToleranceMtfDirection)settings.Direction,
                settings.Frequency, settings.Sampling, settings.Wave).Configure(tolerancing, settings.SeparateFields);
            return;
        }
        if (criterion == ToleranceCriterion.Boresight)
        {
            double Boresight() => MeritFunctionCatalog.ToleranceBoresight(optic);
            tolerancing.AddOperand(new Operand("BSER", 0, 1, Boresight));
            tolerancing.SetCriterionEvaluator(Boresight);
            return;
        }

        if (criterion == ToleranceCriterion.RmsWavefront)
        {
            MeritFunctionCatalog.ConfigureToleranceWavefront(optic, tolerancing, ToleranceSettings.Sampling,
                ToleranceSettings.SeparateFields);
            return;
        }
        var quality = criterion.IsAngular() ? MeritImageQuality.Angular : MeritImageQuality.RmsSpot;
        IReadOnlyList<MeritOperandDefinition> Rms(bool unitFieldWeights) =>
            MeritFunctionCatalog.CreateToleranceRms(optic, quality, ToleranceSettings.Sampling,
                criterion is not (ToleranceCriterion.RmsSpotY or ToleranceCriterion.RmsAngularY),
                criterion is not (ToleranceCriterion.RmsSpotX or ToleranceCriterion.RmsAngularX), unitFieldWeights);
        if (ToleranceSettings.SeparateFields)
        {
            // Measure each field at the same compensated prescription, even at zero design weight.
            var groups = Rms(true).Where(row => row.Enabled && row.Weight != 0)
                .GroupBy(row => row.Field).Select(group => (group.Key, Rows: group.ToArray())).ToArray();
            tolerancing.SetFieldEvaluator(() => groups.Select(group => new ToleranceFieldValue(
                group.Key, EvaluateToleranceCriterionCore(optic, group.Rows))).ToArray());
        }
        var definitions = Rms(false)
            .Where(definition => definition.Enabled && Math.Abs(definition.Weight) > 0)
            .ToArray();
        foreach (var definition in definitions)
        {
            tolerancing.AddOperand(MeritFunctionCatalog.CreateOperand(optic, definition));
        }

        tolerancing.SetCriterionEvaluator(() => EvaluateToleranceCriterionWorker(optic, definitions));
    }

    private static double EvaluateToleranceCriterionWorker(
        Optic optic,
        IReadOnlyList<MeritOperandDefinition> definitions)
        => EvaluateToleranceCriterionCore(optic, definitions);

    private IOptimizationVariable CreateToleranceVariableWorker(Optic optic, ToleranceOperandDto operand)
    {
        var surface = FindSurface(optic, operand.SurfaceNumber);
        if (operand.Kind == ToleranceOperandKind.ParameterCompensator ||
            operand.Kind == ToleranceOperandKind.Compensator && operand.ParameterIndex != 0)
        {
            var kind = operand.Kind == ToleranceOperandKind.ParameterCompensator
                ? ToleranceOperandKind.AsphereCoefficient
                : operand.ParameterIndex == 1 ? ToleranceOperandKind.Curvature : ToleranceOperandKind.Conic;
            var inner = CreateToleranceVariableWorker(optic, operand with { Kind = kind });
            var initial = inner.Value;
            return new DelegateVariable(ToleranceOperandName(operand), () => inner.Value, value => inner.Value = value,
                initial + operand.Minimum, initial + operand.Maximum, inner.StepHint);
        }
        if (operand.Kind.CoatingParameter() is { } film)
            return Core.Services.CoatingLayerMetrics.ToleranceVariable(optic, surface, operand.ParameterIndex, film,
                operand.Minimum, operand.Maximum);
        if (operand.Kind == ToleranceOperandKind.InverseParameter)
        {
            var inner = AsphereCoefficientVariable(optic, operand);
            return new DelegateVariable(ToleranceOperandName(operand), () => 1 / inner.Value, value =>
            {
                if (value == 0 || !double.IsFinite(1 / value))
                    throw new OptimizationEvaluationException("TPAI", "逆参数无法转换为有限值。");
                inner.Value = 1 / value;
            }, -double.MaxValue, double.MaxValue, inner.StepHint);
        }
        if (operand.Kind.BreakParameter() is >= 0 and var parameter)
            return new DelegateVariable(ToleranceOperandName(operand),
                () => FindSurface(optic, operand.SurfaceNumber).Placement!.Break!.Value(parameter),
                value =>
                {
                    var target = FindSurface(optic, operand.SurfaceNumber);
                    var surfaces = optic.SurfaceGroup.Items;
                    // Preserve single-surface errors already drawn in this trial across the
                    // rebuild of downstream pickups and returns.
                    var actual = surfaces.Select(s => s.CoordinateSystem).ToArray();
                    SequentialSurfacePlacement.Rebuild(surfaces, optic);
                    var previous = surfaces.Select(s => s.CoordinateSystem).ToArray();
                    var placement = target.Placement!;
                    target.Placement = placement with { Break = placement.Break!.WithValue(parameter, value) };
                    SequentialSurfacePlacement.Rebuild(surfaces, optic);
                    for (var i = 0; i < surfaces.Count; i++)
                        if (surfaces[i].Placement?.Break is null && actual[i] != previous[i])
                            surfaces[i].CoordinateSystem = actual[i].MoveWithFrame(previous[i], surfaces[i].CoordinateSystem);
                }, -1e9, 1e9, Math.Max(1e-8, ToleranceStep(operand)));
        return operand.Kind switch
        {
            ToleranceOperandKind.Curvature => new DelegateVariable(ToleranceOperandName(operand),
                () => FindSurface(optic, operand.SurfaceNumber) is { IsPlane: false } s ? 1 / s.Radius : 0,
                value => FindSurface(optic, operand.SurfaceNumber).Radius = value == 0 ? 0 : 1 / value,
                -1e9, 1e9, Math.Max(1e-10, ToleranceStep(operand))),
            ToleranceOperandKind.ClearSemiDiameter => new DelegateVariable(ToleranceOperandName(operand),
                () => FindSurface(optic, operand.SurfaceNumber).SemiDiameter,
                value => FindSurface(optic, operand.SurfaceNumber).SemiDiameter = value,
                0, 1e9, Math.Max(1e-8, ToleranceStep(operand))),
            ToleranceOperandKind.SurfaceRunoutX or ToleranceOperandKind.SurfaceRunoutY =>
                RunoutVariable(optic, operand),
            ToleranceOperandKind.Radius => new DelegateVariable(
                ToleranceOperandName(operand),
                () => FindSurface(optic, operand.SurfaceNumber).Radius,
                value => SetSurfaceRadius(FindSurface(optic, operand.SurfaceNumber), value),
                -1e9,
                1e9,
                Math.Max(1e-8, ToleranceStep(operand))),
            ToleranceOperandKind.Thickness => ThicknessVariable(optic, operand, -1e6, 1e6),
            ToleranceOperandKind.Compensator => ThicknessVariable(
                optic,
                operand,
                surface.Thickness + operand.Minimum,
                surface.Thickness + operand.Maximum),
            ToleranceOperandKind.Conic => new DelegateVariable(
                ToleranceOperandName(operand),
                () => FindSurface(optic, operand.SurfaceNumber).Conic,
                value =>
                {
                    var target = FindSurface(optic, operand.SurfaceNumber);
                    target.Conic = value;
                },
                -1e6,
                1e6,
                Math.Max(1e-8, ToleranceStep(operand))),
            ToleranceOperandKind.DecenterX => CoordinateVariableWorker(
                optic,
                operand,
                coordinate => coordinate.Origin.X,
                (coordinate, value) => coordinate with { Origin = coordinate.Origin with { X = value } }),
            ToleranceOperandKind.DecenterY => CoordinateVariableWorker(
                optic,
                operand,
                coordinate => coordinate.Origin.Y,
                (coordinate, value) => coordinate with { Origin = coordinate.Origin with { Y = value } }),
            ToleranceOperandKind.TiltX => CoordinateVariableWorker(
                optic,
                operand,
                coordinate => coordinate.RotationXDegrees,
                (coordinate, value) => coordinate with { RotationXDegrees = value }),
            ToleranceOperandKind.TiltY => CoordinateVariableWorker(
                optic,
                operand,
                coordinate => coordinate.RotationYDegrees,
                (coordinate, value) => coordinate with { RotationYDegrees = value }),
            ToleranceOperandKind.AsphereCoefficient =>
                AsphereCoefficientVariable(optic, operand),
            ToleranceOperandKind.RefractiveIndex => GlassVariable(optic, operand, useAbbeNumber: false),
            ToleranceOperandKind.AbbeNumber => GlassVariable(optic, operand, useAbbeNumber: true),
            _ => throw new NotSupportedException($"Unsupported tolerance operand: {operand.Kind}.")
        };
    }

    internal static IOptimizationVariable ThicknessVariable(
        Optic optic,
        ToleranceOperandDto operand,
        double minimum,
        double maximum) =>
        new DelegateVariable(
            ToleranceOperandName(operand),
            () => FindSurface(optic, operand.SurfaceNumber).Thickness,
            value =>
            {
                var delta = value - FindSurface(optic, operand.SurfaceNumber).Thickness;
                SetToleranceThickness(optic, operand.SurfaceNumber, value);
                if (operand.Kind == ToleranceOperandKind.Thickness && operand.EndSurfaceNumber >= 0
                    && operand.EndSurfaceNumber != operand.SurfaceNumber)
                {
                    var adjust = FindSurface(optic, operand.EndSurfaceNumber);
                    SetToleranceThickness(optic, adjust.Number, adjust.Thickness - delta);
                }
            },
            minimum,
            maximum,
            Math.Max(1e-8, ToleranceStep(operand)));

    private static IOptimizationVariable RunoutVariable(Optic optic, ToleranceOperandDto operand)
    {
        var x = operand.Kind == ToleranceOperandKind.SurfaceRunoutX;
        var initial = LocalSurfacePose(optic, operand.SurfaceNumber);
        return new DelegateVariable(ToleranceOperandName(operand), () =>
        {
            var face = FindSurface(optic, operand.SurfaceNumber);
            var local = LocalSurfacePose(optic, operand.SurfaceNumber);
            var angle = x ? local.RotationYDegrees - initial.RotationYDegrees
                          : local.RotationXDegrees - initial.RotationXDegrees;
            return 2 * face.SemiDiameter * Math.Tan(angle * Math.PI / 180);
        }, value =>
        {
            var face = FindSurface(optic, operand.SurfaceNumber);
            var degrees = Math.Atan2(value, 2 * face.SemiDiameter) * 180 / Math.PI;
            var local = LocalSurfacePose(optic, operand.SurfaceNumber);
            SetLocalSurfacePose(optic, operand.SurfaceNumber, x
                ? local with { RotationYDegrees = initial.RotationYDegrees + degrees }
                : local with { RotationXDegrees = initial.RotationXDegrees + degrees });
        }, -1e9, 1e9, Math.Max(1e-8, ToleranceStep(operand)));
    }

    private static CoordinateSystem LocalSurfacePose(Optic optic, int number)
    {
        var target = FindSurface(optic, number).CoordinateSystem;
        var frame = optic.SurfaceGroup.ReferenceFrameBefore(number);
        return frame == CoordinateSystem.Global ? target : target.MoveWithFrame(frame, CoordinateSystem.Global);
    }

    private static void SetLocalSurfacePose(Optic optic, int number, CoordinateSystem local)
    {
        var frame = optic.SurfaceGroup.ReferenceFrameBefore(number);
        FindSurface(optic, number).CoordinateSystem = frame == CoordinateSystem.Global
            ? local : local.MoveWithFrame(CoordinateSystem.Global, frame);
    }

    private IOptimizationVariable CoordinateVariableWorker(
        Optic optic,
        ToleranceOperandDto operand,
        Func<CoordinateSystem, double> getter,
        Func<CoordinateSystem, double, CoordinateSystem> setter) =>
        new DelegateVariable(
            ToleranceOperandName(operand),
            () => getter(LocalSurfacePose(optic, operand.SurfaceNumber)),
            value => SetLocalSurfacePose(optic, operand.SurfaceNumber,
                setter(LocalSurfacePose(optic, operand.SurfaceNumber), value)),
            -1e6,
            1e6,
            Math.Max(1e-8, ToleranceStep(operand)));

    private IOptimizationVariable GlassVariable(
        Optic optic,
        ToleranceOperandDto operand,
        bool useAbbeNumber) =>
        new DelegateVariable(
            ToleranceOperandName(operand),
            () =>
            {
                var data = ToleranceGlass.Describe(FindSurface(optic, operand.SurfaceNumber).MaterialAfter);
                return useAbbeNumber ? data.Vd : data.Nd;
            },
            value =>
            {
                var target = FindSurface(optic, operand.SurfaceNumber);
                var data = ToleranceGlass.Describe(target.MaterialAfter);
                SetToleranceGlass(optic, target, useAbbeNumber ? data.Nd : value, useAbbeNumber ? Math.Max(0.1, value) : data.Vd);
            },
            useAbbeNumber ? 0.1 : 1,
            useAbbeNumber ? 500 : 5,
            Math.Max(1e-8, ToleranceStep(operand)));

    private static OpticalSurface FindSurface(Optic optic, int surfaceNumber) =>
        optic.SurfaceGroup.Items.FirstOrDefault(surface => surface.Number == surfaceNumber)
        ?? throw new ArgumentOutOfRangeException(nameof(surfaceNumber));

    private static void SetToleranceThickness(Optic optic, int surfaceNumber, double value) =>
        optic.SurfaceGroup.SetAxialGap(surfaceNumber, value);

    private static void SetToleranceGlass(Optic optic, OpticalSurface surface, double nd, double vd)
    {
        var material = ToleranceGlass.WithParameters(surface.MaterialAfter, nd, vd,
            optic.Wavelengths.All(w => ToleranceGlass.InModelBand(w.Nanometers)));
        if (ReferenceEquals(material, surface.MaterialAfter)) return;
        surface.MaterialAfter = material;
        var index = optic.SurfaceGroup.Items.IndexOf(surface);
        if (index >= 0 && index + 1 < optic.SurfaceGroup.Items.Count)
        {
            optic.SurfaceGroup.Items[index + 1].MaterialBefore = material.Clone();
        }
    }
}
