// SPDX-License-Identifier: BSD-2-Clause
// The canvas, the colours, the font and every pen function, then the Zig library's trace replayed to the bit.
// Run with `zig build test`, which hands the trace over.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluxion.DebugDraw;
using static Checks;

static class Checks
{
    public static int Count;

    public static void Check(bool condition, string what)
    {
        Count++;
        if (!condition) throw new Exception("check failed: " + what);
    }

    public static void Near(Vector3 expected, Vector3 actual, string what, float within = 1e-4f) =>
        Check(Vector3.Distance(expected, actual) <= within, $"{what}: {actual} is not {expected}");
}

static class Program
{
    static Line LineAt(float x) => new() { Start = new(x, 0, 0), End = new(x, 1, 0), StartColor = Color.White, EndColor = Color.White, Width = 1 };

    static Vertex[] TriangleAt(float x) => [new() { Position = new(x, 0, 0) }, new() { Position = new(x, 1, 0) }, new() { Position = new(x, 0, 1) }];

    static void Canvases()
    {
        static int At(string field) => (int)Marshal.OffsetOf<Run>($"<{field}>k__BackingField");
        Check(Unsafe.SizeOf<Line>() == Unsafe.SizeOf<Vertex>(), "a vertex is as big as a line: advancing moves both alike");
        Check(Unsafe.SizeOf<Run>() == 24 && At("Kind") == 0 && At("Space") == 1 && At("Depth") == 2 && At("First") == 4 && At("Count") == 8
            && At("Left") == 12 && At("Image") == 16, "a run is laid out as the canvas writes it: three words");

        var canvas = new Canvas();
        for (var i = 0; i < 5; i++) canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(i));
        Check(canvas.Runs.Length == 1 && canvas.Runs[0].Count == 5 && canvas.Lines.Length == 5, "one way is one run");

        canvas.Clear();
        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(0));
        canvas.AddVertices(Space.World, Depth.Tested, 0, TriangleAt(1));
        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(2));
        canvas.AddLine(Space.Screen, Depth.Tested, 0, LineAt(3));
        canvas.AddLine(Space.Screen, Depth.Always, 0, LineAt(4));
        canvas.AddLine(Space.Screen, Depth.Always, 2, LineAt(5));
        var runs = canvas.Runs;
        Check(runs.Length == 6 && runs[1].Kind == Kind.Fills && runs[2].First == 1 && runs[1].First == 0 && runs[1].Count == 3,
            "a change of kind, space, depth or time starts a run");

        canvas.Clear();
        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(0));
        canvas.AddLine(Space.World, Depth.Tested, 1, LineAt(1));
        canvas.AddVertices(Space.World, Depth.Tested, 0, TriangleAt(2));
        canvas.AddVertices(Space.World, Depth.Tested, 1, TriangleAt(3));
        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(4));
        canvas.AddLine(Space.World, Depth.Tested, 3, LineAt(5));
        canvas.Advance(0.5f);
        runs = canvas.Runs;
        Check(runs.Length == 3 && canvas.Lines.Length == 2 && canvas.Lines[0].Start.X == 1 && canvas.Lines[1].Start.X == 5
            && canvas.Vertices[0].Position.X == 3 && runs[2].First == 1 && runs[0].Left == 0.5f && runs[2].Left == 2.5f,
            "advancing keeps the lasting ones in order");

        canvas.Clear();
        canvas.AddLine(Space.World, Depth.Tested, 0.25f, LineAt(0));
        canvas.Advance(0.125f);
        Check(!canvas.IsEmpty, "still there");
        canvas.Advance(0.125f);
        Check(canvas.IsEmpty && canvas.Lines.Length == 0, "gone once its time has passed");

        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(0));
        canvas.AddLine(Space.World, Depth.Tested, 1, LineAt(1));
        canvas.Advance(0);
        Check(canvas.Lines.Length == 1 && canvas.Runs[0].Left == 1, "a paused frame still forgets one frame's shapes");

        canvas.Clear();
        canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(0));
        canvas.AddLine(Space.World, Depth.Always, 5, LineAt(1));
        canvas.AddVertices(Space.World, Depth.Tested, 0, [.. TriangleAt(2), .. TriangleAt(3)]);
        canvas.AddLine(Space.Screen, Depth.Tested, 0, LineAt(4));
        canvas.AddVertices(Space.Screen, Depth.Tested, 0, TriangleAt(5));
        Check(canvas.Count(Space.World) == new CanvasCount(2, 2) && canvas.Count(Space.Screen) == new CanvasCount(1, 1), "counted");
        canvas.Advance(1);
        Check(canvas.Count(Space.World) == new CanvasCount(1, 0) && canvas.Count(Space.Screen) == default, "counted after");

        canvas.Clear();
        canvas.AddLine(Space.World, Depth.Tested, float.PositiveInfinity, LineAt(0));
        canvas.Advance(1000);
        Check(!canvas.IsEmpty, "forever");
        canvas.Clear();
        Check(canvas.IsEmpty, "clearing forgets even what was meant to last");

        for (var i = 0; i < 10000; i++) canvas.AddLine(Space.World, Depth.Tested, 0, LineAt(i));
        Check(canvas.Lines.Length == 10000 && canvas.Lines[9999].Start.X == 9999, "a canvas grows");

        Check(Unsafe.SizeOf<Line>() == 36 && Marshal.OffsetOf<Line>(nameof(Line.StartColor)) == 24 && Marshal.OffsetOf<Line>(nameof(Line.Width)) == 32,
            "the line layout");
        Check(Unsafe.SizeOf<Vertex>() == 36 && Marshal.OffsetOf<Vertex>(nameof(Vertex.Nudge)) == 12 && Marshal.OffsetOf<Vertex>(nameof(Vertex.Uv)) == 24
            && Marshal.OffsetOf<Vertex>(nameof(Vertex.Color)) == 32, "the vertex layout");
    }

    static void Colors()
    {
        Check(Color.Hex(0xFF8000) == new Color(0xFF, 0x80, 0x00), "hex");
        Check(Color.Hexa(0x10203040).A == 0x40 && Color.Hexa(0x10203040).R == 0x10, "hexa");
        Check(Color.Rgba(2, 0.5f, -1, 0) == new Color(255, 128, 0, 0) && Color.White.WithAlpha(0.25f).A == 64, "clamped and rounded");
        Check(Color.Mix(Color.Black, Color.White, 1) == Color.White && Color.Mix(Color.Black, Color.White, 0) == Color.Black
            && Color.Mix(Color.Black, Color.White, 0.5f).G == 128, "mixing");
        Check(Unsafe.SizeOf<Color>() == 4, "four bytes");
    }

    static void Fonts()
    {
        Check(Font.GlyphOf(' ') == 0 && Font.GlyphOf('A') == 'A' - ' ' && Font.GlyphOf('\x7F') == Font.Missing && Font.GlyphOf('\t') == Font.Missing
            && Font.GlyphOf('é') == Font.Missing, "glyphs");
        for (var glyph = 0; glyph < Font.Count; glyph++)
        {
            var ink = 0;
            for (var y = 0; y < Font.GlyphHeight; y++)
                for (var x = 0; x < Font.GlyphWidth; x++)
                    if (Font.Inked(glyph, x, y)) ink++;
            Check(glyph == Font.GlyphOf(' ') ? ink == 0 : ink > 0, $"ink of glyph {glyph}");
        }
        bool Row(char c, int y) => Enumerable.Range(0, Font.GlyphWidth).Any(x => Font.Inked(Font.GlyphOf(c), x, y));
        foreach (var c in "ABCHIMNOSTXZabcdehikmnostuvwxz0123456789") Check(Row(c, 6) && !Row(c, 7), $"{c} on the baseline");
        foreach (var c in "gjpqy") Check(Row(c, 8), $"{c} has a tail");

        var e = Font.GlyphOf('E');
        var uv = Font.UvOf(e);
        int x0 = (int)(uv.X * Font.AtlasWidth), y0 = (int)(uv.Y * Font.AtlasHeight);
        Check((int)(uv.Z * Font.AtlasWidth) - x0 == Font.GlyphWidth && (int)(uv.W * Font.AtlasHeight) - y0 == Font.GlyphHeight, "a glyph's rectangle");
        for (var y = 0; y < Font.GlyphHeight; y++)
            for (var x = 0; x < Font.GlyphWidth; x++)
                Check(Font.Inked(e, x, y) == (Font.Atlas[(y0 + y) * Font.AtlasWidth + x0 + x] == 0xFF), "the atlas holds the ink");
        Check(Font.Atlas[(y0 - 1) * Font.AtlasWidth + x0] == 0 && Font.Atlas[y0 * Font.AtlasWidth + x0 + Font.GlyphWidth] == 0, "and no more");
        int wx = (int)(Font.WhiteUv.X * Font.AtlasWidth), wy = (int)(Font.WhiteUv.Y * Font.AtlasHeight);
        for (var y = wy - 1; y <= wy + 1; y++)
            for (var x = wx - 1; x <= wx + 1; x++)
                Check(Font.Atlas[y * Font.AtlasWidth + x] == 0xFF, "the white block");
    }

    static void Pens()
    {
        var canvas = new Canvas();
        canvas.Pen().With(width: 3).LineGradient(new(1, 2, 3), new(4, 5, 6), Color.Red, Color.Blue);
        var drawn = canvas.Lines[0];
        Check(canvas.Lines.Length == 1 && drawn.Start == new Vector3(1, 2, 3) && drawn.End == new Vector3(4, 5, 6) && drawn.StartColor == Color.Red
            && drawn.EndColor == Color.Blue && drawn.Width == 3, "a line");

        var plain = canvas.Pen().With(width: 2, seconds: 5);
        var changed = plain.With(depth: Depth.Always);
        Check(changed.Style.Width == 2 && changed.Style.Seconds == 5 && changed.Style.Depth == Depth.Always && plain.Style.Depth == Depth.Tested,
            "a style changes only what was named, and only that pen");
        Check(new Style().Segments == 32 && new Style().TextShadow && canvas.Pen().Style.Width == 1, "the default style");

        canvas.Clear();
        var pen = canvas.Pen();
        pen.Line(Vector3.Zero, Vector3.UnitX, Color.White);
        pen.With(depth: Depth.Always, seconds: 2).Line(Vector3.Zero, Vector3.UnitY, Color.White);
        pen.Screen().Line(Vector3.Zero, Vector3.UnitZ, Color.White);
        var runs = canvas.Runs;
        Check(runs.Length == 3 && runs[1].Depth == Depth.Always && runs[1].Left == 2 && runs[2].Space == Space.Screen, "the style decides the run");

        canvas.Clear();
        pen.Within(Matrix4x4.CreateTranslation(10, 0, 0)).Within2D(new(0, 5), MathF.PI / 2).Line2D(Vector2.Zero, new(1, 0), Color.White);
        Near(new(10, 5, 0), canvas.Lines[0].Start, "inner first");
        Near(new(10, 6, 0), canvas.Lines[0].End, "inner first, turned");

        canvas.Clear();
        pen.Within(Matrix4x4.CreateTranslation(100, 100, 0)).Screen().Line2D(new(1, 2), new(3, 4), Color.White);
        Check(canvas.Lines[0].Start == new Vector3(1, 2, 0), "the screen pen leaves the world's transform behind");

        canvas.Clear();
        pen.With(segments: 12).Circle(Vector3.One, Vector3.UnitZ, 2, Color.White);
        Check(canvas.Lines.Length == 12 && canvas.Lines[0].Start == canvas.Lines[11].End, "a circle closes");
        foreach (var s in canvas.Lines) Check(MathF.Abs(Vector3.Distance(s.Start, Vector3.One) - 2) < 1e-4f && MathF.Abs(s.Start.Z - 1) < 1e-4f, "on the circle");

        canvas.Clear();
        pen.Arc2D(Vector2.Zero, 10, 0, MathF.PI / 2, Color.White);
        Check(canvas.Lines.Length == 8, "an arc's share of segments");
        Near(new(10, 0, 0), canvas.Lines[0].Start, "an arc's start");
        Near(new(0, 10, 0), canvas.Lines[7].End, "an arc's end");

        canvas.Clear();
        pen.Arc(Vector3.Zero, Vector3.UnitZ, new(3, 0, 1), MathF.PI / 2, 1, Color.White);
        Near(Vector3.UnitX, canvas.Lines[0].Start, "an arc in space starts");
        Near(Vector3.UnitY, canvas.Lines[^1].End, "and turns anticlockwise");

        canvas.Clear();
        var eight = pen.With(segments: 8);
        eight.Arc2D(Vector2.Zero, 1, 0, 0, Color.White);
        eight.Arc2D(Vector2.Zero, 1, 0, float.NaN, Color.White);
        eight.Arc2D(Vector2.Zero, 1, float.PositiveInfinity, 1, Color.White);
        Check(canvas.IsEmpty, "an arc of nothing or nonsense");
        eight.Arc2D(Vector2.Zero, 1, 0, 1e30f, Color.White);
        Check(canvas.Lines.Length == 8, "an arc of too much is a circle");

        canvas.Clear();
        pen.Box(Vector3.Zero, new(1, 2, 3), Color.White);
        var total = 0f;
        foreach (var edge in canvas.Lines)
        {
            var along = edge.End - edge.Start;
            Check((along.X != 0 ? 1 : 0) + (along.Y != 0 ? 1 : 0) + (along.Z != 0 ? 1 : 0) == 1, "each edge along one axis");
            total += along.Length();
        }
        Check(canvas.Lines.Length == 12 && MathF.Abs(total - 24) < 1e-4f, "a box's twelve edges");

        canvas.Clear();
        pen.OrientedBox(new(5, 5, 5), new(1, 2, 3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f), Color.White);
        foreach (var edge in canvas.Lines)
        {
            var length = Vector3.Distance(edge.Start, edge.End);
            Check(new[] { 2f, 4f, 6f }.Any(side => MathF.Abs(length - side) < 1e-3f), "a turned box keeps its size");
        }

        canvas.Clear();
        pen.With(segments: 16).Sphere(Vector3.UnitY, 3, Color.White);
        Check(canvas.Lines.Length == 48, "three rings");
        foreach (var s in canvas.Lines) Check(MathF.Abs(Vector3.Distance(s.Start, Vector3.UnitY) - 3) < 1e-4f, "round the centre");

        canvas.Clear();
        Check(Matrix4x4.Invert(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 10), out var inverse), "inverted");
        // System.Numerics' projection is D3D's, depth zero to one.
        pen.Frustum(inverse, ClipSpace.D3D, Color.White);
        Check(canvas.Lines.Length == 12, "a frustum's edges");
        Near(new(-1, -1, -1), canvas.Lines[0].Start, "the near corner");
        var farthest = 0f;
        foreach (var edge in canvas.Lines) farthest = MathF.Min(farthest, MathF.Min(edge.Start.Z, edge.End.Z));
        Check(MathF.Abs(farthest + 10) < 1e-3f, "the far plane");

        canvas.Clear();
        pen.With(segments: 8).Capsule(Vector3.One, Vector3.One, 2, Color.White);
        Check(canvas.Lines.Length == 24, "a capsule with no length is a sphere");

        canvas.Clear();
        pen.Circle(Vector3.Zero, Vector3.Zero, 1, Color.White);
        pen.Cone(Vector3.Zero, Vector3.Zero, 1, Color.White);
        pen.Arc(Vector3.Zero, Vector3.UnitZ, Vector3.UnitZ, 1, 1, Color.White);
        Check(canvas.IsEmpty, "no direction, nothing drawn");
        pen.Arrow(Vector3.Zero, Vector3.Zero, Color.White);
        Check(canvas.Lines.Length == 1, "an arrow of no length is its shaft");

        canvas.Clear();
        pen.Point2D(new(4, 5), 6, Color.Yellow);
        Check(canvas.Lines[0].Start == canvas.Lines[0].End && canvas.Lines[0].Width == 6, "a point");

        canvas.Clear();
        pen.SolidRect2D(Vector2.Zero, new(4, 2), Color.Green);
        pen.With(segments: 10).SolidCircle2D(Vector2.Zero, 1, Color.Green);
        pen.SolidBox(Vector3.Zero, Vector3.One, Color.Green);
        pen.SolidPolygon2D([new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(-1, 0.5f)], Color.Green);
        Check(canvas.Vertices.Length == (2 + 10 + 12 + 3) * 3 && canvas.Runs.Length == 1, "filled shapes are triangles");
        foreach (var v in canvas.Vertices) Check(v.Uv == Font.WhiteUv && v.Nudge == Vector3.Zero, "sampling the white block");

        canvas.Clear();
        pen.Text(new(1, 2, 3), "Hi !", Color.White);
        Check(canvas.Vertices.Length == 3 * 6 * 2, "text with its shadow");
        canvas.Clear();
        pen.With(textShadow: false).Text(new(1, 2, 3), "Hi !", Color.White);
        Check(canvas.Vertices.Length == 3 * 6, "text without");
        foreach (var v in canvas.Vertices) Check(v.Position == new Vector3(1, 2, 3) && v.Nudge.Z == 1, "text is placed and nudged");

        canvas.Clear();
        pen.With(textShadow: false, textScale: 2).Text(Vector3.Zero, "ab\nc", Color.White);
        var corners = canvas.Vertices;
        Check(corners[0].Nudge.X == 0 && corners[6].Nudge.X == Font.Advance * 2 && corners[12].Nudge.X == 0 && corners[12].Nudge.Y == Font.LineHeight * 2
            && corners[1].Nudge.X == Font.GlyphWidth * 2, "cells along and lines under");

        canvas.Clear();
        pen.With(textShadow: false, anchor: Anchor.Center).Text2D(Vector2.Zero, "abc", Color.White);
        Check(canvas.Vertices[0].Nudge.X == MathF.Round(-(3f * Font.Advance - 1) / 2, MidpointRounding.AwayFromZero)
            && canvas.Vertices[0].Nudge.Y == MathF.Round(-Font.GlyphHeight / 2f, MidpointRounding.AwayFromZero), "anchored on whole pixels");

        canvas.Clear();
        pen.With(textShadow: false).Text(Vector3.Zero, "é\tx", Color.White);
        Check(canvas.Vertices.Length == 12 && canvas.Vertices[0].Uv.X == Font.UvOf(Font.Missing).X && canvas.Vertices[6].Nudge.X == 4 * Font.Advance,
            "a character the font has not got");
        canvas.Clear();
        pen.With(textShadow: false).Text(Vector3.Zero, "\U0001F600x", Color.White);
        Check(canvas.Vertices.Length == 12 && canvas.Vertices[6].Nudge.X == Font.Advance, "one cell for a character past the first plane");

        canvas.Clear();
        var quiet = pen.With(textShadow: false);
        quiet.Print2D(Vector2.Zero, Color.White, $"{12}+{34}");
        Check(canvas.Vertices.Length == 5 * 6, "printing formats first");
        canvas.Clear();
        quiet.Print2D(Vector2.Zero, Color.White, $"{new string('x', 300)}");
        Check(canvas.Vertices.Length == 256 * 6, "what does not fit is left off");
        canvas.Clear();
        quiet.Print2D(Vector2.Zero, Color.White, $"{new string('x', 250)}{1234567.5:F1}");
        Check(canvas.Vertices.Length == 256 * 6, "a number that does not fit is cut");

        canvas.Clear();
        pen.Text(Vector3.Zero, "", Color.White);
        pen.Text(Vector3.Zero, "\n\n", Color.White);
        pen.Text(Vector3.Zero, "   ", Color.White);
        Check(canvas.IsEmpty, "blank text draws nothing");

        canvas.Clear();
        pen.Grid2D(Vector2.Zero, 10, 2, Color.Gray);
        Check(canvas.Lines.Length == 10, "a grid");
        Near(new(-20, -20, 0), canvas.Lines[0].Start, "a grid's first line starts");
        Near(new(-20, 20, 0), canvas.Lines[0].End, "and ends");

        canvas.Clear();
        pen.Axes2D(Vector2.One, 0, 2);
        Near(new(3, 1, 0), canvas.Lines[0].End, "x");
        Near(new(1, 3, 0), canvas.Lines[1].End, "y a quarter turn on");
        Check(canvas.Lines[0].StartColor == Color.Red, "x is red");
    }

    static int Main(string[] args)
    {
        Canvases();
        Colors();
        Fonts();
        Pens();
        Additions.Run();
        Rendering.Run();
        if (args.Length > 0) Trace.Replay(args[0]);
        else Console.WriteLine("no trace given: the Zig library's vertices not replayed");
        Console.WriteLine($"fluxion-debugdraw: {Count} checks passed");
        return 0;
    }
}
