using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    private sealed class ScriptBuffer
    {
        public ZernikeFitResult? Fit { get; set; }
    }

    private void ConfigureScriptActions(Tolerancing study, Optic optic, ToleranceStageObjectiveDto stage, ScriptBuffer buffer,
        IReadOnlyList<Optic>? simultaneous = null, Action<ToleranceMceAdjustmentDto, double>? perturbCell = null)
    {
        if (stage.Actions is not { Count: > 0 } actions) return;
        study.SetStageActions(stage.Stage, (before, stream) =>
        {
            var output = new List<ToleranceScriptOutput>();
            foreach (var action in actions)
            {
                if (action.Before != before) continue;
                switch (action.Kind)
                {
                    case ToleranceScriptActionKind.Perturb:
                        // The nominal evaluation has no stream. All commands in one trial share its stream.
                        if (stream is null) break;
                        double Draw(double min, double max, ToleranceDistribution distribution) =>
                            distribution == ToleranceDistribution.Normal
                                ? ToleranceSampling.DrawNormal(stream, min, max, action.StandardDeviations)
                                : Sampling(distribution).Draw(stream, min, max);
                        if (action.Mce is { } cell)
                        {
                            if (perturbCell is null) throw new InvalidOperationException("PERTURB 3 需要联合配置。");
                            perturbCell(cell, Draw(cell.Minimum, cell.Maximum, cell.Distribution));
                            break;
                        }
                        var operand = action.Operand!;
                        var change = Draw(operand.Minimum, operand.Maximum, operand.Distribution);
                        var variable = CreateToleranceVariableWorker(optic, operand);
                        variable.Value += change;
                        foreach (var other in simultaneous ?? [])
                            if (!ReferenceEquals(other, optic))
                                CreateToleranceVariableWorker(other, operand).Value += change;
                        break;
                    case ToleranceScriptActionKind.Header:
                        output.Add(new("", action.File, action.Text, Header: true, Quiet: true));
                        break;
                    case ToleranceScriptActionKind.Save:
                        output.Add(new("", action.File, Lens: new ZemaxZmxExporter().Export(optic), Quiet: true));
                        break;
                    case ToleranceScriptActionKind.Report:
                        if (action.Zernike is { Term: 0 } z)
                        {
                            buffer.Fit = ZernikeMetrics.Evaluate(optic, z.Wave, z.Field, z.Sampling, ZernikeBasisKind.Standard, z.Terms);
                            break;
                        }
                        var value = action.Zernike is { } term
                            ? (buffer.Fit ?? throw new InvalidOperationException("SZERNIKE 尚未计算。")).Value(term.Term)
                            : ReportValue(optic, action);
                        var format = (action.Exponential ? "E" : "F") + action.Decimals;
                        var formatted = value?.ToString(format, CultureInfo.InvariantCulture).PadLeft(action.Width) ?? "";
                        output.Add(new(action.Text + formatted, action.File, formatted, action.Binary ? value : null,
                            action.NoBreak, action.Quiet));
                        break;
                }
            }
            return output;
        });
    }

    private double? ReportValue(Optic optic, ToleranceScriptActionDto action)
    {
        if (action.OperandNumber < 0) return null;
        var table = action.Table!;
        if (action.OperandNumber == 0)
            return BuildStageObjective(optic, new(1, ToleranceCriterion.SystemMerit, MeritTable: table)).Criterion();
        var definitions = table.Rows.Select(row => row.ToDefinition()).ToArray();
        var result = MeritFunctionCatalog.EvaluateAll(optic, definitions)[action.OperandNumber - 1];
        if (!string.IsNullOrEmpty(result.Error) || !double.IsFinite(result.Value))
            throw new OptimizationEvaluationException("REPORT " + action.OperandNumber, result.Error ?? "Invalid operand");
        return result.Value;
    }
}
