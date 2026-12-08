// SPDX-License-Identifier: BSD-2-Clause
using System.Numerics;
using System.Runtime.InteropServices;
using Fluxion.Rhi;
using Fluxion.ShaderCompiler;

namespace Fluxion.DebugDraw;

/// <summary>What the renderer's pipelines draw into. With a depth format, shapes tested against depth hide
/// behind what the scene drew; with reversed depth, nearer is larger. <paramref name="PixelScale"/> is screen
/// pixels to a pixel of width or of text, for screens that pack them tight; <paramref name="Alpha"/> fades
/// everything, and <paramref name="HiddenAlpha"/> what x-ray shows of what is hidden.</summary>
public sealed record RendererOptions(Format ColorFormat = Format.Rgba8Unorm, Format DepthFormat = Format.None, bool ReverseZ = false,
    float PixelScale = 1, float Alpha = 1, float HiddenAlpha = 0.3f);

/// <summary>The camera the world's shapes are seen through, and the size of the target in pixels. The clip
/// space is the device's unless given.</summary>
public readonly record struct View(Matrix4x4 ViewProjection, float Width, float Height, ClipSpace? Clip = null);

/// <summary>Where a frame's shapes go: a texture or a surface, a depth buffer to be hidden by, and a colour to
/// clear to first (none keeps what is there).</summary>
public readonly record struct Target(Texture Texture = default, Surface Surface = default, Texture Depth = default, Color4? Clear = null);

public readonly record struct RenderStats(int Lines, int Triangles, int DrawCalls);

/// <summary>Draws canvases: the world before the screen, every canvas in the order given and every shape in
/// the order it was drawn, in as few draw calls as that order allows.</summary>
public sealed class Renderer : IDisposable
{
    internal readonly record struct Batch(Kind Kind, Space Space, Depth Depth, int First, int Count, ulong Image);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Frame
    {
        public Matrix4x4 ViewProjection;
        public Vector4 Viewport, NearPlane, Style;
    }

    /// <summary>The frames shapes are drawn in: the world's, the screen's, and the world's for what x-ray shows
    /// of what is hidden.</summary>
    private const int Hidden = 2;

    private const int InitialLines = 1024, InitialVertices = 3 * 1024;
    private static readonly float[] Corners = [0, -1, 1, -1, 0, 1, 1, 1];

    private readonly Device device;
    private readonly Fluxion.Rhi.Shader lineShader, fillShader;
    private readonly Pipeline[] linePipelines, fillPipelines;
    private readonly GpuBuffer quad;
    private readonly GpuBuffer[] frames = new GpuBuffer[3];
    private readonly Texture glyphs;
    private readonly Sampler sampler, imageSampler;
    private readonly RendererOptions options;
    private GpuBuffer lineBuffer, vertexBuffer;
    private int lineCapacity = InitialLines, vertexCapacity = InitialVertices;

    private Line[] lines = new Line[InitialLines];
    private Vertex[] vertices = new Vertex[InitialVertices];
    private Batch[] batches = new Batch[16];
    private int lineCount, vertexCount, batchCount;

    public RenderStats Stats { get; private set; }
    internal ReadOnlySpan<Batch> Batches => batches.AsSpan(0, batchCount);
    internal ReadOnlySpan<Line> GatheredLines => lines.AsSpan(0, lineCount);
    internal (int Lines, int Vertices) Capacity => (lineCapacity, vertexCapacity);
    internal bool SharesPipelines => linePipelines[0] == linePipelines[1];
    private bool Depthless => options.DepthFormat == Format.None;

    public Renderer(Device device, RendererOptions? options = null)
    {
        this.options = options ??= new RendererOptions();
        this.device = device;
        var lineModule = Compile("lines.fxs");
        var fillModule = Compile("fills.fxs");
        lineShader = CreateShader(lineModule, "debug lines");
        fillShader = CreateShader(fillModule, "debug fills");

        linePipelines = CreatePipelines(new PipelineSetup
        {
            Shader = lineShader,
            Attributes =
            [
                new(0, VertexFormat.Float2),
                new(1, VertexFormat.Float3, (uint)Marshal.OffsetOf<Line>(nameof(Line.Start)), 1),
                new(2, VertexFormat.Float3, (uint)Marshal.OffsetOf<Line>(nameof(Line.End)), 1),
                new(3, VertexFormat.UByte4Norm, (uint)Marshal.OffsetOf<Line>(nameof(Line.StartColor)), 1),
                new(4, VertexFormat.UByte4Norm, (uint)Marshal.OffsetOf<Line>(nameof(Line.EndColor)), 1),
                new(5, VertexFormat.Float, (uint)Marshal.OffsetOf<Line>(nameof(Line.Width)), 1),
            ],
            Buffers = [new(2 * sizeof(float)), new((uint)Marshal.SizeOf<Line>(), VertexStep.PerInstance)],
            Topology = Topology.TriangleStrip,
            Blend = BlendState.Alpha,
            UniformBlocks = [.. lineModule.Blocks.Select(b => b.Name)],
            ColorFormats = [options.ColorFormat],
            DepthFormat = options.DepthFormat,
            Label = "debug lines",
        }, options);
        fillPipelines = CreatePipelines(new PipelineSetup
        {
            Shader = fillShader,
            Attributes =
            [
                new(0, VertexFormat.Float3, (uint)Marshal.OffsetOf<Vertex>(nameof(Vertex.Position))),
                new(1, VertexFormat.Float3, (uint)Marshal.OffsetOf<Vertex>(nameof(Vertex.Nudge))),
                new(2, VertexFormat.Float2, (uint)Marshal.OffsetOf<Vertex>(nameof(Vertex.Uv))),
                new(3, VertexFormat.UByte4Norm, (uint)Marshal.OffsetOf<Vertex>(nameof(Vertex.Color))),
            ],
            Buffers = [new((uint)Marshal.SizeOf<Vertex>())],
            Topology = Topology.Triangles,
            Blend = BlendState.Alpha,
            UniformBlocks = [.. fillModule.Blocks.Select(b => b.Name)],
            Textures = [.. fillModule.Textures.Select(t => t.Name)],
            ColorFormats = [options.ColorFormat],
            DepthFormat = options.DepthFormat,
            Label = "debug fills",
        }, options);

        quad = device.CreateBuffer<float>(BufferKind.Vertex, Corners, label: "debug quad");
        lineBuffer = device.CreateBuffer(BufferKind.Vertex, (nuint)(InitialLines * Marshal.SizeOf<Line>()), true, "debug lines");
        vertexBuffer = device.CreateBuffer(BufferKind.Vertex, (nuint)(InitialVertices * Marshal.SizeOf<Vertex>()), true, "debug fills");
        for (var i = 0; i < frames.Length; i++) frames[i] = device.CreateBuffer(BufferKind.Uniform, (nuint)Marshal.SizeOf<Frame>(), label: "debug frame");
        // White, with the coverage as alpha: fills multiply by what they sample, the font or an image.
        var white = new byte[Font.Atlas.Length * 4];
        for (var i = 0; i < Font.Atlas.Length; i++) (white[4 * i], white[4 * i + 1], white[4 * i + 2], white[4 * i + 3]) = (255, 255, 255, Font.Atlas[i]);
        glyphs = device.CreateTexture(new TextureDesc { Width = Font.AtlasWidth, Height = Font.AtlasHeight, Format = Format.Rgba8Unorm, Usage = Usage.Sampled },
            white, "debug font");
        sampler = device.CreateSampler(new SamplerDesc { MinFilter = Filter.Nearest, MagFilter = Filter.Nearest });
        imageSampler = device.CreateSampler(new SamplerDesc { MinFilter = Filter.Linear, MagFilter = Filter.Linear });
    }

    public void Dispose()
    {
        device.Destroy(imageSampler);
        device.Destroy(sampler);
        device.Destroy(glyphs);
        foreach (var frame in frames) device.Destroy(frame);
        device.Destroy(vertexBuffer);
        device.Destroy(lineBuffer);
        device.Destroy(quad);
        DestroyPipelines(fillPipelines);
        DestroyPipelines(linePipelines);
        device.Destroy(fillShader);
        device.Destroy(lineShader);
    }

    public void Draw(Canvas canvas, in Target target, in View view) => Draw([canvas], target, view);

    public void Draw(ReadOnlySpan<Canvas> canvases, in Target target, in View view)
    {
        Gather(canvases);
        var drawCalls = 0;
        Stats = new(lineCount, vertexCount / 3, 0);
        if (batchCount == 0 && target.Clear is null) return;
        Upload();

        var clip = view.Clip ?? (device.Clip == Clip.Gl ? ClipSpace.Gl : ClipSpace.D3D);
        var viewport = new Vector4(view.Width, view.Height, clip.FlipY ? -1 : 1, 0);
        var world = new Frame { ViewProjection = view.ViewProjection, Viewport = viewport, NearPlane = NearPlane(clip), Style = new(options.PixelScale, options.Alpha, 0, 0) };
        device.UpdateBuffer<Frame>(frames[(int)Space.World], 0, [world]);
        device.UpdateBuffer<Frame>(frames[(int)Space.Screen], 0, [world with { ViewProjection = Screen(view.Width, view.Height, clip) }]);
        device.UpdateBuffer<Frame>(frames[Hidden], 0, [world with { Style = world.Style with { Y = options.Alpha * options.HiddenAlpha } }]);

        device.Begin();
        var pass = new PassDesc { ColorCount = 1 };
        pass.Colors[0] = new ColorAttachment
        {
            Texture = target.Texture,
            Surface = target.Surface,
            Load = target.Clear is null ? LoadOp.Keep : LoadOp.Clear,
            ClearColor = target.Clear ?? Color4.Black,
        };
        if (!target.Depth.IsNone) pass.Depth = new DepthAttachment { Texture = target.Depth, Load = LoadOp.Keep, ClearDepth = 1 };
        device.CmdBeginPass(pass);
        device.CmdSetViewport(new Viewport(0, 0, view.Width, view.Height));

        Pipeline bound = default;
        foreach (var batch in Batches)
        {
            var depth = batch.Depth;
            // X-ray: what is hidden, faded, then what is not as if tested.
            if (depth == Depth.XRay)
            {
                Issue(batch, Hidden, Hidden, ref bound);
                depth = Depth.Tested;
                drawCalls++;
            }
            Issue(batch, (int)depth, (int)batch.Space, ref bound);
            drawCalls++;
        }
        device.CmdEndPass();
        device.Submit();
        Stats = Stats with { DrawCalls = drawCalls };
    }

    private void Issue(in Batch batch, int depth, int frame, ref Pipeline bound)
    {
        var pipeline = (batch.Kind == Kind.Lines ? linePipelines : fillPipelines)[depth];
        if (pipeline != bound)
        {
            device.CmdSetPipeline(pipeline);
            bound = pipeline;
        }
        device.CmdSetUniformBuffer(0, frames[frame]);
        if (batch.Kind == Kind.Lines)
        {
            device.CmdSetVertexBuffer(0, quad);
            device.CmdSetVertexBuffer(1, lineBuffer, (uint)(batch.First * Marshal.SizeOf<Line>()));
            device.CmdDraw(4, (uint)batch.Count);
        }
        else
        {
            device.CmdSetVertexBuffer(0, vertexBuffer);
            if (batch.Image == 0) device.CmdSetTexture(0, glyphs, sampler);
            else device.CmdSetTexture(0, new Texture(batch.Image), imageSampler);
            device.CmdDraw((uint)batch.Count, 1, (uint)batch.First);
        }
    }

    /// <summary>Pixels, origin top left, y down: Fluxion Math's screen projection.</summary>
    public static Matrix4x4 Screen(float width, float height, ClipSpace clip)
    {
        float zNear = clip.ReverseZ ? 1 : -1, zFar = clip.ReverseZ ? -1 : 1, fnr = zFar - zNear, tb = 0 - height;
        var m = new Matrix4x4 { M11 = 2 / width, M22 = 2 / tb, M41 = -(width + 0) / width, M42 = -(0 + height) / tb, M44 = 1 };
        (m.M33, m.M43) = clip.ZeroToOne ? (-1 / fnr, -zNear / fnr) : (-2 / fnr, -(zFar + zNear) / fnr);
        if (clip.FlipY) (m.M22, m.M42) = (-m.M22, -m.M42);
        return m;
    }

    /// <summary>The plane at the near end of clip space, as the coefficients whose dot product with a clip-space
    /// point is positive in front of it.</summary>
    internal static Vector4 NearPlane(ClipSpace clip) =>
        clip.ReverseZ ? new(0, 0, -1, 1) : clip.ZeroToOne ? new(0, 0, 1, 0) : new(0, 0, 1, 1);

    /// <summary>Lay every canvas's shapes out in drawing order, and cut them into batches. On the screen, or
    /// with no depth to test, every depth is drawn over everything, and runs that differ only in it join.</summary>
    private void Gather(ReadOnlySpan<Canvas> canvases)
    {
        lineCount = vertexCount = batchCount = 0;
        for (var space = Space.World; space <= Space.Screen; space++)
            foreach (var canvas in canvases)
            {
                var runs = canvas.Runs;
                for (var i = 0; i < runs.Length; i++)
                {
                    ref readonly var run = ref runs[i];
                    if (run.Space != space || run.Count == 0) continue;
                    var depth = space == Space.Screen || Depthless ? Depth.Always : run.Depth;
                    int first;
                    if (run.Kind == Kind.Lines)
                    {
                        first = lineCount;
                        Append(ref lines, ref lineCount, canvas.Lines.Slice(run.First, run.Count));
                    }
                    else
                    {
                        first = vertexCount;
                        Append(ref vertices, ref vertexCount, canvas.Vertices.Slice(run.First, run.Count));
                    }
                    var image = canvas.ImageOf(i);
                    if (batchCount > 0 && batches[batchCount - 1] is var last && last.Kind == run.Kind && last.Space == space && last.Depth == depth && last.Image == image)
                        batches[batchCount - 1] = last with { Count = last.Count + run.Count };
                    else Append(ref batches, ref batchCount, [new Batch(run.Kind, space, depth, first, run.Count, image)]);
                }
            }
    }

    private static void Append<T>(ref T[] into, ref int count, ReadOnlySpan<T> added)
    {
        if (count + added.Length > into.Length) Array.Resize(ref into, Math.Max(into.Length * 2, count + added.Length));
        added.CopyTo(into.AsSpan(count));
        count += added.Length;
    }

    private void Upload()
    {
        if (lineCount > 0)
        {
            Reserve(ref lineBuffer, ref lineCapacity, lineCount, Marshal.SizeOf<Line>(), "debug lines");
            device.UpdateBuffer<Line>(lineBuffer, 0, GatheredLines);
        }
        if (vertexCount > 0)
        {
            Reserve(ref vertexBuffer, ref vertexCapacity, vertexCount, Marshal.SizeOf<Vertex>(), "debug fills");
            device.UpdateBuffer<Vertex>(vertexBuffer, 0, vertices.AsSpan(0, vertexCount));
        }
    }

    private void Reserve(ref GpuBuffer buffer, ref int capacity, int wanted, int stride, string label)
    {
        if (wanted <= capacity) return;
        var grown = capacity;
        while (grown < wanted) grown *= 2;
        var bigger = device.CreateBuffer(BufferKind.Vertex, (nuint)(grown * stride), true, label);
        device.Destroy(buffer);
        (buffer, capacity) = (bigger, grown);
    }

    internal static CompiledShader Compile(string name)
    {
        using var stream = typeof(Renderer).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"no {name} in the assembly");
        using var reader = new StreamReader(stream);
        var compiled = ShaderCompiler.ShaderCompiler.Compile(reader.ReadToEnd());
        return compiled.Ok ? compiled : throw new ShaderException(compiled.Status, $"{name}:\n{compiled.Log}");
    }

    private Fluxion.Rhi.Shader CreateShader(CompiledShader module, string label)
    {
        ShaderOutput glsl = module[ShaderTarget.Glsl330], es = module[ShaderTarget.GlslEs300], hlsl = module[ShaderTarget.Hlsl50], spirv = module[ShaderTarget.SpirvVulkan];
        return device.CreateShader(new ShaderSources
        {
            GlslVertex = glsl.VertexText,
            GlslFragment = glsl.FragmentText,
            GlslEsVertex = es.VertexText,
            GlslEsFragment = es.FragmentText,
            HlslVertex = hlsl.VertexText,
            HlslFragment = hlsl.FragmentText,
            SpirvVertex = spirv.VertexWords,
            SpirvFragment = spirv.FragmentWords,
            Label = label,
        });
    }

    /// <summary>By <see cref="Depth"/>: tested, always, and the hidden half of x-ray, which draws only behind
    /// what is there. One pipeline for all three without a depth buffer.</summary>
    private Pipeline[] CreatePipelines(PipelineSetup setup, RendererOptions options)
    {
        var drawnOver = device.CreatePipeline(setup);
        if (options.DepthFormat == Format.None) return [drawnOver, drawnOver, drawnOver];
        Pipeline Compared(Compare compare) => device.CreatePipeline(new PipelineSetup
        {
            Shader = setup.Shader,
            Attributes = setup.Attributes,
            Buffers = setup.Buffers,
            Topology = setup.Topology,
            Blend = setup.Blend,
            Depth = new DepthState(true, false, compare),
            UniformBlocks = setup.UniformBlocks,
            Textures = setup.Textures,
            ColorFormats = setup.ColorFormats,
            DepthFormat = setup.DepthFormat,
            Label = setup.Label,
        });
        return options.ReverseZ
            ? [Compared(Compare.GreaterEqual), drawnOver, Compared(Compare.Less)]
            : [Compared(Compare.LessEqual), drawnOver, Compared(Compare.Greater)];
    }

    private void DestroyPipelines(Pipeline[] pipelines)
    {
        foreach (var pipeline in pipelines.Distinct()) device.Destroy(pipeline);
    }
}
