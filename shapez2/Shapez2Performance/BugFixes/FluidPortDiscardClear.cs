using System;
using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortDiscardClear
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-discard-clear";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo clear = PatchGuard.RequireMethod(typeof(FluidPortDiscardSimulation),
            nameof(FluidPortDiscardSimulation.ClearContent), Type.EmptyTypes, typeof(void));
        PatchGuard.RequireField(typeof(FluidPortDiscardSimulation), "LaunchSimulation",
            typeof(FluidPackageLaunchSimulation));
        PatchGuard.RequireMethod(typeof(FluidPackageLaunchSimulation), nameof(FluidPackageLaunchSimulation.ClearContent),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(clear, "State", "get_InputContainer", "Clear");

        batch.Patch(clear, postfix: new HarmonyMethod(typeof(FluidPortDiscardClear), nameof(ClearLaunch)));
    }

    private static void ClearLaunch(FluidPortDiscardSimulation __instance) => __instance.LaunchSimulation.ClearContent();
}
