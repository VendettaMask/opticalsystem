using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class DesignReviewWindow
{
    private sealed record Entry(int Index, DesignOptionDto Data);
    private readonly DataGrid _grid = new()
    {
        Name = "DesignResults", AutoGenerateColumns = false, IsReadOnly = true, CanUserResizeColumns = true,
        SelectionMode = DataGridSelectionMode.Single, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = UiDensity.CompactTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight, FrozenColumnCount = 1
    };

    private static string F(double? x, string fmt = "0.###") =>
        x?.ToString(fmt, CultureInfo.InvariantCulture) ?? "—";

    private static string Supply(DesignGlassDto g) => g.Stock is int stock ? Format("库存 {0}", stock) : g.Status switch
    {
        0 => Text("标准"), 1 => Text("首选"), 3 => Text("特殊"), 4 => Text("熔融"), _ => "—"
    };

    private void BuildColumns()
    {
        void Column(string title, int width, Func<DesignOptionDto, string> value, bool label = false)
        {
            _grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = Text(title), MinWidth = width, Width = label
                    ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
                CellTemplate = new FuncDataTemplate<Entry>((row, _) =>
                {
                    if (row is null) return new TextBlock();
                    string content = value(row.Data);
                    var cell = new TextBlock
                    {
                        Text = content, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
                        TextAlignment = label ? TextAlignment.Left : TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis,
                        FontWeight = label ? FontWeight.SemiBold : FontWeight.Normal
                    };
                    ToolTip.SetTip(cell, content);
                    return cell;
                })
            });
        }
        Column(_glass ? "候选玻璃" : "候选面", _glass ? 164 : 132,
            r => r.Glass?.Name ?? $"S{r.Surface}   {r.Label}", true);
        Column("评分", 68, r => F(r.Score, "0.00"));
        Column("RMS (µm)", 88, r => F(r.Rms, "0.0000"));
        Column("改善 (%)", 88, r => F(r.GainPercent, "+0.00;-0.00;0.00"));
        if (_glass)
        {
            Column("nd", 78, r => F(r.Glass?.IndexD, "0.00000"));
            Column("Vd", 62, r => F(r.Glass?.Abbe, "0.00"));
            Column("内透过率 (%)", 100, r => F(r.Glass?.TransmissionPercent));
            Column("供应", 86, r => Supply(r.Glass!));
            Column("相对成本", 80, r => F(r.Glass?.Cost));
            Column("单价", 70, r => F(r.Glass?.Quote));
            Column("α (ppm/K)", 88, r => F(r.Glass?.Alpha));
            Column("dn/dT (ppm/K)", 120, r => F(r.Glass?.DnDt));
        }
        else
        {
            Column("去除量 (µm)", 114, r => F(r.Departure));
            Column("斜率差 (×10⁻³)", 132, r => F(r.Slope));
            Column("敏感度 (µm)", 116, r => F(r.Sensitivity, "0.0000"));
        }
        Column("调焦量 (mm)", 120, r => F(r.FocusShift, "0.00000"));
        Column("焦距变化 (%)", 128, r => F(r.FocalChangePercent));
    }

    private void Present(DesignReviewDto result)
    {
        _review = result;
        _baseline.Text = Format("原始 RMS {0} µm    同条件基准 {1} µm    {2} 个结构    {3} 个候选，试算 {4} 个，保留 {5} 个",
            F(result.OriginalRms, "0.0000"), F(result.ReferenceRms, "0.0000"), result.Configurations,
            result.Eligible, result.TrialCount, result.Candidates.Count);
        _excluded.Text = result.Exclusions.Count == 0 ? Text("没有试算失败的候选。")
            : string.Join(Environment.NewLine, result.Exclusions.Select(note =>
            {
                int split = note.IndexOf(" · ", StringComparison.Ordinal);
                return split < 0 ? Text(note) : note[..(split + 3)] + Text(note[(split + 3)..]);
            }));
        _grid.ItemsSource = result.Candidates.Select((r, i) => new Entry(i, r)).ToArray();
        bool any = result.Candidates.Count > 0;
        _pages.SelectedIndex = any || result.Exclusions.Count == 0 ? 0 : 1;
        if (any) _grid.SelectedIndex = 0;
        _message.Text = any ? Text("改善率相对同条件基准计算。应用后可撤销。")
            : Text(_glass ? "没有符合条件的玻璃。请检查当前目录、供货清单或筛选上限。" : "未找到满足加工限制且能改善像质的表面。");
        ShowDetails();
    }

    private static string GlassLine(DesignGlassDto g) =>
        Format("{0}    nd {1}    Vd {2}    内透过率 {3}%    α {4}    dn/dT {5} ppm/K    相对成本 {6}    {7}    单价 {8}",
            g.Name, F(g.IndexD, "0.00000"), F(g.Abbe, "0.00"), F(g.TransmissionPercent), F(g.Alpha), F(g.DnDt),
            F(g.Cost), Supply(g), F(g.Quote));

    private void ShowDetails()
    {
        _apply.IsEnabled = _pages.SelectedIndex == 0 && _review is not null && _grid.SelectedItem is Entry;
        if (!_apply.IsEnabled || _grid.SelectedItem is not Entry row) { _details.Text = ""; return; }
        var r = row.Data;
        string values = r.Glass is null
            ? Format("S{0}  偶次非球面    A4 {1} mm⁻³    A6 {2} mm⁻⁵    调焦量 {3} mm",
                r.Surface, F(r.A4, "G8"), F(r.A6, "G8"), F(r.FocusShift, "G7"))
            : GlassLine(_review!.OriginalGlass!) + Environment.NewLine + GlassLine(r.Glass) + Environment.NewLine
                + Format("S{0}  优化前 RMS {1} µm    前后半径 {2} / {3} mm    调焦量 {4} mm",
                    r.Surface, F(r.BeforeOptimization, "0.0000"), F(r.FrontRadius, "G8"), F(r.BackRadius, "G8"), F(r.FocusShift, "G7"));
        if (r.GainPercent < 0) values += Environment.NewLine + Text("此方案的 RMS 大于基准，应用后像质会下降。");
        _details.Text = values;
    }

    private Control Method()
    {
        var stack = new StackPanel { Margin = new Thickness(10), Spacing = 12 };
        stack.Children.Add(Note("逐结构追迹正权重视场和波长，按每个视场的多色质心计算 RMS 半径。各结构等权。候选不得减少任一视场、波长的有效光线数。"));
        stack.Children.Add(Note("原始值取自当前处方。基准与候选使用相同的调焦限制和迭代次数。焦距变化取各结构中最大的绝对百分比。调焦范围设为 0 可固定像面。"));
        if (_glass)
        {
            stack.Children.Add(Note("在当前玻璃目录中按折射率、色散和材料属性初筛。替换后可微调所选镜片前后可用的球面曲率。原玻璃也进行相同优化。"));
            stack.Children.Add(Note("综合评分按像质 65% 和材料 35% 计算。材料项包括 nd、Vd、内透过率、供应、价格、膨胀和热光特性。高分表示综合代价更低。"));
            stack.Children.Add(Note("未输入供货清单时，供应显示目录状态，价格使用相对成本。清单中的库存和单价只用于本次比较。缺失项显示为破折号，设定阈值后缺失项不通过。"));
            stack.Children.Add(Note("内透过率按名义中心厚度和波长权重计算。dn/dT 取 20 °C、1 atm 下 d 线相对折射率的中心差分。材料温度项衡量与原玻璃的匹配程度。"));
        }
        else
        {
            stack.Children.Add(Note("分别将标准空气玻璃界面改为偶次非球面，优化 A4、A6。加工指标采用净口径内最小去除体积球面的最大去除量和最大斜率差。"));
            stack.Children.Add(Note("敏感度为单独扰动 A4 使边缘矢高变化 ±1 µm、保持像距时的最大 RMS 增量。评分按像质 75%、去除量 10%、斜率差 5%、敏感度 10% 计算。"));
        }
        return stack;
    }
}
