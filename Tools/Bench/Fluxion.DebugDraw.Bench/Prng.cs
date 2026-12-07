// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;

/// <summary>Zig's std.Random.DefaultPrng: xoshiro256++ seeded through splitmix64.</summary>
sealed class Prng
{
    private ulong s0, s1, s2, s3;

    public Prng(ulong seed)
    {
        Span<ulong> s = stackalloc ulong[4];
        for (var i = 0; i < 4; i++)
        {
            var z = seed += 0x9e3779b97f4a7c15;
            z = (z ^ z >> 30) * 0xbf58476d1ce4e5b9;
            z = (z ^ z >> 27) * 0x94d049bb133111eb;
            s[i] = z ^ z >> 31;
        }
        (s0, s1, s2, s3) = (s[0], s[1], s[2], s[3]);
    }

    public ulong Next()
    {
        ulong result = BitOperations.RotateLeft(s0 + s3, 23) + s0, t = s1 << 17;
        s2 ^= s0;
        s3 ^= s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = BitOperations.RotateLeft(s3, 45);
        return result;
    }

    public uint UInt() => (uint)Next();

    /// <summary>std.Random.float(f32): 23 bits of mantissa, the exponent from the rest.</summary>
    public float Float()
    {
        var bits = Next();
        var lz = BitOperations.LeadingZeroCount(bits);
        if (lz >= 41)
        {
            lz = 41 + BitOperations.LeadingZeroCount(Next());
            if (lz == 41 + 64) lz += BitOperations.LeadingZeroCount((uint)Next() | 0x7FF);
        }
        return BitConverter.UInt32BitsToSingle((uint)(126 - lz) << 23 | (uint)(bits & 0x7FFFFF));
    }
}
