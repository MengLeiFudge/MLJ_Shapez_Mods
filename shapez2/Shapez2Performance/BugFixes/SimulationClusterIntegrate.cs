using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core.Map.Simulation.Clustering;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SimulationClusterIntegrate
{
    internal const string DisableArgument = "--mlj-perf-original-cluster-integrate";

    private static Action<SimulationCluster, SimulationNode> _addChunks = null!;
    private static Action<SimulationCluster, int> _updateIndices = null!;
    private static AccessTools.FieldRef<SimulationCluster, bool> _hasValidUpdateOrder = null!;

    internal static void Install(PatchBatch batch)
    {
        Type cluster = typeof(SimulationCluster);
        MethodInfo integrate = PatchGuard.RequireMethod(cluster, nameof(SimulationCluster.IntegrateNode),
            new[] { typeof(SimulationNode) }, typeof(bool));
        MethodInfo addChunks = PatchGuard.RequireMethod(cluster, "AddChunks",
            new[] { typeof(SimulationNode) }, typeof(void));
        MethodInfo updateIndices = PatchGuard.RequireMethod(cluster, "UpdateIndices",
            new[] { typeof(int) }, typeof(void));
        PatchGuard.RequireField(cluster, "UpdateOrder", typeof(List<SimulationNode>));
        FieldInfo validOrder = PatchGuard.RequireField(cluster, "<HasValidUpdateOrder>k__BackingField", typeof(bool));
        PatchGuard.RequireBody(integrate, "get_HasValidUpdateOrder", "get_UpdatePriority", "UpdateIndex", "UpdateIndices", "AddChunks");
        PatchGuard.RequireBody(addChunks, "get_HasValidChunks", "get_NumOccupiedChunks", "GetOccupiedChunk");
        PatchGuard.RequireBody(updateIndices, "UpdateOrder", "UpdateIndex");

        _addChunks = AccessTools.MethodDelegate<Action<SimulationCluster, SimulationNode>>(addChunks);
        _updateIndices = AccessTools.MethodDelegate<Action<SimulationCluster, int>>(updateIndices);
        _hasValidUpdateOrder = AccessTools.FieldRefAccess<SimulationCluster, bool>(validOrder);
        batch.Patch(integrate, prefix: new HarmonyMethod(typeof(SimulationClusterIntegrate), nameof(Integrate)));
    }

    private static bool Integrate(SimulationCluster __instance, SimulationNode __0,
        List<SimulationNode> ___UpdateOrder, ref bool __result)
    {
        if (__0 == null || !_hasValidUpdateOrder(__instance))
            return true;

        __0.Cluster = __instance;
        int minDownstream = int.MaxValue;
        int maxUpstream = int.MinValue;
        var connectors = __0.Connectors;
        int count = ___UpdateOrder.Count;
        bool invalidIndex = false;

        for (int i = 0; i < connectors.Count; i++)
        {
            SimulationNodeConnector link = connectors[i];
            if (link == SimulationNodeConnector.Invalid)
                continue;
            SimulationNode neighbor = link.ConnectedNode;
            if (!ReferenceEquals(neighbor.Cluster, __instance))
                continue;
            int neighborIndex = neighbor.UpdateIndex;
            if ((uint)neighborIndex >= (uint)count)
            {
                invalidIndex = true;
                break;
            }

            if (__0.Simulation.GetConnector(i).UpdatePriority >= link.ConnectedConnector.UpdatePriority)
            {
                if (neighborIndex < minDownstream)
                    minDownstream = neighborIndex;
            }
            else if (neighborIndex > maxUpstream)
            {
                maxUpstream = neighborIndex;
            }
        }

        if (invalidIndex || maxUpstream >= minDownstream)
        {
            __0.UpdateIndex = count;
            ___UpdateOrder.Add(__0);
            SetHasValidUpdateOrder(__instance, false);
            _addChunks(__instance, __0);
            __result = false;
            return false;
        }

        if (minDownstream == int.MaxValue)
        {
            __0.UpdateIndex = count;
            ___UpdateOrder.Add(__0);
        }
        else
        {
            ___UpdateOrder.Insert(minDownstream, __0);
            _updateIndices(__instance, minDownstream);
        }

        _addChunks(__instance, __0);
        __result = true;
        return false;
    }

    private static void SetHasValidUpdateOrder(SimulationCluster cluster, bool value) =>
        _hasValidUpdateOrder(cluster) = value;
}
