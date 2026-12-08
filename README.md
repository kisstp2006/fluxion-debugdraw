# Fluxion Debug Draw

Lines, shapes and text for seeing what a program is doing, drawn from anywhere in it, in 2D and in 3D. Part of [Fluxion](https://github.com/kisstp2006/fluxion-engine), in C# for .NET 10: the editor and the engine draw with it directly, so it has no native core under it. It needs no JIT: it is tested compiled ahead of time with NativeAOT, as the engine ships, with no trimming or AOT warnings.

| | What it is |
| --- | --- |
| `Fluxion.DebugDraw` | The canvas and the pen, with no GPU: `Canvas`, `Pen`, `Style`, `Color`, `Font`, `Overlay`. |
| `Fluxion.DebugDraw.Rhi` | The renderer: canvases in, pixels out, through [Fluxion RHI](https://github.com/kisstp2006/fluxion-rhi)'s C# layer, its shaders compiled by [Fluxion Shader](https://github.com/kisstp2006/fluxion-shader)'s. |

```csharp
var canvas = new Canvas();
using var renderer = new Renderer(device, new RendererOptions(DepthFormat: Format.Depth32Float));
var overlay = new Overlay();

while (running)
{
    var pen = canvas.Pen();
    pen.Box(min, max, Color.Yellow);
    pen.Arrow(position, position + velocity, Color.Cyan);
    pen.With(anchor: Anchor.Bottom).Text(head, "player", Color.White);
    pen.With(width: 3, seconds: 2).Cross(hit, 0.5f, Color.Red);
    pen.With(depth: Depth.XRay).Capsule(feet, head, 0.4f, Color.Green);
    overlay.Print(ScreenCorner.TopLeft, 0, Color.White, $"{count} bodies");

    overlay.Draw(pen, 1280, 720);
    renderer.Draw(canvas, new Target(Surface: surface, Depth: depth), new View(viewProjection, 1280, 720));
    canvas.Advance(delta);
}
```

Six decisions run through it:

**Recording is not drawing.** A canvas is vertices in arrays and knows no GPU. A program with a renderer of its own reads `canvas.Lines`, `canvas.Vertices` and `canvas.Runs` - and `canvas.ImageOf(run)` for the texture a run of fills samples - and never references `Fluxion.DebugDraw.Rhi`.

**Drawing does not fail.** A line returns nothing to check. Debug drawing happens in the middle of other code (a physics step, a path search), and nothing it does there should be an error to thread out.

**A pen is a value.** Its style, its space and its transform are fields, and `With`, `Screen` and `Within` hand back a changed copy. Nothing is set on a shared object and forgotten, so a system that draws thick red lines cannot leave the next one drawing thick red lines too.

**A line is as wide as it was asked to be, on every backend.** OpenGL's core profile, Direct3D 11 and WebGL draw one-pixel lines and nothing wider. So each segment is one instanced quad, widened across the screen in the vertex shader and faded over its last pixel in the fragment shader: the width is in pixels at any distance, the edge is smooth without multisampling, the ends are round, and a point is a segment that goes nowhere. A segment that runs behind the camera is cut at the near plane on the GPU before it is measured.

**Text needs no font file.** The font is in the source as pictures of its glyphs, laid out into a ten-kilobyte texture. Labels stay the same size in pixels however far away they are, are put on whole pixels so they stay sharp, and have a shadow so they can be read over anything.

**Order is kept.** Shapes are drawn in the order they were drawn in, lines and triangles alike, with the world first and the screen over it. Shapes of one kind in a row are one draw call.

## Space, depth and time

```csharp
var pen = canvas.Pen();                          // the world, through the camera
var hud = pen.Screen();                          // pixels from the top left, over the world
var body = pen.Within2D(position, angle);        // a body's own frame
var always = pen.With(depth: Depth.Always);      // over the scene
var xray = pen.With(depth: Depth.XRay);          // over the scene, faded where it is hidden
var lasting = pen.With(seconds: 2);              // for two seconds
```

- **Two spaces.** The world goes through the view-projection the renderer is given, a 2D camera's or a 3D camera's. The screen is pixels from the top left, y down, always drawn after the world.
- **2D is 3D at z = 0.** The functions ending in `2D` take `Vector2`s. Angles turn x towards y, which is clockwise on a screen whose y points down.
- **Depth.** A tested shape hides behind what the scene drew in front of it, when the renderer was made with the scene's depth format and is given its depth texture. An x-ray shape is drawn twice: first only where something is in front of it, at `HiddenAlpha` (0.3 unless set), then as if tested. Nothing writes depth, so debug shapes never hide each other. With no depth buffer, every depth draws over everything, in one batch.
- **Time.** `Seconds` is how long a shape stays. `canvas.Advance(delta)` forgets what has had its time, so zero is until the next advance (one frame) and infinity is until `canvas.Clear()`.
- **Counting.** `canvas.Count(Space.World)` is how many lines and triangles are on a canvas in one space now; `renderer.Stats` is what the last `Draw` drew.

## What a pen draws

| | 3D | 2D |
| --- | --- | --- |
| Lines | `Line`, `LineGradient`, `Polyline`, `Polygon`, `Arrow` | `Line2D`, `Polyline2D`, `Polygon2D`, `Arrow2D` |
| Marks | `Point`, `Cross` | `Point2D`, `Cross2D` |
| Curves | `Circle`, `Arc`, `Sphere` | `Circle2D`, `Arc2D` |
| Volumes | `Box`, `BoxCorners`, `OrientedBox`, `Frustum`, `Cone`, `Cylinder`, `Capsule` | `Rect2D`, `Capsule2D` |
| Frames | `Axes`, `Grid` | `Axes2D`, `Grid2D` |
| Filled | `SolidTriangle`, `SolidQuad`, `SolidBox`, `SolidSphere`, `SolidCylinder`, `SolidCone` | `SolidRect2D`, `SolidCircle2D`, `SolidSector2D`, `SolidPolygon2D` |
| Images | `Image` | `Image2D` |
| Text | `Text`, `Print`, `Table` | `Text2D`, `Print2D`, `Table2D` |

The style is `Width` in pixels, `Depth`, `Seconds`, `Segments` in a whole circle, `TextScale`, the text's `Anchor` (which of its nine points goes where it is drawn) and `TextShadow`. `Print` takes an interpolated string and formats it on the stack. `Table` lines up tab-separated cells in columns. An `Overlay` collects lines of text from anywhere in a frame and stacks them in the corners of the screen, by group.

The renderer's options take the colour and depth formats, whether depth is reversed, `PixelScale` (screen pixels to a pixel of width or of text, for screens that pack them tight), `Alpha` (everything faded) and `HiddenAlpha`.

## Beyond the Zig library

This replaced a Zig library, and gives its vertices to the bit: every pen function, the colours, the font atlas and the trigonometry. The tests replay a trace that the Zig library wrote (`Data/UnitTests/DebugDraw/zig_trace.bin`). On top of that it has:

- x-ray depth, and `PixelScale`, `Alpha` and `HiddenAlpha` in the renderer;
- `BoxCorners`, `SolidSphere`, `SolidCylinder` (a radius at each end, closed), `SolidCone` and `SolidSector2D`;
- images: `Image` and `Image2D` draw any texture of the device's, tinted, through the same shader as the fills, whose font is white with its coverage as alpha;
- `Table` and `Overlay`;
- with no depth buffer, runs that differ only in depth are one batch.

## Speed

Against the Zig library, on Windows on an 8-thread laptop (Ryzen 7 3750H, Zen+, AVX2), each case run in turn with the Zig one, at high priority, pinned to one core, seven times (`zig build bench`, the same cases from the same seed). Times are medians in microseconds; the ratio is Zig's over C#'s, over the medians and over the fastest runs. Zig compiles for the CPU it runs on.

**Ahead of time**, as the engine ships: NativeAOT, for `x86-64-v3` (AVX2).

| Case | Zig | C# | Zig / C# (median) | Zig / C# (fastest) |
| --- | --- | --- | --- | --- |
| 10 000 lines in the world | 40.3 | 38.2 | 1.06 | 1.18 |
| 10 000 lines on the screen, 2D | 58.7 | 39.2 | 1.50 | 0.97 |
| 10 000 lines in a body's frame | 49.6 | 49.1 | 1.01 | 0.99 |
| 1 000 boxes | 70.0 | 54.9 | 1.27 | 1.26 |
| 1 000 spheres | 605.2 | 539.3 | 1.12 | 1.45 |
| 1 000 solid boxes | 241.7 | 111.6 | 2.17 | 2.11 |
| 1 000 labels | 913.5 | 675.9 | 1.35 | 1.27 |
| A mixed frame | 386.7 | 128.9 | 3.00 | 2.94 |
| 10 000 lines advanced, half kept | 84.3 | 93.7 | 0.90 | 1.02 |

**On the JIT**, with tiered compilation off, so that every method is fully optimised from the start (pinned to one core, the tiering thread starves and the first tier is what gets measured):

| Case | Zig | C# | Zig / C# (median) | Zig / C# (fastest) |
| --- | --- | --- | --- | --- |
| 10 000 lines in the world | 65.0 | 38.1 | 1.70 | 1.16 |
| 10 000 lines on the screen, 2D | 48.3 | 43.5 | 1.11 | 1.06 |
| 10 000 lines in a body's frame | 49.8 | 44.3 | 1.12 | 0.95 |
| 1 000 boxes | 70.0 | 53.3 | 1.32 | 1.31 |
| 1 000 spheres | 613.7 | 509.8 | 1.20 | 1.43 |
| 1 000 solid boxes | 239.4 | 102.8 | 2.33 | 2.31 |
| 1 000 labels | 679.2 | 521.0 | 1.30 | 1.31 |
| A mixed frame | 373.9 | 128.8 | 2.90 | 3.08 |
| 10 000 lines advanced, half kept | 86.2 | 85.9 | 1.00 | 0.99 |

Shapes are faster, by a tenth to three times. Both benches read their points and colours unchecked, as Zig's ReleaseFast does, so that what is timed is the library. Single lines and advancing are level with Zig or ahead of it, and their times move by a tenth from run to run on this machine, Zig's jumping between two levels (36 and 44 µs for the 2D lines): timed on their own, seven times each, ahead of time, they came to 1.18 and 1.16 in the world, 1.16 and 1.12 in 2D, 1.03 and 0.98 in a body's frame and 1.04 and 1.03 advancing, median and fastest. In a body's frame both transform each point the same way, twelve operations to the bit, and what is left is level. Stores alone of ten thousand lines take 30 to 40 µs here, so the lines themselves are written at close to the speed of memory.

What it takes to be this fast ahead of time, where nothing is known at run time that was not known when compiling:

- **No static that needs a constructor in a hot path.** Under NativeAOT each read of one is checked first, where the JIT folds it into a constant. The named colours and the font's solid patch are properties of constants, and a glyph's place in the atlas is worked out rather than looked up.
- **A pen stays in registers.** Its transform is four columns by value, never read through a reference, so nothing takes its address; `With`, `Screen` and `Within` are inlined, so a pen made in a loop's preamble is not returned through memory.
- **Room on the canvas comes back as a reference.** A span returned from a call comes back through memory and stays there. One made from a reference and a count the pen knows lives in registers, and its bounds checks fold away.
- **A line is two stores and a word.** Field by field a line is seven stores; with SSE4.1 its start and the end's x go out as one, the rest of the end and both colours as another, and its width last. A single colour is one broadcast. Without SSE4.1 it is written field by field.
- **No call where a loop needs its registers.** Starting a run is a call that calls nothing where there is room, so it saves no registers and the caller keeps its own. Advancing moves shapes with a copy of its own, not a `memmove`: with a call in it the loop had more numbers to keep than a call leaves registers for, and its counter went round through the stack every turn - eight cycles for each run it looked at.
- **A run is two words.** Kind, space, depth and where it starts in one, how many and how long it has left in the other; the few runs with an image of their own keep it aside, found with `ImageOf`. Drawing in turns with two pens writes a run a line, so its size is half of what a line costs.
- **An instruction set.** Without `IlcInstructionSet`, NativeAOT compiles for the first x64. Lines in 2D and in a body's frame are then a third slower, for the shuffles that SSE4.1 and AVX do in one instruction. A program that ships with this library should set `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`, or the lowest CPU it supports.

## Build and test

```bash
zig build test       # the tests, then the Zig library's trace replayed to the bit
zig build test-aot   # the same, compiled ahead of time (NativeAOT)
zig build bench [-- --out debugdraw.json]
```

Ahead of time on Windows, NativeAOT links with Visual Studio's linker and finds it through `vswhere.exe`, which has to be on the path (`C:\Program Files (x86)\Microsoft Visual Studio\Installer`); on Linux, with clang.

Zig fetches Fluxion RHI and Fluxion Shader at the commits `build.zig.zon` pins, builds their shared libraries and hands their paths to `dotnet`. Without Zig, `dotnet run --project UnitTests/RendererCoreTest/DebugDraw/Fluxion.DebugDraw.Tests -c Release -- Data/UnitTests/DebugDraw/zig_trace.bin` takes `fluxion-rhi` and `fluxion-shader` checkouts beside this one, with their libraries built (`zig build native` in each).

The tests check the canvas and every pen function for what they store: counts, positions, runs, and what time does to them. The renderer is checked on the `none` backend for its batches and buffers, and then on Direct3D 11's software rasteriser for pixels: a one-pixel line lights one row, a nine-pixel line is nine pixels wide with round ends, a point is a disc, text lands on the whole pixel it was put near, a line from behind the camera is cut rather than turned inside out, a tested line hides behind a depth buffer that an untested one draws over and that an x-ray one shows through at a third, a pixel scale of three makes a one-pixel line three wide, and an image lands where it was put, tinted. Where there is no Direct3D 11, the pictures are skipped.

| Folder | What is in it |
| --- | --- |
| `Code/RendererCore/DebugDraw/` | The two libraries. |
| `Data/Base/Shaders/DebugDraw/` | The line and the fill shader, in Fluxion Shader's language, built into the renderer. |
| `Data/UnitTests/DebugDraw/` | The Zig library's trace. |
| `UnitTests/RendererCoreTest/DebugDraw/` | The tests. |
| `Tools/Bench/` | The bench. |

## What is not here

- **Depth bias.** A tested line lying exactly on a surface fights it for the pixels.
- **Letters beyond ASCII.** Anything else is a hollow box, one cell wide.
- **Mitred joins.** A polyline's segments meet in overlapping round ends, so a translucent one is darker where two meet.
- **Smooth edges on filled shapes.** Lines are antialiased; triangles are not.
- **Threads.** A canvas is drawn on from one thread. Two threads draw on two canvases, and the renderer takes a list of them.

## Licence

BSD-2-Clause.
