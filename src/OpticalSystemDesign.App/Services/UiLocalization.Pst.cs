namespace OpticalSystemDesign.App.Services;

internal static partial class UiLocalization
{
    private static void AddPstTexts(Action<string, string, string> add)
    {
        add("PST 扫描与溯源", "PST Scan and Origins", "PST スキャンと経路寄与");
        add("扫描", "Scan", "スキャン");
        add("组", "Group", "グループ");
        add("段", "Segment", "区間");
        add("命中数", "Hits", "ヒット数");
        add("类别", "Category", "分類");
        add("面", "Face", "面");
        add("对象", "Object", "オブジェクト");
        add("相互作用", "Interaction", "相互作用");
        add("探测器面积 (m²)", "Detector area (m²)", "検出器面積 (m²)");
        add("采样峰值 PST", "Sampled peak PST", "標本ピーク PST");
        add("峰值 θ (°)", "Peak θ (°)", "ピーク θ (°)");
        add("峰值 φ (°)", "Peak φ (°)", "ピーク φ (°)");
        add("峰值命中数", "Peak hits", "ピークのヒット数");
        add("扫描方向数", "Scan directions", "スキャン方向数");
        add("探测器实际对象编号", "Detector object number", "検出器の実オブジェクト番号");
        add("入口全局 X (mm)", "Entrance global X (mm)", "入口のグローバル X (mm)");
        add("入口全局 Y (mm)", "Entrance global Y (mm)", "入口のグローバル Y (mm)");
        add("入口全局 Z (mm)", "Entrance global Z (mm)", "入口のグローバル Z (mm)");
        add("入口 XY 圆半径 (mm)", "Entrance XY circle radius (mm)", "入口 XY 円の半径 (mm)");
        add("起始 θ（从 +Z，°）", "Start θ (from +Z, °)", "開始 θ (+Z から、°)");
        add("终止 θ（从 +Z，°）", "End θ (from +Z, °)", "終了 θ (+Z から、°)");
        add("θ 步长 (°)", "θ step (°)", "θ 間隔 (°)");
        add("起始 φ（+X 朝 +Y，°）", "Start φ (+X toward +Y, °)", "開始 φ (+X から +Y、°)");
        add("均匀方位数", "Uniform azimuth count", "等間隔の方位数");
        add("光束法向辐照度 (W/m²)", "Beam-normal irradiance (W/m²)", "光束垂直面の放射照度 (W/m²)");
        add("每方向射线数 N", "Rays per direction N", "方向ごとの光線数 N");
        add("相对强度截止值", "Relative intensity cutoff", "相対強度の打切り値");
        add("局部加密峰值 θ/φ", "Refine sampled peak θ/φ", "標本ピークの θ/φ を細分化");
        add("复核峰值方向采样", "Check peak sampling stability", "ピーク方向の標本安定性を確認");
        add("路径筛选（空=全部到达功率）", "Path filter (empty = all arrivals)", "経路フィルター (空欄＝全到達光)");
        add("采样稳定性", "Sampling stability", "標本安定性");
        add("溯源", "Origins", "経路寄与");
        add("代表路径", "Representative paths", "代表経路");
        add("截止强度", "Intensity cutoff", "打切り強度");
        add("入口辐照度 (W/m²)", "Entrance irradiance (W/m²)", "入口の放射照度 (W/m²)");
        add("发射功率 (W)", "Launched power (W)", "放射パワー (W)");
        add("探测功率 (W)", "Detector power (W)", "検出パワー (W)");
        add("筛选功率 (W)", "Filtered power (W)", "選択経路パワー (W)");
        add("截断功率 (W)", "Truncated power (W)", "打切りパワー (W)");
        add("截断功率归一值", "Normalized truncated power", "正規化打切りパワー");
        add("声明增益 (W)", "Declared gain (W)", "宣言された利得 (W)");
        add("局部加密", "Local refinement", "局所細分化");
        add("首个相关对象", "First relevant object", "最初の関連オブジェクト");
        add("到达功率 (W)", "Arriving power (W)", "到達パワー (W)");
        add("PST 贡献", "PST contribution", "PST 寄与");
        add("功率占比", "Power fraction", "パワー比率");
        add("代表路径总段数", "Full path segments", "経路全体の区間数");
        add("无反射或散射", "No reflection or scatter", "反射・散乱なし");
        add("一次反射", "One reflection", "1 回反射");
        add("多次反射", "Multiple reflections", "複数回反射");
        add("起点 X (mm)", "Start X (mm)", "始点 X (mm)");
        add("起点 Y (mm)", "Start Y (mm)", "始点 Y (mm)");
        add("起点 Z (mm)", "Start Z (mm)", "始点 Z (mm)");
        add("终点 X (mm)", "End X (mm)", "終点 X (mm)");
        add("终点 Y (mm)", "End Y (mm)", "終点 Y (mm)");
        add("终点 Z (mm)", "End Z (mm)", "終点 Z (mm)");
    }
}
