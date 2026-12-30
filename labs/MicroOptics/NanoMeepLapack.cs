// Reference-LAPACK v3.11.0, DGETRF2, DTRTI2 and DGETRI, small square
// matrices. Copyright 1992–2022 University of Tennessee and UT Research
// Foundation, 2000–2022 University of California Berkeley, 2006–2022
// University of Colorado Denver. See third_party/meep/LAPACK-LICENSE.txt.
namespace OpticalSystemDesign.MicroOptics;

internal static class NanoMeepLapack
{
    // multilevel-atom.cpp::invert supplies row-major storage to Fortran.
    // Preserve the Fortran view for both calls, including the pivot order.
    internal static void Invert(double[] matrix, int n)
    {
        if (n < 1 || n > 64 || matrix.Length != n*n) throw new ArgumentOutOfRangeException(nameof(n));
        int[] pivot = new int[n];
        double[] work = new double[n];
        ref double A(int i, int j) => ref matrix[i+j*n];

        void SwapRows(int first, int last, int beginColumn, int endColumn)
        {
            for (int i = first; i < last; i++)
                if (pivot[i] != i)
                    for (int j = beginColumn; j < endColumn; j++)
                        (A(i,j), A(pivot[i],j)) = (A(pivot[i],j), A(i,j));
        }

        // DGETRF uses DGETRF2 for N <= NB. Indices here are absolute.
        void Factor(int start, int end)
        {
            if (end == start+1)
            {
                int p = start;
                for (int i = start+1; i < n; i++)
                    if (Math.Abs(A(i,start)) > Math.Abs(A(p,start))) p = i;
                pivot[start] = p;
                if (A(p,start) == 0) throw new ArithmeticException("多能级原子跃迁矩阵不可逆。");
                (A(p,start), A(start,start)) = (A(start,start), A(p,start));
                double d = A(start,start);
                for (int i = start+1; i < n; i++)
                    A(i,start) = Math.Abs(d) >= 2.2250738585072014e-308 ? A(i,start)*(1/d) : A(i,start)/d;
                return;
            }
            int mid = start+(end-start)/2;
            Factor(start,mid);
            SwapRows(start,mid,mid,end);
            // DTRSM (Left, Lower, N, Unit), DGEMM (N, N, -1, +1).
            for (int j = mid; j < end; j++)
            for (int k = start; k < mid; k++)
                if (A(k,j) != 0)
                    for (int i = k+1; i < mid; i++) A(i,j) -= A(k,j)*A(i,k);
            for (int j = mid; j < end; j++)
            for (int k = start; k < mid; k++)
            for (int i = mid; i < n; i++) A(i,j) -= A(k,j)*A(i,k);
            Factor(mid,end);
            SwapRows(mid,end,start,mid);
        }
        Factor(0,n);

        // DTRTRI -> DTRTI2: non-unit upper triangular, DTRMV then DSCAL.
        for (int j = 0; j < n; j++)
        {
            A(j,j) = 1/A(j,j);
            for (int k = 0; k < j; k++)
                if (A(k,j) != 0)
                {
                    double temp = A(k,j);
                    for (int i = 0; i < k; i++) A(i,j) += temp*A(i,k);
                    A(k,j) *= A(k,k);
                }
            for (int i = 0; i < j; i++) A(i,j) *= -A(j,j);
        }
        // Unblocked DGETRI, DGEMV and final column permutations.
        for (int j = n-1; j >= 0; j--)
        {
            for (int i = j+1; i < n; i++) { work[i] = A(i,j); A(i,j) = 0; }
            for (int k = j+1; k < n; k++)
            for (int i = 0; i < n; i++) A(i,j) -= work[k]*A(i,k);
        }
        for (int j = n-2; j >= 0; j--)
            if (pivot[j] != j)
                for (int i = 0; i < n; i++) (A(i,j), A(i,pivot[j])) = (A(i,pivot[j]), A(i,j));
    }
}
