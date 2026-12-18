using System.Security.Cryptography;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static (NonSequentialSurfaceBsdf? Model, HashSet<ZemaxNscRecord> Rows) MapTabularReflection(
        string type, ZemaxNscRecord[] rows, bool pure, List<ZemaxNscRecord> records,
        IReadOnlyDictionary<string, string> contents)
    {
        if (!pure || type is not ("NSC_RECT" or "NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI" or "NSC_SPHE")
            || rows.Single(r => r.Keyword == "NSOP").Values.ElementAtOrDefault(6) != "MIRROR") return (null, []);
        var config = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["2", "0", "5", _, _, _, _, _, _, _]);
        if (config is null || Number(config.Values[3]) != 1 || Number(config.Values[4]) != 0
            || config.Values.Skip(6).Any(v => Number(v) != 0)) return (null, []);
        var file = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["55", "0", _, "_NONE_"]);
        if (file is null || !file.Values[2].EndsWith(".bsdf", StringComparison.OrdinalIgnoreCase)) return (null, []);
        var name = file.Values[2];
        if (!contents.TryGetValue(name, out var encoded)) return (null, []);
        var wavelengths = records.Where(r => r.Keyword == "WAVM").Select(r => Number(r.Values[1]) * 1000).Distinct().ToArray();
        if (wavelengths.Length != 1) return (null, []);
        var bytes = Convert.FromBase64String(encoded);
        var data = ZemaxBsdfReader.Read(ZemaxZmxReader.Decode(bytes), name, Convert.ToHexString(SHA256.HashData(bytes)),
            new(BsdfImportSides.BothDeclaredIdentical, wavelengths[0], ZemaxRadiometric: true), default);
        if (data.HasTransmission || data.Coordinates != BsdfCoordinates.IncidentPlane) return (null, []);
        var count = Integer(config.Values[5]);
        if (count is < 1 or > 300) throw new InvalidDataException("表格反射散射线数必须介于 1 和 300 之间。");
        return (new(NonSequentialBsdfKind.Measured, 0, data, MirrorScatterRays: count), [config, file]);
    }
}
