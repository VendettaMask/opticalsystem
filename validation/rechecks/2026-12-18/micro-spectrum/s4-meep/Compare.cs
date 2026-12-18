using OpticalSystemDesign.MicroOptics;

static class Compare
{
    private static double ReadValue(string s) => s.ToLowerInvariant() switch
    {
        "+nan.0" or "-nan.0" or "-nan" or "nan" or "inf" or "-inf" or "+inf.0" or "-inf.0" => double.NaN,
        _ => double.Parse(s)
    };

    static Dictionary<int, string[]> Read(string file, int columns, int[] expected)
    {
        var rows = File.ReadLines(file).Select(line => line.Split(',')).ToDictionary(r => int.Parse(r[0]));
        if (!rows.Keys.Order().SequenceEqual(expected) || rows.Values.Any(r => r.Length != columns))
            throw new InvalidDataException($"Unexpected format or wavelengths in {file}");
        return rows;
    }

    public static void Run(MicroOpticsExamples.Model[] models, bool controls)
    {
        var spectrum = new List<string> { "id,reference,nm,product_T,product_R,reference_T,reference_R,abs_T,abs_R,status" };
        var stats = new List<string> { "id,reference,used,total,mean_abs_T,max_abs_T,max_T_nm,mean_abs_R,max_abs_R,max_R_nm" };
        int[] band = Enumerable.Range(450, 301).ToArray();
        foreach (var model in models)
        foreach (var reference in new[] { "S4", "Meep", "S4-matched", "S4-n25", "Meep-fine" })
        {
            var id = model.Id;
            bool s4 = reference.StartsWith("S4", StringComparison.Ordinal);
            bool fine = reference == "Meep-fine";
            if (fine && (!controls || id is not ("pillars" or "disks"))) continue;
            if (reference.StartsWith("S4-", StringComparison.Ordinal) &&
                (!controls || !id.EndsWith("-grating", StringComparison.Ordinal))) continue;
            var nm = s4 ? band : ReferenceInputs.Wavelengths;
            string suffix = reference switch
            {
                "S4-matched" => "-matched", "S4-n25" => "-n25", "Meep-fine" => "-fine", _ => ""
            };
            var product = Read($"{id}-{(s4 ? "Rcwa" : fine ? "fine-Fdtd" : "Fdtd")}.csv", 4, band);
            var x = s4 ? Read($"results/{id}{suffix}-S4.csv", 5, nm) : Read($"results/{id}{suffix}-x.csv", 3, nm);
            var y = s4 || ReferenceInputs.Symmetric(model.Scene) ? x : Read($"results/{id}{suffix}-y.csv", 3, nm);
            var errors = new List<(int Nm, double T, double R)>();
            foreach (var w in nm)
            {
                var p = product[w];
                double t = ReadValue(p[1]), r = ReadValue(p[2]);
                double tx = ReadValue(x[w][1]), ty = ReadValue(y[w][s4 ? 3 : 1]);
                double rx = ReadValue(x[w][2]), ry = ReadValue(y[w][s4 ? 4 : 2]);
                double rt = (tx + ty) / 2, rr = (rx + ry) / 2;
                bool suspect = tx + rx > 1.01 || ty + ry > 1.01 ||
                    Math.Min(Math.Min(tx, ty), Math.Min(rx, ry)) < -1e-10;
                string status = !double.IsFinite(t + r + rt + rr) ? "nonfinite" :
                    !bool.Parse(p[3]) ? "product-unresolved" :
                    suspect ? "reference-power" : "compared";
                string delta = ",";
                if (status == "compared")
                {
                    double dt = Math.Abs(t - rt), dr = Math.Abs(r - rr);
                    errors.Add((w, dt, dr));
                    delta = $"{dt:R},{dr:R}";
                }
                spectrum.Add($"{id},{reference},{w},{t:R},{r:R},{rt:R},{rr:R},{delta},{status}");
            }
            if (errors.Count == 0) throw new InvalidDataException($"No comparable results for {id}/{reference}");
            var tmax = errors.MaxBy(e => e.T);
            var rmax = errors.MaxBy(e => e.R);
            stats.Add($"{id},{reference},{errors.Count},{nm.Length}," +
                      $"{errors.Average(e => e.T):G8},{tmax.T:G8},{tmax.Nm}," +
                      $"{errors.Average(e => e.R):G8},{rmax.R:G8},{rmax.Nm}");
        }
        File.WriteAllLines("comparison.csv", spectrum);
        File.WriteAllLines("summary.csv", stats);
        if (controls) Report.Write(models, spectrum);
        foreach (var row in stats) Console.WriteLine(row);
    }
}
