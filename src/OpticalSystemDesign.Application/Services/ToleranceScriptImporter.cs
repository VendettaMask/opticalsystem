using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Application.Services;

public sealed record ToleranceScriptLine(int Number, string Text, string Status, string Detail, bool BlocksImport = false);

public sealed record ToleranceScriptPreview(
    IReadOnlyList<ToleranceScriptLine> Lines,
    IReadOnlyList<string> References,
    IReadOnlyList<ToleranceStageObjectiveDto> Stages,
    IReadOnlyList<ToleranceCompensatorDto> Compensators,
    IReadOnlyList<ToleranceMceAdjustmentDto> ConfigurationCompensators,
    ToleranceMeritTableDto? FinalMeritTable,
    int Iterations)
{
    public bool CanImport => Stages.Count > 0 && FinalMeritTable is not null && Lines.All(line => !line.BlocksImport);
}

public static partial class ToleranceScriptImporter
{
    private const int MaximumLines = 2000;
    private const int MaximumIterations = 500;
    private sealed record PendingCompensator(int Surface, int Configuration = 0, int Row = 0,
        ToleranceCompensatorKind Kind = ToleranceCompensatorKind.Thickness, int ParameterIndex = 0);

    public static ToleranceScriptPreview Preview(string script, IReadOnlyDictionary<string, ToleranceMeritTableDto> tables,
        int surfaceCount, IReadOnlyList<MultiConfigurationOperandRowDto> configurationRows,
        ToleranceConfigurationSettingsDto? configurationSettings, double travel, ToleranceMeritTableDto? activeTable = null)
    {
        var lines = new List<ToleranceScriptLine>();
        var references = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stages = new List<ToleranceStageObjectiveDto>();
        var compensators = new List<ToleranceCompensatorDto>();
        var mce = new List<ToleranceMceAdjustmentDto>();
        var pending = new List<PendingCompensator>();
        var completed = new HashSet<PendingCompensator>();
        string? reference = activeTable?.Name;
        ToleranceMeritTableDto? table = activeTable;
        var iterations = 0;
        var total = 0;
        var output = new ScriptOutputState();
        var initialActions = new List<ToleranceScriptActionDto>();
        using var reader = new StringReader(script);
        for (var number = 1; reader.ReadLine() is { } raw; number++)
        {
            if (number > MaximumLines)
            {
                lines.Add(new(number, "", "超出限制", "脚本最多读取 2000 行。", true));
                break;
            }
            var text = raw.Trim();
            if (text.Length == 0) continue;
            var split = text.IndexOfAny([' ', '\t']);
            var command = (split < 0 ? text : text[..split]).ToUpperInvariant();
            var arguments = split < 0 ? "" : text[(split + 1)..].Trim();
            var tokens = arguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (text[0] == '!')
            {
                Add("注释", "");
                continue;
            }

            if (TryAction(command, arguments, tokens, output, table, number, surfaceCount,
                configurationRows, configurationSettings, out var instruction, out var failure))
            {
                if (failure is not null) { Add("语法无效", failure, true); continue; }
                if (instruction is not null)
                {
                    if (stages.Count == 0) initialActions.Add(instruction with { Before = true });
                    else stages[^1] = stages[^1] with { Actions = [.. stages[^1].Actions ?? [], instruction] };
                }
                Add("已映射", command);
                continue;
            }

            switch (command)
            {
                case "CLEARCOMP":
                    if (tokens.Length != 0) { Invalid("CLEARCOMP"); break; }
                    pending.Clear();
                    Add("已映射", "清除当前可调量，保留已完成阶段的调整。");
                    break;
                case "LOADMERIT":
                    if (!TryReference(arguments, out var file, out var identity)) { Invalid("LOADMERIT 文件名.MF 或 文件名.ZMX"); break; }
                    reference = file;
                    if (references.TryGetValue(file, out var previous) && !string.Equals(previous, identity, StringComparison.OrdinalIgnoreCase))
                    { Add("歧义引用", $"多个原始路径使用相同文件名 {file}。请为每张评价表使用不同文件名。", true); break; }
                    references[file] = identity;
                    if (tables.TryGetValue(file, out table))
                        Add("已映射", $"评价表 {table.Name}（{table.Rows.Count} 行）。");
                    else
                        Add("缺少评价表", $"请选择与 {file} 同名的 MF 或 ZMX 文件。", true);
                    break;
                case "CPAR":
                case "COMP":
                    if (tokens.Length != 2 || !Integer(tokens[0], out var surface) || !Integer(tokens[1], out var code))
                    { Invalid($"{command} 表面编号 参数编号"); break; }
                    if (command == "COMP" ? code is < 0 or > 2 : code <= 0)
                    { Add("未支持", "COMP 类型为 0、1 或 2，CPAR 参数编号从 1 开始。", true); break; }
                    if (surface <= 0 || surface >= surfaceCount - 1)
                    { Add("无效引用", $"{command} 须引用当前处方的实体表面。", true); break; }
                    var kind = command == "CPAR" ? ToleranceCompensatorKind.Parameter : code switch
                    {
                        1 => ToleranceCompensatorKind.Curvature,
                        2 => ToleranceCompensatorKind.Conic,
                        _ => ToleranceCompensatorKind.Thickness
                    };
                    AddCompensator(new(surface, Kind: kind, ParameterIndex: command == "CPAR" ? code : 0));
                    break;
                case "CMCO":
                    if (tokens.Length != 2 || !Integer(tokens[0], out var row) || !Integer(tokens[1], out var config))
                    { Invalid("CMCO 操作数行号 配置编号"); break; }
                    var operand = configurationRows.FirstOrDefault(item => item.Number == row);
                    if (operand is null || !operand.Kind.IsContinuous()
                        || config < 1 || config > operand.Values.Count
                        || configurationSettings?.Scope is not (ToleranceConfigurationScope.Selected or ToleranceConfigurationScope.All)
                        || (configurationSettings.Scope == ToleranceConfigurationScope.Selected && configurationSettings.Configurations?.Contains(config) != true))
                    { Add("无效引用", "CMCO 须引用已参与公差的配置和有效连续数值行。", true); break; }
                    AddCompensator(new(operand.SurfaceNumber, config, row));
                    break;
                case "OPTIMIZE":
                case "OPTIMIZE-OD":
                    var cycles = 0;
                    if (tokens.Length > 1 || tokens.Length == 1 && !Integer(tokens[0], out cycles) || cycles is < 0 or > MaximumIterations)
                    { Invalid($"{command} [0–500]"); break; }
                    var algorithm = command == "OPTIMIZE-OD" ? ToleranceCompensationAlgorithm.OrthogonalDescent
                        : ToleranceCompensationAlgorithm.DampedLeastSquares;
                    var budget = cycles == 0 ? Tolerancing.AutomaticCycleLimit : cycles;
                    if (stages.Count == 8 || total + budget > MaximumIterations)
                    { Add("超出限制", "最多 8 阶段，总优化循环数不得超过 500。", true); break; }
                    if (pending.Count == 0 || reference is null)
                    { Add("缺少设置", "OPTIMIZE 前须有可调量和 LOADMERIT。", true); break; }
                    if (pending.Any(completed.Contains))
                    { Add("未支持", "已完成阶段的同一可调量保持锁定。请以 CLEARCOMP 分隔并使用不同可调量。", true); break; }
                    total += budget;
                    if (iterations == 0) iterations = budget;
                    var stage = stages.Count + 1;
                    stages.Add(new(stage, ToleranceCriterion.SystemMerit, MeritTable: table, Cycles: cycles, Algorithm: algorithm,
                        Actions: stage == 1 && initialActions.Count != 0 ? initialActions.ToArray() : null));
                    foreach (var actuator in pending)
                    {
                        completed.Add(actuator);
                        if (actuator.Row == 0)
                            compensators.Add(new(actuator.Surface, actuator.Kind, -travel, travel, Stage: stage, ParameterIndex: actuator.ParameterIndex));
                        else
                        {
                            var target = configurationRows.First(item => item.Number == actuator.Row);
                            mce.Add(new(actuator.Configuration, actuator.Row, actuator.Surface, -travel, travel, true, stage,
                                Kind: target.Kind, Parameter: target.Parameter));
                        }
                    }
                    Add("已映射", $"阶段 {stage}，{command} {(cycles == 0 ? "自动收敛" : $"{cycles} 次循环")}，评价表 {reference}。");
                    break;
                case "GETMERIT":
                    if (tokens.Length != 0) { Invalid("GETMERIT"); break; }
                    if (reference is null)
                    { Add("缺少设置", "GETMERIT 需要有效的当前评价表或 LOADMERIT。", true); break; }
                    Add("已映射", $"评价当前表 {reference}。");
                    break;
                default:
                    Add("未支持", $"{command} 暂无等效装调阶段。此行会阻止应用。", true);
                    break;
            }

            void Add(string status, string detail, bool error = false) => lines.Add(new(number, raw, status, detail, error));
            void Invalid(string syntax) => Add("语法无效", $"应使用 {syntax}。", true);
            void AddCompensator(PendingCompensator actuator)
            {
                if (pending.Contains(actuator)) { Add("重复可调量", "同一阶段重复定义。", true); return; }
                pending.Add(actuator);
                Add("已映射", actuator.Row == 0 ? $"面 {actuator.Surface} 的 {actuator.Kind} {actuator.ParameterIndex}。" : $"配置 {actuator.Configuration} 数值行 {actuator.Row}。");
            }
        }

        if (stages.Count == 0 && initialActions.Count != 0 && table is not null && pending.Count == 0)
        {
            // A report-only script has one execution step but never invokes an optimizer.
            iterations = 1;
            stages.Add(new(1, ToleranceCriterion.SystemMerit, MeritTable: table, Cycles: 1,
                Actions: initialActions.ToArray()));
        }
        if ((compensators.Count > 0 || mce.Count > 0) && (!double.IsFinite(travel) || travel <= 0))
            lines.Add(new(0, "", "缺少行程", "请明确输入 Workbench 对称补偿行程，按各可调量的单位输入。", true));
        if (stages.Count == 0)
            lines.Add(new(0, "", "缺少阶段", "脚本需要可执行的装调阶段或带有效评价表的脚本动作。", true));

        return new(lines, references.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(), stages, compensators, mce, table, iterations);
    }

    private static bool Integer(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryReference(string text, out string file, out string identity)
    {
        file = "";
        identity = "";
        if (text.Length == 0) return false;
        if (text[0] == '"')
        {
            if (text.Length < 3 || text[^1] != '"' || text[1..^1].Contains('"')) return false;
            text = text[1..^1];
        }
        else if (text.Any(char.IsWhiteSpace) || text.Contains('"')) return false;

        // The script identifies a companion by name. Only files explicitly selected by the user are read.
        identity = text.Replace('\\', '/');
        var leaf = identity.Split('/').Last();
        var dot = leaf.LastIndexOf('.');
        if (dot <= 0 || !leaf[(dot + 1)..].Equals("mf", StringComparison.OrdinalIgnoreCase)
            && !leaf[(dot + 1)..].Equals("zmx", StringComparison.OrdinalIgnoreCase)) return false;
        file = leaf[..dot];
        return true;
    }
}
