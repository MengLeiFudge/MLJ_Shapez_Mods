using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.BunchEditing;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformBuildingBatches
{
    internal const string DisableArgument = "--mlj-perf-original-platform-batches";
    private const string OriginalClusterSplitArgument = "--mlj-perf-original-platform-cluster-split";
    internal const string OriginalBuildingRestoreArgument = "--mlj-perf-original-building-restore";
    private const int PlatformsPerBatch = 16;
    [ThreadStatic] private static BuildingBatch? _active;
    [ThreadStatic] private static HashSet<SimulationNode>? _openNeighbors;
    private static Action<SimulationGraph, SimulationNode, HashSet<SimulationNode>> _findNeighbors = null!;
    private static Action<SimulationGraph, SimulationNode> _prepareNeighbors = null!;
    private static Func<SimulationCluster, bool> _hasValidOrder = null!;
    private static Func<SimulationCluster, bool> _hasValidChunks = null!;
    private static AccessTools.FieldRef<SimulationGraph, bool> _updateBeforeModification = null!;
    private static bool _splitClusters;

    internal static void Install(Harmony harmony)
    {
        _splitClusters = !Environment.GetCommandLineArgs().Contains(OriginalClusterSplitArgument, StringComparer.Ordinal);
        if (_splitClusters)
            PlatformClusterSplit.Bind();
        Type action = typeof(ActionModifyIsland);
        MethodInfo place = AccessTools.DeclaredMethod(action, "ExecutePlace",
            new[] { typeof(IInteractionMode), typeof(List<ActionModifyIsland.DeletePayload>) })
            ?? throw new MissingMethodException(action.FullName, "ExecutePlace");
        harmony.Patch(place, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(Begin)),
            transpiler: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(FlushBeforeRestore)),
            finalizer: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(End)));
        MethodInfo child = AccessTools.DeclaredMethod(action, "TryPlaceBuildings",
            new[] { typeof(IInteractionMode), typeof(IReadOnlyList<PlaceBuildingPayload>), typeof(int).MakeByRefType() })
            ?? throw new MissingMethodException(action.FullName, "TryPlaceBuildings");
        harmony.Patch(child, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(BeginChild)));
        MethodInfo state = AccessTools.DeclaredMethod(action, "PreparePlacePayloadWithIslandId")
            ?? throw new MissingMethodException(action.FullName, "PreparePlacePayloadWithIslandId");
        harmony.Patch(state, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(CollectStates)));
        if (!Environment.GetCommandLineArgs().Contains(OriginalBuildingRestoreArgument, StringComparer.Ordinal))
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.ApplySerializedState)),
                prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(HasStateToRestore)));

        Type graph = typeof(SimulationGraph);
        MethodInfo find = AccessTools.DeclaredMethod(graph, "FindConnectableNodes")
            ?? throw new MissingMethodException(graph.FullName, "FindConnectableNodes");
        MethodInfo prepare = AccessTools.DeclaredMethod(graph, "PrepareClustersConnectableToNewNodeForModification")
            ?? throw new MissingMethodException(graph.FullName, "PrepareClustersConnectableToNewNodeForModification");
        MethodInfo settle = AccessTools.DeclaredMethod(graph, "FinalizeBunchEditMode")
            ?? throw new MissingMethodException(graph.FullName, "FinalizeBunchEditMode");
        _findNeighbors = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationNode, HashSet<SimulationNode>>>(find);
        _prepareNeighbors = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationNode>>(prepare);
        _hasValidOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidUpdateOrder"));
        _hasValidChunks = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(AccessTools.PropertyGetter(typeof(SimulationCluster), "HasValidChunks"));
        _updateBeforeModification = AccessTools.FieldRefAccess<SimulationGraph, bool>("UpdateClustersBeforeModification");
        harmony.Patch(settle, transpiler: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(SkipEmptyNeighborPreparation)));
    }

    private static void Begin(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data, out BuildingBatch? __state)
    {
        __state = _active;
        _active = ___Data.Delete.Count == 0 && ___Data.Place.Count >= PlatformsPerBatch
            ? new BuildingBatch(__instance) : null;
    }

    private static void BeginChild(ActionModifyIsland __instance)
    {
        if (_active is { } batch && ReferenceEquals(batch.Action, __instance))
            batch.BeginPlatform();
    }

    private static void End(BuildingBatch? __state)
    {
        BuildingBatch? batch = _active;
        _active = __state;
        batch?.Flush();
    }

    private static IEnumerable<CodeInstruction> FlushBeforeRestore(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo apply = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.ApplySerializedState));
        int index = body.FindIndex(op => op.Calls(apply));
        if (index < 0 || body.Count(op => op.Calls(apply)) != 1)
            throw new InvalidOperationException("找不到平台蓝图恢复建筑状态的调用。");
        body[index].operand = AccessTools.DeclaredMethod(typeof(PlatformBuildingBatches), nameof(RestoreState));
        return body;
    }

    private static IEnumerable<CodeInstruction> SkipEmptyNeighborPreparation(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo prepare = AccessTools.DeclaredMethod(typeof(SimulationGraph), "PrepareClustersConnectableToNewNodeForModification");
        int index = body.FindIndex(op => op.Calls(prepare));
        if (index < 0 || body.Count(op => op.Calls(prepare)) != 1)
            throw new InvalidOperationException("找不到模拟图批处理中的相邻簇准备步骤。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = AccessTools.DeclaredMethod(typeof(PlatformBuildingBatches), nameof(PrepareExistingNeighbors));
        return body;
    }

    private static void PrepareExistingNeighbors(SimulationGraph graph, SimulationNode node)
    {
        if (_openNeighbors is not { } neighbors)
        {
            _prepareNeighbors(graph, node);
            return;
        }

        _findNeighbors(graph, node, neighbors);
        bool needsPreparation = _splitClusters ? PrepareClusters(graph, neighbors) : neighbors.Count != 0;
        neighbors.Clear();
        if (needsPreparation)
            _prepareNeighbors(graph, node);
    }

    private static bool PrepareClusters(SimulationGraph graph, HashSet<SimulationNode> neighbors)
    {
        bool update = _updateBeforeModification(graph);
        bool needsPreparation = false;
        foreach (SimulationNode neighbor in neighbors)
        {
            PlatformClusterSplit.Prepare(graph, neighbor.Cluster);
            SimulationCluster cluster = neighbor.Cluster;
            if (!_hasValidOrder(cluster) || !_hasValidChunks(cluster) || (update && graph.SimulationTime > cluster.ClusterTime))
                needsPreparation = true;
        }
        return needsPreparation;
    }

    private static void RestoreState(IMapModel map, IReadOnlyCollection<PlaceBuildingPayload> payload)
    {
        _active?.Flush();
        ActionModifyBuildings.ApplySerializedState(map, payload);
    }

    private static bool HasStateToRestore(IReadOnlyCollection<PlaceBuildingPayload> __1)
    {
        if (_active == null)
            return true;
        foreach (PlaceBuildingPayload building in __1)
            if (building.SerializedState != null)
                return true;
        return false;
    }

    private static bool CollectStates(ActionModifyIsland __instance, IEnumerable<PlaceBuildingPayload> __0, IslandId __1,
        ref List<PlaceBuildingPayload> __result)
    {
        if (_active is not { } batch || !ReferenceEquals(batch.Action, __instance))
            return true;

        var states = new List<PlaceBuildingPayload>();
        foreach (PlaceBuildingPayload building in __0)
        {
            if (building.SerializedState != null)
                states.Add(new PlaceBuildingPayload(__1, building.Definition, building.Configuration, in building.Transform_I,
                    building.SerializedState, building.AdditionalDataSavegameVersion, building.ForceAllowPlace));
        }
        __result = states;
        return false;
    }

    private sealed class BuildingBatch
    {
        internal readonly ActionModifyIsland Action;
        private BunchEditScope _scope;
        private int _platforms;
        private readonly HashSet<SimulationNode> _neighbors = new();

        internal BuildingBatch(ActionModifyIsland action) => Action = action;

        internal void BeginPlatform()
        {
            if (_platforms == PlatformsPerBatch)
                Flush();
            if (_platforms == 0)
                _scope = ((IBunchEditor)Action.Map).StartBunchEdit();
            _platforms++;
        }

        internal void Flush()
        {
            if (_platforms == 0)
                return;
            _platforms = 0;
            HashSet<SimulationNode>? previous = _openNeighbors;
            _openNeighbors = _neighbors;
            try
            {
                _scope.Dispose();
            }
            finally
            {
                _neighbors.Clear();
                _openNeighbors = previous;
            }
        }
    }
}
