// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Fluxion.DebugDraw;

/// <summary>In the world, through the camera; or in pixels from the top left of the target, y down, over
/// everything in the world.</summary>
public enum Space : byte { World, Screen }

/// <summary>Whether a shape in the world hides behind what the scene drew in front of it: tested, it does;
/// always, it is drawn over everything; x-ray, it is drawn over everything, faded where something is in front.</summary>
public enum Depth : byte { Tested, Always, XRay }

/// <summary>Lines, or filled triangles: those sample the font, or an image of the caller's.</summary>
public enum Kind : byte { Lines, Fills }

/// <summary>One segment: what the line shader reads per instance.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Line
{
    public Vector3 Start, End;
    public Color StartColor, EndColor;
    /// <summary>Pixels, however far away it is.</summary>
    public float Width;
}

/// <summary>One corner of a filled triangle.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Vertex
{
    public Vector3 Position;
    /// <summary>Pixels right and down from where <see cref="Position"/> lands, and one in the last lane to land
    /// it on a whole pixel first: how text keeps its size and stays crisp at any distance.</summary>
    public Vector3 Nudge;
    public Vector2 Uv;
    public Color Color;
}

/// <summary>Shapes of one kind in one space, one after another: two words, which is what drawing in turns
/// with two pens writes a shape. The texture its fills sample is <see cref="Canvas.ImageOf"/>.</summary>
[StructLayout(LayoutKind.Explicit)]
public record struct Run([field: FieldOffset(0)] Kind Kind, [field: FieldOffset(1)] Space Space, [field: FieldOffset(2)] Depth Depth,
    [field: FieldOffset(4)] int First, [field: FieldOffset(8)] int Count, [field: FieldOffset(12)] float Left)
{
    /// <summary>Whether the canvas holds an image for it: the byte its key leaves spare.</summary>
    [FieldOffset(3)] internal bool Imaged;
}

public readonly record struct CanvasCount(int Lines, int Triangles);

/// <summary>Shapes waiting to be drawn, in the order they were drawn in. What draws on it is a <see cref="Pen"/>;
/// what empties it is <see cref="Advance"/>. Any renderer reads <see cref="Lines"/>, <see cref="Vertices"/> and
/// <see cref="Runs"/>.</summary>
public sealed class Canvas
{
    /// <summary>No run is open: no key is all ones, as no kind is.</summary>
    private const ulong NoRun = ulong.MaxValue;

    private Line[] lines = new Line[256];
    private Vertex[] vertices = new Vertex[768];
    private Run[] runs = new Run[32];
    /// <summary>The images of the runs that have one, in the runs' order: few runs have one, so they are kept
    /// aside rather than making every run a word longer.</summary>
    private (int Run, ulong Image)[] images = new (int, ulong)[4];
    private int lineCount, vertexCount, runCount, imageCount;
    /// <summary>The last run's key. Its count is left to stand while shapes join it - they are all from its
    /// first to the end - and is written by <see cref="Settle"/>.</summary>
    private ulong openKey = NoRun, openImage;

    public ReadOnlySpan<Line> Lines => lines.AsSpan(0, lineCount);
    public ReadOnlySpan<Vertex> Vertices => vertices.AsSpan(0, vertexCount);

    public ReadOnlySpan<Run> Runs
    {
        get
        {
            Settle();
            return runs.AsSpan(0, runCount);
        }
    }

    public bool IsEmpty => runCount == 0;

    /// <summary>The texture run <paramref name="run"/> of <see cref="Runs"/> samples, as the renderer's handle
    /// has it: nothing is the font.</summary>
    public ulong ImageOf(int run)
    {
        if (!runs.AsSpan(0, runCount)[run].Imaged) return 0;
        int low = 0, high = imageCount - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (images[middle].Run < run) low = middle + 1;
            else high = middle;
        }
        return images[low].Image;
    }

    /// <summary>A pen on this canvas, drawing in the world in the default style.</summary>
    public Pen Pen() => new(this);

    /// <summary>Let <paramref name="seconds"/> pass. What had no more time than that left is forgotten, and
    /// the rest keep their order.</summary>
    public void Advance(float seconds)
    {
        Settle();
        var passed = seconds > 0 ? seconds : 0;
        if (imageCount > 0) KeepImages(passed);
        ref var run0 = ref MemoryMarshal.GetArrayDataReference(runs);
        ref var line0 = ref MemoryMarshal.GetArrayDataReference(lines);
        // A vertex is as big as a line, so one move serves both: the vertices are moved as if they were lines.
        ref var vertex0 = ref Unsafe.As<Vertex, Line>(ref MemoryMarshal.GetArrayDataReference(vertices));
        int count = runCount, kept = 0, linesKept = 0, verticesKept = 0;
        for (var i = 0; i < count; i++)
        {
            ref var run = ref Unsafe.Add(ref run0, i);
            var left = run.Left;
            if (left <= passed) continue;
            // Read whole and written before its shapes move: the kept run lands at or below it, and on it as
            // often as not.
            int first = run.First, length = run.Count;
            var isLines = run.Kind == Kind.Lines;
            ref var to = ref Unsafe.Add(ref run0, kept++);
            if (!Unsafe.AreSame(ref to, ref run)) to = run;
            to.Left = left - passed;
            if (isLines)
            {
                to.First = linesKept;
                Move(ref line0, first, linesKept, length);
                linesKept += length;
            }
            else
            {
                to.First = verticesKept;
                Move(ref vertex0, first, verticesKept, length);
                verticesKept += length;
            }
        }
        (runCount, lineCount, vertexCount) = (kept, linesKept, verticesKept);
        if (kept == 0) openKey = NoRun;
        else
        {
            ref var last = ref Unsafe.Add(ref run0, kept - 1);
            (openKey, openImage) = (KeyOf(last.Kind, last.Space, last.Depth, last.Left), last.Imaged ? images[imageCount - 1].Image : 0);
        }
    }

    /// <summary>The images of the runs <see cref="Advance"/> keeps, against where those runs land: before it, while
    /// the runs are where they were.</summary>
    private void KeepImages(float passed)
    {
        int kept = 0, run = 0, imagesKept = 0;
        for (var i = 0; i < imageCount; i++)
        {
            var (at, image) = images[i];
            for (; run < at; run++)
                if (runs[run].Left > passed) kept++;
            if (runs[at].Left > passed) images[imagesKept++] = (kept, image);
        }
        imageCount = imagesKept;
    }

    /// <summary>Moves a run's shapes down to where the kept ones end: often nowhere, and often one. Kept shapes
    /// never move up, so copied from the first on, each is read before anything lands on it. A copy here and
    /// not a call: a call in the loop would leave it more numbers to keep than registers to keep them in, and
    /// its counter would go round through memory.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Move(ref Line zero, int from, int to, int count)
    {
        if (from == to) return;
        ref var source = ref Unsafe.As<Line, byte>(ref Unsafe.Add(ref zero, from));
        ref var target = ref Unsafe.As<Line, byte>(ref Unsafe.Add(ref zero, to));
        for (var end = count * Unsafe.SizeOf<Line>(); end > 0; end -= Unsafe.SizeOf<Line>())
        {
            // Two halves and the last word: what a line is in three loads and three stores.
            var (low, high) = (Unsafe.ReadUnaligned<Vector128<byte>>(ref source), Unsafe.ReadUnaligned<Vector128<byte>>(ref Unsafe.Add(ref source, 16)));
            var last = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 32));
            Unsafe.WriteUnaligned(ref target, low);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 16), high);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 32), last);
            source = ref Unsafe.Add(ref source, Unsafe.SizeOf<Line>());
            target = ref Unsafe.Add(ref target, Unsafe.SizeOf<Line>());
        }
    }

    /// <summary>Forget everything, what was meant to last included.</summary>
    public void Clear()
    {
        runCount = lineCount = vertexCount = imageCount = 0;
        openKey = NoRun;
    }

    /// <summary>What is on the canvas in one space as it stands: what the renderer will draw of it.</summary>
    public CanvasCount Count(Space space)
    {
        int lineTotal = 0, vertexTotal = 0;
        foreach (ref readonly var run in Runs)
        {
            if (run.Space != space) continue;
            if (run.Kind == Kind.Lines) lineTotal += run.Count;
            else vertexTotal += run.Count;
        }
        return new(lineTotal, vertexTotal / 3);
    }

    public void AddLine(Space space, Depth depth, float seconds, in Line line) => NextLine(KeyOf(Kind.Lines, space, depth, seconds)) = line;

    /// <summary>Whole triangles: three vertices each.</summary>
    public void AddVertices(Space space, Depth depth, float seconds, ReadOnlySpan<Vertex> added) =>
        added.CopyTo(AddVertices(space, depth, seconds, added.Length));

    /// <summary>Room for <paramref name="count"/> more lines at the end, to be written.</summary>
    public Span<Line> AddLines(Space space, Depth depth, float seconds, int count) =>
        MemoryMarshal.CreateSpan(ref AddLines(KeyOf(Kind.Lines, space, depth, seconds), count), count);

    /// <summary>Room for <paramref name="count"/> more vertices at the end, a multiple of three, to be written.</summary>
    public Span<Vertex> AddVertices(Space space, Depth depth, float seconds, int count) =>
        MemoryMarshal.CreateSpan(ref AddVertices(KeyOf(Kind.Fills, space, depth, seconds), count), count);

    /// <summary>What a run is told apart by, in one word: its kind, space and depth, and the time it has left,
    /// none below zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong KeyOf(Kind kind, Space space, Depth depth, float seconds) =>
        (ulong)BitConverter.SingleToUInt32Bits(seconds > 0 ? seconds : 0) << 32 | (uint)depth << 16 | (uint)space << 8 | (uint)kind;

    /// <summary>One more line, joining the open run: what a pen's single line takes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Line NextLine(ulong key)
    {
        var n = lineCount;
        var array = lines;
        // A line's key is never a fill's, and only fills sample an image: no image is open where the key matches.
        if (key != openKey || (uint)n >= (uint)array.Length) (n, array) = (OpenLine(key), lines);
        else lineCount = n + 1;
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), n);
    }

    /// <summary>The line after the last, starting a run if <paramref name="key"/> is not the open one's: what
    /// drawing in turns with two pens costs a line. It calls nothing where there is room, so it saves no
    /// registers, and the caller keeps its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int OpenLine(ulong key)
    {
        int n = lineCount, r = runCount;
        var array = runs;
        if ((uint)n >= (uint)lines.Length || (uint)r >= (uint)array.Length) return GrowAndOpenLine(key);
        if (key != openKey)
        {
            ref var run = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), r);
            if (r > 0) Settle(ref Unsafe.Subtract(ref run, 1));
            Begin(ref run, key, n, false);
            // The open image is left as it was: it is only read where a fill's key matches, and this is a line's.
            (runCount, openKey) = (r + 1, key);
        }
        lineCount = n + 1;
        return n;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int GrowAndOpenLine(ulong key)
    {
        if (lineCount >= lines.Length) Grow(ref lines);
        if (runCount >= runs.Length) Grow(ref runs);
        return OpenLine(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T[] Grow<T>(ref T[] array)
    {
        Array.Resize(ref array, array.Length * 2);
        return array;
    }

    // The first of the room made, by reference: a span returned from a call would come back through memory and
    // stay there, where one made from a reference and a count the caller knows lives in registers.

    internal ref Line AddLines(ulong key, int count) => ref Add(ref lines, ref lineCount, key, 0, count);

    internal ref Vertex AddVertices(ulong key, int count, ulong image = 0) => ref Add(ref vertices, ref vertexCount, key, image, count);

    private ref T Add<T>(ref T[] array, ref int length, ulong key, ulong image, int count)
    {
        if (count == 0) return ref Unsafe.NullRef<T>();
        var first = length;
        if (first + count > array.Length) Array.Resize(ref array, Math.Max(array.Length * 2, first + count));
        if (key != openKey || image != openImage) OpenAt(key, first, image);
        length = first + count;
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), first);
    }

    private void OpenAt(ulong key, int first, ulong image)
    {
        var n = runCount;
        var array = runs;
        if ((uint)n >= (uint)array.Length) array = Grow(ref runs);
        ref var run = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), n);
        if (n > 0) Settle(ref Unsafe.Subtract(ref run, 1));
        Begin(ref run, key, first, image != 0);
        if (image != 0)
        {
            if (imageCount == images.Length) Array.Resize(ref images, imageCount * 2);
            images[imageCount++] = (n, image);
        }
        runCount = n + 1;
        (openKey, openImage) = (key, image);
    }

    /// <summary>A key is a run's first word laid out as it is - kind, space, depth, a byte spare - over its time
    /// left: so a run starts as two words written, whether it has an image in the spare byte, its first in the
    /// high half of the first word and nothing yet counted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Begin(ref Run run, ulong key, int first, bool imaged)
    {
        ref var words = ref Unsafe.As<Run, ulong>(ref run);
        words = (key & 0xFF_FFFF) | (imaged ? 1UL << 24 : 0) | (ulong)(uint)first << 32;
        Unsafe.Add(ref words, 1) = key & 0xFFFF_FFFF_0000_0000;
    }

    private void Settle()
    {
        if (runCount > 0) Settle(ref runs[runCount - 1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Settle(ref Run open) => open.Count = (open.Kind == Kind.Lines ? lineCount : vertexCount) - open.First;
}
