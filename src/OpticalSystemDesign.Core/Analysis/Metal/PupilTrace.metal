#include <metal_stdlib>
using namespace metal;

// The path difference is a subtraction of two long optical paths, followed
// by division by a wavelength in mm. A float pair is insufficient here.
// Binary64, normal numbers and zero only, round to nearest, ties to even.
// Out-of-domain operations propagate an invalid value for CPU replay.
namespace Trace {
typedef ulong Bits;
constant Bits signBit = 1ul << 63;
constant Bits hidden = 1ul << 52;
constant Bits one = 1023ul << 52;
constant Bits invalid = 2047ul << 52;
inline Bits mag(Bits x) { return x & ~signBit; }
inline Bits neg(Bits x) { return x == 0 ? 0 : x ^ signBit; }
inline int exponent(Bits x) { return int((x >> 52) & 2047); }
inline Bits mantissa(Bits x) { return (x & (hidden - 1)) | hidden; }
inline Bits encode(Bits sign, int e, Bits m)
{
    Bits value = (Bits(e - 1) << 52) + m;
    return e <= 0 || e >= 2047 || value >= invalid ? invalid : sign | value;
}
// Three guard bits, with the last bit sticky.
inline Bits roundMantissa(Bits sign, int e, Bits m)
{
    return encode(sign, e, (m + 3 + ((m >> 3) & 1)) >> 3);
}
inline Bits shiftSticky(Bits value, uint count)
{
    return (value >> count) | Bits((value & ((1ul << count) - 1)) != 0);
}
inline Bits add(Bits a, Bits b)
{
    bool swap = mag(a) < mag(b);
    Bits x = swap ? b : a, y = swap ? a : b;
    if (mag(x) >= invalid) return invalid;
    if (!mag(y)) return x;
    int e = exponent(x);
    uint shift = min(56, e - exponent(y));
    Bits large = mantissa(x) << 3, small = shiftSticky(mantissa(y) << 3, shift);
    Bits sum = ((x ^ y) & signBit) ? large - small : large + small;
    if (!sum) return 0;
    if (sum >= (1ul << 56)) return roundMantissa(x & signBit, e + 1, shiftSticky(sum, 1));
    uint zeros = uint(sum >> 32) ? clz(uint(sum >> 32)) : 32 + clz(uint(sum));
    return roundMantissa(x & signBit, e - int(zeros - 8), sum << (zeros - 8));
}
inline Bits sub(Bits a, Bits b) { return add(a, neg(b)); }
inline Bits mul(Bits a, Bits b)
{
    if (mag(a) >= invalid || mag(b) >= invalid) return invalid;
    if (!mag(a) || !mag(b)) return 0;
    // Exact 53 x 53 product in two words, then round once.
    Bits x = mantissa(a), y = mantissa(b);
    Bits lo = Bits(uint(x)) * uint(y);
    Bits mid = (x >> 32) * uint(y) + (y >> 32) * uint(x) + (lo >> 32);
    Bits hi = (x >> 32) * (y >> 32) + (mid >> 32);
    lo = (mid << 32) | uint(lo);
    int carry = hi >= (1ul << 41);
    uint shift = 49 + carry;
    Bits m = (hi << (64 - shift)) | shiftSticky(lo, shift);
    return roundMantissa((a ^ b) & signBit, exponent(a) + exponent(b) - 1023 + carry, m);
}
inline Bits divide(Bits a, Bits b)
{
    if (mag(a) >= invalid || mag(b) >= invalid || !mag(b)) return invalid;
    if (!mag(a)) return 0;
    Bits x = mantissa(a), y = mantissa(b);
    int shift = x < y;
    Bits r = (x << shift) - y, q = 1;
    // Restoring division. Keep the exact remainder for rounding.
    #pragma clang loop unroll_count(4)
    for (int i = 0; i < 52; ++i) {
        r <<= 1;
        bool take = r >= y;
        r = take ? r - y : r;
        q = (q << 1) | Bits(take);
    }
    r <<= 1;
    return encode((a ^ b) & signBit, exponent(a) - exponent(b) + 1023 - shift,
        q + Bits(r > y || (r == y && (q & 1))));
}
inline Bits root(Bits a)
{
    if (a >= invalid) return invalid;
    if (!a) return 0;
    int e = exponent(a) - 1023;
    Bits digits = mantissa(a) << (10 + (e & 1)), q = 0, r = 0;
    // Consume one pair of radicand bits per result bit. The rounding
    // midpoint squared is q*q + q + 1/4, never an integer.
    #pragma clang loop unroll_count(4)
    for (int i = 0; i < 53; ++i) {
        r = (r << 2) | (digits >> 62);
        digits <<= 2;
        Bits trial = (q << 2) | 1;
        bool take = r >= trial;
        r = take ? r - trial : r;
        q = (q << 1) | Bits(take);
    }
    return encode(0, (e >> 1) + 1023, q + Bits(r > q));
}

struct Vec { Bits x, y, z; };
inline Bits dot3(Vec a, Vec b) { return add(add(mul(a.x,b.x), mul(a.y,b.y)), mul(a.z,b.z)); }
inline Vec scale(Vec v, Bits a) { return {mul(v.x,a), mul(v.y,a), mul(v.z,a)}; }
inline Vec plus(Vec u, Vec v) { return {add(u.x,v.x), add(u.y,v.y), add(u.z,v.z)}; }
inline Vec unit(Vec v) { return scale(v, divide(one, root(dot3(v,v)))); }

struct Surface {
    Bits z, radius, curvature, aperture2, index, ratio, factor;
    int kind, count;
    long identical;
    Bits conic;
};
struct Launch { Vec point, direction; };
struct Result { Vec point, direction; Bits path; long status; };
struct Args { int surfaces, stride, probe, kh, anchor, components, first, count; };

// EvenAsphereGeometry uses the scalar intersection/interaction path even
// within a SIMD bundle. Division by the length is intentionally componentwise.
inline Vec normalizedScalar(Vec d)
{
    Bits length = root(dot3(d,d));
    return {divide(d.x,length), divide(d.y,length), divide(d.z,length)};
}

inline Bits evenSag(constant Surface &s, constant Bits *a, Bits x, Bits y)
{
    Bits r2 = add(mul(x,x),mul(y,y));
    Bits arg = sub(one,mul(s.factor,r2));
    if (arg >= invalid || arg < (1015ul << 52)) return invalid;
    Bits sag = divide(mul(s.curvature,r2),add(one,root(arg)));
    Bits power = r2;
    for (int i = 0; i < s.count; i++) {
        sag = add(sag,mul(a[i],power));
        power = mul(power,r2);
    }
    return sag;
}

// Accept only the direct forward Newton branch of GeometryIntersectionSolver.
// Leave backtracking, domain edges, brackets needing bisection and other
// roots to the managed solver starting from the original launch.
inline bool evenHit(constant Surface &s, constant Bits *a, thread Vec &point,
                    Vec d, thread Bits &distance, thread Vec &normal)
{
    Vec o = point;
    Bits t = divide(neg(o.z),d.z);
    if (t & signBit) t = 0;
    Bits prior = invalid, last = 0, low = 0, high = invalid;
    for (int iteration = 0; iteration < 8; iteration++) {
        point = plus(o,scale(d,t));
        Bits x = point.x, y = point.y;
        Bits sag = evenSag(s,a,x,y);
        Bits residual = sub(point.z,sag);
        if (mag(residual) >= invalid) return false;
        if (iteration && ((prior ^ residual) & signBit) && residual) {
            low = min(last,t);
            high = max(last,t);
        } else if (mag(residual) >= mag(prior)) return false;
        Bits hx = mul(0x3ec0c6f7a0b5ed8dul,max(one,mag(x)));
        Bits hy = mul(0x3ec0c6f7a0b5ed8dul,max(one,mag(y)));
        Bits grad[4];
        #pragma clang loop unroll(disable)
        for (int k = 0; k < 4; k++) {
            Bits u = k == 0 ? sub(x,hx) : k == 1 ? add(x,hx) : x;
            Bits v = k == 2 ? sub(y,hy) : k == 3 ? add(y,hy) : y;
            grad[k] = evenSag(s,a,u,v);
        }
        Bits gx = divide(sub(grad[1],grad[0]),add(hx,hx));
        Bits gy = divide(sub(grad[3],grad[2]),add(hy,hy));
        if (mag(gx) >= invalid || mag(gy) >= invalid) return false;
        Bits tolerance = mul(0x3ddb7cdfd9d7bdbbul,max(one,max(root(dot3(point,point)),mag(sag))));
        if (tolerance >= invalid) return false;
        if (mag(residual) <= tolerance) {
            Bits r2 = add(mul(x,x),mul(y,y));
            Bits poly = 0, power = one;
            for (int i = 0; i < s.count; i++) {
                poly = add(poly,mul(a[10+i],power));
                power = mul(power,r2);
            }
            Bits slope = add(divide(s.curvature,root(sub(one,mul(s.factor,r2)))),poly);
            normal = normalizedScalar({neg(mul(x,slope)),neg(mul(y,slope)),one});
            distance = t;
            return normal.z < invalid;
        }
        Bits derivative = sub(sub(d.z,mul(gx,d.x)),mul(gy,d.y));
        if (mag(derivative) < (1010ul << 52)) return false;
        prior = residual;
        last = t;
        t = sub(t,divide(residual,derivative));
        if (t >= high || (high != invalid && t <= low)) return false;
    }
    return false;
}

// A conic with no polynomial terms uses the managed SIMD quadratic, not
// the Newton iteration. Reject ambiguous roots rather than selecting by sign.
inline bool conicRoot(constant Surface &s, Vec o, Vec d, Bits t)
{
    if (mag(t) >= invalid || ((t & signBit) && mag(t) > 0x3d719799812dea11ul)) return false;
    Vec q = plus(o,scale(d,(t & signBit) ? 0 : t));
    Bits r2 = add(mul(q.x,q.x),mul(q.y,q.y));
    Bits arg = sub(one,mul(s.factor,r2));
    if (mag(arg) >= invalid || ((arg & signBit) && mag(arg) > 0x3d719799812dea11ul)) return false;
    Bits sag = divide(mul(s.curvature,r2),add(one,root((arg & signBit) ? 0 : arg)));
    return mag(sag) < invalid && mag(q.z) < invalid &&
        mag(sub(q.z,sag)) <= mul(0x3e45798ee2308c3aul,max(one,max(mag(q.z),mag(sag))));
}

inline Bits conicDistance(constant Surface &s, Vec o, Vec d)
{
    constexpr Bits two = 1024ul << 52, four = 1025ul << 52;
    Bits k = add(one,s.conic);
    Bits a = add(add(mul(d.x,d.x),mul(d.y,d.y)),mul(mul(k,d.z),d.z));
    Bits b = mul(two,add(sub(add(mul(o.x,d.x),mul(o.y,d.y)),mul(s.radius,d.z)),mul(mul(k,o.z),d.z)));
    Bits c = add(sub(add(mul(o.x,o.x),mul(o.y,o.y)),mul(mul(two,s.radius),o.z)),mul(mul(k,o.z),o.z));
    if (mag(a) < 0x3cd203af9ee75616ul) {
        if (mag(b) < 0x3cd203af9ee75616ul) return invalid;
        Bits t = divide(neg(c),b);
        return conicRoot(s,o,d,t) ? ((t & signBit) ? 0 : t) : invalid;
    }
    Bits r = root(sub(mul(b,b),mul(mul(four,a),c)));
    Bits t1 = divide(sub(neg(b),r),mul(two,a));
    Bits t2 = divide(add(neg(b),r),mul(two,a));
    if (mag(t1) >= invalid || mag(t2) >= invalid) return invalid;
    bool first = conicRoot(s,o,d,t1), second = conicRoot(s,o,d,t2);
    if (first == second) return invalid;
    Bits t = first ? t1 : t2;
    return (t & signBit) ? 0 : t;
}

inline Vec conicNormal(constant Surface &s, Vec p)
{
    Bits zc = mul(p.z,s.curvature);
    Bits arg = add(mul(mul(zc,s.conic),sub(mul(zc,add(s.conic,one)),1024ul << 52)),one);
    Bits scaleN = divide(s.curvature,root(arg));
    Bits offset = sub(divide(one,s.curvature),mul(p.z,s.conic));
    return {neg(mul(p.x,scaleN)),neg(mul(p.y,scaleN)),mul(sub(offset,p.z),scaleN)};
}

inline bool refractScalar(constant Surface &s, Vec n, thread Vec &d)
{
    if (!s.identical) {
        Bits cosine = dot3(d,n);
        if (cosine < (1022ul << 52) || cosine >= invalid) return false;
        Bits transmitted = root(sub(one,mul(mul(s.ratio,s.ratio),sub(one,mul(cosine,cosine)))));
        d = normalizedScalar(plus(scale(d,s.ratio),scale(n,sub(transmitted,mul(s.ratio,cosine)))));
    }
    return d.z < invalid;
}

inline bool advanceEven(constant Surface &s, constant Bits *a, thread Vec &p, thread Vec &d,
                        thread Bits &opl, thread Bits &distance, thread bool &blocked, bool probe)
{
    Vec n;
    if (!evenHit(s,a,p,d,distance,n)) return false;
    Bits r2 = add(mul(p.x,p.x),mul(p.y,p.y));
    if (r2 >= invalid) return false;
    if (!probe && r2 > s.aperture2) { blocked = true; return true; }
    p.z = add(p.z,s.z);
    opl = add(opl,mul(distance,s.index));
    return refractScalar(s,n,d) && mag(opl) < invalid;
}

// Stop probes are scalar geometry-only traces, not SIMD final-ray traces.
// Use the verified vertex-plane solution and its incidence squared. Apertures
// are ignored only in this pass, just like SequentialRayTracer.SurfaceProbe.
inline bool probeFace(constant Surface &s, constant Bits *a, thread Vec &p, thread Vec &d)
{
    if (d.z < (1022ul << 52) || d.z > one + (1ul << 48)) return false;
    p.z = sub(p.z,s.z);
    if (s.kind == 2) {
        Bits path = 0, distance = 0;
        bool blocked = false;
        return advanceEven(s,a,p,d,path,distance,blocked,true);
    }
    if (mag(sub(root(dot3(d,d)),one)) > 0x3d06849b86a12b9bul) return false;
    Bits t = divide(neg(p.z),d.z);
    if (t >= invalid) return false;
    Vec q = {add(p.x,mul(d.x,t)),add(p.y,mul(d.y,t)),0};
    Bits incidence = mul(d.z,d.z);
    Vec n = {0,0,one};
    if (s.radius) {
        Bits c = s.curvature;
        Bits b = sub(d.z,mul(c,add(mul(q.x,d.x),mul(q.y,d.y))));
        Bits r2 = add(mul(q.x,q.x),mul(q.y,q.y));
        Bits quadratic = add(one,mul(mul(s.conic,d.z),d.z));
        incidence = sub(mul(b,b),mul(mul(mul(quadratic,c),c),r2));
        if (b >= invalid || incidence >= invalid || incidence < (1021ul << 52)) return false;
        Bits step = divide(mul(c,r2),add(b,root(incidence)));
        if (add(t,step) >= invalid) return false;
        q = plus(q,scale(d,step));
        Bits arg = sub(one,mul(s.factor,add(mul(q.x,q.x),mul(q.y,q.y))));
        if (arg >= invalid || arg < (1015ul << 52)) return false;
        Bits sag = divide(mul(c,add(mul(q.x,q.x),mul(q.y,q.y))),add(one,root(arg)));
        if (mag(sub(sag,q.z)) > 0x3ddb7cdfd9d7bdbbul) return false;
        n = {neg(mul(c,q.x)),neg(mul(c,q.y)),sub(one,mul(c,q.z))};
        if (n.z >= invalid || dot3(n,d) >= invalid) return false;
        // For negative curvature the other algebraic root must be
        // on the opposite sheet, or behind the launch.
        if (!s.conic && (c & signBit)) {
            Bits other = divide(add(b,root(incidence)),c);
            if (mag(other) >= invalid) return false;
            if (!(add(t,other) & signBit) && mul(mul(d.z,other),c) <= one + (1ul << 46)) return false;
        }
        if (s.conic) n = conicNormal(s,q);
        incidence = min(one,incidence);
    } else if (mag(add(p.z,mul(t,d.z))) > 0x3ddb7cdfd9d7bdbbul) return false;
    p = {q.x,q.y,add(q.z,s.z)};
    if (s.conic && s.radius) return refractScalar(s,n,d);
    if (!s.identical) {
        Bits cosT = root(sub(one,mul(mul(s.ratio,s.ratio),sub(one,incidence))));
        d = plus(scale(d,s.ratio),scale(n,sub(cosT,mul(s.ratio,root(incidence)))));
    }
    return d.z < invalid && mag(p.x) < invalid && mag(p.y) < invalid && mag(p.z) < invalid;
}

// Follows ManagedCpuBackend's operation order, including normalization,
// explicit-sag validation and the circular aperture boundary.
// Only the unambiguous forward, near-vertex branch is handled on device.
inline bool advance(constant Surface &s, constant Bits *a, thread Vec &p, thread Vec &d, thread Bits &opl,
                    thread Bits &distance, thread bool &blocked)
{
    constexpr Bits two = 1024ul << 52, four = 1025ul << 52;
    p.z = sub(p.z, s.z);
    if (d.z < (1022ul << 52) || d.z > one + (1ul << 48)) return false;
    if (s.kind == 2) return advanceEven(s,a,p,d,opl,distance,blocked,false);
    if (!s.radius) {
        distance = divide(neg(p.z), d.z);
    } else if (s.conic) {
        if (mag(p.z) > (1032ul << 52)) return false;
        distance = conicDistance(s,p,d);
    } else {
        if (mag(p.z) > (1032ul << 52)) return false;
        Bits a = dot3(d,d);
        Bits b = mul(two, add(sub(add(mul(p.x,d.x), mul(p.y,d.y)), mul(s.radius,d.z)), mul(p.z,d.z)));
        Bits c = add(sub(add(mul(p.x,p.x), mul(p.y,p.y)), mul(mul(two,s.radius),p.z)),mul(p.z,p.z));
        Bits delta = sub(mul(b,b), mul(mul(four,a),c));
        Bits r = root(delta);
        distance = divide(s.radius & signBit ? add(neg(b),r) : sub(neg(b),r), mul(two,a));
    }
    if (distance >= invalid) return false;
    p = plus(p, scale(d, distance));
    Bits rho2 = add(mul(p.x,p.x), mul(p.y,p.y));
    if (rho2 >= invalid || mag(p.z) >= invalid) return false;
    Vec normal = {0,0,one};
    if (s.radius && s.conic) {
        Bits arg = sub(one,mul(s.factor,rho2));
        normal = conicNormal(s,p);
        if (arg >= invalid || arg < (1015ul << 52) || normal.z >= invalid) return false;
    } else if (s.radius) {
        Bits u = s.curvature;
        Bits arg = sub(one, mul(mul(u,u),rho2));
        if (arg < (1021ul << 52) || arg > one) return false;
        Bits sag = divide(mul(u,rho2), add(one,root(arg)));
        // 2^-28 is strictly inside the scalar 1e-8 absolute sag tolerance.
        if (mag(sub(p.z,sag)) > (995ul << 52)) return false;
        normal = {neg(mul(u,p.x)),neg(mul(u,p.y)),sub(one,mul(u,p.z))};
        // The far root must lie on the opposite hemisphere. Otherwise
        // leave multiple eligible forward hits to the shared CPU solver.
        // z_far/r = z_near/r + 2*(d.n)*d.z/(d.d). Test this
        // directly instead of imposing a paraxial incidence angle limit.
        Bits separation = mul(mul(two,dot3(d,normal)),d.z);
        Bits required = mul(add(normal.z,1013ul << 52),dot3(d,d)); // 2^-10 margin
        if (separation >= invalid || separation <= required) return false;
    }
    if (rho2 > s.aperture2) { blocked = true; return true; }
    p.z = add(p.z,s.z);
    opl = add(opl,mul(distance,s.index));
    d = unit(d);
    normal = unit(normal);
    Bits cosI = dot3(d,normal);
    if (cosI < (1022ul << 52) || cosI >= invalid) return false;
    Bits sinT2 = mul(mul(s.ratio,s.ratio),sub(one,mul(cosI,cosI)));
    Bits cosT = root(sub(one,sinT2));
    d = unit(plus(scale(d,s.ratio), scale(normal, sub(cosT,mul(s.ratio,cosI)))));
    return mag(d.z) < invalid && mag(opl) < invalid;
}
}

kernel void tracePupil(device const Trace::Launch *input [[buffer(0)]],
                       constant Trace::Surface *surfaces [[buffer(1)]],
                       device Trace::Result *output [[buffer(2)]],
                       device Trace::Bits *lengths [[buffer(3)]],
                       constant Trace::Bits *coefficients [[buffer(4)]],
                       constant Trace::Args &args [[buffer(5)]],
                       uint2 gid [[thread_position_in_grid]])
{
    if (gid.x >= uint(args.count)) return;
    // The second dimension is one for ordinary propagation and stop probes.
    // Equal unaimed grids can share launches but never optical data or output.
    int i = args.first + int(gid.x);
    int band = int(gid.y);
    int base = band * args.surfaces;
    Trace::Vec p = input[i].point, d = input[i].direction;
    Trace::Bits path = 0;
    long status = 1;
    for (int j = 0; j < args.surfaces; ++j) {
        if (args.probe) {
            if (!Trace::probeFace(surfaces[j],coefficients + j * 20,p,d)) { status = -1; break; }
            continue;
        }
        Trace::Bits step = 0;
        bool blocked = false;
        if (!Trace::advance(surfaces[base + j], coefficients + (base + j) * 20, p, d, path, step, blocked)) { status = -1; break; }
        if (blocked) { status = j + 1 == args.surfaces ? -1 : 0; break; }
        lengths[(base + j) * args.stride + i] = step;
    }
    output[band * args.stride + i] = {p, d, path, status};
}
