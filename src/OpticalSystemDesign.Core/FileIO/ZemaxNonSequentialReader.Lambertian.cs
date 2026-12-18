namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static bool ReflectiveLambertianRow(ZemaxNscRecord row) =>
        row.Keyword == "NSCS" && row.Values is ["2", var face, "1", var fraction, var width, var count, var a, var b, "1", var c]
        && Integer(face) is >= 0 and <= 1024 && Number(fraction) is >= 0 and <= 1
        && Number(width) == 0 && Integer(count) is >= 1 and <= 300
        && Number(a) == 0 && Number(b) == 0 && Number(c) == 0;

    // These are the same physical front/back/side identities used by geometry and
    // coatings. Unknown source faces remain blocking; zero is not a wildcard.
    private static int[]? LambertianPhysicalFaces(string type, int face) => type switch
    {
        "NSC_RECT" or "NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI" or "NSC_SPHE" when face == 0 => [1],
        "NSC_SLEN" or "NSC_DGRL" when face == 0 => [3, 4, 5],
        "NSC_SLEN" or "NSC_DGRL" or "NSC_CBLK" when face is 1 or 2 => [face],
        "NSC_CBLK" when face == 0 => [3],
        "NSC_EXTR" or "NSC_RBLK" or "NSC_RPIP" when face == 0 => [3],
        "NSC_EXTR" or "NSC_RBLK" or "NSC_RPIP" when face is 1 or 2 => [face],
        "NSC_POBJ" when face is >= 0 and < 1024 => [face + 1],
        _ => null
    };
}
