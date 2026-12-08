// SPDX-License-Identifier: CC0-1.0
// Drawing on a canvas, timed: how many lines, shapes and letters a frame can put down before the renderer sees
// them. The Zig library's cases, with its names, seed and fluxion-bench-v1 file.
//
//   zig build bench                            timings, printed
//   zig build bench -- --out debugdraw.json    and written as fluxion-bench-v1
//   zig build bench -- --only text --quick     some of them, five rounds
//
// Every case starts from an emptied canvas that keeps its memory, as a frame after the first does, so what is
// timed is the pen and the copying, not the allocator.
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Fluxion.DebugDraw;

static class Program
{
    const int MaxRounds = 64;
    const long MinRoundNs = 30_000_000, WarmNs = 100_000_000;

    static string? only, outPath;
    static int rounds = 9;
    static readonly List<(string Name, long Median, long P95, long Iters, long Bytes, long Units, string UnitName)> results = [];

    /// <summary>Red, green, blue, white, yellow and gray, each one's four bytes as one little-endian word. Data in
    /// the executable, its length a constant, as the Zig bench's palette is: a static array would be a static
    /// constructor to check for and a division by a length read from memory at every shape, ahead of time.</summary>
    static ReadOnlySpan<uint> Palette => [0xFF303BFF, 0xFF59C734, 0xFFFF7B2F, 0xFFFFFFFF, 0xFF0AD6FF, 0xFF808080];

    static class Tags
    {
        public static readonly string[] Names = ["player_00042", "enemy-spawn ", "light probe ", "nav waypoint"];
    }

    static int Main(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--out": outPath = value; i++; break;
                case "--only": only = value; i++; break;
                case "--rounds": rounds = Math.Clamp(int.Parse(value, CultureInfo.InvariantCulture), 1, MaxRounds); i++; break;
                case "--quick": rounds = 5; break;
                default: Console.Error.WriteLine($"unknown argument: {args[i]}"); return 1;
            }
        }
        Console.WriteLine($"{"case",-30}{"median",12}{"p95",12}{"spread",8}{"rate",16}");

        // Points scattered through a 100 m cube, the same ones every run: 4096, so k % 4096 is k & 4095.
        var prng = new Prng(0xdeb0_d7a1);
        var points = new Vector3[4096];
        foreach (ref var p in points.AsSpan()) p = new((prng.Float() - 0.5f) * 100, (prng.Float() - 0.5f) * 100, (prng.Float() - 0.5f) * 100);

        var canvas = new Canvas();
        Run("lines-world-10k", canvas, c => Lines(c, points, 10_000), 10_000, "lines_s");
        Run("lines-screen-2d-10k", canvas, c => Lines2D(c, points, 10_000), 10_000, "lines_s");
        Run("lines-within-transform-10k", canvas, c => LinesTransformed(c, points, 10_000), 10_000, "lines_s");
        Run("boxes-1k", canvas, c => Boxes(c, points, 1_000), 12_000, "lines_s");
        // Three rings of 32 segments each.
        Run("spheres-1k", canvas, c => Spheres(c, points, 1_000), 96_000, "lines_s");
        Run("solid-boxes-1k", canvas, c => SolidBoxes(c, points, 1_000), 12_000, "triangles_s");
        // 1000 labels of 12 characters, shadowed: two quads a glyph.
        Run("text-labels-1k", canvas, c => Labels(c, points, 1_000), 12_000, "glyphs_s");
        Run("frame-mixed", canvas, c => Frame(c, points), 1, "frames_s");
        // Half the shapes last a second, half one frame; each operation draws them and lets a frame pass.
        Run("advance-half-kept-10k", canvas, c => DrawAndAdvance(c, points, 10_000), 10_000, "lines_s");
        Finish();
        return 0;
    }

    // ---- What is drawn

    // What the bench reads it reads unchecked, as the Zig bench's ReleaseFast does: the library is what is timed.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Color ColorOf(int k) => Unsafe.BitCast<uint, Color>(Unsafe.Add(ref MemoryMarshal.GetReference(Palette), k % Palette.Length));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ref readonly Vector3 At(Vector3[] points, int i) => ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(points), i);

    /// <summary>k and 7k + 1 round the points, walked rather than divided: the same indices, and what LLVM makes
    /// of the Zig bench's remainders, which RyuJIT leaves as divisions.</summary>
    struct Walk(int length)
    {
        public int A, B = 1 % length;

        public void Next()
        {
            if (++A == length) A = 0;
            if ((B += 7) >= length) B -= length;
        }
    }

    static void Lines(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen();
        var w = new Walk(points.Length);
        for (var k = 0; k < count; k++, w.Next()) pen.Line(At(points, w.A), At(points, w.B), ColorOf(k));
    }

    static void Lines2D(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen().Screen();
        var w = new Walk(points.Length);
        // x * 19 + 960 and y * 10 + 540, as the Zig bench has them, both lanes at once: LLVM finds that on its own.
        Vector2 scale = new(19, 10), centre = new(960, 540);
        for (var k = 0; k < count; k++, w.Next())
        {
            ref readonly Vector3 a = ref At(points, w.A), b = ref At(points, w.B);
            pen.Line2D(new Vector2(a.X, a.Y) * scale + centre, new Vector2(b.X, b.Y) * scale + centre, ColorOf(k));
        }
    }

    static void LinesTransformed(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen().Within(Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, 0.7f) * Matrix4x4.CreateTranslation(3, 4, 5));
        var w = new Walk(points.Length);
        for (var k = 0; k < count; k++, w.Next()) pen.Line(At(points, w.A), At(points, w.B), ColorOf(k));
    }

    static void Boxes(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen();
        for (var k = 0; k < count; k++)
        {
            var p = points[k & points.Length - 1];
            pen.Box(p, p + new Vector3(1, 2, 3), ColorOf(k));
        }
    }

    static void Spheres(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen();
        for (var k = 0; k < count; k++) pen.Sphere(points[k & points.Length - 1], 0.5f + k % 7 * 0.25f, ColorOf(k));
    }

    static void SolidBoxes(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen();
        for (var k = 0; k < count; k++)
        {
            var p = points[k & points.Length - 1];
            pen.SolidBox(p, p + Vector3.One, ColorOf(k));
        }
    }

    static void Labels(Canvas canvas, Vector3[] points, int count)
    {
        var pen = canvas.Pen().With(anchor: Anchor.Bottom);
        for (var k = 0; k < count; k++) pen.Text(points[k & points.Length - 1], Tags.Names[k & 3], ColorOf(k));
    }

    /// <summary>What a busy debug view draws in one frame: physics shapes, a grid, axes, labels and an overlay.</summary>
    static void Frame(Canvas canvas, Vector3[] points)
    {
        var pen = canvas.Pen();
        pen.Grid(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, 50, Color.Gray);
        for (var k = 0; k < 2000; k++) pen.Line(points[k], points[(k + 1) % points.Length], ColorOf(k));
        for (var k = 0; k < 200; k++) pen.Box(points[k], points[k] + Vector3.One, Color.Yellow);
        for (var k = 0; k < 100; k++) pen.Sphere(points[k + 200], 0.75f, Color.Cyan);
        for (var k = 0; k < 50; k++) pen.Capsule(points[k + 300], points[k + 300] + new Vector3(0, 2, 0), 0.4f, Color.Green);
        for (var k = 0; k < 100; k++) pen.Axes(Matrix4x4.CreateTranslation(points[k + 400]), 0.5f);
        for (var k = 0; k < 50; k++) pen.With(anchor: Anchor.Bottom).Print(points[k + 500], Color.White, $"body {k}");
        var overlay = pen.Screen();
        overlay.SolidRect2D(new(8, 8), new(240, 96), new Color(0, 0, 0, 160));
        for (var k = 0; k < 6; k++) overlay.Print2D(new(16, 16 + k * 14f), Color.White, $"stat {k}: {1.25f * k:F2} ms");
        canvas.Advance(1f / 60);
    }

    static void DrawAndAdvance(Canvas canvas, Vector3[] points, int count)
    {
        var framePen = canvas.Pen();
        var lasting = canvas.Pen().With(seconds: 1);
        var w = new Walk(points.Length);
        for (var k = 0; k < count; k++, w.Next())
        {
            // Not (k % 2 == 0 ? framePen : lasting).Line(...): that copies a pen a line.
            if (k % 2 == 0) framePen.Line(At(points, w.A), At(points, w.B), ColorOf(k));
            else lasting.Line(At(points, w.A), At(points, w.B), ColorOf(k));
        }
        canvas.Advance(1f / 60);
    }

    // ---- Timing and the fluxion-bench-v1 file

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Once(Canvas canvas, Action<Canvas> draw)
    {
        canvas.Clear();
        draw(canvas);
        // What was stored: the pen's output.
        return canvas.Lines.Length * Marshal.SizeOf<Line>() + canvas.Vertices.Length * Marshal.SizeOf<Vertex>();
    }

    /// <summary>Warms the case up, sizes a round from that, then times
    /// <see cref="rounds"/> rounds of at least 30 ms each. The result is per operation.</summary>
    static void Run(string name, Canvas canvas, Action<Canvas> draw, long units, string unitName)
    {
        if (only is not null && !name.Contains(only, StringComparison.Ordinal)) return;
        var warm = Stopwatch.StartNew();
        long calls = 0, bytes = 0;
        while (warm.Elapsed.Ticks * 100 < WarmNs || calls < 20)
        {
            bytes = Once(canvas, draw);
            calls++;
        }
        var once = Math.Max(warm.Elapsed.Ticks * 100 / calls, 1);
        var reps = Math.Max(1, MinRoundNs / once);

        var samples = new long[rounds];
        for (var r = 0; r < rounds; r++)
        {
            var t = Stopwatch.GetTimestamp();
            for (var i = 0; i < reps; i++) Once(canvas, draw);
            samples[r] = (long)(Stopwatch.GetElapsedTime(t).Ticks * 100.0 / reps);
        }
        Array.Sort(samples);
        var p95 = samples[Math.Min(rounds - 1, (rounds * 95 + 99) / 100 - 1)];
        var median = Math.Max(samples[rounds / 2], 1);
        results.Add((name, median, p95, reps * rounds, bytes, units, unitName));
        var spread = 100.0 * (p95 - median) / median;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name,-30}{median / 1e6,9:F3} ms{p95 / 1e6,9:F3} ms{spread,7:F1}%{units / (median / 1e9),14:F0} {unitName}"));
    }

    static void Finish()
    {
        if (outPath is null) return;
        var j = new StringBuilder();
        var cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "unknown";
        j.Append(CultureInfo.InvariantCulture,
            $"{{\"schema\": \"fluxion-bench-v1\", \"lib\": \"debugdraw\", \"machine\": {{\"cpu\": \"{cpu}\", \"arch\": \"{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}\", \"os\": \"{RuntimeInformation.OSDescription}\"}}, \"optimize\": \"Release\", \"rounds\": {rounds},\n \"results\": [\n");
        for (var k = 0; k < results.Count; k++)
        {
            var r = results[k];
            j.Append(CultureInfo.InvariantCulture,
                $"  {{\"lib\": \"debugdraw\", \"case\": \"{r.Name}\", \"better\": \"lower\", \"ns_median\": {r.Median}, \"ns_p95\": {r.P95}, \"bytes\": {r.Bytes}, \"iters\": {r.Iters}, \"extra\": {{\"spread_pct\": {100.0 * (r.P95 - r.Median) / r.Median:F2}, \"{r.UnitName}\": {r.Units / (r.Median / 1e9):F0}");
            if (r.Bytes != 0) j.Append(CultureInfo.InvariantCulture, $", \"gb_s\": {(double)r.Bytes / r.Median:F3}");
            j.Append(k + 1 < results.Count ? "}},\n" : "}}\n");
        }
        j.Append(" ]}\n");
        File.WriteAllText(outPath, j.ToString());
        Console.WriteLine($"wrote {outPath}");
    }
}
