// SPDX-License-Identifier: BSD-2-Clause
// The trace the Zig library wrote at 0.2.2, its last version, replayed: the same seed, the same calls in the
// same order, and every byte of the canvas compared.
using System.Numerics;
using System.Runtime.InteropServices;
using Fluxion.DebugDraw;
using static Checks;

static class Trace
{
    static readonly Prng prng = new(0x7ace_d7a1);
    static byte[] trace = [];
    static int at;

    static float R(float spread) => (prng.Float() - 0.5f) * spread;
    static Vector3 V3() => new(R(20), R(20), R(20));
    static Vector2 V2() => new(R(400) + 200, R(400) + 200);
    static Color Col() => Color.Hexa(prng.UInt());

    static uint Word()
    {
        var w = BitConverter.ToUInt32(trace, at);
        at += 4;
        return w;
    }

    static void Bytes(ReadOnlySpan<byte> expected, string what)
    {
        var i = expected.CommonPrefixLength(trace.AsSpan(at));
        Check(i >= expected.Length, $"{what}: byte {i} of {expected.Length}");
        at += expected.Length;
    }

    static void Dump(Canvas canvas, string when)
    {
        Check(Word() == canvas.Lines.Length && Word() == canvas.Vertices.Length && Word() == canvas.Runs.Length, $"{when}: the counts");
        Bytes(MemoryMarshal.AsBytes(canvas.Lines), $"{when}: the lines");
        Bytes(MemoryMarshal.AsBytes(canvas.Vertices), $"{when}: the vertices");
        foreach (var run in canvas.Runs)
            Check(Word() == (uint)run.Kind && Word() == (uint)run.Space && Word() == (uint)run.Depth && Word() == run.First
                && Word() == run.Count && Word() == BitConverter.SingleToUInt32Bits(run.Left), $"{when}: a run");
        foreach (var space in (Space[])[Space.World, Space.Screen])
        {
            var c = canvas.Count(space);
            Check(Word() == c.Lines && Word() == c.Triangles, $"{when}: the count of {space}");
        }
    }

    /// <summary>Every pen function, in the order the Zig tracer calls them.</summary>
    static void Draw(Pen pen)
    {
        pen.Line(V3(), V3(), Col());
        pen.LineGradient(V3(), V3(), Col(), Col());
        Vector3[] pts = [V3(), V3(), V3(), V3()];
        pen.Polyline(pts, Col());
        pen.Polygon(pts, Col());
        pen.Polyline(pts.AsSpan(0, 1), Col());
        pen.Point(V3(), R(10) + 6, Col());
        pen.Cross(V3(), R(4) + 3, Col());
        pen.Arrow(V3(), V3(), Col());
        var a = V3();
        pen.Arrow(a, a, Col());
        pen.Circle(V3(), V3(), R(4) + 3, Col());
        pen.Circle(V3(), Vector3.Zero, 1, Col());
        pen.Arc(V3(), V3(), V3(), R(12), R(4) + 3, Col());
        pen.Arc(V3(), V3(), V3(), 0, 1, Col());
        pen.Sphere(V3(), R(4) + 3, Col());
        var lo = V3();
        pen.Box(lo, lo + new Vector3(1, 2, 3), Col());
        pen.OrientedBox(V3(), V3(), Exact.FromAxisAngle(V3(), R(6)), Col());
        Span<float> m = stackalloc float[16];
        foreach (ref var f in m) f = R(4);
        var frame = MemoryMarshal.Read<Matrix4x4>(MemoryMarshal.AsBytes(m));
        pen.Frustum(frame, ClipSpace.Gl, Col());
        pen.Frustum(frame, ClipSpace.D3D, Col());
        pen.Frustum(frame, new ClipSpace(true, ReverseZ: true), Col());
        pen.Cone(V3(), V3(), R(4) + 3, Col());
        pen.Cylinder(V3(), V3(), R(4) + 3, Col());
        pen.Capsule(V3(), V3(), R(4) + 3, Col());
        var c0 = V3();
        pen.Capsule(c0, c0, 1.5f, Col());
        pen.Axes(Exact.Mul(Exact.Translation(V3()), Exact.RotationOf(V3(), R(6))), R(4) + 3);
        pen.Grid(V3(), V3(), V3(), 3, Col());
        pen.SolidTriangle(V3(), V3(), V3(), Col());
        pen.SolidQuad(V3(), V3(), V3(), V3(), Col());
        pen.SolidBox(lo, lo + new Vector3(2, 1, 1), Col());
        pen.Text(V3(), "Hello, world!\n\tgap\u007fé\r~", Col());
        pen.Text(V3(), "", Col());
        pen.With(anchor: Anchor.Center, textScale: 2, textShadow: false).Text(V3(), "mid\nline two", Col());
        pen.With(anchor: Anchor.BottomRight, textScale: 1.5f).Text(V3(), "corner", Col());
        pen.With(textScale: 0).Text(V3(), "zero scale", Col());

        Vector2[] p2 = [V2(), V2(), V2(), V2(), V2()];
        pen.Line2D(V2(), V2(), Col());
        pen.Polyline2D(p2, Col());
        pen.Polygon2D(p2, Col());
        pen.SolidPolygon2D(p2, Col());
        pen.Point2D(V2(), R(10) + 6, Col());
        pen.Cross2D(V2(), R(10) + 6, Col());
        pen.Arrow2D(V2(), V2(), Col());
        pen.Circle2D(V2(), R(40) + 30, Col());
        pen.SolidCircle2D(V2(), R(40) + 30, Col());
        pen.With(segments: 2).SolidCircle2D(V2(), R(40) + 30, Col());
        pen.Arc2D(V2(), R(40) + 30, R(12), R(12), Col());
        pen.Arc2D(V2(), 10, 0, 100, Col());
        pen.Rect2D(V2(), V2(), Col());
        pen.SolidRect2D(V2(), V2(), Col());
        pen.Capsule2D(V2(), V2(), R(20) + 15, Col());
        var q = V2();
        pen.Capsule2D(q, q, 5, Col());
        pen.Axes2D(V2(), R(12), R(40) + 30);
        pen.Grid2D(V2(), R(10) + 8, 2, Col());
        pen.Text2D(V2(), "2d text", Col());
    }

    public static void Replay(string path)
    {
        trace = File.ReadAllBytes(path);

        foreach (var spread in (float[])[0.5f, 4, 40, 4000, 4e7f])
            for (var i = 0; i < 2048; i++)
            {
                var x = R(2 * spread);
                Check(Word() == BitConverter.SingleToUInt32Bits(Exact.Cos(x)), $"cos {x:R}");
                Check(Word() == BitConverter.SingleToUInt32Bits(Exact.Sin(x)), $"sin {x:R}");
            }

        Span<Color> colors = stackalloc Color[5];
        for (var i = 0; i < 256; i++)
        {
            var w = prng.UInt();
            var t = R(3) + 0.5f;
            var c = Color.Hexa(w);
            colors[0] = c;
            colors[1] = Color.Hex(w >> 3 & 0xFFFFFF);
            colors[2] = Color.Rgba(R(3) + 0.5f, R(3) + 0.5f, R(3) + 0.5f, R(3) + 0.5f);
            colors[3] = c.WithAlpha(t);
            colors[4] = Color.Mix(c, colors[1], t);
            Bytes(MemoryMarshal.AsBytes(colors), "colours");
        }

        Bytes(Font.Atlas, "the atlas");

        var canvas = new Canvas();
        var pen = canvas.Pen();
        Draw(pen);
        Draw(pen.With(width: 3, seconds: 0.75f, segments: 7, depth: Depth.Always));
        Draw(pen.Within(Exact.Mul(Exact.Translation(V3()), Exact.RotationOf(V3(), R(6)))).With(seconds: 2));
        Draw(pen.Within2D(V2(), R(6)).Within2D(V2(), R(6)));
        Draw(pen.Screen().With(seconds: 0.25f, anchor: Anchor.Top));
        Draw(pen.Within2D(V2(), R(6)).Screen());
        Dump(canvas, "drawn");
        canvas.Advance(0.5f);
        Dump(canvas, "advanced half a second");
        canvas.Advance(-1);
        Dump(canvas, "advanced back");
        canvas.Advance(1);
        Dump(canvas, "advanced a second");
        canvas.Clear();
        Dump(canvas, "cleared");
        Check(at == trace.Length, "the whole trace");
    }
}
