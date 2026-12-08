// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static Fluxion.DebugDraw.Exact;

namespace Fluxion.DebugDraw;

/// <summary>In the plane: z = 0.</summary>
public readonly partial struct Pen
{
    public void Line2D(Vector2 from, Vector2 to, Color color)
    {
        if (transformed || !Sse41.IsSupported) Line(Flat(from), Flat(to), color);
        else
        {
            ref var line = ref Canvas.NextLine(key);
            Store(ref line, from.AsVector128Unsafe(), to.AsVector128Unsafe(), Vector128.Create(Bits(color)), true);
            line.Width = Style.Width;
        }
    }

    public void Polyline2D(ReadOnlySpan<Vector2> points, Color color)
    {
        if (points.Length < 2) return;
        var drawn = Lines(points.Length - 1);
        for (var i = 0; i < drawn.Length; i++) Put(ref drawn[i], Flat(points[i]), Flat(points[i + 1]), color);
    }

    public void Polygon2D(ReadOnlySpan<Vector2> points, Color color)
    {
        Polyline2D(points, color);
        if (points.Length > 2) Line2D(points[^1], points[0], color);
    }

    /// <summary>A convex polygon, filled.</summary>
    public void SolidPolygon2D(ReadOnlySpan<Vector2> points, Color color)
    {
        if (points.Length < 3) return;
        var drawn = Fills((points.Length - 2) * 3);
        var first = Place(Flat(points[0]));
        for (var i = 1; i < points.Length - 1; i++)
        {
            Corner(ref drawn[3 * i - 3], first, color);
            Corner(ref drawn[3 * i - 2], Place(Flat(points[i])), color);
            Corner(ref drawn[3 * i - 1], Place(Flat(points[i + 1])), color);
        }
    }

    public void Point2D(Vector2 at, float size, Color color) => Point(Flat(at), size, color);

    public void Cross2D(Vector2 at, float size, Color color)
    {
        var half = size / 2;
        var drawn = Lines(2);
        Put(ref drawn[0], Flat(at + new Vector2(-half, 0)), Flat(at + new Vector2(half, 0)), color);
        Put(ref drawn[1], Flat(at + new Vector2(0, -half)), Flat(at + new Vector2(0, half)), color);
    }

    public void Arrow2D(Vector2 from, Vector2 to, Color color)
    {
        var shaft = to - from;
        if (!TryNormalize(shaft, out var direction))
        {
            Line2D(from, to, color);
            return;
        }
        var head = Length(shaft) * ArrowHead;
        var side = Perpendicular(direction) * (head * 0.4f);
        var foot = to - direction * head;
        var drawn = Lines(3);
        Put(ref drawn[0], Flat(from), Flat(to), color);
        Put(ref drawn[1], Flat(to), Flat(foot + side), color);
        Put(ref drawn[2], Flat(to), Flat(foot - side), color);
    }

    public void Circle2D(Vector2 center, float radius, Color color) =>
        Curve(Flat(center), new Vector3(radius, 0, 0), new Vector3(0, radius, 0), 0, Tau, color);

    public void SolidCircle2D(Vector2 center, float radius, Color color) => Fan(center, radius, 0, Tau, color);

    /// <summary>A slice of a filled circle, from angle <paramref name="from"/> to angle <paramref name="to"/>.</summary>
    public void SolidSector2D(Vector2 center, float radius, float from, float to, Color color) => Fan(center, radius, from, to - from, color);

    private void Fan(Vector2 center, float radius, float from, float sweep, Color color)
    {
        if (!(MathF.Abs(sweep) > 0) || !float.IsFinite(from)) return;
        sweep = Math.Clamp(sweep, -Tau, Tau);
        var closed = MathF.Abs(sweep) >= Tau;
        int whole = Math.Max(Style.Segments, (ushort)3);
        var pieces = closed ? whole : (int)MathF.Max(1, MathF.Ceiling(whole * MathF.Abs(sweep) / Tau));
        var middle = Place(Flat(center));
        var previous = Place(Flat(center + FromAngle(from) * radius));
        var drawn = Fills(pieces * 3);
        for (var i = 1; i <= pieces; i++)
        {
            var next = Place(Flat(center + FromAngle(from + sweep * (closed ? i % pieces : i) / pieces) * radius));
            Corner(ref drawn[3 * i - 3], middle, color);
            Corner(ref drawn[3 * i - 2], previous, color);
            Corner(ref drawn[3 * i - 1], next, color);
            previous = next;
        }
    }

    /// <summary>From angle <paramref name="from"/> to angle <paramref name="to"/>, in radians.</summary>
    public void Arc2D(Vector2 center, float radius, float from, float to, Color color) =>
        Curve(Flat(center), new Vector3(radius, 0, 0), new Vector3(0, radius, 0), from, to - from, color);

    /// <summary>From its top left corner, <paramref name="size"/> across and down.</summary>
    public void Rect2D(Vector2 corner, Vector2 size, Color color)
    {
        var far = corner + size;
        Polygon2D([corner, new(far.X, corner.Y), far, new(corner.X, far.Y)], color);
    }

    public void SolidRect2D(Vector2 corner, Vector2 size, Color color)
    {
        var far = corner + size;
        SolidQuad(Flat(corner), new(far.X, corner.Y, 0), Flat(far), new(corner.X, far.Y, 0), color);
    }

    /// <summary><see cref="Image"/> in a rectangle: its top left corner, <paramref name="size"/> across and down.</summary>
    public void Image2D(Vector2 corner, Vector2 size, ulong image, Color tint)
    {
        var far = corner + size;
        Image(Flat(corner), new(far.X, corner.Y, 0), Flat(far), new(corner.X, far.Y, 0), image, tint);
    }

    public void Capsule2D(Vector2 from, Vector2 to, float radius, Color color)
    {
        if (!TryNormalize(to - from, out var along))
        {
            Circle2D(from, radius, color);
            return;
        }
        var side = Perpendicular(along) * radius;
        var reach = along * radius;
        var drawn = Lines(2);
        Put(ref drawn[0], Flat(from + side), Flat(to + side), color);
        Put(ref drawn[1], Flat(from - side), Flat(to - side), color);
        Curve(Flat(to), Flat(side), Flat(reach), 0, Pi, color);
        Curve(Flat(from), Flat(side), Flat(-reach), 0, Pi, color);
    }

    /// <summary>Where a body is and which way it faces: x red, y green.</summary>
    public void Axes2D(Vector2 at, float angle, float length)
    {
        var x = FromAngle(angle) * length;
        var drawn = Lines(2);
        Put(ref drawn[0], Flat(at), Flat(at + x), Color.Red);
        Put(ref drawn[1], Flat(at), Flat(at + Perpendicular(x)), Color.Green);
    }

    public void Grid2D(Vector2 center, float spacing, uint count, Color color) =>
        Grid(Flat(center), new Vector3(spacing, 0, 0), new Vector3(0, spacing, 0), count, color);

    public void Text2D(Vector2 at, ReadOnlySpan<char> text, Color color) => Text(Flat(at), text, color);

    public void Table2D(Vector2 at, ReadOnlySpan<char> text, Color color) => Table(Flat(at), text, color);

    /// <summary><see cref="Text2D"/>, formatted first. What does not fit in 256 characters is left off.</summary>
    public void Print2D(Vector2 at, Color color, ref TextBuilder text) => Text(Flat(at), text.Text, color);
}
