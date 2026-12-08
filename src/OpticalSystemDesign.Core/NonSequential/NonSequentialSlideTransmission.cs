using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>An immutable, embedded RGB transparency. Pixel rows run top to bottom.</summary>
public sealed class NonSequentialSlideTransmission
{
    public string SourceFileName { get; }
    public string BitmapBase64 { get; }
    [JsonIgnore] public int PixelsX { get; }
    [JsonIgnore] public int PixelsY { get; }
    [JsonIgnore] public string Sha256 { get; }
    private readonly byte[] _rgb;

    [JsonConstructor]
    public NonSequentialSlideTransmission(string sourceFileName, string bitmapBase64)
    {
        if (string.IsNullOrWhiteSpace(sourceFileName) || bitmapBase64 is null
            || bitmapBase64.Length > BoundedFile.MaximumImageDataBytes * 4L / 3 + 4)
            throw new InvalidDataException("Invalid embedded slide bitmap.");
        var bytes = Convert.FromBase64String(bitmapBase64);
        if (bytes.Length < 54 || bytes[0] != 'B' || bytes[1] != 'M')
            throw new NotSupportedException("Slide transmission currently requires an uncompressed BMP bitmap.");
        int I(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        var header = I(14); var width = I(18); var signedHeight = I(22);
        var bits = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(28));
        var start = I(10);
        if (header < 40 || header > bytes.Length - 14 || width < 1 || signedHeight is 0 or int.MinValue
            || (long)width * Math.Abs((long)signedHeight) > Analysis.AnalysisResourceLimits.MaximumSimulationPixels
            || BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(26)) != 1 || bits is not (8 or 24 or 32) || I(30) != 0)
            throw new InvalidDataException("Unsupported slide BMP dimensions or pixel encoding.");
        var height = Math.Abs(signedHeight); var stride = checked((width * bits + 31) / 32 * 4);
        var paletteStart = checked(14 + header);
        var colors = bits == 8 ? (I(46) == 0 ? 256 : I(46)) : 0;
        if (colors < 0 || colors > 256 || start < paletteStart + colors * 4
            || start > bytes.Length || (long)stride * height > bytes.Length - start)
            throw new InvalidDataException("Truncated slide BMP pixels or palette.");
        _rgb = new byte[checked(width * height * 3)];
        for (var y = 0; y < height; y++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            var row = start + (signedHeight > 0 ? height - 1 - y : y) * stride;
            for (var x = 0; x < width; x++)
            {
                var at = row + x * (bits / 8);
                if (bits == 8)
                {
                    var index = bytes[at];
                    if (index >= colors) throw new InvalidDataException("Slide BMP palette index is absent.");
                    at = paletteStart + index * 4;
                }
                var target = (y * width + x) * 3;
                _rgb[target] = bytes[at + 2]; _rgb[target + 1] = bytes[at + 1]; _rgb[target + 2] = bytes[at];
            }
        }
        SourceFileName = sourceFileName; BitmapBase64 = bitmapBase64;
        PixelsX = width; PixelsY = height; Sha256 = Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static NonSequentialSlideTransmission Load(string path) => new(Path.GetFileName(path),
        Convert.ToBase64String(BoundedFile.ReadAllBytes(path, BoundedFile.MaximumImageDataBytes, "Slide bitmap")));

    public double Transmittance(double x, double y, double width, double height, double nanometers)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height)
            || width <= 0 || height <= 0 || !double.IsFinite(nanometers) || nanometers <= 0)
            throw new ArgumentOutOfRangeException(nameof(x));
        if (Math.Abs(x) > width / 2 || Math.Abs(y) > height / 2) return 0;
        // A transparency is viewed from its incident side: local +X runs
        // towards the bitmap's left, and +Y towards its top.
        var px = Math.Clamp((int)Math.Floor(PixelsX * .5 - x * (PixelsX / width)), 0, PixelsX - 1);
        var py = Math.Clamp((int)Math.Floor(PixelsY * .5 - y * (PixelsY / height)), 0, PixelsY - 1);
        var offset = (py * PixelsX + px) * 3;
        var red = _rgb[offset] / 255d; var green = _rgb[offset + 1] / 255d; var blue = _rgb[offset + 2] / 255d;
        // RGB transparency convention, independently checked with native
        // monochromatic rays. The plateaus are not a physical color spectrum.
        return nanometers <= 470 ? blue : nanometers < 500 ? blue + (green - blue) * ((nanometers - 470) / 30)
            : nanometers <= 570 ? green : nanometers < 600 ? green + (red - green) * ((nanometers - 570) / 30) : red;
    }

    internal void Validate(NonSequentialObjectDefinition item)
    {
        if (item.Parameters is not PlaneRectangleParameters { Behavior: NonSequentialSurfaceBehavior.Refractive } plane
            || !plane.MaterialBefore.Equals(plane.MaterialAfter, StringComparison.OrdinalIgnoreCase)
            || item.SurfaceBsdf is not null || plane.Waveplate is not null || plane.Grating is not null
            || plane.LambertianSettings is not null || plane.BulkScatter is not null || plane.IdealCoatings is not null)
            throw new NotSupportedException("Slide transparency requires a plane in one medium with no competing surface model.");
    }
}
