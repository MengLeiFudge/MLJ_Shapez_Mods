using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortTiming
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-transfer";
    private static AccessTools.FieldRef<FluidPackageLaunchSimulation, IFluidPackageReceiver> _receiver = null!;

    internal static void Install(Harmony harmony)
    {
        _receiver = AccessTools.FieldRefAccess<FluidPackageLaunchSimulation, IFluidPackageReceiver>("PackageReceiver");
        Patch(typeof(FluidPortTransferSimulation), nameof(UpdatePair));
        Patch(typeof(SpaceFluidPortSenderSimulation), nameof(UpdateSpaceSender));
        Patch(typeof(FluidPortDiscardSimulation), nameof(UpdateDiscard));

        void Patch(System.Type simulation, string patch) => harmony.Patch(
            AccessTools.DeclaredMethod(simulation, "Update", new[] { typeof(Ticks), typeof(Ticks) }),
            prefix: new HarmonyMethod(typeof(FluidPortTiming), patch) { priority = Priority.Low });
    }

    private static bool UpdatePair(FluidPortTransferSimulation __instance, Ticks deltaTicks, Ticks ___LaunchDuration_T)
    {
        if (___LaunchDuration_T <= Ticks.Zero || __instance.PackagingSize <= FluidUnit.Zero)
            return true;
        __instance.FluidPortReceiver.Update(deltaTicks);
        Advance(__instance.LaunchSimulation, __instance.FluidPortSender, __instance.PackagingSize, ___LaunchDuration_T, deltaTicks);
        return false;
    }

    private static bool UpdateSpaceSender(SpaceFluidPortSenderSimulation __instance, Ticks deltaTicks, Ticks ___LaunchDuration_T)
    {
        if (___LaunchDuration_T <= Ticks.Zero || __instance.PackagingSize <= FluidUnit.Zero)
            return true;
        __instance.BufferInput.UpdateInput(deltaTicks);
        Advance(__instance.LaunchSimulation, __instance.FluidContainer, __instance.PackagingSize, ___LaunchDuration_T, deltaTicks);
        return false;
    }

    private static bool UpdateDiscard(FluidPortDiscardSimulation __instance, Ticks deltaTicks, Ticks ___LaunchDuration_T)
    {
        if (___LaunchDuration_T <= Ticks.Zero || __instance.PackagingSize <= FluidUnit.Zero)
            return true;
        Advance(__instance.LaunchSimulation, __instance.FluidPortSender, __instance.PackagingSize, ___LaunchDuration_T, deltaTicks);
        return false;
    }

    private static void Advance(FluidPackageLaunchSimulation launch, ConsumingFluidContainer sender,
        FluidUnit packageSize, Ticks duration, Ticks delta)
    {
        Ticks budget = Ticks.Zero;
        if (launch.HasTravellingPackage)
        {
            Ticks remaining = launch.State.TravellingPackageLaunch.RemainingTicks;
            // A package blocked at the destination resumes at this update's boundary.
            launch.Update(remaining > Ticks.Zero ? delta : Ticks.Zero);
            if (launch.HasTravellingPackage)
                return;
            if (remaining > Ticks.Zero)
                budget = delta - remaining;
        }

        var receiver = _receiver(launch);
        while (sender.Value >= packageSize)
        {
            var package = new FluidPackageData(sender.Fluid, packageSize);
            if (!receiver.CanReceivePackage(package))
                return;
            launch.CreateNewLaunch(duration, package, Ticks.Zero);
            sender.Take(packageSize);
            if (budget <= Ticks.Zero)
                return;
            launch.Update(budget);
            if (launch.HasTravellingPackage)
                return;
            budget -= duration;
        }
    }
}
