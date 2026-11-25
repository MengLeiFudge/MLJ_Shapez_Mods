using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-removal";
    private const int MinimumPlatforms = 32;
    private const int MinimumClusterSize = 128;
    private static readonly AccessTools.FieldRef<SimulationCluster, List<SimulationNode>> UpdateOrder =
        AccessTools.FieldRefAccess<SimulationCluster, List<SimulationNode>>("UpdateOrder");
    private static Func<SimulationCluster, bool> _hasValidOrder = null!;
    [ThreadStatic] private static Dictionary<SimulationCluster, int>? _firstLiveNodes;

    internal static void Install(Harmony harmony)
    {
        Type graph = typeof(SimulationGraph);
        Type patch = typeof(BlueprintRemoval);
        _hasValidOrder = AccessTools.MethodDelegate<Func<SimulationCluster, bool>>(Method(typeof(SimulationCluster), "get_HasValidUpdateOrder"));
        var remove = Method(graph, "ExecuteRemove");
        var remember = Method(patch, nameof(UseRemovalCursor));
        var delete = Method(typeof(ActionModifyIsland), "ExecuteDelete");
        harmony.Patch(remove, transpiler: new HarmonyMethod(remember));
        try
        {
            harmony.Patch(delete, prefix: new HarmonyMethod(patch, nameof(Begin)),
                finalizer: new HarmonyMethod(patch, nameof(End)));
        }
        catch
        {
            harmony.Unpatch(remove, remember);
            throw;
        }
    }

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void Begin(ActionModifyIsland.Payload ___Data, out Dictionary<SimulationCluster, int>? __state)
    {
        __state = _firstLiveNodes;
        _firstLiveNodes = ___Data.Delete.Count >= MinimumPlatforms ? new Dictionary<SimulationCluster, int>() : null;
    }

    private static void End(Dictionary<SimulationCluster, int>? __state) => _firstLiveNodes = __state;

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
