namespace OpticalSystemDesign.Core.Analysis;

/// <summary>Frozen linear shadowgram intensities on the same grid and orientation as the calculation.</summary>
public sealed record FoucaultReference
{
    public FoucaultReference(int size, IReadOnlyList<double> values)
    {
        if (size is < 8 or > 512 || values is null || values.Count != size * size
            || values.Any(value => !double.IsFinite(value) || value < 0))
            throw new ArgumentException("Reference shadowgram must contain a finite nonnegative square intensity grid.");
        Size = size; Values = Array.AsReadOnly(values.ToArray());
    }
    public int Size { get; }
    public IReadOnlyList<double> Values { get; }
    public double Value(int row, int column) => Values[row * Size + column];

    public double RmsDifference(double[,] calculated)
    {
        if (calculated.GetLength(0) != Size || calculated.GetLength(1) != Size)
            throw new ArgumentException("Reference and calculated shadowgram grids must match; automatic registration is not applied.");
        var sum = 0d;
        for (var row = 0; row < Size; row++)
            for (var column = 0; column < Size; column++)
            {
                var delta = calculated[row, column] - Value(row, column);
                if (!double.IsFinite(delta)) throw new InvalidOperationException("The calculated shadowgram has invalid intensities.");
                sum += delta * delta;
            }
        return Math.Sqrt(sum / (Size * Size));
    }
}
