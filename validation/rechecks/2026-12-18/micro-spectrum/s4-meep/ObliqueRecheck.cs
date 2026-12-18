using System.Text.Json;

static partial class ObliqueCheck
{
    // Separate a solver change from a change in reference sampling. Compare
    // both product versions against each reference on the same eligible points.
    static string PairWithBaseline(string html, List<string> results)
    {
        var baseline = File.ReadLines("baseline.csv").Skip(1).Select(line => line.Split(','))
            .Where(p => p[1] == "Meep").ToDictionary(p => (p[0], p[2]));
        var lines = new List<string> {
            "case,nm,old_T,old_R,new_T,new_R,old_Meep_T,old_Meep_R,matched_Meep_T,matched_Meep_R," +
            "old_resolved,new_resolved,old_reference_ok,matched_reference_ok,common_old,common_matched"
        };
        var before = new Dictionary<string, double[]>();
        foreach (string line in results.Skip(1))
        {
            var post = line.Split(',');
            var pre = baseline[(post[0], post[2])];
            static bool Valid(string[] p) => bool.Parse(p[19]) && bool.Parse(p[20]) && p[9] != "nonfinite";
            bool both = bool.Parse(pre[18]) && bool.Parse(post[18]);
            lines.Add(string.Join(",", post[0], post[2], pre[3], pre[4], post[3], post[4],
                pre[5], pre[6], post[5], post[6], pre[18], post[18], Valid(pre), Valid(post),
                both && Valid(pre), both && Valid(post)));
            if (both && Valid(post))
                before.Add($"{post[0]}/{post[2]}", [double.Parse(pre[3]), double.Parse(pre[4])]);
        }
        if (lines.Count != baseline.Count + 1) throw new InvalidDataException("Different sample selection");
        File.WriteAllLines("report/paired.csv", lines);

        return html.Replace("斜入射 · 光谱对照", "斜入射 FDTD · 修正前后")
            .Replace("斜入射对照结果", "修正后与 Meep 的对照结果")
            .Replace("Meep · 三维", "Meep · 对齐网格")
            .Replace("S4 同步计算全部 301 点。", "灰色空心点为两版都通过检查的旧版结果。")
            .Replace("相同结构与角度的 RCWA 仅列一次。Meep-YZ 为沿 X 不变时的二维复算，三维空场异常的点仅留作排查。一维光栅取 25 阶，二维阵列取 3 阶。",
                "两版均以同一组 Meep 结果为参考。× 表示修正后仍未通过比较条件。")
            .Replace("const groups={};", $"const before={JsonSerializer.Serialize(before)};const groups={{}};")
            .Replace("C# '+(s4?'RCWA':'FDTD')", "修正后 · C# FDTD'")
            .Replace("<span class=\"ref\"", "<span style=\"color:#65758b\">○ 修正前</span><span class=\"ref\"")
            .Replace("const f=v=>", "const old=before[m.value+'/'+p.w];const f=v=>")
            .Replace("<span>C#　'+f(p.v[metric])", "<span>原　'+f(old?.[metric])+'</span><span>现　'+f(p.v[metric])")
            .Replace("if(valid){line(x,Z(0)", """
                const old=before[id+'/'+p.w];
                if(old)h+='<circle cx="'+x+'" cy="'+Y(old[metric])+'" r="7" stroke="#65758b" stroke-width="2" fill="none"/>';
                if(valid){line(x,Z(0)
                """);
    }
}
