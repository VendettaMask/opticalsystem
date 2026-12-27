// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoRcwa
{
    // S4/pattern/pattern.c, Jinc and the CIRCLE Fourier integral.
    private static double Jinc(double x)
    {
        ReadOnlySpan<double> a1 = [0.1171875, -0.1441955566406250, 0.6765925884246826, -6.883914268109947,
            1.215978918765359e2, -3.302272294480852e3, 1.276412726461746e5, -6.656367718817688e6,
            4.502786003050393e8, -3.833857520742790e10, 4.011838599133198e12, -5.060568503314727e14,
            7.572616461117958e16, -1.326257285320556e19];
        ReadOnlySpan<double> b1 = [-0.1025390625, 0.2775764465332031, -1.993531733751297,
            2.724882731126854e1, -6.038440767050702e2, 1.971837591223663e4, -8.902978767070678e5,
            5.310411010968522e7, -4.043620325107754e9, 3.827011346598605e11, -4.406481417852278e13,
            6.065091351222699e15, -9.833883876590679e17, 1.855045211579828e20];
        x *= 2 * Math.PI;
        if (x < 1e-9) return 1 - x * x / 8;
        if (x <= 12)
        {
            double x2 = x * x, j1 = 1, r = 1;
            for (int k = 1; k <= 30; k++)
            {
                r *= -.25 * x2 / (k * (k + 1));
                j1 += r;
                if (Math.Abs(r) < Math.Abs(j1) * 1e-15) break;
            }
            return j1;
        }
        double cu = Math.Sqrt((2 / Math.PI) / x), t2 = x - .75 * Math.PI;
        double p1 = 1, q1 = .375 / x;
        int kz = x >= 50 ? 8 : x >= 35 ? 10 : 12;
        for (int k = 0; k < kz; k++)
        {
            p1 += a1[k] * Math.Pow(x, -2 * k - 2);
            q1 += b1[k] * Math.Pow(x, -2 * k - 3);
        }
        return 2 * cu * (p1 * Math.Cos(t2) - q1 * Math.Sin(t2)) / x;
    }

    // S4/fmm/fft_iface.cpp, fft_next_fast_size
    private static int NextFastSize(int n)
    {
        for (;; n++)
        {
            int m = n;
            while (m % 2 == 0) m /= 2;
            while (m % 3 == 0) m /= 3;
            while (m % 5 == 0) m /= 5;
            if (m <= 1) return n;
        }
    }

}
