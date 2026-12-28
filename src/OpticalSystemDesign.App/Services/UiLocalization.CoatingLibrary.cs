namespace OpticalSystemDesign.App.Services;

internal static partial class UiLocalization
{
    private static void AddCoatingLibraryTexts(Action<string, string, string> add)
    {
        add("膜层库", "Coating Library", "コーティングライブラリ");
        add("打开膜层库", "Open Coating Library", "コーティングライブラリを開く");
        add("用户膜层库", "Personal coating library", "ユーザーコーティングライブラリ");
        add("搜索膜系或表面", "Search coatings or surfaces", "コーティングまたは面を検索");
        add("全部膜系", "All coatings", "すべてのコーティング");
        add("当前工程", "Current project", "現在のプロジェクト");
        add("工程文件", "Project file", "プロジェクトファイル");
        add("我的膜层", "My coatings", "マイコーティング");
        add("内置示例", "Built-in examples", "内蔵サンプル");
        add("内置膜系", "Built-in coating", "内蔵コーティング");
        add("导入膜系", "Import coating", "膜系を読み込む");
        add("导出 CSV", "Export CSV", "CSV 出力");
        add("起始 (nm)", "Start (nm)", "開始 (nm)");
        add("终止 (nm)", "End (nm)", "終了 (nm)");
        add("步长 (nm)", "Step (nm)", "間隔 (nm)");
        add("入射角 (°)", "Incidence (°)", "入射角 (°)");
        add("查询波长 (nm)", "Probe (nm)", "照会波長 (nm)");
        add("系统波长", "System wavelengths", "システム波長");
        add("查询", "Evaluate", "照会");
        add("透过率", "Transmittance", "透過率");
        add("反射率", "Reflectance", "反射率");
        add("吸收率", "Absorptance", "吸収率");
        add("光谱", "Spectrum", "スペクトル");
        add("逐波长数据", "Wavelength data", "波長別データ");
        add("膜层结构", "Layer stack", "膜構成");
        add("层号", "Layer", "層番号");
        add("厚度 (nm)", "Thickness (nm)", "膜厚 (nm)");
        add("个波长", "wavelengths", "波長点");
        add("单角度功率表", "Single-angle power table", "単一角度のパワー表");
        add("离散分光膜", "Discrete beam splitter", "離散波長の分光膜");
        add("理想无损膜", "Ideal lossless coating", "理想無損失膜");
        add("固定功率", "Constant power coefficients", "固定パワー係数");
        add("按 Enter 或点击查询以更新光谱。", "Press Enter or Evaluate to update the spectrum.", "Enter または照会でスペクトルを更新します。");
        add("没有匹配的膜系。", "No matching coatings.", "該当する膜系がありません。");
        add("正在读取膜层库…", "Reading coating library…", "ライブラリを読込中…");
        add("正在读取膜系…", "Reading coating…", "膜系を読込中…");
        add("正在导入膜系…", "Importing coating…", "膜系をインポート中…");
        add("正在计算光谱…", "Computing spectrum…", "スペクトルを計算中…");
        add("正在导出光谱…", "Exporting spectrum…", "スペクトルを出力中…");
        add("只显示工程中的离散波长，未定义的波长不插值。", "Only the tabulated wavelengths are defined. No interpolation.", "表にある波長のみ表示します。補間は行いません。");
        add("入射角固定，表内按波长线性插值。", "The angle is fixed. Wavelengths between table rows use linear interpolation.", "入射角は固定です。表の波長間は線形補間します。");
        add("该模型的功率与波长、角度无关。", "Power coefficients are independent of wavelength and angle.", "パワー係数は波長と角度に依存しません。");
        add("整片响应，包含背面。", "Whole plate including the rear surface.", "裏面を含む基板全体の応答です。");
        add("T 为进入基底的功率，A 为有限膜层的吸收。", "T enters the substrate. A is absorption in the finite layers.", "T は基板への透過率、A は有限膜層の吸収率です。");
        add("阴影区沿用材料表端点值", "Shaded regions use material table endpoints", "網掛け領域には材料表の端点値を使用");
        add("不透明反射镜，未反射的功率计入吸收。", "Opaque mirror. Unreflected power is absorbed.", "不透明ミラーです。未反射のパワーは吸収されます。");
        add("采样来源", "Sample type", "データ種別");
        add("原始采样", "Source", "元データ");
        add("插值", "Interpolated", "補間");
    }
}
