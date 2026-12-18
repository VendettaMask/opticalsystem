using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3)
    throw new ArgumentException("Check.cs <previous comparison.csv> <scratch> <report directory>");
string root = args[1], dest = args[2];
const string baseline = "50322488718", first = "50329960674", extended = "50331644908";
var previous = File.ReadLines(args[0]).Skip(1).Select(l => l.Split(',')).ToArray();
if (previous.Length != 168 || previous.Count(c => c[9] != "compared") != 46 ||
    previous.Select(c => (c[0], c[2])).Distinct().Count() != 168)
    throw new InvalidDataException("Unexpected baseline");
var history = new SortedSet<string>(StringComparer.Ordinal);
var pairs = new List<string>();
var sensitivity = new List<string>();
var spectra = new List<string>();
var summary = new List<(bool Retry, bool Cutoff, bool Valid, double T, double R)>();

static bool Air(double[] a) => a[3] < 0 && a[4] < 0 && Math.Abs(a[3] / a[4] - 1) < .02;
static bool Power(double[] a) => a[1] >= -1e-10 && a[2] >= -1e-10 && a[1] + a[2] <= 1.01;
static bool Settled(double[] a) => Air(a) && Power(a) && a[1] + a[2] >= .98 &&
    a[1] >= 0 && a[2] >= 0 && Math.Abs(a[1] - a[6]) <= .004 && Math.Abs(a[2] - a[7]) <= .004;

double[] Read(string run, string id, string pol, int nm)
{
    var file = Path.Combine(root, "ref-" + run, $"{id}-{pol}-{nm}.csv");
    var rows = File.ReadLines(file).Select(line => line.Split(',').Select(double.Parse).ToArray()).ToArray();
    for (int j = 0; j < rows.Length; j++)
    {
        var a = rows[j];
        if (a.Length != 9 || !a.All(double.IsFinite) || a[0] != nm || a[5] != (600 << j) ||
            Math.Abs(a[8] - 48 - .299792458 * a[5]) > .05 || (j > 0 && Settled(rows[j - 1])))
            throw new InvalidDataException(file);
        history.Add($"{id},{pol},{run},{string.Join(',', a)},{Settled(a)}");
    }
    return rows.Last();
}

foreach (var block in previous.GroupBy(c => c[0]))
{
    string model = block.Key;
    string id = model.Replace("-t1200", "");
    string file = Path.Combine(root, "final", "product", model + "-fdtd.csv");
    var data = File.ReadLines(file).Select(x => x.Split(',')).ToArray();
    if (data.Length != 301 || data.Where((a, i) => a.Length != 4 || int.Parse(a[0]) != i + 450 ||
        !double.IsFinite(double.Parse(a[1]) + double.Parse(a[2]))).Any())
        throw new InvalidDataException(file);
    var old = File.ReadLines(Path.Combine(root, "prior", model + "-fdtd.csv")).Select(x => x.Split(',')).ToArray();
    if (old.Length != 301) throw new InvalidDataException("Bad prior series");
    spectra.Add($"{model},{old.Count(a => bool.Parse(a[3]))},{data.Count(a => bool.Parse(a[3]))}," +
        string.Join(' ', data.Where(a => !bool.Parse(a[3])).Select(a => a[0])));
    foreach (var c in block)
    {
        int nm = int.Parse(c[2]);
        var row = data[nm - 450];
        var prior = old[nm - 450];
        if (prior[1] != c[3] || prior[2] != c[4] || prior[3] != c[18])
            throw new InvalidDataException("Mismatched baseline " + model);
        double t = double.Parse(row[1]), r = double.Parse(row[2]);
        bool retry = c[9] != "compared";
        bool cutoff = id.StartsWith("step-grating", StringComparison.Ordinal) && nm == 600;
        var run = baseline;
        double[] p = [nm, double.Parse(c[10]), double.Parse(c[11]), double.Parse(c[14]), double.Parse(c[15])];
        double[] s = [nm, double.Parse(c[12]), double.Parse(c[13]), double.Parse(c[16]), double.Parse(c[17])];
        if (retry)
        {
            run = first;
            p = Read(run, id, "p", nm);
            s = Read(run, id, "s", nm);
            if (!Settled(p) || !Settled(s))
            {
                run = extended;
                p = Read(run, id, "p", nm);
                s = Read(run, id, "s", nm);
            }
            if (!Settled(p) || !Settled(s)) throw new InvalidDataException("Unsettled " + id + "/" + nm);
        }
        if (!Air(p) || !Air(s) || !Power(p) || !Power(s))
            throw new InvalidDataException("Invalid Meep power " + id);
        double mt = (p[1] + s[1]) / 2, mr = (p[2] + s[2]) / 2;
        double dt = Math.Abs(mt - t), dr = Math.Abs(mr - r);
        bool valid = bool.Parse(row[3]);
        summary.Add((retry, cutoff, valid, dt, dr));
        string error = valid ? $"{dt:R},{dr:R}" : ",";
        pairs.Add($"{model},{nm},{retry},{c[18]},{c[20]},{c[3]},{c[4]},{row[3]},{t:R},{r:R},{1-t-r:R}," +
            $"{mt:R},{mr:R},{error},{run},{p[1]:R},{p[2]:R},{s[1]:R},{s[2]:R}");
        if (cutoff)
        {
            var a = Read(extended, id, "p", nm);
            var b = Read(extended, id, "s", nm);
            if (!Settled(a) || !Settled(b)) throw new InvalidDataException("Unsettled PML check");
            sensitivity.Add($"{model},{nm},{t:R},{r:R},{mt:R},{mr:R},{(a[1]+b[1])/2:R},{(a[2]+b[2])/2:R}");
        }
    }
}

Directory.CreateDirectory(dest);
void Write(string file, string header, IEnumerable<string> rows) =>
    File.WriteAllLines(Path.Combine(dest, file + ".csv"), rows.Prepend(header));
Write("comparison", "case,nm,recheck,old_resolved,old_meep_power_ok,old_T,old_R,resolved,T,R,one_minus_T_R,Meep_T,Meep_R,abs_T,abs_R,Meep_run,Meep_Tp,Meep_Rp,Meep_Ts,Meep_Rs", pairs);
Write("settling", "case,pol,run,nm,T,R,air_front,air_back,fs,T75,R75,meep_time,settled", history);
Write("cutoff", "case,nm,T,R,Meep_T_16,Meep_R_16,Meep_T_64,Meep_R_64", sensitivity);
Write("full-band", "case,prior_resolved,resolved,unresolved_nm", spectra);
foreach (var group in new[] { "all", "prior", "retry", "retry-other", "step-cutoff" })
{
    var rows = summary.Where(x => group switch
    {
        "prior" => !x.Retry, "retry" => x.Retry, "retry-other" => x.Retry && !x.Cutoff,
        "step-cutoff" => x.Cutoff, _ => true
    }).ToArray();
    var ok = rows.Where(x => x.Valid).ToArray();
    Console.WriteLine($"{group} {ok.Length}/{rows.Length} MAE {100*ok.Average(x=>x.T):F4} {100*ok.Average(x=>x.R):F4} max {100*ok.Max(x=>x.T):F4} {100*ok.Max(x=>x.R):F4} pp");
}
if (summary.Any(x => !x.Valid)) Environment.ExitCode = 1;
