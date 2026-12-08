// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Fluxion.DebugDraw;

/// <summary>The arithmetic the pen rests on, written out sum by sum as Fluxion Math does it, so every vertex
/// is the Zig library's to the bit: no fused multiply-add, no reordered dot product, and Zig's own sine and
/// cosine. A <see cref="Matrix4x4"/> is Fluxion Math's mat4 as it lies in memory: its rows are the columns,
/// so a point goes through it as <c>Vector3.Transform</c> takes it.</summary>
internal static class Exact
{
    public const float Tau = 6.28318548f;
    public const float Pi = 3.14159274f;

    public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vector3 Cross(Vector3 a, Vector3 b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static float Length(Vector3 v) => MathF.Sqrt(Dot(v, v));

    public static float Length(Vector2 v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y);

    public static bool TryNormalize(Vector3 v, out Vector3 unit)
    {
        var length = Length(v);
        unit = length == 0 ? default : v * (1f / length);
        return length != 0;
    }

    public static bool TryNormalize(Vector2 v, out Vector2 unit)
    {
        var length = Length(v);
        unit = length == 0 ? default : v * (1f / length);
        return length != 0;
    }

    /// <summary>A unit vector at right angles to <paramref name="v"/>: crossed with the axis it is least along.</summary>
    public static Vector3 AnyPerpendicular(Vector3 v)
    {
        var a = Vector3.Abs(v);
        var axis = a.X <= a.Y && a.X <= a.Z ? Vector3.UnitX : a.Y <= a.Z ? Vector3.UnitY : Vector3.UnitZ;
        TryNormalize(Cross(v, axis), out var unit);
        return unit;
    }

    public static Vector3 Reject(Vector3 v, Vector3 from)
    {
        var d = Dot(from, from);
        return d == 0 ? v - Vector3.Zero : v - from * (Dot(v, from) / d);
    }

    public static Vector2 Perpendicular(Vector2 v) => new(-v.Y, v.X);

    public static Vector2 FromAngle(float radians) => new(Cos(radians), Sin(radians));

    // ---- Matrices: the columns are the rows of a Matrix4x4

    private static ref Vector4 Column(ref Matrix4x4 m, int i) => ref Unsafe.Add(ref Unsafe.As<Matrix4x4, Vector4>(ref m), i);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector4 Mul(in Matrix4x4 m, Vector4 v) => Columns.Of(m).Mul(v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 MulPoint(in Matrix4x4 m, Vector3 v) => Columns.Of(m).Point(v);

    /// <summary>A matrix as its four columns, by value: what a pen keeps, so that nothing takes its address and it
    /// can stay in registers.</summary>
    internal readonly record struct Columns(Vector128<float> X, Vector128<float> Y, Vector128<float> Z, Vector128<float> W)
    {
        public static Columns Of(in Matrix4x4 m) => Unsafe.BitCast<Matrix4x4, Columns>(m);

        public Matrix4x4 Matrix => Unsafe.BitCast<Columns, Matrix4x4>(this);

        /// <summary>((c0 x + c1 y) + c2 z) + c3 w, two roundings a term.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector4 Mul(Vector4 v) => (Linear(v.AsVector128()) + W * Vector128.Shuffle(v.AsVector128(), Vector128.Create(3))).AsVector4();

        /// <summary><see cref="Mul"/> with w one: c3 itself, which is what c3 times one is, to the bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector3 Point(Vector3 v) => Point(v.AsVector128Unsafe()).AsVector3();

        /// <summary><see cref="Point"/> lane by lane: the last lane is whatever it comes to.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector128<float> Point(Vector128<float> v) => Linear(v) + W;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Vector128<float> Linear(Vector128<float> p) =>
            X * Vector128.Shuffle(p, Vector128.Create(0)) + Y * Vector128.Shuffle(p, Vector128.Create(1)) + Z * Vector128.Shuffle(p, Vector128.Create(2));
    }

    /// <summary>Fluxion's a times b: b applied first.</summary>
    public static Matrix4x4 Mul(in Matrix4x4 a, Matrix4x4 b)
    {
        for (var i = 0; i < 4; i++) Column(ref b, i) = Mul(a, Column(ref b, i));
        return b;
    }

    /// <summary>The point through <paramref name="m"/> and the perspective divide; false where w is zero.</summary>
    public static bool Project(in Matrix4x4 m, Vector3 v, out Vector3 projected)
    {
        var p = Mul(m, new Vector4(v, 1));
        if (p.W == 0)
        {
            projected = default;
            return false;
        }
        var inverse = 1f / p.W;
        projected = new Vector3(p.X * inverse, p.Y * inverse, p.Z * inverse);
        return true;
    }

    public static Matrix4x4 Translation(Vector3 t) => Matrix4x4.CreateTranslation(t);

    /// <summary>Fluxion's quaternion of a turn: the identity for a zero axis.</summary>
    public static Quaternion FromAxisAngle(Vector3 axis, float radians)
    {
        if (!TryNormalize(axis, out var unit)) return Quaternion.Identity;
        var half = radians * 0.5f;
        var s = Sin(half);
        return new Quaternion(unit.X * s, unit.Y * s, unit.Z * s, Cos(half));
    }

    /// <summary>Fluxion's rotation matrix of a turn about <paramref name="axis"/>.</summary>
    public static Matrix4x4 RotationOf(Vector3 axis, float radians)
    {
        var q = FromAxisAngle(axis, radians);
        var length = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
        if (length == 0) q = Quaternion.Identity;
        else
        {
            var inverse = 1f / length;
            q = new Quaternion(q.X * inverse, q.Y * inverse, q.Z * inverse, q.W * inverse);
        }
        float x = q.X, y = q.Y, z = q.Z, w = q.W;
        float xx = x * x, yy = y * y, zz = z * z, xy = x * y, xz = x * z, yz = y * z, wx = w * x, wy = w * y, wz = w * z;
        return new Matrix4x4(
            1 - 2 * (yy + zz), 2 * (xy + wz), 2 * (xz - wy), 0,
            2 * (xy - wz), 1 - 2 * (xx + zz), 2 * (yz + wx), 0,
            2 * (xz + wy), 2 * (yz - wx), 1 - 2 * (xx + yy), 0,
            0, 0, 0, 1);
    }

    /// <summary>v turned by q: v + 2w(u × v) + u × 2(u × v).</summary>
    public static Vector3 Rotate(Quaternion q, Vector3 v)
    {
        var u = new Vector3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2f;
        return v + t * q.W + Cross(u, t);
    }

    // ---- Zig's sine and cosine of a float (compiler-rt, after musl)

    private const double Pio2x1 = 1 * Math.PI / 2, Pio2x2 = 2 * Math.PI / 2, Pio2x3 = 3 * Math.PI / 2, Pio2x4 = 4 * Math.PI / 2;

    public static float Cos(float x)
    {
        var ix = BitConverter.SingleToUInt32Bits(x);
        var sign = ix >> 31 != 0;
        ix &= 0x7fffffff;
        if (ix <= 0x3f490fda) return ix < 0x39800000 ? 1f : CosKernel(x);
        if (ix <= 0x407b53d1)
            return ix > 0x4016cbe3 ? -CosKernel(sign ? x + Pio2x2 : x - Pio2x2) : SinKernel(sign ? x + Pio2x1 : Pio2x1 - x);
        if (ix <= 0x40e231d5)
            return ix > 0x40afeddf ? CosKernel(sign ? x + Pio2x4 : x - Pio2x4) : SinKernel(sign ? -x - Pio2x3 : x - Pio2x3);
        if (ix >= 0x7f800000) return x - x;
        var n = ReduceByHalfPi(x, out var y);
        return (n & 3) switch { 0 => CosKernel(y), 1 => SinKernel(-y), 2 => -CosKernel(y), _ => SinKernel(y) };
    }

    public static float Sin(float x)
    {
        var ix = BitConverter.SingleToUInt32Bits(x);
        var sign = ix >> 31 != 0;
        ix &= 0x7fffffff;
        if (ix <= 0x3f490fda) return ix < 0x39800000 ? x : SinKernel(x);
        if (ix <= 0x407b53d1)
        {
            if (ix <= 0x4016cbe3) return sign ? -CosKernel(x + Pio2x1) : CosKernel(x - Pio2x1);
            return SinKernel(sign ? -(x + Pio2x2) : -(x - Pio2x2));
        }
        if (ix <= 0x40e231d5)
        {
            if (ix <= 0x40afeddf) return sign ? CosKernel(x + Pio2x3) : -CosKernel(x - Pio2x3);
            return SinKernel(sign ? x + Pio2x4 : x - Pio2x4);
        }
        if (ix >= 0x7f800000) return x - x;
        var n = ReduceByHalfPi(x, out var y);
        return (n & 3) switch { 0 => SinKernel(y), 1 => CosKernel(y), 2 => SinKernel(-y), _ => -CosKernel(y) };
    }

    private static float CosKernel(double x)
    {
        const double C0 = -0.499999997251031003120, C1 = 0.0416666233237390631894, C2 = -0.00138867637746099294692, C3 = 0.0000243904487962774090654;
        double z = x * x, w = z * z, r = C2 + z * C3;
        return (float)(((1.0 + z * C0) + w * C1) + (w * z) * r);
    }

    private static float SinKernel(double x)
    {
        const double S1 = -0.166666666416265235595, S2 = 0.0083333293858894631756, S3 = -0.000198393348360966317347, S4 = 0.0000027183114939898219064;
        double z = x * x, w = z * z, r = S3 + z * S4, s = z * x;
        return (float)((x + s * (S1 + z * S2)) + s * w * r);
    }

    /// <summary>x less the nearest multiple of pi/2, and which multiple. Below 2^28 pi/2 as Zig does it; past
    /// that - no angle a pen is given - through the double cosine's own reduction.</summary>
    private static int ReduceByHalfPi(float x, out double y)
    {
        const double ToInt = 1.5 * 4503599627370496.0, InvPio2 = 6.36619772367581382433e-01, Pio2x1Head = 1.57079631090164184570e+00, Pio2x1Tail = 1.58932547735281966916e-08,
            Pio4 = 0.785398185253143310546875;
        if ((BitConverter.SingleToUInt32Bits(x) & 0x7fffffff) >= 0x4dc90fdb)
        {
            var turns = Math.Round(x / (Math.PI / 2));
            y = Math.IEEERemainder(x, Math.PI / 2);
            return (int)(long)turns;
        }
        var fn = (double)x * InvPio2 + ToInt - ToInt;
        var n = (int)fn;
        y = x - fn * Pio2x1Head - fn * Pio2x1Tail;
        if (y < -Pio4)
        {
            n--;
            fn--;
            y = x - fn * Pio2x1Head - fn * Pio2x1Tail;
        }
        else if (y > Pio4)
        {
            n++;
            fn++;
            y = x - fn * Pio2x1Head - fn * Pio2x1Tail;
        }
        return n;
    }
}
