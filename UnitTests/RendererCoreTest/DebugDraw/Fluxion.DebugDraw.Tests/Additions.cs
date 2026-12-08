// SPDX-License-Identifier: BSD-2-Clause
// What this library draws beyond the Zig one: corner boxes, solid round shapes, images, tables, the overlay.
using System.Numerics;
using Fluxion.DebugDraw;
using static Checks;

static class Additions
{
    public static void Run()
    {
        BoxCorners();
        Solids();
        Images();
        Tables();
        Overlays();
    }

    static void BoxCorners()
    {
        var canvas = new Canvas();
        canvas.Pen().BoxCorners(Vector3.Zero, new(2, 4, 8), 0.25f, Color.White);
        var lines = canvas.Lines;
        Check(lines.Length == 24, "three lines at each corner");
        var total = 0f;
        foreach (var line in lines) total += Vector3.Distance(line.Start, line.End);
        Check(MathF.Abs(total - 8 * 0.25f * (2 + 4 + 8)) < 1e-4f, "a quarter of every edge from each end");
        Near(new(0.5f, 0, 0), lines[0].End, "the first one along x");
    }

    static void Solids()
    {
        var canvas = new Canvas();
        var pen = canvas.Pen().With(segments: 8);
        pen.SolidSphere(new(1, 2, 3), 2, Color.White);
        var vertices = canvas.Vertices;
        Check(vertices.Length == 8 * 3 * 6, "a sphere's triangles: two a band, one at each pole");
        foreach (var vertex in vertices) Check(MathF.Abs(Vector3.Distance(vertex.Position, new(1, 2, 3)) - 2) < 1e-4f, "on the sphere");
        var area = 0f;
        for (var i = 0; i < vertices.Length; i += 3)
            area += Vector3.Cross(vertices[i + 1].Position - vertices[i].Position, vertices[i + 2].Position - vertices[i].Position).Length() / 2;
        Check(area > 0.75f * 16 * MathF.PI && area < 16 * MathF.PI, "and no triangle is a point");

        canvas.Clear();
        pen.SolidCylinder(Vector3.Zero, new(0, 0, 4), 1, 2, Color.White);
        Check(canvas.Vertices.Length == 8 * 12, "a cylinder: sides and both caps");
        foreach (var vertex in canvas.Vertices)
        {
            var radius = new Vector2(vertex.Position.X, vertex.Position.Y).Length();
            Check(radius < 1e-5f || MathF.Abs(radius - (1 + vertex.Position.Z / 4)) < 1e-4f, "its radius goes from one end's to the other's");
        }

        canvas.Clear();
        pen.SolidCone(new(0, 0, 4), Vector3.Zero, 1, Color.White);
        Check(canvas.Vertices.Length == 8 * 9, "a cone has one cap");

        canvas.Clear();
        pen.SolidSector2D(Vector2.Zero, 2, 0, MathF.PI / 2, Color.White);
        Check(canvas.Vertices.Length == 2 * 3, "a quarter of eight pieces is two");
        Near(new(2, 0, 0), canvas.Vertices[1].Position, "from the first angle");
        Near(new(0, 2, 0), canvas.Vertices[5].Position, "to the last", 1e-5f);
        canvas.Clear();
        pen.SolidSector2D(Vector2.Zero, 2, 1, 1, Color.White);
        Check(canvas.IsEmpty, "no sweep, nothing");
    }

    static void Images()
    {
        var canvas = new Canvas();
        var pen = canvas.Pen().Screen();
        pen.Image2D(new(4, 4), new(8, 8), 7, Color.White);
        pen.Image2D(new(20, 4), new(8, 8), 7, Color.Red);
        pen.Image2D(new(4, 20), new(8, 8), 9, Color.White);
        pen.SolidRect2D(new(20, 20), new(8, 8), Color.White);
        pen.Image2D(Vector2.Zero, Vector2.One, 0, Color.White);
        var runs = canvas.Runs;
        Check(runs.Length == 3 && canvas.ImageOf(0) == 7 && runs[0].Count == 12 && canvas.ImageOf(1) == 9 && canvas.ImageOf(2) == 0, "an image is a run of its own");
        Check(canvas.Vertices[0].Uv == Vector2.Zero && canvas.Vertices[2].Uv == Vector2.One && canvas.Vertices[5].Uv == Vector2.UnitY, "the whole image");
        Check(canvas.Vertices[2].Position == new Vector3(12, 12, 0) && canvas.Vertices[6].Color == Color.Red, "where it is, tinted");

        canvas.Pen().Line(Vector3.Zero, Vector3.One, Color.White);
        canvas.Advance(0);
        canvas.Pen().With(seconds: 1).Image(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, 5, Color.White);
        canvas.Pen().With(seconds: 1).SolidTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        canvas.Advance(0.5f);
        canvas.Pen().With(seconds: 0.5f).SolidTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        Check(canvas.Runs.Length == 2 && canvas.ImageOf(0) == 5 && canvas.ImageOf(1) == 0 && canvas.Runs[1].Count == 6, "advancing keeps an image's run apart");

        canvas.Clear();
        canvas.Pen().Image(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, 3, Color.White);
        canvas.Pen().With(seconds: 1).Image(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, 4, Color.White);
        canvas.Advance(0.5f);
        Check(canvas.Runs.Length == 1 && canvas.ImageOf(0) == 4, "a forgotten run's image goes with it");
    }

    static void Tables()
    {
        var canvas = new Canvas();
        var pen = canvas.Pen().Screen().With(textShadow: false);
        pen.Table2D(Vector2.Zero, "a\tbbb\tc\nddddd\te\tf", Color.White);
        // Glyphs in order: a b b b c / d d d d d e f, six vertices each, the first at a glyph's top left.
        float LeftOf(int glyph) => canvas.Vertices[6 * glyph].Nudge.X;
        Check(canvas.Vertices.Length == 12 * 6, "every inked character");
        Check(LeftOf(1) == LeftOf(10) && LeftOf(1) == 7 * Font.Advance, "a column starts two past its widest cell");
        Check(LeftOf(4) == LeftOf(11) && LeftOf(4) == 12 * Font.Advance, "and so does the next");

        canvas.Clear();
        var many = string.Join('\t', Enumerable.Range(0, Pen.TableColumns + 2).Select(i => "x"));
        pen.Table2D(Vector2.Zero, many, Color.White);
        Check(canvas.Vertices.Length == (Pen.TableColumns + 2) * 6 && canvas.Vertices[^6].Nudge.X == (3 * (Pen.TableColumns - 1) + 4) * Font.Advance,
            "past the last column a tab is a space");
    }

    static void Overlays()
    {
        var canvas = new Canvas();
        var overlay = new Overlay();
        overlay.Write(ScreenCorner.BottomRight, 0, "last", Color.White);
        overlay.Write(ScreenCorner.TopLeft, 1, "second", Color.White);
        overlay.Write(ScreenCorner.TopLeft, 0, "first", Color.White);
        overlay.Write(ScreenCorner.TopLeft, 0, "two\nrows", Color.White);
        overlay.Write(ScreenCorner.Top, 0, "mid", Color.White);
        overlay.Draw(canvas.Pen().With(textShadow: false), 200, 100);
        Check(overlay.IsEmpty && canvas.Runs.Length == 1 && canvas.Runs[0].Space == Space.Screen, "drawn on the screen, then forgotten");

        // Text is placed at its anchor and nudged from there, so a glyph's top left is the sum.
        var corners = canvas.Vertices.ToArray();
        Vector2 TopLeft(int glyph) => new(corners[6 * glyph].Position.X + corners[6 * glyph].Nudge.X, corners[6 * glyph].Position.Y + corners[6 * glyph].Nudge.Y);
        // In order: first(5) two(3) rows(4) second(6), then mid(3), then last(4).
        Check(TopLeft(0) == new Vector2(Overlay.Margin, Overlay.Margin), "first in the top left corner");
        Check(TopLeft(5).Y == Overlay.Margin + Font.LineHeight && TopLeft(8).Y == Overlay.Margin + 2 * Font.LineHeight, "one under another");
        Check(TopLeft(12).Y == Overlay.Margin + 3.5f * Font.LineHeight, "the next group half a line further");
        Check(TopLeft(18).X == MathF.Round(100 - 3 * Font.Advance / 2f, MidpointRounding.AwayFromZero) && TopLeft(18).Y == Overlay.Margin, "centred at the top");
        Check(TopLeft(21 + 3).X + Font.GlyphWidth == 200 - Overlay.Margin && TopLeft(21).Y + Font.GlyphHeight == 100 - Overlay.Margin, "the bottom right corner");
    }
}
