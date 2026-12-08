// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

/// <summary>Shapes of one kind in one space, one after another. <see cref="Image"/> is the texture fills
/// sample, as the renderer's handle has it; nothing is the font.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct Run(Kind Kind, Space Space, Depth Depth, int First, int Count, float Left, ulong Image = 0);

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
    private int lineCount, vertexCount, runCount;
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

    /// <summary>A pen on this canvas, drawing in the world in the default style.</summary>
    public Pen Pen() => new(this);

    /// <summary>Let <paramref name="seconds"/> pass. What had no more time than that left is forgotten, and
    /// the rest keep their order.</summary>
    public void Advance(float seconds)
    {
        Settle();
        var passed = seconds > 0 ? seconds : 0;
        ref var run0 = ref MemoryMarshal.GetArrayDataReference(runs);
        ref var line0 = ref MemoryMarshal.GetArrayDataReference(lines);
        // A vertex is as big as a line, so one move serves both: the vertices are moved as if they were lines.
        ref var vertex0 = ref Unsafe.As<Vertex, Line>(ref MemoryMarshal.GetArrayDataReference(vertices));
        int kept = 0, linesKept = 0, verticesKept = 0;
        for (var i = 0; i < runCount; i++)
        {
            ref var run = ref Unsafe.Add(ref run0, i);
            if (run.Left <= passed) continue;
            // Moved down first and changed where it lands: no run is copied out and back.
            ref var to = ref Unsafe.Add(ref run0, kept++);
            if (kept <= i) to = run;
            to.Left -= passed;
            var isLines = to.Kind == Kind.Lines;
            var at = isLines ? linesKept : verticesKept;
            Move(ref isLines ? ref line0 : ref vertex0, to.First, at, to.Count);
            to.First = at;
            if (isLines) linesKept += to.Count;
            else verticesKept += to.Count;
        }
        (runCount, lineCount, vertexCount) = (kept, linesKept, verticesKept);
        if (kept == 0) openKey = NoRun;
        else
        {
            ref var last = ref Unsafe.Add(ref run0, kept - 1);
            (openKey, openImage) = (KeyOf(last.Kind, last.Space, last.Depth, last.Left), last.Image);
        }
    }

    /// <summary>Moves a run's shapes down to where the kept ones end: often nowhere, and often one. Kept shapes
    /// never move up, so what is moved has been read already or is being.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Move(ref Line zero, int from, int to, int count)
    {
        if (from == to) return;
        if (count == 1) Unsafe.Add(ref zero, to) = Unsafe.Add(ref zero, from);
        else MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref zero, from), count).CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref zero, to), count));
    }

    /// <summary>Forget everything, what was meant to last included.</summary>
    public void Clear()
    {
        runCount = lineCount = vertexCount = 0;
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
        if (key != openKey || (uint)n >= (uint)array.Length) return ref AddLines(key, 1);
        lineCount = n + 1;
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), n);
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
        if (key != openKey || image != openImage) Open(key, image, first);
        length = first + count;
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), first);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Open(ulong key, ulong image, int first)
    {
        var n = runCount;
        if (n == runs.Length) Array.Resize(ref runs, n * 2);
        ref var run = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(runs), n);
        if (n > 0) Settle(ref Unsafe.Subtract(ref run, 1));
        // A key is a run's first word laid out as it is - kind, space, depth, a byte spare - over its time left: so
        // the run is three words written, its first in the high half of the first and nothing yet counted.
        ref var words = ref Unsafe.As<Run, ulong>(ref run);
        words = (key & 0xFF_FFFF) | (ulong)(uint)first << 32;
        Unsafe.Add(ref words, 1) = key & 0xFFFF_FFFF_0000_0000;
        Unsafe.Add(ref words, 2) = image;
        runCount = n + 1;
        (openKey, openImage) = (key, image);
    }

    private void Settle()
    {
        if (runCount > 0) Settle(ref runs[runCount - 1]);
    }

    private void Settle(ref Run open) => open.Count = (open.Kind == Kind.Lines ? lineCount : vertexCount) - open.First;
}
