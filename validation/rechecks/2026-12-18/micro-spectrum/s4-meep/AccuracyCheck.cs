using System.Diagnostics;
using OpticalSystemDesign.MicroOptics;

static class AccuracyCheck
{
    public static void Run(MicroOpticsExamples.Model[] models)
    {
        var jobs = models.SelectMany(m => m.Scene.MaxFourierOrder == 25
            ? new[] { (m, 5), (m, 25) } : new[] { (m, m.Scene.FourierOrder) })
            .Concat(models.Where(m => m.Id is "pillars" or "disks").Select(m => (m, 0)))
            .OrderBy(job => job.Item2).ToArray();
        var rows = new string[jobs.Length];
        Parallel.For(0, jobs.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var (model, order) = jobs[i];
            var scene = model.Scene;
            bool fdtd = order == 0;
            var plan = NanoSpectrumSolver.PlanMesh(scene);
            if (fdtd && (!scene.AutoMesh || plan.Step != 10 || scene.TimeWindowFs != 600 || !ReferenceInputs.Symmetric(scene)))
                throw new InvalidDataException("Mismatched Meep control");
            if (order == 5) scene = scene with { FourierOrder = 5 };
            if (!fdtd && order != scene.FourierOrder) throw new InvalidDataException("Mismatched S4 order");
            var timer = Stopwatch.StartNew();
            var samples = NanoSpectrumSolver.Calculate(scene, fdtd ? NanoSolver.Fdtd : NanoSolver.Rcwa);
            timer.Stop();
            var label = fdtd ? "Meep-10nm" : $"S4-n{order}";
            var suffix = fdtd ? "fine-x" : order == 25 ? "n25-S4" : "S4";
            var lines = File.ReadAllLines($"results/{model.Id}-{suffix}.csv");
            if (lines.Length != (fdtd ? 7 : 301)) throw new InvalidDataException("Incomplete reference");
            var diffs = new List<(int Nm, double T, double R)>();
            var data = new List<string> { "nm,product_T,product_R,reference_T,reference_R" };
            foreach (string line in lines)
            {
                var raw = line.Split(',').Select(double.Parse).ToArray();
                int nm = 450 + diffs.Count * (fdtd ? 50 : 1);
                var p = samples[nm - 450];
                if (raw.Length != (fdtd ? 3 : 5) || raw[0] != nm || p.Wavelength != nm || !p.Resolved ||
                    !double.IsFinite(raw.Sum() + p.Transmission + p.Reflection) || raw.Skip(1).Min() < -1e-10 ||
                    raw[1] + raw[2] > 1.01 || (!fdtd && raw[3] + raw[4] > 1.01))
                    throw new InvalidDataException($"{model.Id} {label} {nm} nm failed validation");
                double t = fdtd ? raw[1] : (raw[1] + raw[3]) / 2;
                double r = fdtd ? raw[2] : (raw[2] + raw[4]) / 2;
                diffs.Add((nm, Math.Abs(p.Transmission - t), Math.Abs(p.Reflection - r)));
                data.Add($"{nm},{p.Transmission:R},{p.Reflection:R},{t:R},{r:R}");
            }
            File.WriteAllLines($"after-{model.Id}-{label}.csv", data);
            var mt = diffs.MaxBy(d => d.T);
            var mr = diffs.MaxBy(d => d.R);
            rows[i] = $"{model.Id},{label},{diffs.Count},{diffs.Average(d => d.T):G9},{mt.T:G9},{mt.Nm}," +
                $"{diffs.Average(d => d.R):G9},{mr.R:G9},{mr.Nm},{plan.Step},{plan.Limited},{timer.Elapsed.TotalSeconds:F3}";
            Console.WriteLine(rows[i]);
            if (Math.Max(mt.T, mr.R) > (fdtd ? .0005 : 1e-7)) throw new InvalidDataException(rows[i]);
        });
        File.WriteAllLines("accuracy-after.csv", new[]
            { "id,reference,count,mean_abs_T,max_abs_T,max_T_nm,mean_abs_R,max_abs_R,max_R_nm,planned_dz_nm,limited,seconds" }.Concat(rows));
    }
}
