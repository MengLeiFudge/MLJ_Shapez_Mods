using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.BunchEditing;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformBuildingBatches
{
    internal const string DisableArgument = "--mlj-perf-original-platform-batches";
    internal const string OriginalBuildingRestoreArgument = "--mlj-perf-original-building-restore";
    private const int MinimumPlatforms = 16;
    private const int DefaultBatchSize = 128;
    private const string BenchmarkBatchArgument = "--mlj-perf-platform-batch=";
    internal static int BatchSize { get; private set; } = MinimumPlatforms;
    [ThreadStatic] private static BuildingBatch? _active;
    [ThreadStatic] private static HashSet<SimulationNode>? _openNeighbors;
    private static Action<SimulationGraph, SimulationNode, HashSet<SimulationNode>> _findNeighbors = null!;
    private static Action<SimulationGraph, SimulationNode> _prepareNeighbors = null!;
    private static Func<SimulationCluster, bool> _hasValidOrder = null!;
    private static Func<SimulationCluster, bool> _hasValidChunks = null!;
    private static AccessTools.FieldRef<SimulationGraph, bool> _updateBeforeModification = null!;
    private static bool _splitClusters;
    private static Action<BuildingModel, PlaceBuildingPayload> _deserializeState = null!;
    private static bool _fastRestore;

    internal static void Install(PatchBatch batch)
    {
        _splitClusters = PlatformClusterSplit.Enabled;
        string[] args = Environment.GetCommandLineArgs();
        BatchSize = _splitClusters ? DefaultBatchSize : MinimumPlatforms;
        if (_splitClusters && args.Any(arg => arg.StartsWith("--mlj-perf-save=", StringComparison.Ordinal)))
        {
            string? size = args.FirstOrDefault(arg => arg.StartsWith(BenchmarkBatchArgument, StringComparison.Ordinal));
            if (size != null && int.TryParse(size.Substring(BenchmarkBatchArgument.Length), out int value) && value is 16 or 64 or 128)
                BatchSize = value;
        }
        Type action = typeof(ActionModifyIsland);
        MethodInfo place = PatchGuard.RequireBody(PatchGuard.RequireMethod(action, "ExecutePlace", new[] { typeof(IInteractionMode), typeof(List<ActionModifyIsland.DeletePayload>) }, typeof(void)), "TryPlaceIsland", "TryPlaceBuildings", "ApplySerializedState");
        batch.Patch(place, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(Begin)),
            transpiler: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(FlushBeforeRestore)),
            finalizer: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(End)));
        MethodInfo child = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyIsland), "TryPlaceBuildings", new[] { typeof(IInteractionMode), typeof(IReadOnlyList<PlaceBuildingPayload>), typeof(int).MakeByRefType() }, typeof(bool)), "ActionModifyBuildings", "PlayerAction.ExecuteChildAction");
        batch.Patch(child, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(BeginChild)));
        _fastRestore = !args.Contains(OriginalBuildingRestoreArgument, StringComparer.Ordinal);
        if (_fastRestore)
        {
            MethodInfo state = PatchGuard.RequireBody(PatchGuard.RequireMethod(action, "PreparePlacePayloadWithIslandId", new[] { typeof(IEnumerable<PlaceBuildingPayload>), typeof(IslandId) }, typeof(List<PlaceBuildingPayload>)), "Enumerable.Select", "Enumerable.ToList");
            _deserializeState = AccessTools.MethodDelegate<Action<BuildingModel, PlaceBuildingPayload>>(
                PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "DeserializeBuildingState", new[] { typeof(BuildingModel), typeof(PlaceBuildingPayload) }, typeof(void)));
            batch.Patch(state, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(CollectStates)));
            batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.ApplySerializedState), new[] { typeof(IMapModel), typeof(IReadOnlyCollection<PlaceBuildingPayload>) }, typeof(void)), "TryGetIsland", "TryGetBuilding", "DeserializeBuildingState"),
                prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(HasStateToRestore)));
        }

        Type graph = typeof(SimulationGraph);
        MethodInfo find = PatchGuard.RequireMethod(graph, "FindConnectableNodes", new[] { typeof(SimulationNode), typeof(HashSet<SimulationNode>) }, typeof(void));
        MethodInfo prepare = PatchGuard.RequireMethod(graph, "PrepareClustersConnectableToNewNodeForModification", new[] { typeof(SimulationNode) }, typeof(void));
        MethodInfo settle = PatchGuard.RequireBody(PatchGuard.RequireMethod(graph, "FinalizeBunchEditMode", Type.EmptyTypes, typeof(void)), "PrepareClustersConnectableToNewNodeForModification", "ConnectNode", "ConsumeClusterFast");
        _findNeighbors = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationNode, HashSet<SimulationNode>>>(find);
        _prepareNeighbors = AccessTools.MethodDelegate<Action<SimulationGraph, SimulationNode>>(prepare);
        _hasValidOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(PatchGuard.RequireMethod(typeof(SimulationCluster), "get_HasValidUpdateOrder", Type.EmptyTypes, typeof(bool)));
        _hasValidChunks = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(PatchGuard.RequireMethod(typeof(SimulationCluster), "get_HasValidChunks", Type.EmptyTypes, typeof(bool)));
        _updateBeforeModification = AccessTools.FieldRefAccess<SimulationGraph, bool>(
            PatchGuard.RequireField(typeof(SimulationGraph), "UpdateClustersBeforeModification", typeof(bool)));
        batch.Patch(settle, transpiler: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(SkipEmptyNeighborPreparation)));
    }

    private static void Begin(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data, out BuildingBatch? __state)
    {
        __state = _active;
        _active = ___Data.Delete.Count == 0 && ___Data.Place.Count >= MinimumPlatforms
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
        MethodInfo apply = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.ApplySerializedState), new[] { typeof(IMapModel), typeof(IReadOnlyCollection<PlaceBuildingPayload>) }, typeof(void)), "TryGetIsland", "TryGetBuilding", "DeserializeBuildingState");
        int index = body.FindIndex(op => op.Calls(apply));
        if (index < 0 || body.Count(op => op.Calls(apply)) != 1)
            throw new InvalidOperationException("找不到平台蓝图恢复建筑状态的调用。");
        body[index].operand = PatchGuard.RequireOwnedHook(typeof(PlatformBuildingBatches), nameof(RestoreState));
        return body;
    }

    private static IEnumerable<CodeInstruction> SkipEmptyNeighborPreparation(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo prepare = PatchGuard.RequireMethod(typeof(SimulationGraph), "PrepareClustersConnectableToNewNodeForModification", new[] { typeof(SimulationNode) }, typeof(void));
        int index = body.FindIndex(op => op.Calls(prepare));
        if (index < 0 || body.Count(op => op.Calls(prepare)) != 1)
            throw new InvalidOperationException("找不到模拟图批处理中的相邻簇准备步骤。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = PatchGuard.RequireOwnedHook(typeof(PlatformBuildingBatches), nameof(PrepareExistingNeighbors));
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
        if (_fastRestore && _active is { } batch && ReferenceEquals(batch.Action.Map, map))
            batch.RestoreStates();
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
        if (_active is not { } batch || !ReferenceEquals(batch.Action, __instance) ||
            __instance.Map.GetType() != typeof(MapModel) || __0 is not IReadOnlyList<PlaceBuildingPayload> blueprint)
            return true;

        // The original payload is still owned by the action. Delay rebinding it until simulations are registered.
        foreach (var building in blueprint)
        {
            if (building.SerializedState == null)
                continue;
            batch.States.Add((__1, blueprint));
            break;
        }
        __result = batch.NoStates;
        return false;
    }

    private sealed class BuildingBatch
    {
        internal readonly ActionModifyIsland Action;
        internal readonly List<(IslandId Island, IReadOnlyList<PlaceBuildingPayload> Buildings)> States = new();
        internal readonly List<PlaceBuildingPayload> NoStates = new();
        private BunchEditScope _scope;
        private int _platforms;
        private readonly HashSet<SimulationNode> _neighbors = new();

        private readonly int _batchSize;

        internal BuildingBatch(ActionModifyIsland action)
        {
            Action = action;
            _batchSize = action.Data.Place.Count >= BatchSize ? BatchSize : MinimumPlatforms;
        }

        internal void BeginPlatform()
        {
            if (_platforms == _batchSize)
                Flush();
            if (_platforms == 0)
                _scope = ((IBunchEditor)Action.Map).StartBunchEdit();
            _platforms++;
        }

        internal void RestoreStates()
        {
            var layout = Action.Map.Layout;
            bool stockLayout = layout.GetType() == typeof(MapLayout);
            foreach (var (islandId, payload) in States)
            {
                if (!Action.Map.TryGetIsland(islandId, out var island))
                    continue;
                var origin = island.Position;
                foreach (var item in payload)
                {
                    if (item.SerializedState == null)
                        continue;
                    bool empty = BuildingEditOverhead.IsEmptyUndoState(item.SerializedState);
                    if (empty && stockLayout)
                    {
                        var position = item.Transform_I.Position.ToGlobal(in origin);
                        if (!layout.TryGetBuilding(in position, out var instance) || instance.State.As<ISimulationState>() == null)
                            continue;
                    }
                    if (!island.TryGetBuilding(in item.Transform_I.Position, out var building) ||
                        building.Definition != item.Definition || !building.Transform_I.Equals(item.Transform_I))
                        continue;
                    if (empty && building.State.As<ISimulationState>() == null)
                        continue;
                    _deserializeState(building, new PlaceBuildingPayload(islandId, item.Definition, item.Configuration, in item.Transform_I,
                        item.SerializedState, item.AdditionalDataSavegameVersion, item.ForceAllowPlace));
                }
            }
            States.Clear();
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
