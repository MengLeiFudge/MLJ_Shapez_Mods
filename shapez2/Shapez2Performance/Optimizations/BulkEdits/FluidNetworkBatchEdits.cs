using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Core.Pooling;
using Game.Core.BunchEditing;
using Game.Core.Coordinates;
using Game.Content.FluidNetwork.Prediction;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidNetworkBatchEdits
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-networks";
    private const int MinimumPipes = 128;
    private static PipeBatch<ConnectableFluidNetworkSimulation> _world = null!;
    private static PipeBatch<ConnectableFluidNetworkPredictionSimulation> _prediction = null!;
    [ThreadStatic] private static HashSet<ConnectableFluidNetwork>? _removedNetworks;

    internal static void Install(PatchBatch batch)
    {
        _world = new();
        _prediction = new();
        Type patch = typeof(FluidNetworkBatchEdits);
        var finish = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(Simulator), "FinishBunchEdit", Type.EmptyTypes, typeof(void)), "BunchEditSystems", "FinalizeBunchEditMode");
        batch.Patch(finish, prefix: new HarmonyMethod(patch, nameof(PrepareBatches)),
            finalizer: new HarmonyMethod(patch, nameof(RestoreRemovedNetworks)));
        foreach (Type network in new[] { typeof(ConnectableFluidNetworkSimulation), typeof(ConnectableFluidNetworkPredictionSimulation) })
        {
            batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(network, "TryRemoveConnector", new[] { typeof(GlobalTilePivot).MakeByRefType() }, typeof(bool)), "Connectors", "get_Pivot", "RemoveAt"), prefix: new HarmonyMethod(patch, nameof(SkipTransientConnectors)));
            batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(network, nameof(ConnectableFluidNetwork.Clear), Type.EmptyTypes, typeof(void)), "Connectors", "NetworkSimulation", "ConnectableFluidNetwork.Clear"), prefix: new HarmonyMethod(patch, nameof(ForgetClearedNetwork)));
        }
    }

    private static void PrepareBatches(List<IBunchEditSystem> ___BunchEditSystems, IReadOnlyMapLayout ___Layout,
        out HashSet<ConnectableFluidNetwork>? __state)
    {
        __state = _removedNetworks;
        _removedNetworks = null;
        foreach (var system in ___BunchEditSystems)
        {
            if (system is FluidNetworkSimulationSystem world)
                _world.Prepare(world, ___Layout);
            else if (system is FluidNetworkPredictionSimulationSystem prediction)
                _prediction.Prepare(prediction, ___Layout);
        }
    }

    private static bool SkipTransientConnectors(ConnectableFluidNetwork __instance, ref bool __result)
    {
        if (_removedNetworks?.Contains(__instance) != true)
            return true;

        // The original path unregisters the network first and clears its connectors when returning it to the pool.
        __result = true;
        return false;
    }

    private static void ForgetClearedNetwork(ConnectableFluidNetwork __instance) => _removedNetworks?.Remove(__instance);

    private static void RestoreRemovedNetworks(HashSet<ConnectableFluidNetwork>? __state) => _removedNetworks = __state;

    private sealed class PipeBatch<T> where T : class, IConnectableFluidNetworkSimulation, IPoolable
    {
        private readonly AccessTools.FieldRef<FluidNetworkSystem<T>, HashSet<BuildingInstance>> _adding =
            AccessTools.FieldRefAccess<FluidNetworkSystem<T>, HashSet<BuildingInstance>>(
            PatchGuard.RequireField(typeof(FluidNetworkSystem<T>), "BuildingsScheduledToAdd", typeof(HashSet<BuildingInstance>)));
        private readonly AccessTools.FieldRef<FluidNetworkSystem<T>, HashSet<BuildingInstance>> _removing =
            AccessTools.FieldRefAccess<FluidNetworkSystem<T>, HashSet<BuildingInstance>>(
            PatchGuard.RequireField(typeof(FluidNetworkSystem<T>), "BuildingsScheduledToRemove", typeof(HashSet<BuildingInstance>)));
        private readonly AccessTools.FieldRef<FluidNetworkSystem<T>, Dictionary<GlobalTilePivot, T>> _byPivot =
            AccessTools.FieldRefAccess<FluidNetworkSystem<T>, Dictionary<GlobalTilePivot, T>>(
            PatchGuard.RequireField(typeof(FluidNetworkSystem<T>), "NetworkByJunctionPivot", typeof(Dictionary<GlobalTilePivot, T>)));

        internal void Prepare(FluidNetworkSystem<T> system, IReadOnlyMapLayout layout)
        {
            var adding = _adding(system);
            var removing = _removing(system);
            var existing = _byPivot(system);
            if (removing.Count == 0 && adding.Count >= MinimumPipes)
                OrderPlacement(adding, existing, layout);
            else if (adding.Count == 0 && removing.Count >= MinimumPipes)
                MarkWholeNetworks(removing, existing);
        }

        private static void MarkWholeNetworks(HashSet<BuildingInstance> removing, Dictionary<GlobalTilePivot, T> existing)
        {
            var counts = new Dictionary<ConnectableFluidNetwork, int>();
            foreach (var building in removing)
            {
                var junctions = Junctions(building);
                if (junctions.Count == 0 || !existing.TryGetValue(junctions[0].Pivot(in building.Transform), out T network) ||
                    network is not ConnectableFluidNetwork concrete || concrete.GetType() != typeof(T) ||
                    concrete.Buildings.Count < MinimumPipes || !concrete.Buildings.Contains(building))
                    continue;
                counts.TryGetValue(concrete, out int count);
                counts[concrete] = count + 1;
            }

            foreach (var pair in counts)
                if (pair.Value == pair.Key.Buildings.Count)
                    (_removedNetworks ??= new()).Add(pair.Key);
        }

        private static bool HasDevicePort(BuildingInstance building, GlobalTilePivot pivot)
        {
#pragma warning disable CS0618
            foreach (var connector in building.Definition.ConnectorData.BuildingConnectorsOfType<BuildingFluidIO>())
#pragma warning restore CS0618
                if (connector is BuildingFluidInput or BuildingFluidOutput && connector.Pivot(in building.Transform) == pivot)
                    return true;
            return false;
        }

        private static IReadOnlyList<BuildingFluidJunction> Junctions(BuildingInstance building)
        {
            // Match FluidNetworkSystem.TryGetJunction for custom building definitions as well.
#pragma warning disable CS0618
            return building.Definition.ConnectorData.BuildingConnectorsOfType<BuildingFluidJunction>();
#pragma warning restore CS0618
        }

        private static void OrderPlacement(HashSet<BuildingInstance> pending, Dictionary<GlobalTilePivot, T> existing,
            IReadOnlyMapLayout layout)
        {
            BuildingInstance[] buildings = pending.ToArray();
            var pivotOwners = new Dictionary<GlobalTilePivot, int>(buildings.Length);
            var neighbors = new List<GlobalTilePivot>(buildings.Length);
            var offsets = new int[buildings.Length + 1];
            var touchesExisting = new bool[buildings.Length];
            for (int i = 0; i < buildings.Length; i++)
            {
                var building = buildings[i];
                var junctions = Junctions(building);
                if (junctions.Count == 0)
                    return;
                foreach (var junction in junctions)
                {
                    var pivot = junction.Pivot(in building.Transform);
                    var neighbor = pivot.CounterpartConnector();
                    if (!pivotOwners.TryAdd(pivot, i))
                        return;
                    touchesExisting[i] |= existing.ContainsKey(pivot) || existing.ContainsKey(neighbor);
                    neighbors.Add(neighbor);
                }
                offsets[i + 1] = neighbors.Count;
            }

            // Grow one network at a time so that a new pipe never has to merge two partly built networks.
            var order = new int[buildings.Length];
            var seen = new bool[buildings.Length];
            var reordered = new int[buildings.Length];
            for (int i = 0; i < reordered.Length; i++)
                reordered[i] = i;
            var positions = new List<int>();
            bool changed = false;
            int next = 0, count = 0;
            for (int root = 0; root < buildings.Length; root++)
            {
                if (seen[root])
                    continue;
                int start = count;
                bool touchesOldNetwork = false;
                seen[root] = true;
                order[count++] = root;
                int attachedPorts = 0;
                while (next < count)
                {
                    int current = order[next++];
                    touchesOldNetwork |= touchesExisting[current];
                    for (int p = offsets[current]; p < offsets[current + 1]; p++)
                    {
                        var neighbor = neighbors[p];
                        if (!pivotOwners.TryGetValue(neighbor, out int connected))
                        {
                            // Multiple connected devices can make registration order observable in the fluid simulation.
                            if (layout.TryGetBuilding(neighbor.Position, out var device) &&
                                HasDevicePort(device, neighbor))
                                attachedPorts++;
                            continue;
                        }
                        if (seen[connected])
                            continue;
                        seen[connected] = true;
                        order[count++] = connected;
                    }
                }
                if (touchesOldNetwork || attachedPorts > 1 || count - start < MinimumPipes)
                    continue;

                // Replace only this component's original positions. Other networks keep their exact registration order.
                positions.Clear();
                for (int i = start; i < count; i++)
                    positions.Add(order[i]);
                positions.Sort();
                for (int i = 0; i < positions.Count; i++)
                {
                    changed |= positions[i] != order[start + i];
                    reordered[positions[i]] = order[start + i];
                }
            }

            if (!changed)
                return;
            // Unity's Mono HashSet enumerates slots in insertion order after Clear.
            pending.Clear();
            foreach (int index in reordered)
                pending.Add(buildings[index]);
        }
    }
}
