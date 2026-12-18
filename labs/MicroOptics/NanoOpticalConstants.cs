using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal static class NanoOpticalConstants
{
    // Optical constants only, not response curves. CC0, refractiveindex.info.
    // TiO2: Siefke ALD film, DOI 10.1002/adom.201600250, linear resampling of
    // third_party/coating-reference/TiO2-Siefke.yml. Si: Green (300 K),
    // database/data/main/Si/nk/Green-2008.yml, DOI 10.1016/j.solmat.2008.06.009.
    private static readonly (double TiN, double TiK, double SiN, double SiK)[] Indices =
    [
        (2.551339956094, 0.00001396043, 4.691, 0.086302), // 450
        (2.534129367516, 0.000007154888, 4.587, 0.071381), // 460
        (2.518705520874, 0.000003775988, 4.497, 0.062086), // 470
        (2.504806336374, 0.000002059173, 4.419, 0.055004), // 480
        (2.492191054703, 0.000001144736, 4.35, 0.049131), // 490
        (2.480709454383, 6.52801e-7, 4.294, 0.044165), // 500
        (2.470197499718, 3.79869e-7, 4.241, 0.039367), // 510
        (2.460556894426, 2.27153e-7, 4.193, 0.036415), // 520
        (2.451667485939, 1.37943e-7, 4.151, 0.033108), // 530
        (2.443450630595, 8.5334e-8, 4.112, 0.030295), // 540
        (2.435844167145, 5.3945e-8, 4.077, 0.027968), // 550
        (2.428774317371, 3.4602e-8, 4.045, 0.025758), // 560
        (2.422188548928, 2.2514e-8, 4.015, 0.024131), // 570
        (2.416040558616, 1.4928e-8, 3.988, 0.022524), // 580
        (2.410289401381, 9.977e-9, 3.963, 0.021081), // 590
        (2.404898758346, 6.777e-9, 3.94, 0.019934), // 600
        (2.39983632801, 4.646e-9, 3.918, 0.018446), // 610
        (2.3950733034, 3.221e-9, 3.898, 0.017367), // 620
        (2.390590499045, 2.25e-9, 3.879, 0.016444), // 630
        (2.386359616218, 1.587e-9, 3.861, 0.015432), // 640
        (2.382358987044, 1.118e-9, 3.844, 0.014431), // 650
        (2.378573171991, 7.89e-10, 3.828, 0.013498), // 660
        (2.37498887569, 5.55e-10, 3.813, 0.012743), // 670
        (2.37158377706, 3.85e-10, 3.798, 0.011905), // 680
        (2.368353784362, 2.62e-10, 3.784, 0.011201), // 690
        (2.365278040676, 1.7e-10, 3.772, 0.010528), // 700
        (2.362353128191, 1.02e-10, 3.759, 0.010057), // 710
        (2.359560942206, 5e-11, 3.748, 0.0096257), // 720
        (2.356902097574, 1.1e-11, 3.737, 0.0089461), // 730
        (2.354359744997, 0, 3.727, 0.008362), // 740
        (2.351928910175, 0, 3.717, 0.0078185), // 750
    ];

    internal static Complex Permittivity(NanoMaterial material, double nm)
    {
        if (nm is < 450 or > 750 || !double.IsFinite(nm))
            throw new ArgumentOutOfRangeException(nameof(nm));

        double um = nm / 1000;
        double Term(double strength, double pole) => strength * um * um / (um * um - pole * pole);
        // Sellmeier coefficients (µm), fused silica: Malitson, DOI 10.1364/JOSA.55.001205.
        if (material == NanoMaterial.Silica)
            return 1 + Term(.6961663, .0684043) + Term(.4079426, .1162414) + Term(.8974794, 9.896161);
        // Si3N4: Luke et al., DOI 10.1364/OL.40.004823.
        if (material == NanoMaterial.SiliconNitride)
            return 1 + Term(3.0249, .1353406) + Term(40314, 1239.842);

        int i = Math.Min((int)((nm - 450) / 10), Indices.Length - 2);
        Complex Index(int row) => material switch
        {
            NanoMaterial.Titania => new(Indices[row].TiN, Indices[row].TiK),
            NanoMaterial.Silicon => new(Indices[row].SiN, Indices[row].SiK),
            _ => throw new ArgumentOutOfRangeException(nameof(material))
        };
        var n = Index(i) + (Index(i + 1) - Index(i)) * ((nm - 450 - 10 * i) / 10);
        return n * n;
    }
}
