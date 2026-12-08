// SPDX-License-Identifier: BSD-2-Clause
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fluxion.DebugDraw;

/// <summary>Four bytes, as a vertex buffer holds them: <c>ubyte4_norm</c>, straight alpha.</summary>
/// <remarks>The named colours are properties rather than fields: each one is a constant wherever it is used,
/// with no static constructor to check for first when compiled ahead of time.</remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Color(byte R, byte G, byte B, byte A = 0xFF)
{
    public static Color Transparent => new(0, 0, 0, 0);
    public static Color Black => Hex(0x000000);
    public static Color White => Hex(0xFFFFFF);
    public static Color Gray => Hex(0x808080);
    public static Color Red => Hex(0xFF3B30);
    public static Color Green => Hex(0x34C759);
    public static Color Blue => Hex(0x2F7BFF);
    public static Color Yellow => Hex(0xFFD60A);
    public static Color Orange => Hex(0xFF9500);
    public static Color Cyan => Hex(0x32D2F0);
    public static Color Magenta => Hex(0xE040FB);

    /// <summary><c>0xRRGGBB</c>, opaque.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Color Hex(uint value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    /// <summary><c>0xRRGGBBAA</c>: the alpha is last, as in CSS.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Color Hexa(uint value) => new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    /// <summary>From four numbers between zero and one, as a renderer keeps them.</summary>
    public static Color Rgba(float r, float g, float b, float a) => new(ToByte(r), ToByte(g), ToByte(b), ToByte(a));

    public Color WithAlpha(float a) => this with { A = ToByte(a) };

    public static Color Mix(Color from, Color to, float t)
    {
        var k = Clamp01(t);
        return new(Lerp(from.R, to.R, k), Lerp(from.G, to.G, k), Lerp(from.B, to.B, k), Lerp(from.A, to.A, k));
    }

    /// <summary>Zig's clamp: a NaN is the upper bound, as its <c>@min</c> drops a NaN.</summary>
    private static float Clamp01(float value) => float.MaxNumber(0, float.MinNumber(value, 1));

    private static byte ToByte(float value) => (byte)MathF.Round(Clamp01(value) * 255, MidpointRounding.AwayFromZero);

    private static byte Lerp(byte from, byte to, float t) => (byte)MathF.Round(from + (to - (float)from) * t, MidpointRounding.AwayFromZero);
}
