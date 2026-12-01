using System;
using System.Reflection;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortTiming
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-transfer";
    private static AccessTools.FieldRef<FluidPackageLaunchSimulation, IFluidPackageReceiver> _receiver = null!;

    internal static void Install(PatchBatch batch)
    {
        _receiver = AccessTools.FieldRefAccess<FluidPackageLaunchSimulation, IFluidPackageReceiver>(
            PatchGuard.RequireField(typeof(FluidPackageLaunchSimulation), "PackageReceiver",
                typeof(IFluidPackageReceiver)));
        PatchGuard.RequireMethod(typeof(FluidPackageLaunchSimulation), nameof(FluidPackageLaunchSimulation.Update),
            new[] { typeof(Ticks) }, typeof(void));
        MethodInfo transfer = Patch(typeof(FluidPortTransferSimulation), nameof(UpdatePair),
            "LaunchSimulation", "ProvidingFluidContainer.Update", "FluidPortSender");
        MethodInfo space = Patch(typeof(SpaceFluidPortSenderSimulation), nameof(UpdateSpaceSender),
            "LaunchSimulation", "UpdateInput", "FluidContainer");
        MethodInfo discard = Patch(typeof(FluidPortDiscardSimulation), nameof(UpdateDiscard),
            "LaunchSimulation", "FluidPortSender");

        var patch = typeof(FluidPortTiming);
        batch.Patch(transfer,
            prefix: new HarmonyMethod(patch, nameof(UpdatePair)) { priority = Priority.Low });
        batch.Patch(space,
            prefix: new HarmonyMethod(patch, nameof(UpdateSpaceSender)) { priority = Priority.Low });
        batch.Patch(discard,
            prefix: new HarmonyMethod(patch, nameof(UpdateDiscard)) { priority = Priority.Low });


        MethodInfo Patch(Type simulation, string prefix, params string[] anchors)
        {
            MethodInfo update = PatchGuard.RequireMethod(simulation, "Update",
                new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
            PatchGuard.RequireField(simulation, "LaunchDuration_T", typeof(Ticks));
            PatchGuard.RequireBody(update, anchors);
            return update;
        }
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
