// SPDX-License-Identifier: BSD-2-Clause

const std = @import("std");

pub fn build(b: *std.Build) void {
    const target = b.standardTargetOptions(.{});
    const optimize = b.standardOptimizeOption(.{});

    const math = b.dependency("fluxion_math", .{ .target = target, .optimize = optimize });

    const mod = b.addModule("fluxion_debugdraw", .{
        .root_source_file = b.path("src/root.zig"),
        .target = target,
        .optimize = optimize,
        .imports = &.{
            .{ .name = "fluxion_math", .module = math.module("fluxion_math") },
        },
    });

    const test_step = b.step("test", "Run the test suite");
    test_step.dependOn(&b.addRunArtifact(b.addTest(.{
        .name = "fluxion-debugdraw-tests",
        .root_module = mod,
    })).step);

    // zig build bench [-- --out debugdraw.json]: lines, shapes and text put
    // on a canvas, timed. Always optimised, the library and its math with it:
    // a debug build's timings say nothing.
    const bench_optimize: std.lang.Optimize = if (optimize == .debug) .fast else optimize;
    const bench_math = b.dependency("fluxion_math", .{ .target = target, .optimize = bench_optimize }).module("fluxion_math");
    const bench_lib = b.createModule(.{
        .root_source_file = b.path("src/root.zig"),
        .target = target,
        .optimize = bench_optimize,
        .imports = &.{.{ .name = "fluxion_math", .module = bench_math }},
    });
    const bench_mod = b.createModule(.{
        .root_source_file = b.path("bench/bench.zig"),
        .target = target,
        .optimize = bench_optimize,
        .imports = &.{
            .{ .name = "fluxion_debugdraw", .module = bench_lib },
            .{ .name = "fluxion_math", .module = bench_math },
        },
    });
    const bench = b.addExecutable(.{ .name = "fluxion-debugdraw-bench", .root_module = bench_mod });
    const run_bench = b.addRunArtifact(bench);
    run_bench.addPassthruArgs();
    b.step("bench", "Time drawing lines, shapes and text on a canvas").dependOn(&run_bench.step);

    const docs_lib =b.addLibrary(.{ .name = "fluxion-debugdraw", .root_module = mod });
    const install_docs = b.addInstallDirectory(.{
        .source_dir = docs_lib.getEmittedDocs(),
        .install_dir = .prefix,
        .install_subdir = "docs",
    });
    b.step("docs", "Generate API documentation into zig-out/docs").dependOn(&install_docs.step);
}
