/*
/*
   A C-program for MT19937, with initialization improved 2002/1/26.
   Coded by Takuji Nishimura and Makoto Matsumoto.

   Before using, initialize the state by using init_genrand(seed)
   or init_by_array(init_key, key_length).

   Copyright (C) 1997 - 2002, Makoto Matsumoto and Takuji Nishimura,
   All rights reserved.

   Redistribution and use in source and binary forms, with or without
   modification, are permitted provided that the following conditions
   are met:

     1. Redistributions of source code must retain the above copyright
        notice, this list of conditions and the following disclaimer.

     2. Redistributions in binary form must reproduce the above copyright
        notice, this list of conditions and the following disclaimer in the
        documentation and/or other materials provided with the distribution.

     3. The names of its contributors may not be used to endorse or promote
        products derived from this software without specific prior written
        permission.

   THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
   "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
   LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
   A PARTICULAR PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL THE COPYRIGHT OWNER OR
   CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
   EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
   PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
   PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
   LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
   NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
   SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.


   Any feedback is very welcome.
   http://www.math.sci.hiroshima-u.ac.jp/~m-mat/MT/emt.html
   email: m-mat @ math.sci.hiroshima-u.ac.jp (remove space)
*/
// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.

namespace OpticalSystemDesign.MicroOptics;

// support/mt19937ar.c and random.cpp. State is per simulation, including
// the seed, so concurrent solves cannot advance one another's sequence.
internal sealed class NanoMeepRandom
{
    private const int N = 624, M = 397;
    private readonly uint[] _mt = new uint[N];
    private int _next = N;
    internal NanoMeepRandom(uint seed)
    {
        _mt[0] = seed;
        for (int i = 1; i < N; i++)
        {
            uint x = _mt[i - 1];
            _mt[i] = unchecked(1812433253U * (x ^ (x >> 30)) + (uint)i);
        }
    }

    private uint GenRand()
    {
        if (_next == N)
        {
            for (int k = 0; k < N; k++)
            {
                uint y = (_mt[k] & 0x80000000U) | (_mt[(k+1) % N] & 0x7fffffffU);
                _mt[k] = _mt[(k+M) % N] ^ (y >> 1) ^ ((y & 1) != 0 ? 0x9908b0dfU : 0);
            }
            _next = 0;
        }
        uint v = _mt[_next++];
        v ^= v >> 11;
        v ^= (v << 7) & 0x9d2c5680U;
        v ^= (v << 15) & 0xefc60000U;
        return v ^ (v >> 18);
    }

    private double Res53() => ((GenRand() >> 5) * 67108864d + (GenRand() >> 6)) * (1 / 9007199254740992d);

    internal double Gaussian(double stddev)
    {
        double v1, v2, s;
        do
        {
            v1 = 2 * Res53() - 1;
            v2 = 2 * Res53() - 1;
            s = v1*v1 + v2*v2;
        } while (s >= 1);
        return s == 0 ? 0 : v1 * Math.Sqrt(-2 * Math.Log(s) / s) * stddev;
    }
}
