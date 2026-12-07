// SPDX-License-Identifier: BSD-2-Clause
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Fluxion.DebugDraw;

public readonly partial struct Pen
{
    /// <summary>Printable ASCII, at the same size in pixels however far away it is. <c>\n</c> starts a line and
    /// <c>\t</c> moves to the next column of four; anything else the font has not got is a hollow box.</summary>
    public void Text(Vector3 at, ReadOnlySpan<char> text, Color color)
    {
        var scale = Style.TextScale > 0 ? Style.TextScale : 1;
        var (columns, rows, inked) = Measure(text);
        if (columns == 0) return;

        float width = columns * Font.Advance - (Font.Advance - Font.GlyphWidth);
        float height = rows * Font.LineHeight - (Font.LineHeight - Font.GlyphHeight);
        var anchor = (int)Style.Anchor;
        var left = MathF.Round(-(anchor % 3 / 2f) * width * scale, MidpointRounding.AwayFromZero);
        var top = MathF.Round(-(anchor / 3 / 2f) * height * scale, MidpointRounding.AwayFromZero);
        var where = Place(at);
        if (inked == 0) return;

        var drawn = Fills((Style.TextShadow ? 12 : 6) * inked);
        if (Style.TextShadow)
        {
            Glyphs(drawn, where, text, left + scale, top + scale, scale, new Color(0, 0, 0, (byte)(color.A * 3 / 4)));
            drawn = drawn[(6 * inked)..];
        }
        Glyphs(drawn, where, text, left, top, scale, color);
    }

    /// <summary><see cref="Text"/>, formatted first. What does not fit in 256 characters is left off.</summary>
    public void Print(Vector3 at, Color color, ref TextBuilder text) => Text(at, text.Text, color);

    /// <summary>Rows split by <c>\n</c> and cells by <c>\t</c>, each column as wide as its widest cell and two
    /// spaces from the next. Past <see cref="TableColumns"/> columns a tab is a space.</summary>
    public void Table(Vector3 at, ReadOnlySpan<char> text, Color color)
    {
        Span<int> widths = stackalloc int[TableColumns];
        widths.Clear();
        int column = 0, cell = 0, columns = 1, rows = 1;
        foreach (var c in text)
        {
            if (c == '\t' && column < TableColumns - 1 || c == '\n')
            {
                widths[column] = Math.Max(widths[column], cell);
                (column, cell) = c == '\n' ? (0, 0) : (column + 1, 0);
                rows += c == '\n' ? 1 : 0;
                columns = Math.Max(columns, column + 1);
            }
            else if (StartsCharacter(c)) cell++;
        }
        widths[column] = Math.Max(widths[column], cell);

        var rented = ArrayPool<char>.Shared.Rent(text.Length + rows * (Sum(widths[..columns]) + 2 * columns));
        var n = 0;
        (column, cell) = (0, 0);
        foreach (var c in text)
        {
            if (c == '\t' && column < TableColumns - 1)
            {
                for (var pad = widths[column] - cell + 2; pad > 0; pad--) rented[n++] = ' ';
                (column, cell) = (column + 1, 0);
                continue;
            }
            if (c == '\n') (column, cell) = (0, 0);
            else if (StartsCharacter(c)) cell++;
            rented[n++] = c == '\t' ? ' ' : c;
        }
        Text(at, rented.AsSpan(0, n), color);
        ArrayPool<char>.Shared.Return(rented);
    }

    public const int TableColumns = 32;

    private static int Sum(ReadOnlySpan<int> values)
    {
        var sum = 0;
        foreach (var value in values) sum += value;
        return sum;
    }

    internal static (int Columns, int Rows, int Inked) Measure(ReadOnlySpan<char> text)
    {
        int widest = 0, column = 0, rows = 1, inked = 0;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                widest = Math.Max(widest, column);
                column = 0;
                rows++;
            }
            else if (c == '\t') column = NextTab(column);
            else if (StartsCharacter(c))
            {
                column++;
                if (c != ' ') inked++;
            }
        }
        return (Math.Max(widest, column), rows, inked);
    }

    private static void Glyphs(Span<Vertex> into, Vector3 where, ReadOnlySpan<char> text, float left, float top, float scale, Color color)
    {
        int column = 0, row = 0, k = 0;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                column = 0;
                row++;
                continue;
            }
            if (c == '\t')
            {
                column = NextTab(column);
                continue;
            }
            if (!StartsCharacter(c)) continue;
            if (c == ' ')
            {
                column++;
                continue;
            }
            var x0 = left + column * Font.Advance * scale;
            var y0 = top + row * Font.LineHeight * scale;
            var x1 = x0 + Font.GlyphWidth * scale;
            var y1 = y0 + Font.GlyphHeight * scale;
            var uv = Font.UvOf(Font.GlyphOf(c));
            column++;

            Glyph(ref into[k], where, x0, y0, uv.X, uv.Y, color);
            Glyph(ref into[k + 1], where, x1, y0, uv.Z, uv.Y, color);
            Glyph(ref into[k + 2], where, x1, y1, uv.Z, uv.W, color);
            Glyph(ref into[k + 3], where, x0, y0, uv.X, uv.Y, color);
            Glyph(ref into[k + 4], where, x1, y1, uv.Z, uv.W, color);
            Glyph(ref into[k + 5], where, x0, y1, uv.X, uv.W, color);
            k += 6;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Glyph(ref Vertex corner, Vector3 where, float x, float y, float u, float v, Color color)
    {
        corner.Position = where;
        corner.Nudge = new(x, y, 1);
        corner.Uv = new(u, v);
        corner.Color = color;
    }

    private static int NextTab(int column) => (column / 4 + 1) * 4;

    /// <summary>Not a carriage return, and not the second half of a character outside the first plane.</summary>
    private static bool StartsCharacter(char c) => c != '\r' && !char.IsLowSurrogate(c);
}

/// <summary>Where <see cref="Pen.Print"/> formats its text: on the stack, 256 characters at most, the rest left
/// off.</summary>
[InterpolatedStringHandler]
public ref struct TextBuilder
{
    public const int Capacity = 256;

    [InlineArray(Capacity)]
    private struct Chars
    {
        private char first;
    }

    private Chars chars;
    private int length;

    public TextBuilder(int literalLength, int formattedCount) { }

    [UnscopedRef]
    public ReadOnlySpan<char> Text => ((ReadOnlySpan<char>)chars)[..length];

    public void AppendLiteral(string value) => AppendFormatted(value.AsSpan());

    public void AppendFormatted(ReadOnlySpan<char> value)
    {
        var fits = Math.Min(value.Length, Capacity - length);
        value[..fits].CopyTo(((Span<char>)chars)[length..]);
        length += fits;
    }

    public void AppendFormatted<T>(T value, string? format = null)
    {
        if (value is ISpanFormattable && ((ISpanFormattable)value).TryFormat(((Span<char>)chars)[length..], out var written, format, CultureInfo.InvariantCulture))
        {
            length += written;
            return;
        }
        AppendFormatted((value is IFormattable ? ((IFormattable)value).ToString(format, CultureInfo.InvariantCulture) : value?.ToString()).AsSpan());
    }
}
