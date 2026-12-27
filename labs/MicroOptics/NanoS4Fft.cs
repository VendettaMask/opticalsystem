// C# port 2026-12-27 of S4/kiss_fft/kiss_fft.c and tools/kiss_fftnd.c.
// Copyright (c) 2003-2010, Mark Borgerding. BSD-3-Clause.
// See third_party/S4/KISS-FFT-LICENSE.txt for the terms and disclaimer.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// S4 uses sign +1, an unscaled inverse. Use kf_bfly_generic for all
// radices. S4 also uses a singleton dimension for 1D transforms.
internal sealed class NanoS4Fft
{
    private readonly int _n;
    private readonly Complex[] _twiddles;
    private readonly List<(int P, int M)> _factors = [];

    internal NanoS4Fft(int size)
    {
        _n = size;
        _twiddles = new Complex[size];
        for (int i = 0; i < size; i++)
            _twiddles[i] = Complex.FromPolarCoordinates(1, 2 * Math.PI * i / size);

        int p = 4, floor = (int)Math.Sqrt(size);
        do
        {
            while (size % p != 0)
            {
                p = p switch { 4 => 2, 2 => 3, _ => p + 2 };
                if (p > floor) p = size;
            }
            size /= p;
            _factors.Add((p, size));
        } while (size > 1);
    }

    // kiss_fftnd: transform each column into a row, twice.
    internal Complex[] Transform(Complex[] input, int columns)
    {
        if (columns == 1)
        {
            var line = new Complex[_n];
            Work(line, 0, input, 0, 1, 0, 1);
            return line;
        }
        var other = columns == _n ? this : new NanoS4Fft(columns);
        var temp = new Complex[input.Length];
        var output = new Complex[input.Length];
        for (int i = 0; i < columns; i++) Work(temp, i * _n, input, i, 1, 0, columns);
        for (int i = 0; i < _n; i++) other.Work(output, i * columns, temp, i, 1, 0, _n);
        return output;
    }

    private void Work(Complex[] output, int first, Complex[] input, int start, int stride, int level, int step)
    {
        var (p, m) = _factors[level];
        for (int i = 0; i < p; i++)
        {
            if (m == 1) output[first + i] = input[start];
            else Work(output, first + i * m, input, start, stride * p, level + 1, step);
            start += stride * step;
        }
        Span<Complex> scratch = stackalloc Complex[p];
        for (int u = 0; u < m; u++)
        {
            for (int q = 0; q < p; q++) scratch[q] = output[first + u + q * m];
            for (int q1 = 0, k = u; q1 < p; q1++, k += m)
            {
                int tw = 0;
                output[first + k] = scratch[0];
                for (int q = 1; q < p; q++)
                {
                    tw += stride * k;
                    if (tw >= _n) tw -= _n;
                    output[first + k] += scratch[q] * _twiddles[tw];
                }
            }
        }
    }
}
