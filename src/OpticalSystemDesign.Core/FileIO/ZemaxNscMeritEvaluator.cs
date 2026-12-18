using System.Globalization;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.FileIO;

public sealed record ZemaxNscMeritRow(int Number, int Line, string Keyword, double? Value, double Target,
    double Weight, string Unit, string Status, string Detail);

public sealed record ZemaxNscMeritResult(IReadOnlyList<ZemaxNscMeritRow> Rows, int TraceCount)
{
    public bool Complete => Rows.All(r => r.Status is "Evaluated" or "Comment");
}

/// <summary>Read-only evaluation of archived operands against the current one-based NSC object table.</summary>
public static class ZemaxNscMeritEvaluator
{
    public static ZemaxNscMeritResult Evaluate(NonSequentialDocument document, MaterialRegistry materials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(materials);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ComputationCancellation.Current, cancellationToken);
        using var scope = ComputationCancellation.Push(linked.Token);
        ComputationCancellation.ThrowIfCancellationRequested();
        if (document.OriginalDesign is not { MeritFunction.Count: > 0 } original)
            throw new InvalidOperationException("当前场景没有可求值的原件评价函数。");
        var scene = document.Clone();
        var registry = materials.CreateSnapshot();
        var rows = new List<ZemaxNscMeritRow>(original.MeritFunction.Count);
        NonSequentialDocumentTraceResult? trace = null;
        bool cleared = false;
        int traceCount = 0;
        foreach (var record in original.MeritFunction)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            // The archive reader checks all ten fields for finiteness. BLNK
            // retains its original text and still occupies an operand number.
            double Read(int index) => double.Parse(record.Values[index], NumberStyles.Float, CultureInfo.InvariantCulture);
            var target = record.Keyword == "BLNK" ? 0 : Read(6);
            var weight = record.Keyword == "BLNK" ? 0 : Read(7);
            void Add(string status, string detail, double? value = null, string unit = "") =>
                rows.Add(new(rows.Count + 1, record.Line, record.Keyword, value, target, weight, unit, status, detail));
            if (record.Keyword is "BLNK" or "DMFS")
            {
                Add("Comment", record.Keyword == "BLNK" ? string.Join(" ", record.Values) : "默认评价函数标记");
                continue;
            }
            if (record.Keyword == "NSLT")
            {
                // A regular ray trace cannot produce a LightningTrace frame.
                trace = null;
                cleared = false;
                Add("Unsupported", "尚未实现 LightningTrace，后续探测器读数不可用。");
                continue;
            }
            bool changesFrame = record.Keyword == "NSTR" || record.Keyword == "NSDD" && Read(1) <= 0;
            if (changesFrame) trace = null;
            int[] p = new int[6];
            bool valid = true;
            for (int k = 0; k < p.Length; k++)
            {
                var value = Read(k);
                if (value < int.MinValue || value > int.MaxValue || value != Math.Truncate(value)) valid = false;
                else p[k] = (int)value;
            }
            if (!valid)
            {
                if (changesFrame) cleared = false;
                Add("Unsupported", "该行参数不在支持的整数范围内。");
                continue;
            }
            NonSequentialObjectDefinition? item = p[1] > 0 && p[1] <= scene.Objects.Count ? scene.Objects[p[1] - 1] : null;
            switch (record.Keyword)
            {
                case "NSDD" when p is [1, 0, 0, 0, 0, 0]:
                    trace = null;
                    cleared = true;
                    Add("Evaluated", "清空本次评价的全部探测器。", 0);
                    break;
                case "NSTR":
                    if (!cleared)
                    {
                        Add("Blocked", "须先以 NSDD 清空全部探测器，暂不支持多次追迹累加。");
                        break;
                    }
                    cleared = false;
                    if (p is not [1, >= 0, 0, 0, 0, 0 or 1])
                    {
                        Add("Unsupported", "目前支持单组、关闭分束、散射和偏振的普通追迹。");
                        break;
                    }
                    if (p[1] != 0 && item is not { Enabled: true, Parameters: SourceParameters })
                    {
                        Add("Blocked", $"当前对象 {p[1]} 不是启用的光源。");
                        break;
                    }
                    scene.TraceSettings = scene.TraceSettings with
                    {
                        UsePolarization = false,
                        SplitFresnelRays = false,
                        TraceSurfaceScattering = false,
                        CoherentDetection = false,
                        UseUnpolarizedFresnel = false
                    };
                    var request = new NonSequentialDocumentTraceRequest(SourceObjectId: item?.Id,
                        OutputMode: NonSequentialTraceOutputMode.SummaryOnly, SplittingMode: NonSequentialSplittingMode.None);
                    int rays = NonSequentialDocumentTracer.SourceRayCount(scene, request);
                    if (rays == 0)
                    {
                        Add("Blocked", "没有可发射的分析光线。");
                        break;
                    }
                    trace = new NonSequentialDocumentTracer().Trace(scene, registry, request);
                    traceCount++;
                    Add("Evaluated", $"光源 {(item is null ? "全部" : p[1].ToString(CultureInfo.InvariantCulture))}，{rays} 条分析光线。IgEr={p[5]}，追迹失败时停止求值。", 0);
                    break;
                case "NSDD":
                    if (p is not [1, > 0, 0 or -9, 0 or 1 or 2, 0, 0] || p[2] == 0 && p[3] == 1)
                    {
                        if (changesFrame) cleared = false;
                        Add("Unsupported", "支持全部清空、位置或角度总通量，以及矩形探测器像元的 RMS 半径。");
                        break;
                    }
                    if (trace is null)
                    {
                        Add("Blocked", "此前没有成功的探测器追迹。");
                        break;
                    }
                    if (item is not { Enabled: true, Parameters: DetectorRectangleParameters { Polar: null } detector }
                        || trace.Detectors.FirstOrDefault(d => d.DetectorId == item.Id) is not { } frame)
                    {
                        Add("Blocked", $"当前对象 {p[1]} 没有可用的矩形探测器结果。");
                        break;
                    }
                    var metric = DetectorMetric(scene, original, detector, frame, p[2], p[3]);
                    Add(metric.Value.HasValue ? "Evaluated" : "Blocked", metric.Detail, metric.Value, metric.Unit);
                    break;
                // The native reciprocal may retain a default second slot of
                // one. Other auxiliary arguments have no verified meaning.
                case "RECI" when p is [_, 0 or 1, 0, 0, 0, 0]:
                case "OPGT" when p is [_, 0, 0, 0, 0, 0]:
                    if (p[0] < 1 || p[0] > rows.Count || rows[p[0] - 1].Value is not double operand)
                    {
                        Add("Blocked", $"依赖的第 {p[0]} 行没有可用数值。");
                        break;
                    }
                    string unit = rows[p[0] - 1].Unit;
                    if (record.Keyword == "OPGT")
                        Add("Evaluated", $"第 {p[0]} 行下限约束。", Math.Min(operand, target), unit);
                    else if (operand == 0 || !double.IsFinite(1 / operand))
                        Add("Blocked", $"第 {p[0]} 行无有限倒数。");
                    else Add("Evaluated", $"第 {p[0]} 行的倒数。", 1 / operand, unit.Length > 0 ? "1/" + unit : "");
                    break;
                case "FREZ" when p is [1, > 0, 1 or 4 or 5, >= 1 and <= 3, 0, 0]:
                    if (item?.Parameters is not FreeformZParameters profile)
                    {
                        Add("Blocked", $"当前对象 {p[1]} 不是旋转自由曲面。");
                        break;
                    }
                    double raw = Dimension(profile, p[2]) / ZemaxZmxReader.MillimetersPerUnit(original.LensUnit);
                    double bounded = p[3] switch { 2 => Math.Min(raw, target), 3 => Math.Max(raw, target), _ => raw };
                    Add("Evaluated", $"对象 {p[1]}，约束前 {raw:G12}，模式 {p[3]}。", bounded, original.LensUnit.ToLowerInvariant());
                    break;
                default:
                    Add("Unsupported", "尚未实现该操作数或参数组合。");
                    break;
            }
        }
        return new(rows.AsReadOnly(), traceCount);
    }

    // Evaluate stationary points of every cubic segment, including extrema
    // between the saved knots. The display tessellation is not used.
    internal static double Dimension(FreeformZParameters profile, int data)
    {
        if (data == 1) return profile.Points[^1].Z;
        bool minimum = data == 4;
        double extreme = minimum ? profile.Points.Min(p => p.Radius) : profile.Points.Max(p => p.Radius);
        for (int i = 0; i < profile.Pieces.Count; i++)
        {
            var s = profile.Pieces[i];
            double width = profile.Points[i + 1].Z - profile.Points[i].Z;
            void Include(double t)
            {
                if (t > 0 && t < width)
                    extreme = minimum ? Math.Min(extreme, s.At(t)) : Math.Max(extreme, s.At(t));
            }
            if (s.D == 0)
            {
                if (s.C != 0) Include(-s.B / (2 * s.C));
                continue;
            }
            double discriminant = s.C * s.C - 3 * s.D * s.B;
            if (discriminant < 0) continue;
            double q = -s.C - Math.CopySign(Math.Sqrt(discriminant), s.C);
            Include(q / (3 * s.D));
            if (q != 0) Include(s.B / q);
        }
        return extreme;
    }

    private static (double? Value, string Unit, string Detail) DetectorMetric(NonSequentialDocument scene,
        ZemaxNscOriginalDesign original, DetectorRectangleParameters detector, NonSequentialDetectorFrame frame,
        int pixel, int data)
    {
        bool angular = data == 2, photometric = original.SourceUnit == "L";
        var bands = angular ? frame.AngularPowerByWavelength : frame.PowerByWavelength;
        if (bands is null) return (null, "", "探测器没有角度数据。");
        double scale = ZemaxZmxReader.MillimetersPerUnit(original.LensUnit);
        var moments = new NonSequentialMomentAccumulator();
        foreach (var (number, powers) in bands)
        {
            if (photometric && (number < 1 || number > scene.Wavelengths.Count))
                return (null, "", "探测器缺少该波段的光度换算信息。");
            double gain = photometric ? 683 * NonSequentialColorimetry.Response(scene.Wavelengths[number - 1].Nanometers).Y : 1;
            for (int y = 0; y < detector.PixelsY; y++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < detector.PixelsX; x++)
                {
                    double flux = powers[y * detector.PixelsX + x] * gain;
                    if (flux == 0) continue;
                    if (pixel == 0) { moments.Add(0, 0, flux); continue; }
                    double u = (x + .5) / detector.PixelsX, v = (y + .5) / detector.PixelsY;
                    if (angular)
                    {
                        double solid = NonSequentialDetectorAngles.PixelSolidAngle(detector, x, y);
                        if (!(solid > 0)) return (null, "", "有光通量的像元缺少有效立体角。");
                        moments.Add(detector.AngularXMinDegrees + u * (detector.AngularXMaxDegrees - detector.AngularXMinDegrees),
                            detector.AngularYMinDegrees + v * (detector.AngularYMaxDegrees - detector.AngularYMinDegrees), flux / solid);
                    }
                    else
                    {
                        // Every rectangular pixel has the same area, so the
                        // common area factor cancels in normalized moments.
                        moments.Add((u - .5) * detector.WidthMillimeters / scale, (v - .5) * detector.HeightMillimeters / scale, flux);
                    }
                }
            }
        }
        var result = moments.Snapshot();
        if (pixel == 0) return (result.PowerWatts, photometric ? "lm" : "W", angular ? "角度域总通量。" : "位置域总通量。");
        if (result.PowerWatts <= 0) return (null, "", "无有效入射通量，无法计算质心和半径。");
        return (result.RmsRadiusMillimeters, angular ? "°" : original.LensUnit.ToLowerInvariant(),
            angular ? "按单位立体角通量加权的像元角度 RMS 半径。" : "按像元通量加权的位置 RMS 半径。");
    }
}
