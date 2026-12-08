// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static Fluxion.DebugDraw.Exact;

namespace Fluxion.DebugDraw;

/// <summary>Which point of a piece of text goes where it is drawn.</summary>
public enum Anchor : byte { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }

/// <summary>How a pen draws. The defaults are a one-pixel line, hidden behind the scene, for one frame.</summary>
public struct Style
{
    /// <summary>Pixels.</summary>
    public float Width = 1;
    public Depth Depth = Depth.Tested;
    /// <summary>How long it stays. Zero is until the canvas next advances: one frame.</summary>
    public float Seconds = 0;
    /// <summary>Straight pieces in a whole circle.</summary>
    public ushort Segments = 32;
    /// <summary>Screen pixels to a font pixel. Whole numbers stay sharp.</summary>
    public float TextScale = 1;
    public Anchor Anchor = Anchor.TopLeft;
    public bool TextShadow = true;

    public Style() { }
}

/// <summary>A graphics API's clip space: its depth range, whether y points down, whether depth is reversed.</summary>
public readonly record struct ClipSpace(bool ZeroToOne, bool FlipY = false, bool ReverseZ = false)
{
    public static ClipSpace Gl => new(false);
    public static ClipSpace D3D => new(true);
    public static ClipSpace Vulkan => new(true, FlipY: true);

    /// <summary>The clip-space depths of the near and the far plane.</summary>
    public (float Near, float Far) DepthRange => (ReverseZ ? 1 : ZeroToOne ? 0 : -1, ReverseZ ? (ZeroToOne ? 0 : -1) : 1);
}

/// <summary>What draws on a <see cref="Canvas"/>. A value: copy it, change its style, keep it - nothing it does
/// changes any other pen.
/// <code>
/// var pen = canvas.Pen();
/// pen.Line(Vector3.Zero, new(0, 2, 0), Color.Green);
/// pen.With(width: 3, seconds: 2).Sphere(hit, 0.25f, Color.Red);
/// pen.Screen().Print2D(new(8, 8), Color.White, $"{count} bodies");
/// </code>
/// The functions ending in <c>2D</c> take <see cref="Vector2"/>s and put them at z = 0, with angles turning x
/// towards y: clockwise on a screen whose y points down. Filled shapes start with <c>Solid</c>; everything else
/// is lines. With <see cref="Depth.XRay"/> what is hidden shows through, faded.</summary>
public readonly partial struct Pen
{
    private const float ArrowHead = 0.2f;

    public readonly Canvas Canvas;
    public readonly Space Space;
    public readonly Style Style;
    private readonly Columns transform;
    private readonly bool transformed;
    /// <summary>The canvas's key for this pen's lines; its fills' is one more.</summary>
    private readonly ulong key;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Pen(Canvas canvas) : this(canvas, Space.World, new Style(), default, false) { }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Pen(Canvas canvas, Space space, Style style, in Matrix4x4 transform, bool transformed)
    {
        (Canvas, Space, Style, this.transform, this.transformed) = (canvas, space, style, Columns.Of(transform), transformed);
        key = Canvas.KeyOf(Kind.Lines, space, style.Depth, style.Seconds);
    }

    /// <summary>Applied to every point before it is stored. Pixel sizes are not moved by it: widths and text stay
    /// the size they were asked to be.</summary>
    public Matrix4x4? Transform => transformed ? transform.Matrix : null;

    /// <summary>This pen with some of its style changed: each one left out stays as it was. Inlined, so that
    /// what is left out costs nothing and the pen made can stay in registers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Pen With(float? width = null, Depth? depth = null, float? seconds = null, ushort? segments = null,
        float? textScale = null, Anchor? anchor = null, bool? textShadow = null) =>
        new(Canvas, Space, new Style
        {
            Width = width ?? Style.Width,
            Depth = depth ?? Style.Depth,
            Seconds = seconds ?? Style.Seconds,
            Segments = segments ?? Style.Segments,
            TextScale = textScale ?? Style.TextScale,
            Anchor = anchor ?? Style.Anchor,
            TextShadow = textShadow ?? Style.TextShadow,
        }, transform.Matrix, transformed);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Pen With(Style style) => new(Canvas, Space, style, transform.Matrix, transformed);

    /// <summary>This pen, drawing in pixels from the top left of the target, over the world. The transform stays
    /// behind: it was the world's.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Pen Screen() => new(Canvas, Space.Screen, Style, default, false);

    /// <summary>This pen, drawing in the frame <paramref name="frame"/> puts things in: a body's local space, or
    /// a bone's.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Pen Within(in Matrix4x4 frame) => new(Canvas, Space, Style, transformed ? Mul(transform.Matrix, frame) : frame, true);

    public Pen Within2D(Vector2 at, float angle) => Within(Mul(Translation(Flat(at)), RotationOf(Vector3.UnitZ, angle)));

    // ---- Lines and points

    public void Line(Vector3 from, Vector3 to, Color color) => Put(ref Canvas.NextLine(key), from, to, color);

    public void LineGradient(Vector3 from, Vector3 to, Color fromColor, Color toColor) => Put(ref Canvas.NextLine(key), from, to, fromColor, toColor);

    public void Polyline(ReadOnlySpan<Vector3> points, Color color)
    {
        if (points.Length < 2) return;
        var drawn = Lines(points.Length - 1);
        for (var i = 0; i < drawn.Length; i++) Put(ref drawn[i], points[i], points[i + 1], color);
    }

    /// <summary>A polyline back to where it started.</summary>
    public void Polygon(ReadOnlySpan<Vector3> points, Color color)
    {
        Polyline(points, color);
        if (points.Length > 2) Line(points[^1], points[0], color);
    }

    /// <summary>A round dot <paramref name="size"/> pixels across, however far away.</summary>
    public void Point(Vector3 at, float size, Color color)
    {
        ref var dot = ref Canvas.NextLine(key);
        dot.Start = dot.End = Place(at);
        dot.StartColor = dot.EndColor = color;
        dot.Width = size;
    }

    /// <summary>Three lines through a point, along the axes, <paramref name="size"/> long.</summary>
    public void Cross(Vector3 at, float size, Color color)
    {
        var half = size / 2;
        var drawn = Lines(3);
        Put(ref drawn[0], at + new Vector3(-half, 0, 0), at + new Vector3(half, 0, 0), color);
        Put(ref drawn[1], at + new Vector3(0, -half, 0), at + new Vector3(0, half, 0), color);
        Put(ref drawn[2], at + new Vector3(0, 0, -half), at + new Vector3(0, 0, half), color);
    }

    public void Arrow(Vector3 from, Vector3 to, Color color)
    {
        var shaft = to - from;
        if (!TryNormalize(shaft, out var direction))
        {
            Line(from, to, color);
            return;
        }
        var head = Length(shaft) * ArrowHead;
        var side = AnyPerpendicular(direction) * (head * 0.4f);
        var other = Exact.Cross(direction, side);
        var foot = to - direction * head;
        var drawn = Lines(5);
        Put(ref drawn[0], from, to, color);
        Put(ref drawn[1], to, foot + side, color);
        Put(ref drawn[2], to, foot - side, color);
        Put(ref drawn[3], to, foot + other, color);
        Put(ref drawn[4], to, foot - other, color);
    }

    // ---- The workings

    /// <summary>At z = 0: the lanes past a <see cref="Vector2"/>'s are zeroed, which is one instruction where
    /// building a <see cref="Vector3"/> from it is four.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector3 Flat(Vector2 at) => at.AsVector128().AsVector3();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector3 Place(Vector3 at) => transformed ? transform.Point(at) : at;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Put(ref Line line, Vector3 from, Vector3 to, Color color) => Put(ref line, from, to, Vector128.Create(Bits(color)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Put(ref Line line, Vector3 from, Vector3 to, Color fromColor, Color toColor) =>
        Put(ref line, from, to, Vector128.CreateScalarUnsafe(Bits(fromColor)).WithElement(1, Bits(toColor)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Bits(Color color) => Unsafe.BitCast<Color, uint>(color);

    /// <summary>A line written where it lies: built elsewhere and copied, its colours would be read back as one
    /// word just after they were written as two.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Put(ref Line line, Vector3 from, Vector3 to, Vector128<uint> colors)
    {
        if (Sse41.IsSupported)
        {
            Vector128<float> start = from.AsVector128Unsafe(), end = to.AsVector128Unsafe();
            if (transformed) (start, end) = (transform.Point(start), transform.Point(end));
            Store(ref line, start, end, colors, false);
        }
        else
        {
            if (transformed) (from, to) = (transform.Point(from), transform.Point(to));
            line.Start = from;
            line.End = to;
            line.StartColor = Unsafe.BitCast<uint, Color>(colors.GetElement(0));
            line.EndColor = Unsafe.BitCast<uint, Color>(colors.GetElement(1));
        }
        line.Width = Style.Width;
    }

    /// <summary>All of a line but its width in two stores, where field by field it is six: start and the end's x,
    /// then the rest of the end and both colours. Stores are what a line costs. Flat, the points are
    /// <see cref="Vector2"/>s and their z is zeroed on the way.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(ref Line line, Vector128<float> start, Vector128<float> end, Vector128<uint> colors, bool flat)
    {
        ref var at = ref Unsafe.As<Line, byte>(ref line);
        Unsafe.WriteUnaligned(ref at, flat ? Sse41.Insert(start, end, 0x34) : Sse41.Insert(start, end, 0x30));
        var rest = flat ? Sse41.Insert(end, end, 0x42) : Sse.Shuffle(end, end, 0b_00_00_10_01);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref at, 16), Sse.MoveLowToHigh(rest, colors.AsSingle()));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Span<Line> Lines(int count) => MemoryMarshal.CreateSpan(ref Canvas.AddLines(key, count), count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Span<Vertex> Fills(int count, ulong image = 0) => MemoryMarshal.CreateSpan(ref Canvas.AddVertices(key | 1, count, image), count);

    /// <summary>A corner of a filled shape, at a point already placed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Corner(ref Vertex corner, Vector3 placed, Color color) => Corner(ref corner, placed, color, Font.WhiteUv);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Corner(ref Vertex corner, Vector3 placed, Color color, Vector2 uv)
    {
        corner.Position = placed;
        corner.Nudge = default;
        corner.Uv = uv;
        corner.Color = color;
    }
}
