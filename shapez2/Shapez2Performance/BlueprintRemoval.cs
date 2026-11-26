using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-removal";
    private const int MinimumClusterSize = 128;
    private static readonly AccessTools.FieldRef<SimulationCluster, List<SimulationNode>> UpdateOrder =
        AccessTools.FieldRefAccess<SimulationCluster, List<SimulationNode>>("UpdateOrder");
    private static Func<SimulationCluster, bool> _hasValidOrder = null!;
    [ThreadStatic] private static Dictionary<SimulationCluster, int>? _firstLiveNodes;
    [ThreadStatic] private static MapLayout? _deletingLayout;

    internal static bool IsBulkRemoval => _firstLiveNodes != null;

    internal static void Install(Harmony harmony)
    {
        Type graph = typeof(SimulationGraph);
        Type patch = typeof(BlueprintRemoval);
        _hasValidOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(Method(typeof(SimulationCluster), "get_HasValidUpdateOrder"));
        var remove = Method(graph, "ExecuteRemove");
        var remember = Method(patch, nameof(UseRemovalCursor));
        var delete = Method(typeof(ActionModifyIsland), "ExecuteDelete");
        var deleteBuildings = Method(typeof(ActionModifyBuildings), "ExecuteInternal");
        var deleteIsland = Method(typeof(Map), nameof(Map.DeleteIsland));
        var removeBuilding = Method(typeof(MapLayout), nameof(MapLayout.RemoveBuilding));
        harmony.Patch(remove, transpiler: new HarmonyMethod(remember));
        try
        {
            harmony.Patch(delete, prefix: new HarmonyMethod(patch, nameof(Begin)),
                finalizer: new HarmonyMethod(patch, nameof(End)));
            harmony.Patch(deleteBuildings, prefix: new HarmonyMethod(patch, nameof(BeginBuildings)),
                finalizer: new HarmonyMethod(patch, nameof(End)));
            if (Environment.GetCommandLineArgs().Contains("--mlj-perf-original-platform-layout-delete", StringComparer.Ordinal))
                return;
            harmony.Patch(deleteIsland, prefix: new HarmonyMethod(patch, nameof(BeginIsland)),
                finalizer: new HarmonyMethod(patch, nameof(EndIsland)));
            harmony.Patch(removeBuilding, prefix: new HarmonyMethod(patch, nameof(RemoveFromIsland)));
        }
        catch
        {
            harmony.Unpatch(remove, remember);
            harmony.Unpatch(delete, Method(patch, nameof(Begin)));
            harmony.Unpatch(delete, Method(patch, nameof(End)));
            harmony.Unpatch(deleteBuildings, Method(patch, nameof(BeginBuildings)));
            harmony.Unpatch(deleteBuildings, Method(patch, nameof(End)));
            harmony.Unpatch(deleteIsland, Method(patch, nameof(BeginIsland)));
            harmony.Unpatch(deleteIsland, Method(patch, nameof(EndIsland)));
            harmony.Unpatch(removeBuilding, Method(patch, nameof(RemoveFromIsland)));
            throw;
        }
    }

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void Begin(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data,
        out Dictionary<SimulationCluster, int>? __state)
    {
        __state = _firstLiveNodes;
        _firstLiveNodes = BulkMapEdits.IsLargeDeletion(__instance.Map, ___Data) ? new() : null;
    }

    private static void BeginBuildings(ModifyBuildingsPayload ___Data, bool ___UseBunchEditMode,
        out Dictionary<SimulationCluster, int>? __state)
    {
        __state = _firstLiveNodes;
        _firstLiveNodes = ___UseBunchEditMode && ___Data.Place.Count == 0 && ___Data.Delete.Count >= BulkMapEdits.MinimumBuildings
            ? new() : null;
    }

    private static void End(Dictionary<SimulationCluster, int>? __state) => _firstLiveNodes = __state;

    private static void BeginIsland(Map __instance, out MapLayout? __state)
    {
        __state = _deletingLayout;
        _deletingLayout = _firstLiveNodes == null ? null : __instance.Layout as MapLayout;
    }

    private static void EndIsland(MapLayout? __state) => _deletingLayout = __state;

    private static bool RemoveFromIsland(MapLayout __instance, BuildingInstance __0,
        Dictionary<GlobalTileCoordinate, BuildingInstance> ___BuildingsByPosition,
        MultiRegisterEvent<BuildingInstance> ____OnBuildingRemoved, ILogger ___Logger)
    {
        if (!ReferenceEquals(_deletingLayout, __instance))
            return true;

        TileVector[] tiles = __0.Definition.CustomData.Get<IBuildingConnectorData>().Tiles;
        ____OnBuildingRemoved.InvokeSafe(__0, ___Logger);
        GlobalTileTransform transform = __0.Transform;
        foreach (TileVector tile in tiles)
        {
            GlobalTileCoordinate key = tile.ToGlobal(in transform);
            if (!___BuildingsByPosition.Remove(key, out var occupant))
                throw new InvalidOperationException($"找不到要拆除的建筑占用格 {key}。");
            if (__0 != occupant)
            {
                ___BuildingsByPosition.Add(key, occupant);
                throw new InvalidOperationException($"要拆除的建筑与占用格 {key} 的记录不一致。");
            }
        }
        return false;
    }

    private static IEnumerable<CodeInstruction> UseRemovalCursor(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo original = Method(typeof(SimulationGraph), "IsClusterEmpty");
        int index = body.FindIndex(op => op.Calls(original));
        if (index < 0 || body.Count(op => op.Calls(original)) != 1)
            throw new InvalidOperationException("找不到删除模拟节点后的空簇判断。");
        body[index].operand = Method(typeof(BlueprintRemoval), nameof(IsEmpty));
        return body;
    }

    private static bool IsEmpty(SimulationCluster cluster)
    {
        List<SimulationNode> nodes = UpdateOrder(cluster);
        if (_hasValidOrder(cluster))
            return nodes.Count == 0;

        Dictionary<SimulationCluster, int>? cursors = nodes.Count >= MinimumClusterSize ? _firstLiveNodes : null;
        int index = 0;
        if (cursors != null)
            cursors.TryGetValue(cluster, out index);
        // Dirty clusters leave null slots until the batch closes. Follow the first surviving node.
        while (index < nodes.Count && nodes[index] == null)
            index++;
        if (index == nodes.Count)
        {
            cursors?.Remove(cluster);
            return true;
        }
        if (cursors != null)
            cursors[cluster] = index;
        return false;
    }
}
