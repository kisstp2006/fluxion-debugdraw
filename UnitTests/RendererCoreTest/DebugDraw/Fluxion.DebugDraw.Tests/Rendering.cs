// SPDX-License-Identifier: BSD-2-Clause
// The renderer on a device that draws nothing, then on Direct3D 11's software rasteriser where there is one.
using System.Numerics;
using System.Runtime.InteropServices;
using Fluxion.DebugDraw;
using Fluxion.Rhi;
using Fluxion.ShaderCompiler;
using static Checks;
using Color = Fluxion.DebugDraw.Color;

static class Rendering
{
    static readonly View ScreenView = new(Matrix4x4.Identity, 64, 64);

    static Texture TargetOf(Device device, uint side) =>
        device.CreateTexture(new TextureDesc { Width = side, Height = side, Format = Format.Rgba8Unorm, Usage = Usage.Sampled | Usage.RenderTarget });

    static Texture DepthOf(Device device, uint side) =>
        device.CreateTexture(new TextureDesc { Width = side, Height = side, Format = Format.Depth32Float, Usage = Usage.RenderTarget });

    public static void Run()
    {
        Shaders();
        Nothing();
        Order();
        Counted();
        Growing();
        DepthPipelines();
        NearPlanes();
        Pictures();
    }

    static void Shaders()
    {
        var lines = Renderer.Compile("lines.fxs");
        var fills = Renderer.Compile("fills.fxs");
        string[] lineNames = ["corner", "start_point", "end_point", "start_color", "end_color", "thickness"];
        for (var i = 0; i < lineNames.Length; i++) Check(lines.Attributes[i].Name == lineNames[i] && lines.Attributes[i].Location == i, $"line attribute {i}");
        string[] fillNames = ["place", "nudge", "texel", "tint"];
        for (var i = 0; i < fillNames.Length; i++) Check(fills.Attributes[i].Name == fillNames[i] && fills.Attributes[i].Location == i, $"fill attribute {i}");
        foreach (var module in (CompiledShader[])[lines, fills])
        {
            var frame = module.Blocks.Single(b => b.Name == "Frame");
            Check(frame.Size == Marshal.SizeOf<Renderer.Frame>() && frame.Fields.Single(f => f.Name == "viewport").Offset == 64
                && frame.Fields.Single(f => f.Name == "near_plane").Offset == 80 && frame.Fields.Single(f => f.Name == "style").Offset == 96, "the frame block");
        }
    }

    static void Nothing()
    {
        using var device = Device.Open(Backend.None);
        using var renderer = new Renderer(device);
        renderer.Draw(new Canvas(), new Target(TargetOf(device, 64)), ScreenView);
        Check(renderer.Stats.DrawCalls == 0, "nothing to draw is no pass at all");
    }

    static void Order()
    {
        using var device = Device.Open(Backend.None);
        using var renderer = new Renderer(device);
        Canvas first = new(), second = new();
        var pen = first.Pen();
        pen.Screen().Text2D(new(4, 4), "hud", Color.White);
        pen.Line(Vector3.Zero, Vector3.UnitX, Color.Red);
        pen.Line(Vector3.Zero, Vector3.UnitY, Color.Green);
        pen.SolidTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.Blue);
        second.Pen().Line(Vector3.Zero, Vector3.UnitZ, Color.Blue);
        second.Pen().Screen().Line2D(Vector2.Zero, new(8, 8), Color.White);
        renderer.Draw([first, second], new Target(TargetOf(device, 64)), ScreenView);

        var b = renderer.Batches;
        Check(b.Length == 5 && b[0].Kind == Kind.Lines && b[0].Count == 2 && b[1].Kind == Kind.Fills && b[2].Kind == Kind.Lines && b[2].First == 2
            && b[3].Space == Space.Screen && b[3].Kind == Kind.Fills && b[4].Space == Space.Screen, "the world before the screen, each in order");
        Check(renderer.Stats.DrawCalls == 5 && renderer.Stats.Lines == 4 && renderer.GatheredLines[2].End == Vector3.UnitZ, "drawn as gathered");
    }

    static void Counted()
    {
        using var device = Device.Open(Backend.None);
        using var renderer = new Renderer(device);
        var canvas = new Canvas();
        var pen = canvas.Pen();
        pen.Sphere(Vector3.Zero, 1, Color.Green);
        pen.With(seconds: 3).SolidBox(Vector3.Zero, Vector3.One, Color.Red);
        pen.Text(Vector3.Zero, "label", Color.White);
        pen.Screen().Print2D(new(4, 4), Color.White, $"{canvas.Count(Space.World).Lines} lines");
        pen.Screen().Circle2D(new(30, 30), 10, Color.White);
        CanvasCount world = canvas.Count(Space.World), screen = canvas.Count(Space.Screen);
        renderer.Draw(canvas, new Target(TargetOf(device, 64)), ScreenView);
        Check(world.Lines + screen.Lines == renderer.Stats.Lines && world.Triangles + screen.Triangles == renderer.Stats.Triangles
            && world.Lines > 0 && world.Triangles > 0 && screen.Lines > 0 && screen.Triangles > 0, "what a canvas counts is what is drawn");
    }

    static void Growing()
    {
        using var device = Device.Open(Backend.None);
        using var renderer = new Renderer(device);
        var canvas = new Canvas();
        var (lines, vertices) = renderer.Capacity;
        var pen = canvas.Pen();
        for (var i = 0; i <= lines; i++) pen.Line(Vector3.Zero, new(i, 1, 0), Color.White);
        for (var i = 0; i <= vertices / 3; i++) pen.SolidTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        renderer.Draw(canvas, new Target(TargetOf(device, 64)), ScreenView);
        Check(renderer.Capacity.Lines > lines && renderer.Capacity.Vertices > vertices && renderer.Stats.Lines == lines + 1, "the buffers grow");
    }

    static void DepthPipelines()
    {
        using var device = Device.Open(Backend.None);
        using var renderer = new Renderer(device, new RendererOptions(DepthFormat: Format.Depth32Float));
        Check(!renderer.SharesPipelines, "tested and untested pipelines differ");
        var canvas = new Canvas();
        canvas.Pen().Line(Vector3.Zero, Vector3.UnitX, Color.White);
        canvas.Pen().With(depth: Depth.Always).Line(Vector3.Zero, Vector3.UnitY, Color.White);
        canvas.Pen().With(depth: Depth.XRay).Line(Vector3.Zero, Vector3.UnitZ, Color.White);
        renderer.Draw(canvas, new Target(TargetOf(device, 64), Depth: DepthOf(device, 64)), ScreenView);
        Check(renderer.Stats.DrawCalls == 4, "x-ray draws twice: what is hidden, then what is not");

        using var depthless = new Renderer(device);
        canvas.Pen().With(depth: Depth.XRay).Line(Vector3.Zero, Vector3.UnitZ, Color.White);
        depthless.Draw(canvas, new Target(TargetOf(device, 64)), ScreenView);
        Check(depthless.Stats.DrawCalls == 1, "without depth, once and plainly");

        canvas.Clear();
        ulong one = TargetOf(device, 4).Bits, other = TargetOf(device, 4).Bits;
        canvas.Pen().Screen().Image2D(Vector2.Zero, Vector2.One, one, Color.White);
        canvas.Pen().Screen().Image2D(Vector2.One, Vector2.One, one, Color.White);
        canvas.Pen().Screen().Image2D(Vector2.Zero, Vector2.One, other, Color.White);
        canvas.Pen().Screen().Text2D(Vector2.Zero, "x", Color.White);
        depthless.Draw(canvas, new Target(TargetOf(device, 64)), ScreenView);
        var b = depthless.Batches;
        Check(b.Length == 3 && b[0].Image == one && b[0].Count == 12 && b[1].Image == other && b[2].Image == 0, "one draw an image, the font another");
    }

    static void NearPlanes()
    {
        Vector4 front = new(0, 0, -5, 1), back = new(0, 0, 5, 1);
        foreach (var (zeroToOne, reverse) in (ReadOnlySpan<(bool, bool)>)[(false, false), (true, false), (true, true), (false, true)])
        {
            float n = 0.5f, f = 50, zn = reverse ? f : n, zf = reverse ? n : f, s = 1 / MathF.Tan(0.5f);
            var p = new Matrix4x4 { M11 = s, M22 = s, M34 = -1 };
            (p.M33, p.M43) = zeroToOne ? (zf / (zn - zf), zf * zn / (zn - zf)) : ((zf + zn) / (zn - zf), 2 * zf * zn / (zn - zf));
            var plane = Renderer.NearPlane(new ClipSpace(zeroToOne, ReverseZ: reverse));
            Check(Vector4.Dot(Vector4.Transform(front, p), plane) > 0 && Vector4.Dot(Vector4.Transform(back, p), plane) < 0, "the near plane is in front");
        }
    }

    // ---- On a real GPU

    sealed class Picture : IDisposable
    {
        public readonly Device Device;
        public readonly Renderer Renderer;
        public readonly Canvas Canvas = new();
        public readonly Texture Target;
        public readonly uint Size;

        public Picture(Device device, uint size, RendererOptions? options = null)
        {
            (Device, Size) = (device, size);
            Renderer = new Renderer(device, options);
            Target = TargetOf(device, size);
        }

        public View Flat => new(Renderer.Screen(Size, Size, ClipSpace.D3D), Size, Size);

        public byte[] Render(in View view, Texture depth = default)
        {
            Renderer.Draw(Canvas, new Target(Target, Depth: depth, Clear: Color4.Black), view);
            var pixels = new byte[Size * Size * 4];
            Device.ReadTexture(Target, pixels);
            Canvas.Clear();
            return pixels;
        }

        public byte Red(byte[] pixels, int x, int y) => pixels[(y * Size + x) * 4];

        public void Dispose() => Renderer.Dispose();
    }

    static void Pictures()
    {
        Device device;
        try { device = Device.Open(new DeviceDesc { Backend = Backend.D3D11, Software = true }); }
        catch (RhiException)
        {
            Console.WriteLine("no Direct3D 11: the pictures not drawn");
            return;
        }
        using (device)
        {
            using (var p = new Picture(device, 64))
            {
                p.Canvas.Pen().Line2D(new(8, 32.5f), new(56, 32.5f), Color.White);
                var px = p.Render(p.Flat);
                Check(p.Red(px, 32, 32) > 240 && p.Red(px, 32, 30) < 10 && p.Red(px, 32, 34) < 10 && p.Red(px, 3, 32) < 10 && p.Red(px, 61, 32) < 10,
                    "a one-pixel line lights its row alone");

                p.Canvas.Pen().With(width: 9).Line2D(new(20, 32), new(44, 32), Color.White);
                px = p.Render(p.Flat);
                Check(p.Red(px, 32, 29) > 240 && p.Red(px, 32, 35) > 240 && p.Red(px, 32, 38) < 10 && p.Red(px, 16, 32) > 240 && p.Red(px, 16, 28) < 60,
                    "a wide line, with round ends");

                p.Canvas.Pen().With(width: 3).Line(new(0, -1, 5), new(0, -1, -10), Color.White);
                px = p.Render(new View(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 0.1f, 100), 64, 64));
                Check(p.Red(px, 32, 36) > 200 && p.Red(px, 32, 60) > 200 && p.Red(px, 32, 20) < 10 && p.Red(px, 10, 50) < 10,
                    "a line from behind the camera is cut at the near plane");
            }
            using (var p = new Picture(device, 32))
            {
                p.Canvas.Pen().Point2D(new(16, 16), 10, Color.White);
                var px = p.Render(p.Flat);
                Check(p.Red(px, 16, 16) > 240 && p.Red(px, 18, 18) > 200 && p.Red(px, 20, 20) < 60 && p.Red(px, 23, 16) < 10, "a point is a disc");

                p.Canvas.Pen().With(textShadow: false).Screen().Text2D(new(10.3f, 10.4f), "|", Color.White);
                px = p.Render(p.Flat);
                for (var y = 10; y < 17; y++) Check(p.Red(px, 12, y) == 255, "text on whole pixels");
                Check(p.Red(px, 11, 13) == 0 && p.Red(px, 13, 13) == 0 && p.Red(px, 12, 9) == 0, "and nowhere else");
            }
            using (var p = new Picture(device, 32, new RendererOptions(DepthFormat: Format.Depth32Float)))
            {
                var depth = DepthOf(device, 32);
                void ClearDepth(float to)
                {
                    device.Begin();
                    var pass = PassDesc.To(p.Target);
                    pass.Depth = new DepthAttachment { Texture = depth, Load = LoadOp.Clear, ClearDepth = to };
                    device.CmdBeginPass(pass);
                    device.CmdEndPass();
                    device.Submit();
                }
                ClearDepth(0.25f);
                var pen = p.Canvas.Pen().With(width: 3);
                pen.Line2D(new(4, 8), new(28, 8), Color.White);
                pen.With(depth: Depth.Always).Line2D(new(4, 24), new(28, 24), Color.White);
                pen.With(depth: Depth.XRay).Line2D(new(4, 16), new(28, 16), Color.White);
                var px = p.Render(p.Flat, depth);
                Check(p.Red(px, 16, 8) < 10 && p.Red(px, 16, 24) > 240, "tested hides behind the scene, always does not");
                Check(p.Red(px, 16, 16) is > 60 and < 95, $"x-ray shows what is hidden at less than a third: {p.Red(px, 16, 16)}");

                ClearDepth(1);
                pen.With(depth: Depth.XRay).Line2D(new(4, 16), new(28, 16), Color.White);
                px = p.Render(p.Flat, depth);
                Check(p.Red(px, 16, 16) > 240, "and what is not, whole");
            }
            using (var p = new Picture(device, 32, new RendererOptions(PixelScale: 3, Alpha: 0.5f)))
            {
                p.Canvas.Pen().Line2D(new(4, 16.5f), new(28, 16.5f), Color.White);
                var px = p.Render(p.Flat);
                Check(p.Red(px, 16, 15) is > 120 and < 135 && p.Red(px, 16, 17) is > 120 and < 135 && p.Red(px, 16, 13) < 10 && p.Red(px, 16, 19) < 10,
                    "a pixel three wide, at half strength");
            }
            using (var p = new Picture(device, 32))
            {
                var image = device.CreateTexture(new TextureDesc { Width = 1, Height = 1, Format = Format.Rgba8Unorm, Usage = Usage.Sampled }, [40, 200, 90, 255]);
                p.Canvas.Pen().Screen().Image2D(new(8, 8), new(16, 16), image.Bits, Color.White);
                p.Canvas.Pen().Screen().Image2D(new(0, 0), new(4, 4), image.Bits, new Color(255, 0, 255));
                var px = p.Render(p.Flat);
                int At(int x, int y, int channel) => px[(y * 32 + x) * 4 + channel];
                Check(At(16, 16, 0) == 40 && At(16, 16, 1) == 200 && At(16, 16, 2) == 90 && At(4, 16, 1) == 0, "an image where it was put");
                Check(At(2, 2, 0) == 40 && At(2, 2, 1) == 0 && At(2, 2, 2) == 90, "tinted");
                device.Destroy(image);
            }
        }
    }
}
