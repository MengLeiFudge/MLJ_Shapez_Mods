using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Content.FluidNetwork.Prediction;
using Game.Core.Coordinates;
using Game.Core.Fluids;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidConnectorIndex
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-connector-index";
    private const int MinimumConnectors = 128;

    internal static void Install(Harmony harmony)
    {
        InstallPortMethods<FluidNetworkConnector>(harmony, typeof(ConnectableFluidNetworkSimulation), nameof(RemoveWorld));
        InstallPortMethods<FluidNetworkPredictionConnector>(harmony, typeof(ConnectableFluidNetworkPredictionSimulation), nameof(RemovePrediction));
    }

    private static void InstallPortMethods<T>(Harmony harmony, Type owner, string remove)
    {
        Type index = typeof(Ports<T>);
        harmony.Patch(AccessTools.DeclaredMethod(owner, "CreateConnector"), transpiler: new HarmonyMethod(index, nameof(Ports<T>.TrackAppend)));
        harmony.Patch(AccessTools.DeclaredMethod(owner, "TryRemoveConnector"), prefix: new HarmonyMethod(typeof(FluidConnectorIndex), remove) { priority = Priority.Low });
        harmony.Patch(AccessTools.DeclaredMethod(owner, nameof(ConnectableFluidNetwork.Clear)), prefix: new HarmonyMethod(index, nameof(Ports<T>.Reset)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(owner, nameof(ConnectableFluidNetwork.NumConnectors)), prefix: new HarmonyMethod(index, nameof(Ports<T>.Count)));
        harmony.Patch(AccessTools.DeclaredMethod(owner, nameof(ConnectableFluidNetwork.GetConnector)), prefix: new HarmonyMethod(index, nameof(Ports<T>.Flush)));
    }

    private static bool RemoveWorld(in GlobalTilePivot __0, List<FluidNetworkConnector> ___Connectors, ref bool __result)
    {
        if (!Ports<FluidNetworkConnector>.TryIndex(___Connectors, static port => port.Pivot, out var index))
            return true;
        __result = index!.Remove(__0, out _);
        return false;
    }

    private static bool RemovePrediction(in GlobalTilePivot __0, List<FluidNetworkPredictionConnector> ___Connectors,
        FluidNetworkPredictionSimulation ___NetworkSimulation, ref bool __result)
    {
        if (!Ports<FluidNetworkPredictionConnector>.TryIndex(___Connectors, static port => port.Pivot, out var index))
            return true;
        __result = index!.Remove(__0, out var port);
        if (__result)
        {
            ___NetworkSimulation.RemoveReceiver(port.Receiver);
            ___NetworkSimulation.RemoveProvider(port.Provider);
        }
        return false;
    }

    private sealed class Ports<T>
    {
        private static readonly ConditionalWeakTable<List<T>, Ports<T>> Indices = new();
        private readonly Dictionary<GlobalTilePivot, LinkedListNode<T>> _byPivot = new();
        private readonly LinkedList<T> _ordered = new();
        private readonly Func<T, GlobalTilePivot> _pivot;
        private bool _dirty;

        private Ports(Func<T, GlobalTilePivot> pivot) => _pivot = pivot;

        internal static bool TryIndex(List<T> list, Func<T, GlobalTilePivot> pivot, out Ports<T>? index)
        {
            if (Indices.TryGetValue(list, out index))
                return true;
            if (list.Count < MinimumConnectors)
                return false;
            var created = new Ports<T>(pivot);
            foreach (T port in list)
            {
                GlobalTilePivot key = pivot(port);
                if (created._byPivot.ContainsKey(key))
                    return false;
                created._byPivot.Add(key, created._ordered.AddLast(port));
            }
            Indices.Add(list, created);
            index = created;
            return true;
        }

        internal bool Remove(GlobalTilePivot pivot, out T value)
        {
            value = default!;
            if (!_byPivot.Remove(pivot, out var port))
                return false;
            value = port.Value;
            _ordered.Remove(port);
            _dirty = true;
            return true;
        }

        private static void Append(List<T> list, T port)
        {
            if (!Indices.TryGetValue(list, out var index))
            {
                list.Add(port);
                return;
            }
            GlobalTilePivot pivot = index._pivot(port);
            if (index._byPivot.ContainsKey(pivot))
            {
                Flush(list);
                Indices.Remove(list);
                list.Add(port);
                return;
            }
            index._byPivot.Add(pivot, index._ordered.AddLast(port));
            index._dirty = true;
        }

        internal static bool Count(List<T> ___Connectors, ref int __result)
        {
            if (!Indices.TryGetValue(___Connectors, out var index))
                return true;
            __result = index._ordered.Count;
            return false;
        }

        internal static void Flush(List<T> ___Connectors)
        {
            if (!Indices.TryGetValue(___Connectors, out var index) || !index._dirty)
                return;
            ___Connectors.Clear();
            ___Connectors.AddRange(index._ordered);
            index._dirty = false;
        }

        internal static void Reset(List<T> ___Connectors) => Indices.Remove(___Connectors);

        internal static IEnumerable<CodeInstruction> TrackAppend(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var add = AccessTools.DeclaredMethod(typeof(List<T>), nameof(List<T>.Add));
            var calls = body.Where(op => op.Calls(add)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException("找不到管网端口的追加调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = AccessTools.DeclaredMethod(typeof(Ports<T>), nameof(Append));
            return body;
        }
    }
}
