using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Shapez2Performance;

internal enum Stage
{
    ReadFile, InflateZip, InitWorld, RestoreSave, LoadGameMode, RestoreResources,
    RestoreMap, RestorePlatform, RestorePlatformBuildings, RestoreTrainsAndCargo,
    FinishSimulatorBatch, FinishGraphBatch, InitHud, RefreshBlueprintLibrary,
    Tick, FinishLogic, TickHud, DrawMap, UpdatePlacement, ProcessBuildingBlueprint,
    ProcessIslandBlueprint, ReadBlueprintCache, StagePreview, RebuildPreviewDrawData,
    DrawPreview, QueuePlacement, ExecuteActions, ModifyPlatforms, PlacePlatforms,
    DeletePlatforms, ModifyBuildings,
    SetupPredictions, StartPredictionUpdate, ApplyPredictionChanges,
    PrepareNeighborClusters, ReindexCluster, RecomputeClusterChunks,
    FindConnectableNodes, RecomputeClusterOrder,
    ImportLibraryBlueprint, ParseBlueprintContent, ResolveBlueprintDefinitions,
    SaveCurrent, SerializeSave, SerializeMap, SaveSimulationUpdate, WriteSaveArchive,
    QuitCallback, PrepareForShutdown, DisposeSession, DisposeGraph, DisposeMap,
    DisposeDraw, DisposeExpiringResources, AnalyticsQuit, DisposeSessionGc,
    RemoveMapIsland, RemoveMapBuilding, RemoveLayoutBuilding, NotifyRemovedBuilding,
    UnregisterBuildingSimulation, RemoveSimulationNode, SyncEntityState,
    AddMapBuilding, ValidateBuildingAction, RestoreBuildingActionState,
    RegisterSignalBuilding, UnregisterSignalBuilding, CommitSimulationEdits,
    NotifyMapDrawer, NotifyBuildingConflicts, UnregisterNotches, UnregisterStaticBuildings,
    UnregisterBuildingAnimations, TerminateBuildingOffer, ConcealBuilding,
    UnregisterSimulationRendering, UnregisterPredictionRendering,
}

internal static class TimingProbe
{
    private const int TicksPerReport = 240;
    private static readonly Stage[] AllStages = (Stage[])Enum.GetValues(typeof(Stage));
    private static readonly ConditionalWeakTable<object, Report> Sessions = new();
    private static int _sequence;

    // 游戏的同步阶段共用调用线程。异步模拟用主线程等待时间衡量，避免把多个工作线程的时间重复相加。
    [ThreadStatic] private static Report? _active;
    [ThreadStatic] private static long _directChildTicks;

    internal static PerformanceLog? Log { get; set; }
    internal static readonly Dictionary<MethodBase, Stage> Stages = new();

    internal static void Start(MethodBase __originalMethod, out Sample __state)
    {
        __state = default;
        if (!Stages.TryGetValue(__originalMethod, out Stage stage))
            return;

        if (_active == null && stage is Stage.ReadFile or Stage.InitWorld or Stage.InitHud or Stage.SaveCurrent or Stage.WriteSaveArchive
            or Stage.QuitCallback or Stage.PrepareForShutdown or Stage.DisposeSession or Stage.AnalyticsQuit)
        {
            _active = new Report();
            __state = new Sample(stage, isRoot: true);
        }
        else
        {
            __state = StartStage(stage);
        }
    }

    internal static Sample StartStage(Stage stage) => _active == null ? default : new Sample(stage, isRoot: false);

    internal static void StartTick(object __instance, out Sample __state)
    {
        __state = default;
        if (_active == null)
        {
            _active = Sessions.GetValue(__instance, static _ => new Report());
            __state = new Sample(Stage.Tick, isRoot: true);
        }
    }

    internal static void ReportTick(string label)
    {
        if (_active != null)
            _active.Label = label;
    }

    internal static void Finish(Sample __state, Exception? __exception)
    {
        Report? report = _active;
        if (!__state.Started || report == null)
            return;

        long elapsed = Stopwatch.GetTimestamp() - __state.StartedAt;
        ref Measurement measurement = ref report.Measurements[(int)__state.Stage];
        measurement.Count++;
        measurement.Total += elapsed;
        measurement.Self += Math.Max(0, elapsed - _directChildTicks);
        measurement.Max = Math.Max(measurement.Max, elapsed);
        _directChildTicks = __state.ParentChildTicks + elapsed;
        if (!__state.IsRoot)
            return;

        _active = null;
        _directChildTicks = 0;
        if (__state.Stage == Stage.Tick && measurement.Count < TicksPerReport && report.Label == null && __exception == null)
            return;

        WriteReport(report, __state.Stage, __exception);
        if (__state.Stage == Stage.QuitCallback)
            ExitTiming.Mark("QuitCallback 结束");
        Array.Clear(report.Measurements, 0, report.Measurements.Length);
        report.Label = null;
    }

    private static void WriteReport(Report report, Stage stage, Exception? exception)
    {
        int sequence = System.Threading.Interlocked.Increment(ref _sequence);
        string result = exception == null ? "ok" : exception.GetType().Name;
        string label = report.Label == null ? "" : $" {report.Label}";
        var text = new StringBuilder($"[perf {sequence}] {stage} ({result}){label} 毫秒\n阶段 | 次数 | 总计 | 自身 | 单次最大");
        double msPerTick = 1000d / Stopwatch.Frequency;
        foreach (Stage item in AllStages)
        {
            Measurement time = report.Measurements[(int)item];
            if (time.Count == 0)
                continue;

            text.AppendFormat(CultureInfo.InvariantCulture, "\n{0} | {1} | {2:F2} | {3:F2} | {4:F2}",
                item, time.Count, time.Total * msPerTick, time.Self * msPerTick, time.Max * msPerTick);
        }
        Log?.LogInfo(text.ToString());
    }

    internal readonly struct Sample
    {
        internal readonly bool Started;
        internal readonly bool IsRoot;
        internal readonly Stage Stage;
        internal readonly long StartedAt;
        internal readonly long ParentChildTicks;

        internal Sample(Stage stage, bool isRoot)
        {
            Started = true;
            IsRoot = isRoot;
            Stage = stage;
            ParentChildTicks = _directChildTicks;
            _directChildTicks = 0;
            StartedAt = Stopwatch.GetTimestamp();
        }
    }

    private sealed class Report
    {
        internal readonly Measurement[] Measurements = new Measurement[AllStages.Length];
        internal string? Label;
    }

    private struct Measurement
    {
        internal int Count;
        internal long Total;
        internal long Self;
        internal long Max;
    }
}
