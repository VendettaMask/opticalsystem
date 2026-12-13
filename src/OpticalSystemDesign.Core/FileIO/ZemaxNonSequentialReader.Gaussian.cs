using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static (NonSequentialGaussianScattering? Model, HashSet<ZemaxNscRecord> Rows) MapGaussianScattering(
        string type, IReadOnlyList<ZemaxNscRecord> rows, bool pureNonSequential)
    {
        var mappedRows = new HashSet<ZemaxNscRecord>();
        var faces = new List<NonSequentialGaussianFace>();
        if (!pureNonSequential || type is not ("NSC_RECT" or "NSC_POBJ" or "NSC_SLID" or "NSC_CBLK")
            || type == "NSC_CBLK" && !rows.Any(r => r.Keyword == "NSOG")) return (null, mappedRows);
        foreach (var row in rows.Where(r => r.Keyword == "NSCS" && r.Values is { Count: 10 } v
            && v[0] == "2" && v[2] is "2" or "4" && v.Skip(6).All(s => Number(s) == 0)))
        {
            var v = row.Values; var nativeFace = Integer(v[1]);
            if (nativeFace < 0 || type is "NSC_RECT" or "NSC_SLID" && nativeFace != 0) continue;
            if (type == "NSC_CBLK" && nativeFace > 2) continue;
            var face = type switch
            {
                "NSC_POBJ" => checked(nativeFace + 1),
                "NSC_CBLK" => nativeFace == 0 ? 3 : nativeFace,
                _ => 1
            };
            if (v[2] == "2")
                faces.Add(new(face, Number(v[3]), Number(v[4]), Number(v[4]), Integer(v[5])));
            else
            {
                // Implement this named direction model in Core; never load or execute the DLL.
                if (type != "NSC_RECT" || Number(v[4]) != 0) continue;
                var data = rows.Where(r => r.Keyword == "NSCS" && r.Values.Count >= 3
                    && r.Values[0] == "9" && r.Values[1] == v[1]).ToArray();
                var name = data.SingleOrDefault(r => r.Values[2] == "0");
                if (name?.Values is not { Count: 5 } names
                    || !names[3].Equals("Gaussian_XY.DLL", StringComparison.OrdinalIgnoreCase) || names[4] != "_NONE_") continue;
                var parameters = data.Where(r => r.Values[2] != "0").ToArray();
                if (parameters.Any(r => r.Values.Count != 4 || Integer(r.Values[2]) is < 1 or > 6)) continue;
                var values = parameters.ToDictionary(r => Integer(r.Values[2]), r => Number(r.Values[3]));
                if (!values.ContainsKey(1) || !values.ContainsKey(2) || !values.ContainsKey(3)) continue;
                faces.Add(new(face, Number(v[3]), values[2], values[3], Integer(v[5]), values[1],
                    NonSequentialGaussianModel.PlaneOfIncidence, values.GetValueOrDefault(4),
                    values.GetValueOrDefault(5), values.GetValueOrDefault(6)));
                mappedRows.UnionWith(data);
            }
            mappedRows.Add(row);
        }
        return (faces.Count == 0 ? null : new(faces), mappedRows);
    }
}
