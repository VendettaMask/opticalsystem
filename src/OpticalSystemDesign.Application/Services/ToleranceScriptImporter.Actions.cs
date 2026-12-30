using System.Globalization;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Application.Services;

public static partial class ToleranceScriptImporter
{
    private sealed class ScriptOutputState
    {
        public string File = "";
        public bool Binary, Quiet, Exponential;
        public int Width = 12, Decimals = 6, ZernikeCount;
    }

    private static bool TryAction(string command, string arguments, string[] tokens, ScriptOutputState state,
        ToleranceMeritTableDto? table, int number, int surfaceCount,
        IReadOnlyList<MultiConfigurationOperandRowDto> configurationRows, ToleranceConfigurationSettingsDto? settings,
        out ToleranceScriptActionDto? action, out string? error)
    {
        action = null;
        error = null;
        static bool Numeric(string text, out double value) => double.TryParse(text, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        static bool Quoted(string text, out string label, out string tail)
        {
            label = tail = "";
            if (text.Length < 2 || text[0] != '"' || text.IndexOf('"', 1) is not (>= 1 and var end)) return false;
            label = text[1..end];
            tail = text[(end + 1)..].Trim();
            return true;
        }

        switch (command)
        {
            case "PERTURB":
                if (tokens.Length != 8 || !Integer(tokens[0], out var type)
                    || !Integer(tokens[1], out var surface) || surface < 1 || type != 3 && surface >= surfaceCount - 1
                    || !Integer(tokens[2], out var parameter) || !Integer(tokens[3], out var third) || third != 0
                    || !Integer(tokens[4], out var stat) || stat is < 0 or > 2 || !Numeric(tokens[5], out var span)
                    || (stat == 0 && span is < .01 or > 100)
                    || !Numeric(tokens[6], out var min) || !Numeric(tokens[7], out var max) || min > max)
                { error = "PERTURB 需要类型、表面、参数、0、分布、标准差倍数和有序上下限。"; break; }
                var kind = (type, parameter) switch
                {
                    (0, 0) => ToleranceOperandKind.Thickness,
                    (0, 1) => ToleranceOperandKind.Radius,
                    (0, 2) => ToleranceOperandKind.Conic,
                    (0, 3) => ToleranceOperandKind.ClearSemiDiameter,
                    (1, > 0) => ToleranceOperandKind.AsphereCoefficient,
                    _ => ToleranceOperandKind.Unmapped
                };
                var distribution = stat switch
                {
                    0 => ToleranceDistribution.Normal,
                    1 => ToleranceDistribution.Uniform,
                    _ => ToleranceDistribution.Parabolic
                };
                if (type == 3)
                {
                    var target = configurationRows.FirstOrDefault(row => row.Number == parameter);
                    if (target is null || !target.Kind.IsContinuous() || surface > target.Values.Count
                        || settings?.Scope is not (ToleranceConfigurationScope.Selected or ToleranceConfigurationScope.All)
                        || settings.Scope == ToleranceConfigurationScope.Selected && settings.Configurations?.Contains(surface) != true)
                    { error = "PERTURB 3 需要参与分析的配置号、连续数值行号和 0。"; break; }
                    action = new(ToleranceScriptActionKind.Perturb, StandardDeviations: span,
                        Mce: new(surface, target.Number, target.SurfaceNumber, min, max, Distribution: distribution,
                            Kind: target.Kind, Parameter: target.Parameter));
                    break;
                }
                if (kind == ToleranceOperandKind.Unmapped)
                { error = "该 PERTURB 类型或参数尚未映射。"; break; }
                action = new(ToleranceScriptActionKind.Perturb, StandardDeviations: span,
                    Operand: new(number, true, kind, surface, min, max, distribution, ParameterIndex: type == 1 ? parameter : 0));
                break;
            case "FORMAT":
                var parts = tokens.FirstOrDefault()?.Split('.');
                if (tokens.Length is < 1 or > 2 || parts is not { Length: 2 }
                    || !Integer(parts[0].Length == 0 ? "1" : parts[0], out var width) || width is < 1 or > 128
                    || !Integer(parts[1], out var decimals) || decimals is < 0 or > 30
                    || tokens.Length == 2 && !tokens[1].Equals("EXP", StringComparison.OrdinalIgnoreCase))
                { error = "FORMAT m.n [EXP]"; break; }
                (state.Width, state.Decimals, state.Exponential) = (width, decimals, tokens.Length == 2);
                break;
            case "QUIET":
                if (arguments.ToUpperInvariant() is not ("ON" or "OFF")) { error = "QUIET ON/OFF"; break; }
                state.Quiet = arguments.Equals("ON", StringComparison.OrdinalIgnoreCase);
                break;
            case "OPENFILE":
                if (!Quoted(arguments, out var filename, out var mode) || string.IsNullOrWhiteSpace(filename)
                    || mode.ToUpperInvariant() is not ("TXT" or "BIN"))
                { error = "OPENFILE \"文件名\" TXT/BIN"; break; }
                // Only a display name is retained. A script can never choose an output directory.
                state.File = filename.Replace('\\', '/').Split('/').Last();
                if (!ValidLeaf(state.File)) { error = "输出文件名无效。"; break; }
                state.Binary = mode.Equals("BIN", StringComparison.OrdinalIgnoreCase);
                break;
            case "CLOSEFILE":
                if (arguments != "") { error = "CLOSEFILE"; break; }
                state.File = "";
                state.Binary = false;
                break;
            case "HEADER":
                if (state.File == "" || state.Binary || !Quoted(arguments, out var header, out var extra) || extra.Length != 0)
                { error = "HEADER 需要已打开的文本文件和带引号的标题。"; break; }
                action = new(ToleranceScriptActionKind.Header, Text: header, File: state.File);
                break;
            case "REPORT":
            case "REPORT_NB":
                if (!Quoted(arguments, out var label, out var operand))
                { error = "REPORT 需要带引号的文字。"; break; }
                ToleranceScriptZernikeDto? zernike = null;
                var parameters = operand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                int index = -1;
                if (parameters.Length >= 2 && parameters[0].Equals("SZERNIKE", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Integer(parameters[1], out var term) || term < 0 || term > state.ZernikeCount)
                    { error = "SZERNIKE 必须先计算系数，读取项号不能超过最近计算的项数。"; break; }
                    if (term == 0)
                    {
                        if (parameters.Length != 6 || !Integer(parameters[2], out var field) || field < 1
                            || !Integer(parameters[3], out var wave) || wave < 1
                            || !Integer(parameters[4], out var sampling) || sampling is < 1 or > 5
                            || !Integer(parameters[5], out var terms) || terms is < 1 or > 231)
                        { error = "SZERNIKE 0 视场 波长 采样(1–5) 项数(1–231)"; break; }
                        state.ZernikeCount = terms;
                        zernike = new(0, field, wave, sampling, terms);
                    }
                    else if (parameters.Length == 2) zernike = new(term);
                    else { error = "SZERNIKE 读取系数时只接受一个项号。"; break; }
                }
                else if (!Integer(operand, out index) || index < -1 || index >= 0 && (table is null || index > table.Rows.Count))
                { error = "REPORT 需要带引号的文字和已加载评价表中的行号，0 表示总评价值，-1 表示纯文本。"; break; }
                action = new(ToleranceScriptActionKind.Report, Text: label, OperandNumber: index,
                    Table: index >= 0 ? table : null, Width: state.Width, Decimals: state.Decimals, Exponential: state.Exponential,
                    Zernike: zernike, NoBreak: command == "REPORT_NB", File: state.File, Binary: state.Binary, Quiet: state.Quiet);
                break;
            case "SAVE":
                if (!Integer(arguments, out var id) || id is < 0 or > 9999) { error = "SAVE 0–9999"; break; }
                action = new(ToleranceScriptActionKind.Save, File: $"TSAV{id:D4}.ZMX");
                break;
            default: return false;
        }
        return true;
    }

    internal static bool ValidLeaf(string name) => name.Length is > 0 and <= 200 && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(char.IsControl);
}
