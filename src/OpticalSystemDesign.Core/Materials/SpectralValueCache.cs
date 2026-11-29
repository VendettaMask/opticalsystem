namespace OpticalSystemDesign.Core.Materials;

// Only immutable material models own these caches. Exact wavelength bits and
// the owning model identify a result; published arrays are never mutated.
internal sealed class SpectralValueCache : SpectralValueCache<double> { }

internal class SpectralValueCache<T>
{
    internal const int Capacity = 8;
    private Entry[] _entries = [];
    private readonly record struct Entry(long WavelengthBits, T Value);

    internal int Count => Volatile.Read(ref _entries).Length;

    internal bool TryGet(double wavelength, out T value)
    {
        var bits = BitConverter.DoubleToInt64Bits(wavelength);
        foreach (var entry in Volatile.Read(ref _entries))
            if (entry.WavelengthBits == bits) { value = entry.Value; return true; }
        value = default!;
        return false;
    }

    internal void Store(double wavelength, T value)
    {
        var bits = BitConverter.DoubleToInt64Bits(wavelength);
        while (true)
        {
            var current = Volatile.Read(ref _entries);
            foreach (var entry in current) if (entry.WavelengthBits == bits) return;
            var next = new Entry[Math.Min(Capacity, current.Length + 1)];
            next[0] = new(bits, value);
            Array.Copy(current, 0, next, 1, next.Length - 1);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _entries, next, current), current)) return;
        }
    }
}
