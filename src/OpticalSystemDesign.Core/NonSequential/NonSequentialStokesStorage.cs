using System.Collections;
using System.Collections.Frozen;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Shared bounded storage for noncoherent polarization, charged by occupied cells.</summary>
internal sealed class NonSequentialStokesStorage
{
    private long _remaining;
    internal bool Sparse { get; }
    internal bool SparseScalar { get; }
    internal NonSequentialStokesStorage(NonSequentialDocument document, Guid? detector = null)
    {
        Sparse = document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection && !NonSequentialFieldBudget.HasPsf(document);
        var dense = NonSequentialFieldBudget.ScalarSlots(document, detector);
        SparseScalar = dense > NonSequentialDocument.MaximumDetectorPixelWavelengths && NonSequentialFieldBudget.CanUseSparseDetector(document);
        _remaining = NonSequentialDocument.MaximumDetectorPixelWavelengths - (SparseScalar ? 0 : dense);
    }
    internal void ReserveBand()
    {
        // Dictionaries, immutable plane wrappers and snapshot metadata for an occupied band.
        if (_remaining < 256) throw new InvalidOperationException("探测器的实际稀疏存储超过既有数值槽预算。");
        _remaining -= 256;
    }
    internal void ReserveCell()
    {
        // Five doubles plus hash entries and an independent immutable snapshot,
        // conservatively charged as 20 eight-byte slots. Never relax the existing cap.
        if (_remaining < 20) throw new InvalidOperationException("偏振探测器的实际稀疏存储超过既有数值槽预算。");
        _remaining -= 20;
    }
}

internal readonly record struct NonSequentialStokesCell(double I, double Q, double U, double V, double Z)
{
    internal double Component(int component) => component switch { 0 => I, 1 => Q, 2 => U, 3 => V, _ => Z };
    public static NonSequentialStokesCell operator +(NonSequentialStokesCell a, NonSequentialStokesCell b) =>
        new(a.I + b.I, a.Q + b.Q, a.U + b.U, a.V + b.V, a.Z + b.Z);
}

internal sealed class NonSequentialSparseStokesPlane(int count, FrozenDictionary<int, NonSequentialStokesCell> cells, int component) : IReadOnlyList<double>
{
    public int Count => count;
    public double this[int index] => index < 0 || index >= count ? throw new ArgumentOutOfRangeException(nameof(index))
        : cells.GetValueOrDefault(index).Component(component);
    public IEnumerator<double> GetEnumerator() { for (var i = 0; i < count; i++) yield return this[i]; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
