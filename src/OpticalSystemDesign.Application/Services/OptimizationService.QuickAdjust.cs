using System.Runtime.CompilerServices;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class OptimizationService
{
    private const string StaleAdjustment = "工程已变化，请重新试算。";
    private sealed record Adjustment(long Generation, LoadedOpticalDocument Document);
    private readonly ConditionalWeakTable<QuickAdjustResultDto, Adjustment> _adjustments = new();

    public async Task<QuickAdjustResultDto> PreviewQuickAdjustAsync(QuickAdjustRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        LoadedOpticalDocument document;
        CancellationTokenSource linked;
        long generation;
        lock (Gate)
        {
            if (request.Revision != Workspace.Revision) throw new InvalidOperationException(StaleAdjustment);
            ValidateAdjustment(Runtime, request);
            generation = Workspace.DocumentGeneration;
            document = Runtime.CaptureDocument();
            linked = Workspace.LinkDocumentToken(cancellationToken);
        }
        using (linked)
        {
            var (result, winner) = await Task.Run(() => SearchAdjustment(document, request, linked.Token),
                linked.Token).ConfigureAwait(false);
            lock (Gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (request.Revision != Workspace.Revision || generation != Workspace.DocumentGeneration)
                    throw new InvalidOperationException(StaleAdjustment);
                if (winner != null) _adjustments.Add(result, new(generation, winner));
                return result;
            }
        }
    }

    public void ApplyQuickAdjust(QuickAdjustResultDto preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!_adjustments.TryGetValue(preview, out var adjustment))
            throw new InvalidOperationException(StaleAdjustment);
        Workspace.MutateTransactional(WorkspaceChangeCategory.Optimization, () =>
        {
            if (Workspace.Revision != preview.Request.Revision || Workspace.DocumentGeneration != adjustment.Generation)
                throw new InvalidOperationException(StaleAdjustment);
            Runtime.CommitComputedDocument(adjustment.Document, "已应用快速调整。");
        }, refreshAutomaticSemiDiameters: false);
        _adjustments.Remove(preview);
    }

    private static void ValidateAdjustment(WorkbenchRuntime runtime, QuickAdjustRequestDto request)
    {
        var n = request.SurfaceNumber;
        if (n <= 0 || n >= runtime.Surfaces.Count - 1 || request.EvaluationSurface <= n ||
            request.EvaluationSurface >= runtime.Surfaces.Count)
            throw new ArgumentException("评价面必须位于调整面之后。");
        if (!Enum.IsDefined(request.Criterion) || request.Parameter is not (OptimizationVariableKind.Radius
            or OptimizationVariableKind.Thickness or OptimizationVariableKind.Curvature))
            throw new ArgumentOutOfRangeException(nameof(request));
        var thickness = request.Parameter == OptimizationVariableKind.Thickness;
        if (thickness ? runtime.GetThicknessSolve(n).Kind == ThicknessSolveKind.Pickup ||
                        runtime.IsMultiConfigurationPickupTarget(n, "thickness") || runtime.IsThermalThicknessTarget(n)
                      : runtime.GetRadiusSolve(n).Kind == RadiusSolveKind.Pickup ||
                        runtime.IsMultiConfigurationPickupTarget(n, "radius"))
            throw new InvalidOperationException("此参数受拾取控制，请选择其他参数。");

        var current = AdjustmentValue(runtime.Surfaces[n], request.Parameter);
        if (!double.IsFinite(current) || !double.IsFinite(request.Maximum - request.Minimum)
            || request.Minimum >= request.Maximum || current < request.Minimum || current > request.Maximum)
            throw new ArgumentException("下限必须小于上限，且范围须包含当前值。");
        if (request.Parameter == OptimizationVariableKind.Radius && request.Minimum <= 0 && request.Maximum >= 0)
            throw new ArgumentException("半径范围不能跨越零，平面请选曲率。");
    }

    private static double AdjustmentValue(OpticalSurface surface, OptimizationVariableKind kind) => kind switch
    {
        OptimizationVariableKind.Thickness => surface.Thickness,
        OptimizationVariableKind.Curvature => SurfaceCurvatureParameter.Read(surface),
        _ => surface.Radius
    };

    private (QuickAdjustResultDto Result, LoadedOpticalDocument? Winner) SearchAdjustment(
        LoadedOpticalDocument document, QuickAdjustRequestDto request, CancellationToken token)
    {
        using var scope = ComputationCancellation.Push(token);
        var parameter = request.Parameter;
        var n = request.SurfaceNumber;
        var angular = request.Criterion is QuickAdjustCriterion.Angular or QuickAdjustCriterion.AngularX
            or QuickAdjustCriterion.AngularY;
        QuickAdjustMetric Measure(Optic optic) => QuickAdjustMetric.Evaluate(optic, request.EvaluationSurface, angular);
        double Score(QuickAdjustMetric metric) => request.Criterion switch
        {
            QuickAdjustCriterion.SpotX or QuickAdjustCriterion.AngularX => metric.X,
            QuickAdjustCriterion.SpotY or QuickAdjustCriterion.AngularY => metric.Y,
            _ => metric.Radial
        };
        var original = Measure(document.ActiveOptic);
        var initial = AdjustmentValue(document.ActiveOptic.SurfaceGroup.Items[n], parameter);
        var initialRms = Score(original);
        double best = initial, bestRms = initialRms;
        LoadedOpticalDocument? winner = null;
        var validTrials = 0;
        double Trial(double value)
        {
            token.ThrowIfCancellationRequested();
            if (value == initial) return initialRms;
            // Start every trial from the original prescription. Solves, automatic
            // apertures and configuration pickups must not leak between samples.
            var worker = WorkbenchRuntime.CreateComputationRuntime(document);
            var surface = worker.Surfaces[n];
            var thickness = parameter == OptimizationVariableKind.Thickness;
            try
            {
                if (thickness) surface.Thickness = value;
                else if (parameter == OptimizationVariableKind.Curvature) SurfaceCurvatureParameter.Write(surface, value);
                else if (Math.Abs(value) >= 1e-9) surface.Radius = value;
                else return double.PositiveInfinity;
                worker.CommitSurfaceEdit(surface, thickness ? nameof(OpticalSurface.Thickness) : nameof(OpticalSurface.Radius));
                Workspace.RefreshAutomaticSemiDiameters(worker, token);
                var actual = AdjustmentValue(worker.Surfaces[n], parameter);
                if (!double.IsFinite(actual) || Math.Abs(actual - value) > 1e-12 * Math.Max(1, Math.Abs(value)))
                    return double.PositiveInfinity;
                var measured = Measure(worker.CurrentOptic);
                if (measured.RayCounts.Count != original.RayCounts.Count ||
                    measured.RayCounts.Where((count, i) => count < original.RayCounts[i]).Any())
                    return double.PositiveInfinity;
                var rms = Score(measured);
                validTrials++;
                if (rms < bestRms && initialRms - rms > 1e-12 * Math.Max(1, initialRms))
                {
                    best = actual;
                    bestRms = rms;
                    winner = worker.CaptureDocument();
                }
                return rms;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or ArithmeticException)
            {
                // A trial can be outside the traceable region of the prescription.
                token.ThrowIfCancellationRequested();
                return double.PositiveInfinity;
            }
        }

        // Bracket the best sampled minimum, keeping both bounds and the original as candidates.
        var points = Enumerable.Range(0, 9).Select(i => i == 8 ? request.Maximum :
            request.Minimum + (request.Maximum - request.Minimum) * (i / 8d))
            .Append(initial).Distinct().Order().ToArray();
        foreach (var point in points) Trial(point);
        var index = Enumerable.Range(0, points.Length).MinBy(i => Math.Abs(points[i] - best));
        var left = points[Math.Max(0, index - 1)];
        var right = points[Math.Min(points.Length - 1, index + 1)];
        const double phi = 0.6180339887498949;
        var x = right - phi * (right - left);
        var y = left + phi * (right - left);
        var fx = Trial(x);
        var fy = Trial(y);
        for (var step = 0; step < 28 && right - left > 1e-10 * Math.Max(1, Math.Abs(best)); step++)
        {
            if (fx < fy || (fx == fy && best <= x + (y - x) / 2))
            {
                right = y; y = x; fy = fx;
                x = right - phi * (right - left);
                fx = Trial(x);
            }
            else
            {
                left = x; x = y; fx = fy;
                y = left + phi * (right - left);
                fy = Trial(y);
            }
        }
        if (validTrials == 0) throw new InvalidOperationException("范围内没有有效候选值，请检查光线或调整范围。");
        var atLimit = winner != null && (best == request.Minimum || best == request.Maximum);
        return (new(request, initial, best, initialRms, bestRms, atLimit), winner);
    }
}
