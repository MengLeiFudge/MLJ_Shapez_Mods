using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MegaClusterParallel
{
    internal const string DisableArgument = "--mlj-perf-original-mega-cluster-parallel";
    internal const string OriginalPlanArgument = "--mlj-perf-original-mega-cluster-plan";
    internal const string OriginalNodeLoopArgument = "--mlj-perf-original-mega-node-loop";
    internal const string OriginalMainStagesArgument = "--mlj-perf-original-mega-main-stages";
    private static bool _splitMain;
    private static bool _cacheUpdates;
    private static bool _useOriginalPlan;
    private static readonly ConditionalWeakTable<SimulationCluster, CachedPlan> Plans = new();
    private static AccessTools.FieldRef<SimulationCluster, List<SimulationNode>> _order = null!;
    private static AccessTools.FieldRef<List<SimulationNode>, int> _orderVersion = null!;
    private static Func<SimulationCluster, bool> _validOrder = null!;
    private static Action<SimulationCluster, Ticks> _setDelta = null!;
    private static Func<SimulationCluster, int, string> _debug = null!;
    private static PerformanceLog _log = null!;
    private static bool _installed;
    private static int _parallelDispatch;
    [ThreadStatic] private static int _worldWorkers;

    internal static void Install(Harmony harmony, PerformanceLog log, bool useOriginalPlan, bool cacheUpdates, bool splitMain)
    {
        Type graph = typeof(SimulationGraph);
        Type cluster = typeof(SimulationCluster);
        Type patch = typeof(MegaClusterParallel);
        var dispatch = AccessTools.DeclaredMethod(graph, "UpdateClusters", Type.EmptyTypes);
        var update = AccessTools.DeclaredMethod(cluster, nameof(SimulationCluster.Update), new[] { typeof(Ticks) });
        var clear = AccessTools.DeclaredMethod(cluster, nameof(SimulationCluster.Clear), Type.EmptyTypes);
        var arguments = cluster.Assembly.GetType("Game.Core.Map.Simulation.Clustering.ClusterCreationArguments");
        var reorder = arguments == null ? null : AccessTools.DeclaredMethod(cluster, "RecomputeUpdateOrder", new[] { arguments.MakeByRefType() });
        var connect = AccessTools.DeclaredMethod(graph, "ConnectNode", new[] { typeof(SimulationNode) });
        var disconnect = AccessTools.DeclaredMethod(graph, "DisconnectNode", new[] { typeof(SimulationNode) });
        if (dispatch == null || update == null || clear == null || reorder == null || connect == null || disconnect == null)
            throw new MissingMethodException("模拟簇更新或拓扑变更的方法签名已改变。");

        _order = AccessTools.FieldRefAccess<SimulationCluster, List<SimulationNode>>("UpdateOrder");
        _orderVersion = AccessTools.FieldRefAccess<List<SimulationNode>, int>("_version");
        _validOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(cluster, "HasValidUpdateOrder"));
        _setDelta = AccessTools.MethodDelegate<Action<SimulationCluster, Ticks>>(AccessTools.PropertySetter(cluster, nameof(SimulationCluster.DeltaTime)));
        _debug = AccessTools.MethodDelegate<Func<SimulationCluster, int, string>>(AccessTools.DeclaredMethod(
            AccessTools.TypeByName("Game.Core.Map.Simulation.Clustering.SimulationClusterDebugExtensions"), "CreateDebugInfo"));
        _log = log;
        _useOriginalPlan = useOriginalPlan;
        _cacheUpdates = cacheUpdates;
        _splitMain = splitMain;

        var invalidate = new HarmonyMethod(patch, nameof(Invalidate));
        var invalidateConnections = new HarmonyMethod(patch, nameof(InvalidateConnections));
        harmony.Patch(clear, prefix: invalidate);
        harmony.Patch(reorder, prefix: invalidate);
        harmony.Patch(connect, postfix: invalidateConnections);
        harmony.Patch(disconnect, prefix: invalidateConnections);
        harmony.Patch(dispatch, prefix: new HarmonyMethod(patch, nameof(EnterWorldWorker)),
            finalizer: new HarmonyMethod(patch, nameof(LeaveWorldWorker)));
        harmony.Patch(update, prefix: new HarmonyMethod(patch, nameof(Update)) { priority = Priority.Last });
        _installed = true;
    }

    private static void EnterWorldWorker(SimulationGraph __instance, bool ___UpdateClustersBeforeModification, out int __state)
    {
        __state = _worldWorkers;
        // 世界图会在编辑前追赶邻簇，预测图用同一类但关闭该选项。
        _worldWorkers = _installed && ___UpdateClustersBeforeModification ? __instance.CurrentUpdate?.Config.NumThreads ?? 0 : 0;
    }

    private static void LeaveWorldWorker(int __state) => _worldWorkers = __state;

    // 对象池归还时先 Clear，复用的节点列表仍有独立的版本检查。
    private static void Invalidate(SimulationCluster __instance)
    {
        if (_installed)
            Plans.Remove(__instance);
    }

    private static void InvalidateConnections(SimulationNode __0)
    {
        if (!_installed)
            return;
        SimulationCluster? cluster = __0.Cluster;
        if (cluster != null && _order(cluster).Count >= MegaClusterPlan.MinimumNodes)
            Plans.Remove(cluster);
        foreach (var edge in __0.Connectors)
            if (edge.ConnectedNode?.Cluster is { } neighbor && neighbor != cluster && _order(neighbor).Count >= MegaClusterPlan.MinimumNodes)
                Plans.Remove(neighbor);
    }

    private static bool Update(SimulationCluster __instance, Ticks __0)
    {
        if (_worldWorkers <= 1 || !_validOrder(__instance))
            return true;
        List<SimulationNode> order = _order(__instance);
        if (order.Count < MegaClusterPlan.MinimumNodes)
            return true;

        var cached = Plans.GetValue(__instance, static _ => new CachedPlan());
        int version = _orderVersion(order);
        int workers = _useOriginalPlan ? 0 : _worldWorkers;
        if (cached.Version != version || cached.Workers != workers)
        {
            cached.Version = version;
            cached.Workers = workers;
            cached.Plan = null;
            try
            {
                cached.Plan = MegaClusterPlan.Build(__instance, order, workers, _cacheUpdates, _splitMain);
            }
            catch (Exception error)
            {
                _log.LogWarning($"模拟簇 {__instance.Id} 划分失败，沿用原版更新。{error.GetBaseException().Message}");
            }
        }

        // 同一时间只允许一个簇向线程池追加任务，其他工作线程照常推进原版队列。
        if (cached.Plan is not { } plan || Interlocked.CompareExchange(ref _parallelDispatch, 1, 0) != 0)
            return true;
        try
        {
            RunParallel(__instance, plan, __0, _worldWorkers);
        }
        finally
        {
            Volatile.Write(ref _parallelDispatch, 0);
        }
        return false;
    }

    private static void RunParallel(SimulationCluster cluster, MegaClusterPlan plan, Ticks delta, int workerLimit)
    {
        Ticks start = cluster.ClusterTime;
        try
        {
            _setDelta(cluster, delta);
            RunNodes(cluster, plan.Main, start, delta, plan.MainUpdates);

            if (plan.EarlyBlockCount != 0)
                RunStage(0, plan.EarlyBlockCount);
            RunStage(plan.EarlyBlockCount, plan.Blocks.Length);
        }
        finally
        {
            cluster.ClusterTime += delta;
            _setDelta(cluster, Ticks.Zero);
        }

        void RunStage(int first, int end)
        {
            int workerCount = Math.Min(workerLimit, end - first);
            var jobs = new Task[workerCount - 1];
            Array.Fill(jobs, Task.CompletedTask);
            int next = first;
            Exception? currentFailure = null;
            try
            {
                for (int i = 0; i < jobs.Length; i++)
                    jobs[i] = Task.Run(RunRemaining);
                RunNodes(cluster, plan.Blocks[first], start, delta, plan.BlockUpdates?[first]);
                RunRemaining();
            }
            catch (Exception error)
            {
                currentFailure = error;
            }
            finally
            {
                try
                {
                    Task.WaitAll(jobs);
                }
                catch (AggregateException workerFailures) when (currentFailure != null)
                {
                    throw new AggregateException(currentFailure, workerFailures).Flatten();
                }
            }
            if (currentFailure != null)
                ExceptionDispatchInfo.Capture(currentFailure).Throw();

            void RunRemaining()
            {
                int index;
                while ((index = Interlocked.Increment(ref next)) < end)
                    RunNodes(cluster, plan.Blocks[index], start, delta, plan.BlockUpdates?[index]);
            }
        }
    }

    private static void RunNodes(SimulationCluster cluster, SimulationNode[] nodes, Ticks start, Ticks delta, IUpdatableSimulation?[]? updates)
    {
        if (updates != null)
        {
            for (int i = 0; i < updates.Length; i++)
            {
                try
                {
                    updates[i]?.Update(start, delta);
                }
                catch (Exception error)
                {
                    throw new AggregateException(_debug(cluster, nodes[i].UpdateIndex), error);
                }
            }
            return;
        }
        foreach (SimulationNode node in nodes)
        {
            try
            {
                node.Updatable?.Update(start, delta);
            }
            catch (Exception error)
            {
                throw new AggregateException(_debug(cluster, node.UpdateIndex), error);
            }
        }
    }

    private sealed class CachedPlan
    {
        internal int? Version;
        internal int Workers;
        internal MegaClusterPlan? Plan;
    }
}
