using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class RcwaMatrix
{
    // Right eigenvectors of a generally non-Hermitian magnetic-field
    // operator. Reduce unitarily to Hessenberg form, chase the shifted
    // QR bulge to the bottom of each active block, then back-substitute
    // in the triangular Schur form. No real/symmetric approximation.
    internal (Complex[] Values, RcwaMatrix Vectors) Modes(CancellationToken token)
    {
        int n = Size;
        var h = (Complex[])_a.Clone();
        var u = Identity(n);
        double scale = h.Max(z => z.Magnitude);
        const double eps = 2.220446049250313e-16;
        for (int col = 0; col + 2 < n; col++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = n - 2; i > col; i--)
            {
                int a = i * n + col;
                if (h[a + n] == Complex.Zero) continue;
                Rotate(h[a], h[a + n], i, col, n - 1);
                h[a + n] = 0;
            }
        }

        int high = n - 1, iteration = 0;
        while (high > 0)
        {
            token.ThrowIfCancellationRequested();
            int low = high;
            while (low > 0)
            {
                int d = low * (n + 1);
                double adjacent = h[d].Magnitude + h[d - n - 1].Magnitude;
                if (h[d - 1].Magnitude <= 8 * eps * (adjacent == 0 ? scale : adjacent))
                {
                    h[d - 1] = 0;
                    break;
                }
                low--;
            }
            if (low == high)
            {
                high--;
                iteration = 0;
                continue;
            }
            if (++iteration > 100)
                throw new ArithmeticException("RCWA 层本征模未收敛，请检查材料和傅里叶阶数。");

            int end = high * (n + 1);
            Complex last = h[end];
            Complex delta = .5 * (h[end - n - 1] - last);
            Complex product = h[end - n] * h[end - 1];
            Complex root = Complex.Sqrt(delta * delta + product);
            Complex divisor = (delta + root).Magnitude >= (delta - root).Magnitude ? delta + root : delta - root;
            Complex shift = divisor == 0 ? last : last - product / divisor;
            if (iteration % 20 == 0) shift = last + h[end - 1].Magnitude;

            for (int i = low; i < high; i++)
            {
                int col = i == low ? i : i - 1;
                int index = i * n + col;
                Rotate(i == low ? h[index] - shift : h[index], h[index + n], i, col, Math.Min(i + 2, high));
                if (i != low) h[index + n] = 0;
            }
        }

        var values = new Complex[n];
        var basis = new RcwaMatrix(n);
        var y = new Complex[n];
        for (int j = 0; j < n; j++)
        {
            token.ThrowIfCancellationRequested();
            var lambda = values[j] = h[j * (n + 1)];
            y[j] = 1;
            for (int i = j - 1; i >= 0; i--)
            {
                Complex sum = 0;
                for (int k = i + 1; k <= j; k++) sum += h[i * n + k] * y[k];
                Complex gap = lambda - h[i * (n + 1)];
                double floor = eps * scale;
                if (gap.Magnitude <= floor && sum.Magnitude <= 16 * floor) y[i] = 0;
                else y[i] = sum / (gap.Magnitude < floor ? floor : gap);
                if (y[i].Magnitude > 1e50)
                    for (int k = i; k <= j; k++) y[k] *= 1e-50;
            }
            double norm = 0;
            for (int i = 0; i <= j; i++) norm += y[i].Real * y[i].Real + y[i].Imaginary * y[i].Imaginary;
            double factor = 1 / Math.Sqrt(norm);
            for (int i = 0; i < n; i++)
            {
                Complex sum = 0;
                for (int k = 0; k <= j; k++) sum += u[i, k] * y[k];
                basis[i, j] = factor * sum;
            }
        }
        return (values, basis);

        // L = [conj(a) conj(b); -b a]. Apply L H L* and accumulate U L*.
        void Rotate(Complex x, Complex z, int row, int first, int last)
        {
            if (z == 0) return;
            double length = double.Hypot(x.Magnitude, z.Magnitude);
            Complex a = x / length, b = z / length;
            Complex ac = Complex.Conjugate(a), bc = Complex.Conjugate(b);
            int index = row * n;
            for (int k = index + first; k < index + n; k++)
            {
                var r = h[k];
                var s = h[k + n];
                h[k] = ac * r + bc * s;
                h[k + n] = a * s - b * r;
            }
            Columns(h, last);
            Columns(u._a, n - 1);

            void Columns(Complex[] matrix, int limit)
            {
                for (int k = row; k <= row + limit * n; k += n)
                {
                    var r = matrix[k];
                    var s = matrix[k + 1];
                    matrix[k] = a * r + b * s;
                    matrix[k + 1] = ac * s - bc * r;
                }
            }
        }
    }

    internal RcwaMatrix Transpose()
    {
        var t = new RcwaMatrix(Size);
        for (int i = 0; i < Size; i++)
            for (int j = 0; j < Size; j++) t[i, j] = this[j, i];
        return t;
    }
}
