using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using System.IO.Compression;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;

object Azimuth(bool reversed)
{
    var grid = new PhotometricAngularQuantiles([-1, 1], [-.6, -.3, 0, .3, .6],
        reversed ? [0, 0, 0, 1, 0, 0, 1e-20, 0, 0, 0] : [0, 1e-20, 0, 0, 0, 0, 0, 0, 1, 0], 1);
    var u = reversed ? 1 - 1e-9 : 1e-9;
    var small = Math.Sin(Math.PI * .5 * Math.Min(u, 1 - u));
    var bright = small * small;
    var fractionBelowHorizon = (1 - bright) * 1e-20 / ((1 - bright) * 1e-20 + bright);
    var below = 0;
    const int count = 8192;
    for (int i = 0; i < count; i++)
        if (grid.Direction(u, (i + .5) / count).Y < 0) below++;
    return new { reversed, count, below, fractionBelowHorizon, expectedBelow = Math.Round(fractionBelowHorizon * count) };
}

object SolidAngle(double alpha, double intensity)
{
    var table = FormattableString.Invariant($"TILT=NONE\n1 1 1 2 1 1 1 0 0 0 1 1 0\n0 {alpha:R}\n0\n{intensity:R} {intensity:R}");
    var source = new PhotometricSourceDistribution(table);
    var maximumError = 0.0;
    for (int i = 0; i < 1024; i++)
    {
        var u = (i + .5) / 1024;
        var ray = source.Next(new Coordinates(.5, u, .25, 0));
        var polarAngle = Math.Atan2(Math.Sqrt(ray.X * ray.X + ray.Y * ray.Y), ray.Z);
        var ratio = Math.Sin(polarAngle / 2) / Math.Sin(alpha * Math.PI / 360);
        maximumError = Math.Max(maximumError, Math.Abs(u - ratio * ratio));
    }
    return new { alpha, intensity, maximumError };
}

object Transmission(double a, double b, double wavelength)
{
    var data = new OpticalGlassDefinition { InternalTransmissions = [new(.4, a, 1), new(.8, b, 1)] };
    var material = new CatalogGlassMaterial("test", "test", "zemax formula 1", 300, 1000,
        [1.5, 0, 0, 0, 0, 0], zemaxData: data);
    var alpha = 4 * Math.PI * material.ExtinctionCoefficient(wavelength) / (wavelength * 1e-6);
    var t = ((800 - wavelength) * a + (wavelength - 400) * b) / 400;
    var expected = b > .5 ? (1 - b) / 2 : -Math.Log(t);
    return new { a, b, wavelength, expected, alpha, relativeError = Math.Abs(alpha / expected - 1) };
}

var examples = Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
static string Digest(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
object MaterialControl()
{
    using var file = File.OpenRead("../../2026-12-13/nsc-audit/native-6.json.gz");
    using var reference = JsonDocument.Parse(new GZipStream(file, CompressionMode.Decompress));
    var source = Path.Combine(examples, reference.RootElement.GetProperty("file").GetString()!);
    var hash = Digest(source);
    if (!hash.Equals(reference.RootElement.GetProperty("sha").GetString(), StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Design hash");
    var document = ZemaxNonSequentialReader.Read(source).OpenDocument();
    var catalog = document.ResolveMaterials(new MaterialRegistry());
    var rows = new List<object>();
    foreach (var name in NonSequentialSceneHasher.ReferencedMaterialNames(document))
    {
        if (catalog.Resolve(name) is not CatalogGlassMaterial { ZemaxData: { } data } glass) continue;
        var wave = document.Wavelengths.Single().Nanometers;
        var nodes = data.InternalTransmissions.TakeWhile(sample => sample.WavelengthMicrometers != 0)
            .OrderBy(sample => sample.WavelengthMicrometers).ToArray();
        var below = nodes.Last(sample => sample.WavelengthMicrometers * 1000 < wave);
        var above = nodes.First(sample => sample.WavelengthMicrometers * 1000 > wave);
        rows.Add(new { name, wave, glass.Formula, glass.Coefficients, below, above,
            n = glass.RefractiveIndex(wave), k = glass.ExtinctionCoefficient(wave) });
    }
    return new { hash, rows };
}

object FresnelInputs()
{
    var catalog = new MaterialRegistry();
    return new[] { "N-BK7", "F2", "N-SF6" }.Select(name =>
    {
        var material = (CatalogGlassMaterial)catalog.Resolve("SCHOTT:" + name);
        return new { name, material.Formula, material.Coefficients };
    }).ToArray();
}

object DarkControl()
{
    var path = Path.Combine(examples, "Objects/Sources/IESNA/Projector.ies");
    var hash = Digest(path);
    var text = File.ReadAllText(path);
    var numbers = text.Split("TILT=NONE")[1].Split([' ', ',', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
        .Select(number => double.Parse(number, CultureInfo.InvariantCulture)).ToArray();
    int nv = (int)numbers[3], nh = (int)numbers[4];
    var horizontal = numbers.Skip(13 + nv).Take(nh).ToArray();
    var rows = numbers.Skip(13 + nv + nh).Chunk(nv).ToArray();
    var dark = rows.Select(row => row.All(value => value == 0)).ToArray();
    var source = new PhotometricSourceDistribution(text);
    var random = new NonSequentialSobolSource(1);
    const int rays = 1_000_000;
    int emittedInDarkBands = 0, outOfRange = 0;
    for (int i = 0; i < rays; i++)
    {
        random.BeginRay(i);
        var ray = source.Next(random);
        var azimuth = Math.Atan2(ray.X, ray.Z) * 180 / Math.PI;
        if (horizontal[0] == 0) azimuth = Math.Abs(azimuth);
        int index = Array.BinarySearch(horizontal, azimuth);
        if (index >= 0) continue;
        index = ~index;
        if (index == 0 || index == nh) outOfRange++;
        else if (dark[index - 1] && dark[index]) emittedInDarkBands++;
    }
    return new { hash, nv, nh, darkIntervals = dark.Zip(dark.Skip(1)).Count(pair => pair.First && pair.Second),
        rays, emittedInDarkBands, outOfRange };
}

var result = new
{
    coreSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(CatalogGlassMaterial).Assembly.Location))),
    azimuth = new[] { Azimuth(false), Azimuth(true) },
    solidAngle = new[] { 180d, 1e-7, 1e-14 }.SelectMany(alpha =>
        new[] { 1.0, 1e308, 1e-318 }.Select(intensity => SolidAngle(alpha, intensity))),
    transmission = new[] { Transmission(1, Math.BitDecrement(1), 600), Transmission(1, 1e-18, Math.BitDecrement(800)) },
    material = MaterialControl(),
    fresnelInputs = FresnelInputs(),
    photometry = DarkControl()
};
File.WriteAllText(args[0], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }) + "\n");

sealed class Coordinates(params double[] values) : Random
{
    private int _index;
    public override double NextDouble() => values[_index++];
}
