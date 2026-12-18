using System.Globalization;
using System.Text;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class NonSequentialPstScanAnalysis : BaseAnalysis
{
    public const string Key = "Non-Sequential PST Scan";
    private readonly NonSequentialDocument _document;
    private readonly NonSequentialPstOptions _options;

    public NonSequentialPstScanAnalysis(Optic optic, NonSequentialDocument? document = null,
        NonSequentialPstOptions? options = null) : base(optic)
    {
        _document = (document ?? StarOptProjectStore.CreateDefaultNonSequentialDocument(optic)).Clone();
        _options = options ?? new(DetectorNumber: _document.Objects.Select((o, i) => (Object: o, Number: i + 1))
            .FirstOrDefault(p => NonSequentialPstScan.IsEligibleDetector(p.Object)).Number);
    }

    public override string Name => Key;

    public override AnalysisData GenerateData()
    {
        if (!_document.Objects.Any(NonSequentialPstScan.IsEligibleDetector))
            return AnalysisData.Unavailable(Name, "PST 需要启用的吸收式平面矩形探测器。");
        var result = NonSequentialPstScan.Run(_document, Optic.Materials, _options);
        static string N(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
        static IReadOnlyList<string> Row(params string[] cells) => cells;
        AnalysisTable Samples(IEnumerable<NonSequentialPstSample> samples) => new(
            ["θ (°)", "φ (°)", "PST", "筛选功率 (W)", "命中数", "射线数", "截止强度", "截断功率归一值",
                "截断功率 (W)", "入口辐照度 (W/m²)", "发射功率 (W)", "探测功率 (W)", "声明增益 (W)", "局部加密"],
            samples.Select(s => Row(N(s.Direction.Theta), N(s.Direction.Phi), N(s.Pst), N(s.SelectedPower),
                s.Hits.ToString(CultureInfo.InvariantCulture), s.Rays.ToString(CultureInfo.InvariantCulture), N(s.Cutoff),
                N(s.TruncatedPower / (result.DetectorAreaSquareMeters * s.IncidentIrradiance)),
                N(s.TruncatedPower), N(s.IncidentIrradiance), N(s.LaunchedPower), N(s.DetectorPower),
                N(s.DeclaredGain), s.Refined ? "是" : "否")).ToArray());
        var scan = Samples(result.Samples);
        var origins = new AnalysisTable(["类别", "首个相关对象", "面", "到达功率 (W)", "PST 贡献", "功率占比", "命中数", "代表路径总段数"],
            result.Origins.Select(o => Row(o.Category, o.ObjectNumber.ToString(CultureInfo.InvariantCulture),
                o.FaceNumber.ToString(CultureInfo.InvariantCulture), N(o.Power),
                N(o.Power / (result.DetectorAreaSquareMeters * result.Peak.IncidentIrradiance)),
                result.Peak.SelectedPower > 0 ? N(o.Power / result.Peak.SelectedPower) : "—",
                o.Hits.ToString(CultureInfo.InvariantCulture), o.FullSegmentCount.ToString(CultureInfo.InvariantCulture))).ToArray());
        var numbers = _document.Objects.Select((o, i) => (o.Id, Number: i + 1)).ToDictionary(o => o.Id, o => o.Number);
        var paths = new AnalysisTable(["组", "段", "对象", "面", "相互作用", "起点 X (mm)", "起点 Y (mm)", "起点 Z (mm)",
            "终点 X (mm)", "终点 Y (mm)", "终点 Z (mm)", "功率 (W)", "波长 (nm)"],
            result.Origins.SelectMany((o, group) => o.Representative.Select((s, segment) => Row(
                (group + 1).ToString(CultureInfo.InvariantCulture), (segment + 1).ToString(CultureInfo.InvariantCulture),
                (s.ObjectId is Guid id ? numbers.GetValueOrDefault(id) : 0).ToString(CultureInfo.InvariantCulture),
                s.FaceNumber.ToString(CultureInfo.InvariantCulture), s.InteractionKind?.ToString() ?? "—",
                N(s.Start.X), N(s.Start.Y), N(s.Start.Z), N(s.End.X), N(s.End.Y), N(s.End.Z), N(s.Intensity),
                N(s.WavelengthNanometers)))).ToArray());
        var sections = new List<AnalysisReportSection>
        {
            new("PST 扫描", "扫描", "", scan), new("峰值方向路径贡献", "溯源", "W", origins),
            new("峰值方向代表路径", "代表路径", "mm / W", paths)
        };
        if (result.Stability.Count > 0) sections.Add(new("峰值方向采样稳定性", "采样稳定性", "", Samples(result.Stability)));
        var report = new StringBuilder("PST 扫描与溯源\n");
        report.AppendLine($"原场景追迹身份：{NonSequentialSceneHasher.ComputeTrace(_document, Optic.Materials)}");
        report.AppendLine($"扫描设置：{System.Text.Json.JsonSerializer.Serialize(_options)}");
        report.AppendLine($"场景追迹设置：{System.Text.Json.JsonSerializer.Serialize(_document.TraceSettings)}");
        report.AppendLine($"场景波长与权重：{System.Text.Json.JsonSerializer.Serialize(_document.Wavelengths)}");
        report.AppendLine($"探测器：{_options.DetectorNumber} — {result.DetectorName}；ID：{result.DetectorId}；面积：{N(result.DetectorAreaSquareMeters)} m²");
        report.AppendLine($"入口：全局 XY 平面；中心 ({N(_options.EntranceX)}, {N(_options.EntranceY)}, {N(_options.EntranceZ)}) mm；半径 {N(_options.EntranceRadius)} mm");
        report.AppendLine($"θ 从全局 +Z 起算；φ 从 +X 朝 +Y 起算；光线沿该方向向场景传播。法向于光束的辐照度：{N(_options.Irradiance)} W/m²；随机种子：{_options.Seed}。");
        report.AppendLine($"路径筛选：{(string.IsNullOrWhiteSpace(_options.PathFilter) ? "全部到达路径（含直接光与正常成像光）" : _options.PathFilter)}");
        report.AppendLine($"测试光源实际对象编号：{_document.Objects.Count + 1}；原有对象编号保持不变。");
        report.AppendLine("PST = 筛选到达功率 / 探测器实际面积 / 入口平面辐照度；入口平面辐照度 = 光束法向辐照度 × cos θ。保留场景波长、谱权重、偏振、分支、散射与追迹限制；原场景光源仅在独立计算副本中停用。");
        report.AppendLine($"采样峰值：θ={N(result.Peak.Direction.Theta)}°，φ={N(result.Peak.Direction.Phi)}°，PST={N(result.Peak.Pst)}。局部加密不证明全局最大值。");
        report.AppendLine("溯源按首个散射对象/面分组；无散射时按首个反射对象/面分组；无反射或散射记为对象 0。对象 -1 为同类别溢出合并，功率仍完整计入。每组显示到达功率最大的实际路径，最多显示前 256 段；总段数单独列出。相互作用类型来自追迹事件，不自动推断鬼像或机械杂散光。");
        report.AppendLine("稳定性协议：N、2N（同截止值）、2N（截止值/10），其余输入保持相同。截止值为 0 时仅执行前两项。该复核没有统计置信度或自动通过判据；零命中不证明不存在杂散光。");
        if (result.Stability.Count > 1)
        {
            for (int i = 1; i < result.Stability.Count; i++)
            {
                double a = result.Stability[i - 1].Pst, b = result.Stability[i].Pst;
                string difference = Math.Max(Math.Abs(a), Math.Abs(b)) > 0
                    ? N(Math.Abs(a - b) / Math.Max(Math.Abs(a), Math.Abs(b))) : "未定义（两项均为零）";
                report.AppendLine($"复核 {i} 与前项的 PST 相对变化：{difference}。");
            }
        }
        report.AppendLine("截断功率是全场景未继续追迹的功率；归一值用于观察可能遗漏的量级，不是所选探测器的已测贡献。声明功率增益非零时不能将其视为被动系统上界。");
        foreach (var section in sections)
        {
            report.AppendLine().AppendLine(section.Title).AppendLine(string.Join('\t', section.Table.Columns));
            foreach (var row in section.Table.Rows) report.AppendLine(string.Join('\t', row));
        }
        var axial = result.Samples.FirstOrDefault(s => s.Direction.Theta == 0);
        var curveSamples = result.Samples.Any(s => s.Direction.Theta > 0)
            ? result.Samples.Where(s => s.Direction.Theta > 0) : result.Samples;
        var series = curveSamples.GroupBy(s => s.Direction.Phi).OrderBy(g => g.Key).Select(g => new AnalysisSeries(
            "θ (°)", "PST", (axial is not null && !g.Contains(axial) ? g.Prepend(axial) : g)
                .OrderBy(s => s.Direction.Theta).Select(s => new AnalysisPoint(s.Direction.Theta, s.Pst)).ToArray(),
            Name: $"φ = {g.Key.ToString("G6", CultureInfo.InvariantCulture)}°", ShowMarkers: true,
            XQuantity: AnalysisAxisQuantity.Angle, XUnit: AnalysisAxisUnit.Degree,
            YQuantity: AnalysisAxisQuantity.IrradianceRatio, YUnit: AnalysisAxisUnit.Dimensionless)).ToArray();
        return new(Name, new Dictionary<string, object>
        {
            ["探测器对象"] = _options.DetectorNumber,
            ["探测器面积 (m²)"] = result.DetectorAreaSquareMeters,
            ["采样峰值 PST"] = result.Peak.Pst,
            ["峰值 θ (°)"] = result.Peak.Direction.Theta,
            ["峰值命中数"] = result.Peak.Hits,
            ["峰值 φ (°)"] = result.Peak.Direction.Phi,
            ["扫描方向数"] = result.Samples.Count
        }, SeriesList: series, PlotOptions: new(YMinimum: 0,
            YMaximum: result.Peak.Pst > 0 ? result.Peak.Pst * 1.1 : 1,
            ShowLegend: series.Length is > 1 and <= 12),
            Table: scan, ReportText: report.ToString(), ReportSections: sections);
    }
}
