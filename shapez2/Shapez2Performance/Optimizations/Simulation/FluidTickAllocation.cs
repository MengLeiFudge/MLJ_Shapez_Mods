using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Content.Features.Fluids;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidTickAllocation
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-tick-allocation";
    private const int InsertionSortThreshold = 16;

    [ThreadStatic] private static Sample<IFluidProvider>[]? _providerScratch;
    [ThreadStatic] private static Sample<IFluidReceiver>[]? _receiverScratch;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(FluidTickAllocation);
        MethodInfo gather = PatchGuard.RequireMethod(typeof(FluidNetworkSimulation), "GatherFluid",
            new[] { typeof(FluidUnit), typeof(HashSet<IFluidProvider>) }, typeof(FluidUnit));
        MethodInfo supply = PatchGuard.RequireMethod(typeof(FluidNetworkSimulation), "SupplyFluid",
            new[] { typeof(FluidUnit), typeof(HashSet<IFluidReceiver>) }, typeof(FluidUnit));
        // 前缀按名注入 DeltaTime_T 字段，先确认字段名与类型未变。
        PatchGuard.RequireField(typeof(FluidNetworkSimulation), "DeltaTime_T", typeof(Ticks));

        batch.Patch(PatchGuard.RequireBody(gather, "Sort", "TryTake"),
            prefix: new HarmonyMethod(patch, nameof(GatherFast)));
        batch.Patch(PatchGuard.RequireBody(supply, "Sort", "TryGive"),
            prefix: new HarmonyMethod(patch, nameof(SupplyFast)));
    }

    private static bool GatherFast(FluidNetworkSimulation __instance, FluidUnit __0, HashSet<IFluidProvider> __1,
        Ticks ___DeltaTime_T, ref FluidUnit __result)
    {
        int count = __1.Count;
        if (count == 0)
        {
            __result = FluidUnit.Zero;
            return false;
        }
        IFluid fluid = __instance.Fluid;
        if (count == 1)
        {
            __result = FluidUnit.Zero;
            foreach (var provider in __1)
            {
                FluidUnit taken = provider.TryTake(fluid, __0 / 1, ___DeltaTime_T);
                __result = __0 - (__0 - taken);
            }
            return false;
        }

        var buffer = EnsureCapacity(ref _providerScratch, count);
        int index = 0;
        bool sorted = true;
        // Mono 的大数组排序会交换同权端口，影响最后一份余量的归属。
        bool reorderEqual = count > InsertionSortThreshold;
        FluidUnit previous = default;
        foreach (var provider in __1)
        {
            FluidUnit supply = provider.CurrentSupply(fluid, ___DeltaTime_T);
            if (index > 0 && (supply < previous || (reorderEqual && supply == previous)))
                sorted = false;
            previous = supply;
            buffer[index++] = new Sample<IFluidProvider>(provider, supply);
        }

        if (!sorted)
            Sort(buffer, index);

        FluidUnit remaining = __0;
        for (int i = 0; i < index; i++)
        {
            FluidUnit taken = buffer[i].Port.TryTake(fluid, remaining / (index - i), ___DeltaTime_T);
            remaining -= taken;
            buffer[i] = default;
        }
        __result = __0 - remaining;
        return false;
    }

    private static bool SupplyFast(FluidNetworkSimulation __instance, FluidUnit __0, HashSet<IFluidReceiver> __1,
        Ticks ___DeltaTime_T, ref FluidUnit __result)
    {
        int count = __1.Count;
        if (count == 0 || __0 == FluidUnit.Zero)
        {
            __result = __0;
            return false;
        }
        IFluid fluid = __instance.Fluid;
        if (count == 1)
        {
            FluidUnit remainingSingle = __0;
            foreach (var receiver in __1)
                remainingSingle -= receiver.TryGive(fluid, remainingSingle / 1, ___DeltaTime_T);
            __result = remainingSingle;
            return false;
        }

        var buffer = EnsureCapacity(ref _receiverScratch, count);
        int index = 0;
        bool sorted = true;
        bool reorderEqual = count > InsertionSortThreshold;
        FluidUnit previous = default;
        foreach (var receiver in __1)
        {
            FluidUnit demand = receiver.CurrentDemand(fluid, ___DeltaTime_T);
            if (index > 0 && (demand < previous || (reorderEqual && demand == previous)))
                sorted = false;
            previous = demand;
            buffer[index++] = new Sample<IFluidReceiver>(receiver, demand);
        }

        if (!sorted)
            Sort(buffer, index);

        FluidUnit remaining = __0;
        int i = 0;
        for (; i < index; i++)
        {
            if (remaining == FluidUnit.Zero)
                break;
            FluidUnit given = buffer[i].Port.TryGive(fluid, remaining / (index - i), ___DeltaTime_T);
            remaining -= given;
            buffer[i] = default;
        }
        for (; i < index; i++)
            buffer[i] = default;

        __result = remaining;
        return false;
    }

    private static T[] EnsureCapacity<T>(ref T[]? scratch, int count)
    {
        if (scratch == null || scratch.Length < count)
        {
            int size = scratch == null ? 16 : scratch.Length;
            while (size < count)
                size <<= 1;
            scratch = new T[size];
        }
        return scratch;
    }

    private static void Sort<T>(Sample<T>[] items, int count)
    {
        if (count <= InsertionSortThreshold)
        {
            for (int i = 1; i < count; i++)
            {
                Sample<T> key = items[i];
                int j = i - 1;
                while (j >= 0 && key.Amount < items[j].Amount)
                {
                    items[j + 1] = items[j];
                    j--;
                }
                items[j + 1] = key;
            }
            return;
        }
        Array.Sort(items, 0, count, SampleComparer<T>.Instance);
    }

    private readonly struct Sample<T>
    {
        internal readonly T Port;
        internal readonly FluidUnit Amount;

        internal Sample(T port, FluidUnit amount) => (Port, Amount) = (port, amount);
    }

    private sealed class SampleComparer<T> : IComparer<Sample<T>>
    {
        internal static readonly SampleComparer<T> Instance = new();
        public int Compare(Sample<T> x, Sample<T> y) => x.Amount.CompareTo(y.Amount);
    }
}
