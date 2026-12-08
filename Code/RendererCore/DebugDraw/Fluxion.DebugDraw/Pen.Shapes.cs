// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using static Fluxion.DebugDraw.Exact;

namespace Fluxion.DebugDraw;

public readonly partial struct Pen
{
    // ---- Curves

    public void Circle(Vector3 center, Vector3 normal, float radius, Color color)
    {
        if (PlaneOf(normal, out var u, out var v)) Curve(center, u * radius, v * radius, 0, Tau, color);
    }

    /// <summary>Part of a circle, from <paramref name="start"/> round the normal by <paramref name="sweep"/>
    /// radians, anticlockwise looking down the normal at it.</summary>
    public void Arc(Vector3 center, Vector3 normal, Vector3 start, float sweep, float radius, Color color)
    {
        if (!TryNormalize(normal, out var n) || !TryNormalize(Reject(start, n), out var u)) return;
        Curve(center, u * radius, Exact.Cross(n, u) * radius, 0, sweep, color);
    }

    /// <summary>Three rings, one round each axis.</summary>
    public void Sphere(Vector3 center, float radius, Color color)
    {
        var x = Vector3.UnitX * radius;
        var y = Vector3.UnitY * radius;
        var z = Vector3.UnitZ * radius;
        Curve(center, x, y, 0, Tau, color);
        Curve(center, y, z, 0, Tau, color);
        Curve(center, z, x, 0, Tau, color);
    }

    // ---- Volumes

    public void Box(Vector3 min, Vector3 max, Color color)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        CornersOf(min, max, corners);
        Edges(corners, color);
    }

    /// <summary>Only the corners of a box: from each, <paramref name="fraction"/> of the way along its three
    /// edges, so that what is inside stays in sight.</summary>
    public void BoxCorners(Vector3 min, Vector3 max, float fraction, Color color)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        CornersOf(min, max, corners);
        var drawn = Lines(24);
        var k = 0;
        for (var i = 0; i < 8; i++)
            for (var bit = 1; bit < 8; bit <<= 1)
                Put(ref drawn[k++], corners[i], corners[i] + (corners[i ^ bit] - corners[i]) * fraction, color);
    }

    public void OrientedBox(Vector3 center, Vector3 halfExtents, Quaternion rotation, Color color)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        for (var i = 0; i < 8; i++) corners[i] = center + Rotate(rotation, halfExtents * new Vector3(Sign(i, 1), Sign(i, 2), Sign(i, 4)));
        Edges(corners, color);
    }

    /// <summary>The edges of what a camera sees, from the inverse of the view-projection it was drawn with.</summary>
    public void Frustum(in Matrix4x4 inverseViewProjection, ClipSpace clip, Color color)
    {
        var (near, far) = clip.DepthRange;
        Span<Vector3> corners = stackalloc Vector3[8];
        for (var i = 0; i < 8; i++)
            if (!Project(inverseViewProjection, new Vector3(Sign(i, 1), Sign(i, 2), (i & 4) != 0 ? far : near), out corners[i])) return;
        Edges(corners, color);
    }

    /// <summary>A ring at the base, and four lines up to the point.</summary>
    public void Cone(Vector3 apex, Vector3 @base, float radius, Color color)
    {
        if (!PlaneOf(@base - apex, out var u, out var v)) return;
        u *= radius;
        v *= radius;
        Curve(@base, u, v, 0, Tau, color);
        var drawn = Lines(4);
        Put(ref drawn[0], apex, @base + u, color);
        Put(ref drawn[1], apex, @base + v, color);
        Put(ref drawn[2], apex, @base + -u, color);
        Put(ref drawn[3], apex, @base + -v, color);
    }

    public void Cylinder(Vector3 from, Vector3 to, float radius, Color color)
    {
        if (!PlaneOf(to - from, out var u, out var v)) return;
        Tube(from, to, u * radius, v * radius, color);
    }

    /// <summary>Every point within <paramref name="radius"/> of the segment: a sphere when the two ends meet.</summary>
    public void Capsule(Vector3 from, Vector3 to, float radius, Color color)
    {
        if (!TryNormalize(to - from, out var along))
        {
            Sphere(from, radius, color);
            return;
        }
        if (!PlaneOf(along, out var u, out var v)) return;
        u *= radius;
        v *= radius;
        var up = along * radius;
        Tube(from, to, u, v, color);
        Curve(to, u, up, 0, Pi, color);
        Curve(to, v, up, 0, Pi, color);
        Curve(from, u, -up, 0, Pi, color);
        Curve(from, v, -up, 0, Pi, color);
    }

    /// <summary>A frame's three axes, <paramref name="length"/> long: x red, y green, z blue.</summary>
    public void Axes(in Matrix4x4 frame, float length)
    {
        var origin = MulPoint(frame, Vector3.Zero);
        var drawn = Lines(3);
        Put(ref drawn[0], origin, MulPoint(frame, new Vector3(length, 0, 0)), Color.Red);
        Put(ref drawn[1], origin, MulPoint(frame, new Vector3(0, length, 0)), Color.Green);
        Put(ref drawn[2], origin, MulPoint(frame, new Vector3(0, 0, length)), Color.Blue);
    }

    /// <summary><paramref name="count"/> cells out from the centre each way, each cell one
    /// <paramref name="cellU"/> by one <paramref name="cellV"/>.</summary>
    public void Grid(Vector3 center, Vector3 cellU, Vector3 cellV, uint count, Color color)
    {
        var reach = (float)count;
        var drawn = Lines(checked((int)(2 * count + 1) * 2));
        for (var i = 0; i < drawn.Length / 2; i++)
        {
            var at = i - reach;
            var acrossU = center + cellU * at;
            var acrossV = center + cellV * at;
            Put(ref drawn[2 * i], acrossU - cellV * reach, acrossU + cellV * reach, color);
            Put(ref drawn[2 * i + 1], acrossV - cellU * reach, acrossV + cellU * reach, color);
        }
    }

    // ---- Filled

    public void SolidTriangle(Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        var drawn = Fills(3);
        Corner(ref drawn[0], Place(a), color);
        Corner(ref drawn[1], Place(b), color);
        Corner(ref drawn[2], Place(c), color);
    }

    public void SolidQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color) => Quad(Fills(6), a, b, c, d, color);

    /// <summary>An image of the caller's, its top left at <paramref name="a"/> and on round to
    /// <paramref name="d"/>, multiplied by <paramref name="tint"/>. <paramref name="image"/> is a texture as the
    /// renderer's handle has it, its bits; nothing is not one.</summary>
    public void Image(Vector3 a, Vector3 b, Vector3 c, Vector3 d, ulong image, Color tint)
    {
        if (image == 0) return;
        var drawn = Fills(6, image);
        var (pa, pc) = (Place(a), Place(c));
        Corner(ref drawn[0], pa, tint, Vector2.Zero);
        Corner(ref drawn[1], Place(b), tint, Vector2.UnitX);
        Corner(ref drawn[2], pc, tint, Vector2.One);
        Corner(ref drawn[3], pa, tint, Vector2.Zero);
        Corner(ref drawn[4], pc, tint, Vector2.One);
        Corner(ref drawn[5], Place(d), tint, Vector2.UnitY);
    }

    public void SolidBox(Vector3 min, Vector3 max, Color color)
    {
        Span<Vector3> c = stackalloc Vector3[8];
        CornersOf(min, max, c);
        var drawn = Fills(36);
        Quad(drawn, c[0], c[2], c[6], c[4], color);
        Quad(drawn[6..], c[1], c[3], c[7], c[5], color);
        Quad(drawn[12..], c[0], c[1], c[5], c[4], color);
        Quad(drawn[18..], c[2], c[3], c[7], c[6], color);
        Quad(drawn[24..], c[0], c[1], c[3], c[2], color);
        Quad(drawn[30..], c[4], c[5], c[7], c[6], color);
    }

    /// <summary>Rings round the z axis from pole to pole, <see cref="Style.Segments"/> pieces round and half
    /// as many from top to bottom.</summary>
    public void SolidSphere(Vector3 center, float radius, Color color)
    {
        int round = Math.Max(Style.Segments, (ushort)3), rings = Math.Max(round / 2, 2);
        var drawn = Fills(round * (rings - 1) * 6);
        var k = 0;
        for (var j = 0; j < round; j++)
        {
            Vector2 west = FromAngle(Tau * j / round), east = FromAngle(Tau * ((j + 1) % round) / round);
            var (a, d) = (center + new Vector3(0, 0, radius), center + new Vector3(0, 0, radius));
            for (var i = 1; i <= rings; i++)
            {
                var down = FromAngle(Pi * i / rings) * radius;
                Vector3 b = center + new Vector3(west * down.Y, down.X), c = center + new Vector3(east * down.Y, down.X);
                if (i == rings) (b, c) = (center - new Vector3(0, 0, radius), center - new Vector3(0, 0, radius));
                // Each band is a quad a b c d; at the poles one of its halves is a point.
                if (i < rings) Triangle(drawn, ref k, a, b, c, color);
                if (i > 1) Triangle(drawn, ref k, a, c, d, color);
                (a, d) = (b, c);
            }
        }
    }

    /// <summary>A round tube from <paramref name="from"/> to <paramref name="to"/>, its radius going from one
    /// to the other, closed at each end that has one.</summary>
    public void SolidCylinder(Vector3 from, Vector3 to, float radiusFrom, float radiusTo, Color color)
    {
        if (!PlaneOf(to - from, out var u, out var v)) return;
        int round = Math.Max(Style.Segments, (ushort)3);
        var drawn = Fills(round * (6 + (radiusFrom > 0 ? 3 : 0) + (radiusTo > 0 ? 3 : 0)));
        var k = 0;
        var previous = u;
        for (var i = 1; i <= round; i++)
        {
            var turn = FromAngle(Tau * (i % round) / round);
            var next = u * turn.X + v * turn.Y;
            Vector3 a = from + previous * radiusFrom, b = from + next * radiusFrom, c = to + next * radiusTo, d = to + previous * radiusTo;
            Triangle(drawn, ref k, a, b, c, color);
            Triangle(drawn, ref k, a, c, d, color);
            if (radiusFrom > 0) Triangle(drawn, ref k, from, b, a, color);
            if (radiusTo > 0) Triangle(drawn, ref k, to, d, c, color);
            previous = next;
        }
    }

    public void SolidCone(Vector3 apex, Vector3 @base, float radius, Color color) => SolidCylinder(@base, apex, radius, 0, color);

    // ---- The workings

    /// <summary><c>center + u cos t + v sin t</c> for t from <paramref name="from"/> to from + sweep: a circle when
    /// u and v are at right angles and as long as each other, and an ellipse when they are not.</summary>
    private void Curve(Vector3 center, Vector3 u, Vector3 v, float from, float wantedSweep, Color color)
    {
        if (!(MathF.Abs(wantedSweep) > 0) || !float.IsFinite(from)) return;
        var sweep = Math.Clamp(wantedSweep, -Tau, Tau);
        var whole = (float)Math.Max(Style.Segments, (ushort)3);
        var pieces = (int)MathF.Max(1, MathF.Ceiling(whole * MathF.Abs(sweep) / Tau));
        var closed = MathF.Abs(sweep) >= Tau;
        var step = sweep / pieces;
        float turnX = Exact.Cos(step), turnY = Exact.Sin(step);

        float x = Exact.Cos(from), y = Exact.Sin(from);
        var first = center + u * x + v * y;
        var previous = first;
        var drawn = Lines(pieces);
        for (var i = 1; i <= pieces; i++)
        {
            Vector3 next;
            if (i < pieces)
            {
                (x, y) = (x * turnX - y * turnY, x * turnY + y * turnX);
                next = center + u * x + v * y;
            }
            else next = closed ? first : center + u * Exact.Cos(from + sweep) + v * Exact.Sin(from + sweep);
            Put(ref drawn[i - 1], previous, next, color);
            previous = next;
        }
    }

    /// <summary>A ring at each end, and four lines along.</summary>
    private void Tube(Vector3 from, Vector3 to, Vector3 u, Vector3 v, Color color)
    {
        Curve(from, u, v, 0, Tau, color);
        Curve(to, u, v, 0, Tau, color);
        var drawn = Lines(4);
        Put(ref drawn[0], from + u, to + u, color);
        Put(ref drawn[1], from + v, to + v, color);
        Put(ref drawn[2], from + -u, to + -u, color);
        Put(ref drawn[3], from + -v, to + -v, color);
    }

    private void Triangle(Span<Vertex> into, ref int k, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        Corner(ref into[k], Place(a), color);
        Corner(ref into[k + 1], Place(b), color);
        Corner(ref into[k + 2], Place(c), color);
        k += 3;
    }

    private void Quad(Span<Vertex> into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
    {
        if (into.Length < 6) return;
        var (pa, pc) = (Place(a), Place(c));
        Corner(ref into[0], pa, color);
        Corner(ref into[1], Place(b), color);
        Corner(ref into[2], pc, color);
        Corner(ref into[3], pa, color);
        Corner(ref into[4], pc, color);
        Corner(ref into[5], Place(d), color);
    }

    /// <summary>Two unit vectors at right angles to each other and to <paramref name="normal"/>.</summary>
    private static bool PlaneOf(Vector3 normal, out Vector3 u, out Vector3 v)
    {
        if (!TryNormalize(normal, out var n))
        {
            u = v = default;
            return false;
        }
        u = AnyPerpendicular(n);
        v = Exact.Cross(n, u);
        return true;
    }

    /// <summary>Minus one or one, by one bit of a corner's index.</summary>
    private static float Sign(int index, int bit) => (index & bit) != 0 ? 1 : -1;

    /// <summary>The corners of a box, x in the first bit of the index, y in the second and z in the third.</summary>
    private static void CornersOf(Vector3 min, Vector3 max, Span<Vector3> corners)
    {
        for (var i = 0; i < 8; i++)
            corners[i] = new((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
    }

    /// <summary>The twelve edges between corners one bit apart, from each corner in turn.</summary>
    private void Edges(ReadOnlySpan<Vector3> corners, Color color)
    {
        var drawn = Lines(12);
        for (var k = 0; k < 12; k++) Put(ref drawn[k], corners[EdgeEnds[2 * k]], corners[EdgeEnds[2 * k + 1]], color);
    }

    private static ReadOnlySpan<byte> EdgeEnds => [0, 1, 0, 2, 0, 4, 1, 3, 1, 5, 2, 3, 2, 6, 3, 7, 4, 5, 4, 6, 5, 7, 6, 7];
}
