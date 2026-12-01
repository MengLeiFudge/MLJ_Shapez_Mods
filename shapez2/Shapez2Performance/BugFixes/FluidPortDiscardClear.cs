using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortDiscardClear
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-discard-clear";

    internal static void Install(Harmony harmony) => harmony.Patch(
        AccessTools.DeclaredMethod(typeof(FluidPortDiscardSimulation), nameof(FluidPortDiscardSimulation.ClearContent)),
        postfix: new HarmonyMethod(typeof(FluidPortDiscardClear), nameof(ClearLaunch)));

    private static void ClearLaunch(FluidPortDiscardSimulation __instance) => __instance.LaunchSimulation.ClearContent();
}
