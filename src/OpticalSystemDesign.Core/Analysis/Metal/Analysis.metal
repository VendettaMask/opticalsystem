#include <metal_stdlib>
using namespace metal;

// Layout matches MetalNative.Parameters. The FFT uses height for log2(width).
struct Args {
    int width, height, kw, kh, anchor, components, first, count;
};

// Each scalar is (high, low). Safe math is required: never reassociate the
// residuals, and use a fused product only where explicitly requested.
inline float2 addPair(float2 a, float2 b)
{
    float s = a.x + b.x, v = s - a.x;
    float r = ((a.x - (s - v)) + (b.x - v)) + (a.y + b.y);
    float hi = s + r;
    return float2(hi, (s - hi) + r);
}

inline float2 mulPair(float2 a, float2 b)
{
    float p = a.x * b.x;
    float e = fma(a.x, b.x, -p) + (a.x * b.y + a.y * b.x);
    float hi = p + e;
    return float2(hi, (p - hi) + e);
}

// One group per line. For a pupil, kw is the unpadded input width. Modes
// 1/2 are the PSF passes, 3 is both MTF axes. A pair holds one real scalar.
kernel void fftRows(device const float4* input [[buffer(0)]], device float2* output [[buffer(1)]],
                    constant float4* roots [[buffer(2)]], constant Args& a [[buffer(3)]],
                    threadgroup float4* line [[threadgroup(0)]],
                    uint group [[threadgroup_position_in_grid]], uint lane [[thread_index_in_threadgroup]],
                    uint threads [[threads_per_threadgroup]])
{
    uint n = a.width;
    uint width = a.kw ? a.kw : n;
    bool axes = a.components == 3;
    // kh is the number of groups for one pupil, or zero for the original
    // single transform. Each pupil owns its input and output slices.
    uint batch = a.kh ? group / uint(a.kh) : 0;
    uint row = group - batch * uint(a.kh);
    input += batch * width * (a.components == 2 ? n : width);
    output += batch * n * (a.components == 2 ? n : 2 * width);
    uint offset = axes ? 0 : (n - width) / 2;
    for (uint i = lane; i < n; i += threads) {
        uint col = i - offset;
        float4 value = 0;
        if (col < width) {
            if (axes) value = row < width ? input[col * width + row] : input[(row - width) * width + col];
            else value = input[row * width + col];
        }
        line[reverse_bits(i) >> (32 - a.height)] = value;
    }
    for (uint h = 1; h < n; h *= 2) {
        threadgroup_barrier(mem_flags::mem_threadgroup);
        for (uint i = lane; i < n / 2; i += threads) {
            uint j = i % h, k = (i - j) * 2 + j;
            float4 x = line[k], y = line[k + h], z = roots[h + j];
            float2 re = addPair(mulPair(y.xy, z.xy), -mulPair(y.zw, z.zw));
            float2 im = addPair(mulPair(y.xy, z.zw),  mulPair(y.zw, z.xy));
            line[k] = float4(addPair(x.xy, re), addPair(x.zw, im));
            line[k + h] = float4(addPair(x.xy, -re), addPair(x.zw, -im));
        }
    }
    threadgroup_barrier(mem_flags::mem_threadgroup);
    for (uint i = lane; i < n; i += threads) {
        float4 v = line[i];
        if (axes || a.components == 2) {
            uint pos = axes ? row * n + i : ((i + n / 2) % n) * n + ((row + n / 2) % n);
            output[pos] = addPair(mulPair(v.xy, v.xy), mulPair(v.zw, v.zw));
        } else {
            uint pos = 2 * (i * width + row);
            output[pos] = v.xy;
            output[pos + 1] = v.zw;
        }
    }
}

// Four pre-normalized weights per source. Axes contain left/right field
// numbers and top/bottom field row offsets, including clamped halo pixels.
kernel void sampledGrid(device const float2* weights [[buffer(0)]], device const float2* samples [[buffer(1)]],
                        device const int2* axes [[buffer(2)]], device float2* output [[buffer(3)]],
                        constant Args& a [[buffer(4)]], uint id [[thread_position_in_grid]])
{
    if (id >= uint(a.count)) return;
    int i = a.first + id, cx = i % a.width + a.anchor, cy = i / a.width + (a.kh - 1) / 2;
    int area = a.kw * a.kh;
    float2 sum = 0;
    for (int y = max(0, cy - a.kh + 1); y <= min(a.height - 1, cy); ++y) {
        int2 rows = axes[a.width + y];
        for (int x = max(0, cx - a.kw + 1); x <= min(a.width - 1, cx); ++x) {
            int2 columns = axes[x];
            int k = (cy - y) * a.kw + cx - x;
            int p = (y * a.width + x) * 4;
            float2 s = mulPair(weights[p], samples[(rows.x + columns.x) * area + k]);
            s = addPair(s, mulPair(weights[p+1], samples[(rows.x + columns.y) * area + k]));
            s = addPair(s, mulPair(weights[p+2], samples[(rows.y + columns.x) * area + k]));
            s = addPair(s, mulPair(weights[p+3], samples[(rows.y + columns.y) * area + k]));
            sum = addPair(sum, s);
        }
    }
    output[i] = sum;
}

inline float2 reconstruct(device const float2* taps, device const float2* maps, constant Args& a, int p, int k)
{
    float2 value = taps[k];
    for (int j = 0; j < a.components; ++j)
        value = addPair(value, mulPair(maps[j * a.width * a.height + p], taps[(j + 1) * a.kw + k]));
    return value;
}

// For basis kernels kw is the number of nonzero tap positions. Keep signed
// mass separate from positive mass; finite-window clipping only happens later.
kernel void normalizeBasis(device const float2* taps [[buffer(0)]], device const float2* maps [[buffer(1)]],
                           device float4* masses [[buffer(2)]], constant Args& a [[buffer(3)]],
                           uint id [[thread_position_in_grid]])
{
    if (id >= uint(a.count)) return;
    int p = a.first + id;
    float2 pos = 0, neg = 0;
    for (int k = 0; k < a.kw; ++k) {
        float2 v = reconstruct(taps, maps, a, p, k);
        if (v.x > 0) pos = addPair(pos, v);
        else neg = addPair(neg, -v);
    }
    masses[p] = float4(pos, neg);
}

kernel void gatherBasis(device const float2* taps [[buffer(0)]], device const float2* maps [[buffer(1)]],
                        device const int2* offsets [[buffer(2)]], device const float2* scales [[buffer(3)]],
                        device float2* output [[buffer(4)]], constant Args& a [[buffer(5)]],
                        uint id [[thread_position_in_grid]])
{
    if (id >= uint(a.count)) return;
    int i = a.first + id;
    int2 dest(i % a.width, i / a.width);
    float2 sum = 0;
    for (int k = a.kw - 1; k >= 0; --k) {
        int2 src = dest - offsets[k];
        if (any(src < int2(0)) || any(src >= int2(a.width, a.height))) continue;
        int p = src.y * a.width + src.x;
        if (scales[p].x == 0) continue;
        float2 v = reconstruct(taps, maps, a, p, k);
        if (v.x > 0) sum = addPair(sum, mulPair(v, scales[p]));
    }
    output[i] = sum;
}
