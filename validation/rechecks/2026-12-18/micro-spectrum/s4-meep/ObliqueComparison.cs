using System.Text.Json;
using OpticalSystemDesign.MicroOptics;

static partial class ObliqueCheck
{
    static void CompareAngles(Case[] cases, bool partialResults, bool matched = false)
    {
        string[] runs = ["ref-50316615879", "ref-50317167608"];
        var results = new List<string> {
            "case,reference,nm,product_T,product_R,reference_T,reference_R,abs_T,abs_R,status,reference_Tp,reference_Rp,reference_Ts,reference_Rs,p_air_front,p_air_back,s_air_front,s_air_back,product_resolved,air_ok,power_ok"
        };
        var summary = new List<string> {
            "case,reference,theta,phi,order,dz_nm,window_fs,used,total,mean_abs_T,max_abs_T,max_T_nm,mean_abs_R,max_abs_R,max_R_nm,all_product_resolved"
        };
        var curves = new Dictionary<string, double?[][]>();
        var names = new Dictionary<string, string>();
        foreach (var c in cases)
        {
            var scene = c.Scene;
            bool longer = scene.TimeWindowFs > 200;
            bool duplicate = longer || scene.MeshStep == 10;
            var id = c.Id;
            var root = matched ? "ref-50322488718" : runs[longer ? 1 : 0];
            if (partialResults && !File.Exists($"{root}/{id}-p-600.csv")) continue;
            string name = scene.Name.Split('·')[0].Trim();
            names.Add(id, $"{name}　θ {scene.IncidenceDegrees}° φ {scene.AzimuthDegrees}°　{scene.MeshStep} nm · {scene.TimeWindowFs} fs");
            foreach (string reference in new[] { "S4", "Meep", "Meep-YZ" })
            {
                if (matched && reference != "Meep") continue;
                bool s4 = reference == "S4";
                bool planar = reference == "Meep-YZ";
                if (planar && !(scene.MaxFourierOrder == 25 && scene.IncidenceDegrees == 30 &&
                    scene.AzimuthDegrees == 90 && (!longer || scene.MeshStep == 10))) continue;
                string path = planar ? $"ref-50318558311/{id}-yz" : $"{root}/{id}";
                if (partialResults && planar && !File.Exists($"{path}-p-600.csv")) continue;
                var productFile = $"product/{id}-{(s4 ? "rcwa" : "fdtd")}.csv";
                if (s4 && duplicate)
                {
                    if (!longer && !File.ReadAllBytes(productFile).SequenceEqual(File.ReadAllBytes(productFile.Replace("-d10-", "-d20-"))))
                        throw new InvalidDataException("RCWA changed with FDTD mesh");
                    continue;
                }
                var product = File.ReadLines(productFile).Select(line => line.Split(',')).ToArray();
                var band = Enumerable.Range(450,301).ToArray();
                if (product.Length != 301 || !product.Select(p => int.Parse(p[0])).SequenceEqual(band))
                    throw new InvalidDataException(productFile);
                var key = $"{id}-{(s4 ? "Rcwa" : "Fdtd")}";
                curves[key] = product.Select(p => new double?[] { double.Parse(p[0]),
                    bool.Parse(p[3]) ? double.Parse(p[1]) : null, bool.Parse(p[3]) ? double.Parse(p[2]) : null }).ToArray();
                int[] wavelengths = s4 ? band : ReferenceInputs.Wavelengths;
                var diffs = new List<(int Nm, double T, double R)>();
                var lines = s4 ? File.ReadAllLines($"{root}/{id}-S4.csv") : [];
                if (s4 && lines.Length != 301) throw new InvalidDataException(id);
                foreach (int nm in wavelengths)
                {
                    double[] Read(string line)
                    {
                        var row = line.Split(',').Select(x => x is "+nan.0" or "-nan.0" or "-nan" ? double.NaN : double.Parse(x)).ToArray();
                        if (row.Length != 5 || row[0] != nm) throw new InvalidDataException($"{id}/{reference} at {nm}");
                        return row;
                    }
                    double[] Meep(string pol) => Read(File.ReadLines($"{path}-{pol}-{nm}.csv").Single());
                    static bool Air(double[] raw) => raw[3] < 0 && raw[4] < 0 && Math.Abs(raw[3] / raw[4] - 1) < .02;
                    var p = s4 ? Read(lines[nm - 450]) : Meep("p");
                    var s = s4 ? new[] { (double)nm, p[3], p[4] } : Meep("s");
                    bool air = s4 || (Air(p) && Air(s));
                    bool power = new[] { p, s }.All(x => x[1] >= -1e-10 && x[2] >= -1e-10 && x[1] + x[2] <= 1.01);
                    var q = product[nm - 450];
                    double t = double.Parse(q[1]), r = double.Parse(q[2]);
                    double rt = (p[1] + s[1]) / 2, rr = (p[2] + s[2]) / 2;
                    string status = !double.IsFinite(t+r+p.Sum()+s.Sum()) ? "nonfinite" :
                        !air ? "reference-air" : !power ? "reference-power" : !bool.Parse(q[3]) ? "product-unresolved" : "compared";
                    string delta = ",";
                    if (status == "compared")
                    {
                        double et = Math.Abs(t-rt), er = Math.Abs(r-rr);
                        diffs.Add((nm, et, er));
                        delta = $"{et:R},{er:R}";
                    }
                    string incident = s4 ? ",,," : $"{p[3]:R},{p[4]:R},{s[3]:R},{s[4]:R}";
                    results.Add($"{id},{reference},{nm},{t:R},{r:R},{rt:R},{rr:R},{delta},{status}," +
                        $"{p[1]:R},{p[2]:R},{s[1]:R},{s[2]:R},{incident},{q[3]},{air},{power}");
                }
                var mt = diffs.DefaultIfEmpty().MaxBy(x => x.T);
                var mr = diffs.DefaultIfEmpty().MaxBy(x => x.R);
                string metrics = diffs.Count == 0 ? ",,,,," :
                    $"{diffs.Average(x=>x.T):G10},{mt.T:G10},{mt.Nm},{diffs.Average(x=>x.R):G10},{mr.R:G10},{mr.Nm}";
                string settings = s4 ? $"{scene.FourierOrder},," : $",{scene.MeshStep},{scene.TimeWindowFs}";
                summary.Add($"{id},{reference},{scene.IncidenceDegrees},{scene.AzimuthDegrees},{settings},{diffs.Count},{wavelengths.Length},{metrics},{product.Count(q=>bool.Parse(q[3]))}");
            }
        }
        string folder = partialResults ? "preview" : "report";
        Directory.CreateDirectory(folder);
        File.WriteAllLines($"{folder}/comparison.csv", results);
        File.WriteAllLines($"{folder}/summary.csv", summary);
        var data = new { curves, names, rows = results.Skip(1).Select(line => string.Join(",",line.Split(',').Take(10))) };
        var html = Report.Template
            .Replace("微纳光学 · 光谱对照","斜入射 · 光谱对照")
            .Replace("正入射　·　双偏振功率平均","斜入射　·　双偏振功率平均")
            .Replace("全部模型的基准结果","斜入射对照结果")
            .Replace("基准采用模型自带阶数和 20 nm 网格。光栅的截断方式对照、25 阶参考和两种圆柱结构的 10 nm 复算可在上方切换。",
                "θ 为入射角，φ 为方位角。网格和采样时间只用于 FDTD。相同结构与角度的 RCWA 仅列一次。Meep-YZ 为沿 X 不变时的二维复算，三维空场异常的点仅留作排查。一维光栅取 25 阶，二维阵列取 3 阶。")
            .Replace("Meep · 20 nm","Meep · 固定角度").Replace("S4 · 默认设置","S4 · 同阶")
            .Replace("'reference-power':", "'reference-air':'空场通量异常','reference-power':")
            .Replace("select('pillars','Meep')","select('disks-a30-f90-d20','Meep')")
            .Replace("模型<select", "工况<select")
            .Replace("'Meep-fine':'Meep · 10 nm'", "'Meep-YZ':'Meep · 二维截面'")
            .Replace("['S4','Meep']", "['S4','Meep','Meep-YZ']")
            .Replace("s4?'Rcwa':ref==='Meep'?'Fdtd':'fine-Fdtd'", "s4?'Rcwa':'Fdtd'")
            .Replace("Meep · 固定角度", "Meep · 三维")
            .Replace("if(groups[id][ref])s.value=ref;draw()", "if(groups[id][ref])s.value=ref;else if(groups[id]['Meep-YZ'])s.value='Meep-YZ';draw()")
            .Replace("__DATA__", JsonSerializer.Serialize(data));
        if (matched) html = PairWithBaseline(html, results);
        File.WriteAllText($"{folder}/spectra.html", html);
        Console.WriteLine($"{summary.Count-1} comparisons, {results.Count-1} sample pairs");
    }
}
