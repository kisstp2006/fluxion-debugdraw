// SPDX-License-Identifier: CC0-1.0

//! Drawing on a canvas, timed: how many lines, shapes and letters a frame can
//! put down before the renderer sees them.
//!
//!   zig build bench                            timings, printed
//!   zig build bench -- --out debugdraw.json    and written as fluxion-bench-v1
//!   zig build bench -- --only text --quick     some of them, five rounds
//!
//! Every case starts from an emptied canvas that keeps its memory, as a frame
//! after the first does, so what is timed is the pen and the copying, not the
//! allocator. Positions come from a fixed seed, so every run draws the same.

const std = @import("std");
const builtin = @import("builtin");
const debugdraw = @import("fluxion_debugdraw");
const math = @import("fluxion_math");

const Allocator = std.mem.Allocator;
const Io = std.Io;
const Canvas = debugdraw.Canvas;
const Vec2 = math.Vec2;
const Vec3 = math.Vec3;

const lib_name = "debugdraw";

pub fn main(init: std.process.Init) !void {
    const gpa = init.gpa;
    const io = init.io;
    const arena = init.arena.allocator();
    const args = try init.minimal.args.toSlice(arena);

    var options: Options = .{};
    var i: usize = 1;
    while (i < args.len) : (i += 1) {
        const a = args[i];
        const value = if (i + 1 < args.len) args[i + 1] else "";
        if (std.mem.eql(u8, a, "--out")) {
            options.out_path = value;
            i += 1;
        } else if (std.mem.eql(u8, a, "--only")) {
            options.only = value;
            i += 1;
        } else if (std.mem.eql(u8, a, "--rounds")) {
            options.rounds = std.math.clamp(try std.fmt.parseInt(usize, value, 10), 1, max_rounds);
            i += 1;
        } else if (std.mem.eql(u8, a, "--quick")) {
            options.rounds = 5;
        } else {
            std.debug.print("unknown argument: {s}\n", .{a});
            return error.BadArgument;
        }
    }

    var stdout_buffer: [4096]u8 = undefined;
    var stdout: Io.File.Writer = .init(.stdout(), io, &stdout_buffer);
    const out = &stdout.interface;
    defer out.flush() catch {};

    var bench: Bench = .{ .io = io, .arena = arena, .out = out, .options = options };
    try bench.header();

    // Points scattered through a 100 m cube, the same ones every run.
    var prng = std.Random.DefaultPrng.init(0xdeb0_d7a1);
    const points = try arena.alloc(Vec3, 4096);
    for (points) |*p| p.* = .init(
        (prng.random().float(f32) - 0.5) * 100,
        (prng.random().float(f32) - 0.5) * 100,
        (prng.random().float(f32) - 0.5) * 100,
    );

    var canvas: Canvas = .init(gpa);
    defer canvas.deinit();

    {
        var c: Drawing(drawLines) = .{ .canvas = &canvas, .points = points, .count = 10_000 };
        try bench.run("lines-world-10k", &c, .{ .units = 10_000, .unit_name = "lines_s" });
    }
    {
        var c: Drawing(drawLines2d) = .{ .canvas = &canvas, .points = points, .count = 10_000 };
        try bench.run("lines-screen-2d-10k", &c, .{ .units = 10_000, .unit_name = "lines_s" });
    }
    {
        var c: Drawing(drawLinesTransformed) = .{ .canvas = &canvas, .points = points, .count = 10_000 };
        try bench.run("lines-within-transform-10k", &c, .{ .units = 10_000, .unit_name = "lines_s" });
    }
    {
        var c: Drawing(drawBoxes) = .{ .canvas = &canvas, .points = points, .count = 1_000 };
        try bench.run("boxes-1k", &c, .{ .units = 12_000, .unit_name = "lines_s" });
    }
    {
        // Three rings of 32 segments each.
        var c: Drawing(drawSpheres) = .{ .canvas = &canvas, .points = points, .count = 1_000 };
        try bench.run("spheres-1k", &c, .{ .units = 96_000, .unit_name = "lines_s" });
    }
    {
        var c: Drawing(drawSolidBoxes) = .{ .canvas = &canvas, .points = points, .count = 1_000 };
        try bench.run("solid-boxes-1k", &c, .{ .units = 12_000, .unit_name = "triangles_s" });
    }
    {
        // 1000 labels of 12 characters, shadowed: two quads a glyph.
        var c: Drawing(drawLabels) = .{ .canvas = &canvas, .points = points, .count = 1_000 };
        try bench.run("text-labels-1k", &c, .{ .units = 12_000, .unit_name = "glyphs_s" });
    }
    {
        var c: Drawing(drawFrame) = .{ .canvas = &canvas, .points = points, .count = 1 };
        try bench.run("frame-mixed", &c, .{ .unit_name = "frames_s", .units = 1 });
    }
    {
        // Half the shapes last a second, half one frame; each operation
        // draws them and lets a frame pass.
        var c: Drawing(drawAndAdvance) = .{ .canvas = &canvas, .points = points, .count = 10_000 };
        try bench.run("advance-half-kept-10k", &c, .{ .units = 10_000, .unit_name = "lines_s" });
    }

    try bench.finish(gpa);
}

// -------------------------------------------------------------------------
// What is drawn
// -------------------------------------------------------------------------

fn Drawing(comptime draw: fn (*Canvas, []const Vec3, u32) void) type {
    return struct {
        canvas: *Canvas,
        points: []const Vec3,
        count: u32,
        bytes: u64 = 0,

        pub fn run(self: *@This()) !void {
            self.canvas.clear();
            draw(self.canvas, self.points, self.count);
            // What was stored: the pen's output.
            self.bytes = self.canvas.lines.items.len * @sizeOf(debugdraw.Line) +
                self.canvas.vertices.items.len * @sizeOf(debugdraw.Vertex);
            std.mem.doNotOptimizeAway(self.canvas.lines.items.ptr);
            std.mem.doNotOptimizeAway(self.canvas.vertices.items.ptr);
            if (self.canvas.dropped != 0) return error.OutOfMemory;
        }
    };
}

fn colorOf(k: usize) debugdraw.Color {
    const palette = [_]debugdraw.Color{ .red, .green, .blue, .white, .yellow, .gray };
    return palette[k % palette.len];
}

fn drawLines(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen();
    for (0..count) |k| pen.line(points[k % points.len], points[(k * 7 + 1) % points.len], colorOf(k));
}

fn drawLines2d(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen().screen();
    for (0..count) |k| {
        const a = points[k % points.len];
        const b = points[(k * 7 + 1) % points.len];
        pen.line2d(.init(a.x * 19 + 960, a.y * 10 + 540), .init(b.x * 19 + 960, b.y * 10 + 540), colorOf(k));
    }
}

fn drawLinesTransformed(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen().within(math.Mat4.fromTranslation(.init(3, 4, 5)).mul(.fromAxisAngle(.unit_y, 0.7)));
    for (0..count) |k| pen.line(points[k % points.len], points[(k * 7 + 1) % points.len], colorOf(k));
}

fn drawBoxes(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen();
    for (0..count) |k| {
        const p = points[k % points.len];
        pen.box(.init(p, p.add(.init(1, 2, 3))), colorOf(k));
    }
}

fn drawSpheres(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen();
    for (0..count) |k| pen.sphere(points[k % points.len], 0.5 + @as(f32, @floatFromInt(k % 7)) * 0.25, colorOf(k));
}

fn drawSolidBoxes(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen();
    for (0..count) |k| {
        const p = points[k % points.len];
        pen.solidBox(.init(p, p.add(.init(1, 1, 1))), colorOf(k));
    }
}

fn drawLabels(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const pen = canvas.pen().with(.{ .anchor = .bottom });
    const names = [_][]const u8{ "player_00042", "enemy-spawn ", "light probe ", "nav waypoint" };
    for (0..count) |k| pen.text(points[k % points.len], names[k % names.len], colorOf(k));
}

/// What a busy debug view draws in one frame: physics shapes, a grid, axes,
/// labels and an overlay.
fn drawFrame(canvas: *Canvas, points: []const Vec3, _: u32) void {
    const pen = canvas.pen();
    pen.grid(.zero, .unit_x, .unit_z, 50, .gray);
    for (0..2000) |k| pen.line(points[k], points[(k + 1) % points.len], colorOf(k));
    for (0..200) |k| pen.box(.init(points[k], points[k].add(.init(1, 1, 1))), .yellow);
    for (0..100) |k| pen.sphere(points[k + 200], 0.75, .cyan);
    for (0..50) |k| pen.capsule(points[k + 300], points[k + 300].add(.init(0, 2, 0)), 0.4, .green);
    for (0..100) |k| pen.axes(math.Mat4.fromTranslation(points[k + 400]), 0.5);
    for (0..50) |k| pen.with(.{ .anchor = .bottom }).print(points[k + 500], "body {d}", .{k}, .white);
    const overlay = pen.screen();
    overlay.solidRect2d(.init(8, 8), .init(240, 96), .{ .r = 0, .g = 0, .b = 0, .a = 160 });
    for (0..6) |k| overlay.print2d(.init(16, 16 + @as(f32, @floatFromInt(k)) * 14), "stat {d}: {d:.2} ms", .{ k, 1.25 * @as(f32, @floatFromInt(k)) }, .white);
    canvas.advance(1.0 / 60.0);
}

fn drawAndAdvance(canvas: *Canvas, points: []const Vec3, count: u32) void {
    const frame_pen = canvas.pen();
    const lasting = canvas.pen().with(.{ .seconds = 1 });
    for (0..count) |k| {
        const pen = if (k % 2 == 0) frame_pen else lasting;
        pen.line(points[k % points.len], points[(k * 7 + 1) % points.len], colorOf(k));
    }
    canvas.advance(1.0 / 60.0);
}

// -------------------------------------------------------------------------
// Timing and the fluxion-bench-v1 file
// -------------------------------------------------------------------------

const max_rounds = 64;
const min_round_ns = 30 * std.time.ns_per_ms;

const Options = struct {
    out_path: ?[]const u8 = null,
    only: ?[]const u8 = null,
    rounds: usize = 9,
};

/// How a case's figures are worked out from its per-operation time.
const Per = struct {
    /// Things done per operation, for `<unit_name>` a second. Zero: none.
    units: u64 = 0,
    unit_name: []const u8 = "",
};

const Result = struct {
    name: []const u8,
    ns_median: u64,
    ns_p95: u64,
    iters: u64,
    bytes: u64,
    per: Per,
};

const Bench = struct {
    io: Io,
    arena: Allocator,
    out: *Io.Writer,
    options: Options,
    results: std.ArrayList(Result) = .empty,

    fn header(self: *Bench) !void {
        try self.out.print("{s:<30}{s:>12}{s:>12}{s:>8}{s:>16}\n", .{ "case", "median", "p95", "spread", "rate" });
    }

    /// Times `case.run()`: once to warm up and size a round, then `rounds`
    /// rounds of at least 30 ms each. The result is per operation.
    fn run(self: *Bench, name: []const u8, case: anytype, per: Per) !void {
        if (self.options.only) |o| if (std.mem.indexOf(u8, name, o) == null) return;
        const start = Io.Timestamp.now(self.io, .awake);
        try case.run();
        const once = @max(nanosSince(self.io, start), 1);
        const reps: u64 = @max(1, min_round_ns / once);

        var samples: [max_rounds]u64 = undefined;
        const rounds = self.options.rounds;
        for (samples[0..rounds]) |*sample| {
            const t = Io.Timestamp.now(self.io, .awake);
            for (0..reps) |_| try case.run();
            sample.* = nanosSince(self.io, t) / reps;
        }
        std.mem.sort(u64, samples[0..rounds], {}, std.sort.asc(u64));
        const p95_index = @min(rounds - 1, (rounds * 95 + 99) / 100 - 1);
        const r: Result = .{
            .name = name,
            .ns_median = @max(samples[rounds / 2], 1),
            .ns_p95 = samples[p95_index],
            .iters = reps * rounds,
            .bytes = case.bytes,
            .per = per,
        };
        try self.results.append(self.arena, r);
        try self.print(r);
    }

    fn print(self: *Bench, r: Result) !void {
        try self.out.print("{s:<30}{d:>9.3} ms{d:>9.3} ms{d:>7.1}%", .{
            r.name, ms(r.ns_median), ms(r.ns_p95), spreadPct(r),
        });
        if (r.per.units != 0) try self.out.print("{d:>14.0} {s}", .{ rate(r), r.per.unit_name });
        try self.out.writeAll("\n");
        try self.out.flush();
    }

    fn finish(self: *Bench, gpa: Allocator) !void {
        const path = self.options.out_path orelse return;
        var j: Io.Writer.Allocating = .init(gpa);
        defer j.deinit();
        const w = &j.writer;
        try w.print("{{\"schema\": \"fluxion-bench-v1\", \"lib\": \"{s}\", \"machine\": {{\"cpu\": \"{s}\", \"arch\": \"{s}\", \"os\": \"{s}\"}}, \"optimize\": \"{s}\", \"rounds\": {d},\n \"results\": [\n", .{
            lib_name, builtin.cpu.model.name, @tagName(builtin.cpu.arch), @tagName(builtin.os.tag), @tagName(builtin.mode), self.options.rounds,
        });
        for (self.results.items, 0..) |r, k| {
            try w.print("  {{\"lib\": \"{s}\", \"case\": \"{s}\", \"better\": \"lower\", \"ns_median\": {d}, \"ns_p95\": {d}, \"bytes\": {d}, \"iters\": {d}, \"extra\": {{\"spread_pct\": {d:.2}", .{
                lib_name, r.name, r.ns_median, r.ns_p95, r.bytes, r.iters, spreadPct(r),
            });
            if (r.per.units != 0) try w.print(", \"{s}\": {d:.0}", .{ r.per.unit_name, rate(r) });
            if (r.bytes != 0) try w.print(", \"gb_s\": {d:.3}", .{@as(f64, @floatFromInt(r.bytes)) / @as(f64, @floatFromInt(r.ns_median))});
            try w.print("}}}}{s}\n", .{if (k + 1 < self.results.items.len) "," else ""});
        }
        try w.writeAll(" ]}\n");
        try Io.Dir.cwd().writeFile(self.io, .{ .sub_path = path, .data = j.written() });
        try self.out.print("wrote {s}\n", .{path});
    }
};

fn nanosSince(io: Io, start: Io.Timestamp) u64 {
    const elapsed = start.durationTo(Io.Timestamp.now(io, .awake));
    return @intCast(elapsed.nanoseconds);
}

fn ms(ns: u64) f64 {
    return @as(f64, @floatFromInt(ns)) / 1e6;
}

fn spreadPct(r: Result) f64 {
    const median: f64 = @floatFromInt(r.ns_median);
    return 100 * (@as(f64, @floatFromInt(r.ns_p95)) - median) / median;
}

fn rate(r: Result) f64 {
    return @as(f64, @floatFromInt(r.per.units)) / (@as(f64, @floatFromInt(r.ns_median)) / 1e9);
}
