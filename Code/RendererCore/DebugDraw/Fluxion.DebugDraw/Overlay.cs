// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;

namespace Fluxion.DebugDraw;

/// <summary>Where on the screen an <see cref="Overlay"/> stacks text.</summary>
public enum ScreenCorner : byte { TopLeft, Top, TopRight, BottomLeft, Bottom, BottomRight }

/// <summary>Lines of text written from anywhere during a frame and stacked in the corners of the screen when it
/// is drawn: in each corner by group, then in the order they were written, the groups half a line apart.
/// The bottom corners stack upwards, so the last line written sits at the edge.</summary>
public sealed class Overlay
{
    public const float Margin = 8;

    private readonly record struct Entry(ScreenCorner Corner, int Group, int Start, int Length, Color Color);

    private char[] chars = new char[1024];
    private Entry[] entries = new Entry[32];
    private int charCount, entryCount;

    public bool IsEmpty => entryCount == 0;

    public void Write(ScreenCorner corner, int group, ReadOnlySpan<char> text, Color color)
    {
        if (charCount + text.Length > chars.Length) Array.Resize(ref chars, Math.Max(chars.Length * 2, charCount + text.Length));
        if (entryCount == entries.Length) Array.Resize(ref entries, entryCount * 2);
        text.CopyTo(chars.AsSpan(charCount));
        entries[entryCount++] = new(corner, group, charCount, text.Length, color);
        charCount += text.Length;
    }

    /// <summary><see cref="Write"/>, formatted first. What does not fit in 256 characters is left off.</summary>
    public void Print(ScreenCorner corner, int group, Color color, ref TextBuilder text) => Write(corner, group, text.Text, color);

    /// <summary>Draws what was written with <paramref name="pen"/>, in its text style, on a screen
    /// <paramref name="width"/> by <paramref name="height"/> pixels; then forgets it.</summary>
    public void Draw(Pen pen, float width, float height)
    {
        var screen = pen.Screen();
        var scale = screen.Style.TextScale > 0 ? screen.Style.TextScale : 1;
        var ordered = entries.AsSpan(0, entryCount);
        // Stable: by corner and group, in the order written within one.
        for (var i = 1; i < ordered.Length; i++)
            for (var j = i; j > 0 && Before(ordered[j], ordered[j - 1]); j--) (ordered[j], ordered[j - 1]) = (ordered[j - 1], ordered[j]);

        for (var start = 0; start < ordered.Length;)
        {
            var corner = ordered[start].Corner;
            var end = start;
            while (end < ordered.Length && ordered[end].Corner == corner) end++;
            var block = ordered[start..end];
            var bottom = corner >= ScreenCorner.BottomLeft;
            var y = bottom ? height - Margin - Height(block, scale) : Margin;
            var x = ((int)corner % 3) switch { 0 => Margin, 1 => width / 2, _ => width - Margin };
            var writer = screen.With(anchor: (Anchor)((int)corner % 3));
            for (var i = 0; i < block.Length; i++)
            {
                if (i > 0 && block[i].Group != block[i - 1].Group) y += Font.LineHeight * scale / 2;
                var text = chars.AsSpan(block[i].Start, block[i].Length);
                writer.Text(new Vector3(x, y, 0), text, block[i].Color);
                y += Pen.Measure(text).Rows * Font.LineHeight * scale;
            }
            start = end;
        }
        charCount = entryCount = 0;
    }

    private static bool Before(in Entry a, in Entry b) => a.Corner < b.Corner || a.Corner == b.Corner && a.Group < b.Group;

    /// <summary>How tall a corner's stack is, from the top of its first line to the foot of its last.</summary>
    private float Height(ReadOnlySpan<Entry> block, float scale)
    {
        var rows = 0f;
        for (var i = 0; i < block.Length; i++)
        {
            if (i > 0 && block[i].Group != block[i - 1].Group) rows += 0.5f;
            rows += Pen.Measure(chars.AsSpan(block[i].Start, block[i].Length)).Rows;
        }
        return rows * Font.LineHeight * scale - (Font.LineHeight - Font.GlyphHeight) * scale;
    }
}
