using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    // Only records whose additional fields are read below can bypass the
    // standard checks for zero pre-propagation and absence of a source array.
    private static bool IsRayFileProperty(ZemaxNscRecord row) =>
        row.Keyword == "NSCS" && row.Values switch
        {
            ["6", _, _, _, _, _, _, var coherence, _, "0", "0", "0"] => Number(coherence) >= 0,
            ["7", "1", "1", _, _] => true,
            ["7", "2", _, _] => true,
            _ => false
        };

    private static SourceFileParameters ReadRayFileSource(RayFileData data, ZemaxNscRecord[] rows, Func<int, double> p, double scale)
    {
        var source = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values[0] == "6")?.Values;
        var array = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values[0] == "7" && r.Values[1] == "1")?.Values;
        var pitch = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values[0] == "7" && r.Values[1] == "2")?.Values;
        var rectangular = array?[2] == "1";
        int Whole(int k) => p(k) == Math.Truncate(p(k)) ? checked((int)p(k)) : throw new InvalidDataException("光线数与波长编号须为整数。");
        var file = new SourceFileParameters(data, p(6) != 0, p(3), Whole(4), Whole(1), Whole(2),
            source is null ? 0 : Number(source[8]) * scale,
            rectangular ? Integer(array![3]) : 1, rectangular ? Integer(array![4]) : 1,
            rectangular && pitch is not null ? Number(pitch[2]) * scale : 0,
            rectangular && pitch is not null ? Number(pitch[3]) * scale : 0);
        // Parameter 5 is a display colour. Parameters 7-9 are cached summaries
        // of the file flux and wavelength bounds, not optical inputs.
        file.Validate();
        return file;
    }
}
