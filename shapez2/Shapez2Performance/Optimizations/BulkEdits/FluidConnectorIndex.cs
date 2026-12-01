using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Content.Features.Predictions;
using Game.Content.FluidNetwork.Prediction;
using Game.Core.Coordinates;
using Game.Core.Fluids;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidConnectorIndex
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-connector-index";
    private const int MinimumConnectors = 128;
    private static AccessTools.FieldRef<FluidNetworkPredictionSimulation, List<ItemPredictionReceiver>> _receivers = null!;
    private static AccessTools.FieldRef<FluidNetworkPredictionSimulation, List<ItemPredictionProvider>> _providers = null!;

    internal static void Install(PatchBatch batch)
    {
        _receivers = AccessTools.FieldRefAccess<FluidNetworkPredictionSimulation, List<ItemPredictionReceiver>>(
            PatchGuard.RequireField(typeof(FluidNetworkPredictionSimulation), "Receivers", typeof(List<ItemPredictionReceiver>)));
        _providers = AccessTools.FieldRefAccess<FluidNetworkPredictionSimulation, List<ItemPredictionProvider>>(
            PatchGuard.RequireField(typeof(FluidNetworkPredictionSimulation), "Providers", typeof(List<ItemPredictionProvider>)));
        InstallPortMethods(batch, typeof(ConnectableFluidNetworkSimulation), nameof(RemoveWorld),
            static (FluidNetworkConnector port) => port.Pivot);
        InstallPortMethods(batch, typeof(ConnectableFluidNetworkPredictionSimulation), nameof(RemovePrediction),
            static (FluidNetworkPredictionConnector port) => port.Pivot);
    }

    private static void InstallPortMethods<T>(PatchBatch batch, Type owner, string remove, Func<T, GlobalTilePivot> pivot)
    {
        Type index = typeof(Ports<T>);
        Ports<T>.Pivot = pivot;
        MethodInfo create = PatchGuard.RequireMethod(owner, "CreateConnector",
            new[] { typeof(GlobalTilePivot).MakeByRefType() }, typeof(void));
        MethodInfo delete = PatchGuard.RequireMethod(owner, "TryRemoveConnector",
            new[] { typeof(GlobalTilePivot).MakeByRefType() }, typeof(bool));
        MethodInfo clear = PatchGuard.RequireMethod(owner, nameof(ConnectableFluidNetwork.Clear),
            Type.EmptyTypes, typeof(void));

        PatchGuard.RequireBody(create, "Connectors", "Add");
        PatchGuard.RequireBody(delete, "Connectors", "RemoveAt");
        PatchGuard.RequireBody(clear, "Connectors", "Clear");

        batch.Patch(create, transpiler: new HarmonyMethod(index, nameof(Ports<T>.TrackAppend)));
        batch.Patch(delete, prefix: new HarmonyMethod(typeof(FluidConnectorIndex), remove) { priority = Priority.Low });
        batch.Patch(clear, prefix: new HarmonyMethod(index, nameof(Ports<T>.Reset)));
    }

    private static bool RemoveWorld(in GlobalTilePivot __0, List<FluidNetworkConnector> ___Connectors, ref bool __result)
    {
        if (!Ports<FluidNetworkConnector>.TryFind(___Connectors, __0, out var index, out int position))
            return true;
        __result = position >= 0;
        if (__result)
            Ports<FluidNetworkConnector>.Remove(___Connectors, index!, __0, position);
        return false;
    }

    private static bool RemovePrediction(in GlobalTilePivot __0, List<FluidNetworkPredictionConnector> ___Connectors,
        FluidNetworkPredictionSimulation ___NetworkSimulation, ref bool __result)
    {
        if (!Ports<FluidNetworkPredictionConnector>.TryFind(___Connectors, __0, out var index, out int position))
            return true;
        if (position < 0)
        {
            __result = false;
            return false;
        }

        var port = ___Connectors[position];
        var receivers = _receivers(___NetworkSimulation);
        var providers = _providers(___NetworkSimulation);
        int count = ___Connectors.Count;
        if (receivers.Count != count || providers.Count != count || receivers[position] != port.Receiver || providers[position] != port.Provider)
        {
            Ports<FluidNetworkPredictionConnector>.Reset(___Connectors);
            return true;
        }

        // Prediction checks fluid identity and sends the same result to every provider.
        SwapRemove(receivers, position);
        SwapRemove(providers, position);
        Ports<FluidNetworkPredictionConnector>.Remove(___Connectors, index!, __0, position);
        __result = true;
        return false;
    }

    private static void SwapRemove<T>(List<T> list, int position)
    {
        int last = list.Count - 1;
        if (position != last)
            list[position] = list[last];
        list.RemoveAt(last);
    }

    private static class Ports<T>
    {
        internal static Func<T, GlobalTilePivot> Pivot = null!;
        private static readonly ConditionalWeakTable<List<T>, Dictionary<GlobalTilePivot, int>> Indices = new();

        internal static bool TryFind(List<T> list, GlobalTilePivot pivot, out Dictionary<GlobalTilePivot, int>? index, out int position)
        {
            position = -1;
            if (!Indices.TryGetValue(list, out index))
            {
                if (list.Count < MinimumConnectors)
                    return false;
                index = new Dictionary<GlobalTilePivot, int>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    if (!index.TryAdd(Pivot(list[i]), i))
                        return false;
                Indices.Add(list, index);
            }
            if (!index.TryGetValue(pivot, out position))
                position = -1;
            if (index.Count == list.Count && (position < 0 || ((uint)position < (uint)list.Count && Pivot(list[position]) == pivot)))
                return true;

            Reset(list);
            return false;
        }

        internal static void Remove(List<T> list, Dictionary<GlobalTilePivot, int> index, GlobalTilePivot pivot, int position)
        {
            index.Remove(pivot);
            SwapRemove(list, position);
            if (position < list.Count)
                index[Pivot(list[position])] = position;
        }

        private static void Append(List<T> list, T port)
        {
            if (Indices.TryGetValue(list, out var index) && !index.TryAdd(Pivot(port), list.Count))
                Reset(list);
            list.Add(port);
        }

        internal static void Reset(List<T> ___Connectors) => Indices.Remove(___Connectors);

        internal static IEnumerable<CodeInstruction> TrackAppend(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var add = PatchGuard.RequireMethod(typeof(List<T>), nameof(List<T>.Add), new[] { typeof(T) }, typeof(void));
            var calls = body.Where(op => op.Calls(add)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException("找不到管网端口的追加调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = PatchGuard.RequireOwnedHook(typeof(Ports<T>), nameof(Append));
            return body;
        }
    }
}
