// SPDX-License-Identifier: BSD-2-Clause

const std = @import("std");

const tests = "UnitTests/RendererCoreTest/DebugDraw/Fluxion.DebugDraw.Tests/Fluxion.DebugDraw.Tests.csproj";
const bench = "Tools/Bench/Fluxion.DebugDraw.Bench/Fluxion.DebugDraw.Bench.csproj";
const trace = "Data/UnitTests/DebugDraw/zig_trace.bin";

// The library is C#: Zig only fetches Fluxion RHI and Fluxion Shader, builds
// their shared libraries, and hands both to dotnet.
pub fn build(b: *std.Build) void {
    const target = b.standardTargetOptions(.{});
    const dotnet = b.option([]const u8, "dotnet", "Path to the .NET SDK's dotnet") orelse "dotnet";

    // zig build test: the canvas, every pen function and the renderer, on a
    // device that draws nothing and on Direct3D 11's software rasteriser
    // where there is one, then the Zig library's trace replayed to the bit.
    const test_step = b.step("test", "Run the tests (.NET 10)");
    if (b.lazyDependency("fluxion_rhi", .{ .target = target })) |rhi| if (b.lazyDependency("fluxion_shader", .{ .target = target })) |shader| {
        const run = dotnetRun(b, dotnet, tests);
        run.addDirectoryArg2(rhi.path(""), .{ .prefix = "--property:FluxionRhiRoot=", .make_absolute = true });
        run.addDirectoryArg2(shader.path(""), .{ .prefix = "--property:FluxionShaderRoot=", .make_absolute = true });
        run.addDirectoryArg2(nativeOf(rhi, "fluxion_rhi").getEmittedBin().dirname(), .{ .prefix = "--property:FluxionRhiNativeDir=", .make_absolute = true });
        run.addDirectoryArg2(nativeOf(shader, "fluxion_shader").getEmittedBin().dirname(), .{ .prefix = "--property:FluxionShaderNativeDir=", .make_absolute = true });
        run.addArg("--");
        run.addFileArg2(b.path(trace), .{ .make_absolute = true });
        test_step.dependOn(&run.step);
    };

    // zig build bench [-- --out debugdraw.json]: the Zig library's cases from
    // its seed.
    const run_bench = dotnetRun(b, dotnet, bench);
    run_bench.addArg("--");
    run_bench.addPassthruArgs();
    b.step("bench", "Time the canvas and the pen on the Zig library's cases").dependOn(&run_bench.step);
}

fn dotnetRun(b: *std.Build, dotnet: []const u8, project: []const u8) *std.Build.Step.Run {
    const run = b.addSystemCommand(&.{ dotnet, "run", "--configuration", "Release", "--project" });
    run.addFileArg(b.path(project));
    run.has_side_effects = true;
    return run;
}

/// A library a dependency builds for its `native` step.
fn nativeOf(dep: *std.Build.Dependency, name: []const u8) *std.Build.Step.Compile {
    const native = dep.builder.top_level_steps.get("native") orelse @panic("no native step");
    for (native.step.dependencies.items) |step| {
        const install = step.cast(std.Build.Step.InstallArtifact) orelse continue;
        if (std.mem.eql(u8, install.artifact.name, name)) return install.artifact;
    }
    std.debug.panic("no {s} in the native step", .{name});
}
