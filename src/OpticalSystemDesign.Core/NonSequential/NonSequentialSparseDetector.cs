using System.Collections;
using System.Collections.Frozen;
using PowerSum = OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer.PowerSum;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Exact noncoherent rectangular detector data. Empty pixels cost no per-pixel
/// storage but have the same extent, indexing and iteration order as the dense arrays.</summary>
internal sealed class NonSequentialSparseDetector(int count, NonSequentialStokesStorage budget)
{
    private readonly record struct Cell(PowerSum Power, long Hits);
    private readonly Dictionary<int, Dictionary<int, Cell>> _spatial = [], _angular = [];

    internal void Add(int wave, int index, double power, long hits, bool angular = false)
    {
        var bands = angular ? _angular : _spatial;
        if (!bands.TryGetValue(wave, out var band))
        {
            budget.ReserveBand();
            bands.Add(wave, band = []);
        }
        if (!band.TryGetValue(index, out var old)) budget.ReserveCell();
        band[index] = new(old.Power + power, old.Hits + hits);
    }

    internal (IReadOnlyDictionary<int, IReadOnlyList<double>> Power, IReadOnlyDictionary<int, IReadOnlyList<long>> Hits)
        Snapshot(bool angular)
    {
        var bands = angular ? _angular : _spatial;
        var power = new Dictionary<int, IReadOnlyList<double>>();
        var hits = new Dictionary<int, IReadOnlyList<long>>();
        foreach (var (wave, band) in bands)
        {
            var cells = band.ToFrozenDictionary();
            power.Add(wave, new Plane<double>(count, cells, static c => NonSequentialDetectorAccumulator.RoundedPixelPower(c.Power)));
            hits.Add(wave, new Plane<long>(count, cells, static c => c.Hits));
        }
        return (new System.Collections.ObjectModel.ReadOnlyDictionary<int, IReadOnlyList<double>>(power),
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, IReadOnlyList<long>>(hits));
    }

    internal static IEnumerable<int> OccupiedIndices(IReadOnlyList<double> values) =>
        values is Plane<double> plane ? plane.Indices.Order() : Enumerable.Range(0, values.Count);

    private sealed class Plane<T>(int count, FrozenDictionary<int, Cell> cells, Func<Cell, T> value) : IReadOnlyList<T>
    {
        public IEnumerable<int> Indices => cells.Keys;
        public int Count => count;
        public T this[int index] => index < 0 || index >= count ? throw new ArgumentOutOfRangeException(nameof(index))
            : value(cells.GetValueOrDefault(index));
        public IEnumerator<T> GetEnumerator() { for (int i = 0; i < count; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
