using System;
using System.Collections.Generic;
using Game.Content.Features.Fluids;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidTickAllocation
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-tick-allocation";

    internal static void Install(Harmony harmony)
    {
        Type patch = typeof(FluidTickAllocation);
        var gather = AccessTools.DeclaredMethod(typeof(FluidNetworkSimulation), "GatherFluid");
        var supply = AccessTools.DeclaredMethod(typeof(FluidNetworkSimulation), "SupplyFluid");
        harmony.Patch(gather, prefix: new HarmonyMethod(patch, nameof(GatherSingle)));
        harmony.Patch(supply, prefix: new HarmonyMethod(patch, nameof(SupplySingle)));
    }

    private static bool GatherSingle(FluidNetworkSimulation __instance, FluidUnit __0, HashSet<IFluidProvider> __1,
        Ticks ___DeltaTime_T, ref FluidUnit __result)
    {
        if (__1.Count > 1)
            return true;
        __result = FluidUnit.Zero;
        foreach (var provider in __1)
        {
            FluidUnit taken = provider.TryTake(__instance.Fluid, __0 / 1, ___DeltaTime_T);
            __result = __0 - (__0 - taken);
        }
        return false;
    }

    private static bool SupplySingle(FluidNetworkSimulation __instance, FluidUnit __0, HashSet<IFluidReceiver> __1,
        Ticks ___DeltaTime_T, ref FluidUnit __result)
    {
        if (__1.Count > 1)
            return true;
        __result = __0;
        if (__0 != FluidUnit.Zero)
            foreach (var receiver in __1)
                __result -= receiver.TryGive(__instance.Fluid, __0 / 1, ___DeltaTime_T);
        return false;
    }
}
