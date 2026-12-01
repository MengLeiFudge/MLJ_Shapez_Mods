using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class RuntimeBenchmark
{
    internal const string Argument = "--mlj-perf-runtime-benchmark";
    private const int WarmupSeconds = 10;
    private const int SampleSeconds = 30;
    private static volatile RuntimeBenchmark? _sampling;
    private readonly PerformanceLog _log;
    private readonly List<long> _frames = new();
    private GameSessionOrchestrator? _session;
    private SimulationGraph? _graph;
    private DrawManager? _draw;
    private long _warmupStarted;
    private readonly RuntimeBreakdown? _breakdown;
    private long _started;
    private long _lastFrame;
    private Ticks _initialSimulationTime;
    private int _updates;
    private long _updateTime;
    private readonly FrameStage _drawing = new();
    private readonly FrameStage _logicWait = new();

    internal RuntimeBenchmark(Harmony harmony, PerformanceLog log)
    {
        _log = log;
        Type patch = typeof(RuntimeBenchmark);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SimulationGraph), "Update", Type.EmptyTypes),
            prefix: new HarmonyMethod(patch, nameof(BeginGraph)), finalizer: new HarmonyMethod(patch, nameof(EndGraph)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(DrawManager), "DrawMap", Type.EmptyTypes),
            prefix: new HarmonyMethod(patch, nameof(BeginDraw)), finalizer: new HarmonyMethod(patch, nameof(EndDraw)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSessionOrchestrator), "FinalizeLogicUpdate", Type.EmptyTypes),
            prefix: new HarmonyMethod(patch, nameof(BeginLogic)), finalizer: new HarmonyMethod(patch, nameof(EndLogic)));
        if (Array.IndexOf(Environment.GetCommandLineArgs(), RuntimeBreakdown.Argument) >= 0)
            _breakdown = new RuntimeBreakdown(harmony);
    }

    internal bool Advance(GameSessionOrchestrator session)
    {
        long now = Stopwatch.GetTimestamp();
        if (_session == null)
        {
            _session = session;
            var fields = Traverse.Create(session);
            _graph = fields.Field("MapSimulationGraph").GetValue<SimulationGraph>();
            _draw = fields.Field("Draw").GetValue<DrawManager>();
            fields.Field("SimulationSpeed").GetValue<SimulationSpeedManager>().Speed = 1f;
            var camera = session.Viewport.Serialize();
            _log.LogInfo($"[runtime benchmark] 预热 {WarmupSeconds} 秒，存档镜头 ({camera.PositionX:F1}, {camera.PositionY:F1})，缩放 {camera.Zoom:F1}，模拟速度 1×。");
            _warmupStarted = now;
            return false;
        }

        if (_started == 0)
        {
            if (now - _warmupStarted < WarmupSeconds * Stopwatch.Frequency)
                return false;
            _initialSimulationTime = _graph!.SimulationTime;
            _started = _lastFrame = now;
            _sampling = this;
            _breakdown?.Start(session, _graph, _draw!);
            return false;
        }

        _frames.Add(now - _lastFrame);
        _lastFrame = now;
        double seconds = (now - _started) / (double)Stopwatch.Frequency;
        if (seconds < SampleSeconds)
            return false;
        double simulationSeconds = (_graph!.SimulationTime - _initialSimulationTime).Value / (double)Ticks.TicksPerSecond;
        _breakdown?.Report(_log, _frames.Count);
        Stop();
        _frames.Sort();
        int updates = Volatile.Read(ref _updates);
        if (updates == 0 || _drawing.Count == 0)
            throw new InvalidOperationException("持续运行采样未收到世界模拟更新或地图绘制。");
        long updateTime = Interlocked.Read(ref _updateTime);
        double ms = 1000d / Stopwatch.Frequency;
        _log.LogInfo($"[runtime benchmark] {seconds:F2} 秒，{_frames.Count} 帧，FPS {_frames.Count / seconds:F2}，帧 P95 {_frames[(int)Math.Ceiling(_frames.Count * 0.95) - 1] * ms:F2} 毫秒。世界模拟 {updates} 次，UPS {updates / seconds:F2}，模拟时间推进 {simulationSeconds:F2} 秒（{simulationSeconds / seconds:P1}）。");
        _log.LogInfo($"[runtime benchmark] 主线程地图绘制 {_drawing.Count} 次，均值 {_drawing.MeanMilliseconds:F2} 毫秒。主线程收尾逻辑 {_logicWait.Count} 次，均值 {_logicWait.MeanMilliseconds:F2} 毫秒。世界模拟图更新均值 {updateTime * ms / Math.Max(updates, 1):F2} 毫秒。");
        return true;
    }

    internal void Stop()
    {
        _breakdown?.Stop();
        if (ReferenceEquals(_sampling, this))
            _sampling = null;
        _session = null;
        _graph = null;
        _draw = null;
    }

    private static void BeginGraph(SimulationGraph __instance, out (RuntimeBenchmark? Owner, long Time) __state) =>
        __state = _sampling is { } sample && ReferenceEquals(sample._graph, __instance) ? (sample, Stopwatch.GetTimestamp()) : default;

    private static void EndGraph((RuntimeBenchmark? Owner, long Time) __state, Exception? __exception)
    {
        if (__exception == null && __state.Owner is { } sample && ReferenceEquals(_sampling, sample))
        {
            Interlocked.Add(ref sample._updateTime, Stopwatch.GetTimestamp() - __state.Time);
            Interlocked.Increment(ref sample._updates);
        }
    }

    private static void BeginDraw(DrawManager __instance, out long __state) =>
        __state = ReferenceEquals(_sampling?._draw, __instance) ? Stopwatch.GetTimestamp() : 0;

    private static void EndDraw(long __state) => _sampling?._drawing.Record(__state);

    private static void BeginLogic(GameSessionOrchestrator __instance, out long __state) =>
        __state = ReferenceEquals(_sampling?._session, __instance) ? Stopwatch.GetTimestamp() : 0;

    private static void EndLogic(long __state) => _sampling?._logicWait.Record(__state);

    private sealed class FrameStage
    {
        private long _time;
        internal int Count { get; private set; }
        internal double MeanMilliseconds => _time * (1000d / Stopwatch.Frequency) / Math.Max(Count, 1);

        internal void Record(long start)
        {
            if (start == 0)
                return;
            Count++;
            _time += Stopwatch.GetTimestamp() - start;
        }
    }
}
