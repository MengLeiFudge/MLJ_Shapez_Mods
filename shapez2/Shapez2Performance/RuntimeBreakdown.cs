using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using Game.Core.Map.Simulation;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Rendering;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using Unity.Core.Profiling;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal sealed class RuntimeBreakdown
{
    internal const string Argument = "--mlj-perf-runtime-details";
    private static volatile RuntimeBreakdown? _active;
    [ThreadStatic] private static RuntimeBreakdown? _drawing;
    [ThreadStatic] private static long _dispatchStarted;
    private readonly Dictionary<string, Counter> _drawers = new();
    private readonly Dictionary<string, Counter> _renderers = new();
    private readonly Counter _culling = new();
    private readonly GraphTiming _world = new();
    private readonly GraphTiming _prediction = new();
    private SimulationGraph? _worldGraph;
    private SimulationGraph? _predictionGraph;
    private DrawManager? _draw;

    internal RuntimeBreakdown(Harmony harmony)
    {
        Type patch = typeof(RuntimeBreakdown);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SimulationGraph), "Update", new[] { typeof(IReadOnlyList<SimulationLOD>) }),
            prefix: new HarmonyMethod(patch, nameof(BeginGraph)), finalizer: new HarmonyMethod(patch, nameof(EndGraph)),
            transpiler: new HarmonyMethod(patch, nameof(MarkDispatchStart)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SimulationGraph), "UpdateClusters"),
            prefix: new HarmonyMethod(patch, nameof(BeginWorker)), finalizer: new HarmonyMethod(patch, nameof(EndWorker)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(DrawManager), "DrawMap"),
            prefix: new HarmonyMethod(patch, nameof(BeginDraw)), finalizer: new HarmonyMethod(patch, nameof(EndDraw)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(MapDrawer), "Draw"),
            transpiler: new HarmonyMethod(patch, nameof(MeasureMapDraw)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SimulationsDrawer), "Draw"),
            transpiler: new HarmonyMethod(patch, nameof(MeasureSimulationDraw)));
    }

    internal void Start(GameSessionOrchestrator session, SimulationGraph world, DrawManager draw)
    {
        _worldGraph = world;
        _predictionGraph = Traverse.Create(session).Field("PredictionSimulationGraph").GetValue<SimulationGraph>();
        _draw = draw;
        _active = this;
    }

    internal void Stop()
    {
        if (ReferenceEquals(_active, this))
            _active = null;
        _worldGraph = null;
        _predictionGraph = null;
        _draw = null;
    }

    internal void Report(PerformanceLog log, int frames)
    {
        Stop();
        _world.Report(log, "世界图");
        _prediction.Report(log, "预测图");
        log.LogInfo($"[runtime details] 地图裁剪 {_culling.Per(frames):F3} 毫秒/帧，{_culling.Count} 次。");
        foreach (var pair in _drawers.OrderByDescending(p => p.Value.Ticks))
            log.LogInfo($"[runtime details] 地图层 {pair.Key}: {pair.Value.Per(frames):F3} 毫秒/帧，{pair.Value.Count} 次。");
        foreach (var pair in _renderers.OrderByDescending(p => p.Value.Ticks))
            log.LogInfo($"[runtime details] 模拟渲染器 {pair.Key}: {pair.Value.Per(frames):F3} 毫秒/帧，{pair.Value.Count} 次（计入所属地图层）。");
    }

    private GraphTiming? FindGraph(SimulationGraph graph) =>
        ReferenceEquals(graph, _worldGraph) ? _world : ReferenceEquals(graph, _predictionGraph) ? _prediction : null;

    private static void BeginGraph(SimulationGraph __instance, out (GraphTiming? Graph, long Start, long Previous) __state)
    {
        GraphTiming? graph = _active?.FindGraph(__instance);
        __state = (graph, graph == null ? 0 : Stopwatch.GetTimestamp(), _dispatchStarted);
        _dispatchStarted = 0;
    }

    private static void EndGraph((GraphTiming? Graph, long Start, long Previous) __state, Exception? __exception)
    {
        long dispatch = _dispatchStarted;
        _dispatchStarted = __state.Previous;
        if (__exception == null && dispatch != 0 && __state.Graph is { } graph)
        {
            graph.Dispatch.Add(Stopwatch.GetTimestamp() - dispatch);
            graph.Prepare.Add(dispatch - __state.Start);
        }
    }

    private static IEnumerable<CodeInstruction> MarkDispatchStart(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int[] markers = Enumerable.Range(0, body.Count - 1).Where(i => body[i].opcode == OpCodes.Ldstr &&
            Equals(body[i].operand, "UpdateClusters") && body[i + 1].opcode == OpCodes.Newobj &&
            body[i + 1].operand is ConstructorInfo ctor && ctor.DeclaringType == typeof(ScopedProfilerSample)).ToArray();
        if (markers.Length != 1)
            throw new InvalidOperationException("找不到模拟图的任务分发边界。");

        var marker = body[markers[0]];
        var measure = new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RuntimeBreakdown), nameof(BeginDispatch)));
        measure.labels.AddRange(marker.labels);
        measure.blocks.AddRange(marker.blocks);
        marker.labels.Clear();
        marker.blocks.Clear();
        body.Insert(markers[0], measure);
        return body;
    }

    private static void BeginDispatch() => _dispatchStarted = Stopwatch.GetTimestamp();

    private static void BeginWorker(SimulationGraph __instance, out (Counter? Counter, long Start) __state)
    {
        Counter? counter = _active?.FindGraph(__instance)?.Worker;
        __state = (counter, counter == null ? 0 : Stopwatch.GetTimestamp());
    }

    private static void EndWorker((Counter? Counter, long Start) __state, Exception? __exception)
    {
        if (__exception == null)
            __state.Counter?.Add(Stopwatch.GetTimestamp() - __state.Start);
    }

    private static void BeginDraw(DrawManager __instance, out RuntimeBreakdown? __state)
    {
        __state = _drawing;
        RuntimeBreakdown? sample = _active;
        _drawing = ReferenceEquals(sample?._draw, __instance) ? sample : null;
    }

    private static void EndDraw(RuntimeBreakdown? __state) => _drawing = __state;

    private static IEnumerable<CodeInstruction> MeasureMapDraw(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        ReplaceCall(body, AccessTools.DeclaredMethod(typeof(IMapCuller), nameof(IMapCuller.Cull)), nameof(Cull));
        ReplaceCall(body, AccessTools.DeclaredMethod(typeof(IMapSubDrawer), nameof(IMapSubDrawer.Draw)), nameof(DrawMapLayer));
        return body;
    }

    private static IEnumerable<CodeInstruction> MeasureSimulationDraw(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        ReplaceCall(body, AccessTools.DeclaredMethod(typeof(ISimulationRenderer), nameof(ISimulationRenderer.Draw)), nameof(DrawSimulation));
        return body;
    }

    private static void ReplaceCall(List<CodeInstruction> body, MethodInfo original, string replacement)
    {
        var matches = body.Where(op => op.Calls(original)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException($"找不到唯一绘制测点 {original.DeclaringType?.Name}.{original.Name}。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(RuntimeBreakdown), replacement);
    }

    private static MapCullResult Cull(IMapCuller culler, Plane[] planes, float3 camera)
    {
        var counter = _drawing?._culling;
        long start = counter == null ? 0 : Stopwatch.GetTimestamp();
        var result = culler.Cull(planes, camera);
        counter?.Add(Stopwatch.GetTimestamp() - start);
        return result;
    }

    private static void DrawMapLayer(IMapSubDrawer drawer, FrameDrawOptionsNoLOD options, MapCullResult cull)
    {
        var counters = _drawing?._drawers;
        long start = counters == null ? 0 : Stopwatch.GetTimestamp();
        drawer.Draw(options, cull);
        if (counters != null)
            RecordDraw(counters, drawer.GetType().Name, start);
    }

    private static void DrawSimulation(ISimulationRenderer renderer, FrameDrawOptionsNoLOD options, MapCullResult cull)
    {
        var counters = _drawing?._renderers;
        long start = counters == null ? 0 : Stopwatch.GetTimestamp();
        renderer.Draw(options, cull);
        if (counters != null)
            RecordDraw(counters, renderer.GetType().Name, start);
    }

    private static void RecordDraw(Dictionary<string, Counter> counters, string name, long start)
    {
        long elapsed = Stopwatch.GetTimestamp() - start;
        if (!counters.TryGetValue(name, out var counter))
            counters.Add(name, counter = new());
        counter.Add(elapsed);
    }

    private sealed class GraphTiming
    {
        internal readonly Counter Prepare = new();
        internal readonly Counter Dispatch = new();
        internal readonly Counter Worker = new();

        internal void Report(PerformanceLog log, string name)
        {
            int updates = Prepare.Count;
            if (updates == 0)
                return;
            log.LogInfo($"[runtime details] {name} {updates} 次，准备 {Prepare.Per(updates):F3} 毫秒/次，分发/等待及收尾 {Dispatch.Per(updates):F3} 毫秒/次，工作线程合计 {Worker.Per(updates):F3} 毫秒/次（并行时间有重叠）。");
        }
    }

    private sealed class Counter
    {
        private long _ticks;
        private int _count;
        internal long Ticks => Interlocked.Read(ref _ticks);
        internal int Count => Volatile.Read(ref _count);
        internal double Per(int count) => Ticks * (1000d / Stopwatch.Frequency) / Math.Max(count, 1);

        internal void Add(long elapsed)
        {
            Interlocked.Add(ref _ticks, elapsed);
            Interlocked.Increment(ref _count);
        }
    }
}
