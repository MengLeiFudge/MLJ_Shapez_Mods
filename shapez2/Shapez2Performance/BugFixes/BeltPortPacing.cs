using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Belts.BeltPath;
using Game.Core.Simulation;
using Game.Core.Simulation.Buffers;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BeltPortPacing
{
    internal const string DisableArgument = "--mlj-perf-original-belt-port-pacing";

    // Both port systems derive their jump speed from the live conveyor speed.
    private const int JumpSpeedMultiplier = 4;

    private static readonly ConditionalWeakTable<FastBeltPathLane, ExitClock> Clocks = new();

    internal static void Install(PatchBatch batch)
    {
        var patch = typeof(BeltPortPacing);
        HarmonyMethod Hook(string name) => new(patch, name);
        var fast = typeof(FastBeltPathLane);
        var ordinary = typeof(BeltPortTransferSimulation);
        var space = typeof(SpaceBeltPortReceiverSimulation);
        ConstructorInfo ordinaryCtor = PatchGuard.RequireConstructor(ordinary,
            new[] { typeof(BeltPortSenderTransferSimulationState), typeof(IBeltSpeed) });
        ConstructorInfo spaceCtor = PatchGuard.RequireConstructor(space, new[] { typeof(SpacePathToBeltPortReceiverSimulationState),
            typeof(BeltSpeed), typeof(IBeltSpeed), typeof(ISimulationBufferOutput<IBeltItem>) });
        MethodInfo fastUpdate = PatchGuard.RequireMethod(fast, nameof(FastBeltPathLane.Update), new[] { typeof(Ticks) },
            typeof(void));
        MethodInfo fastHandover = PatchGuard.RequireMethod(fast, nameof(FastBeltPathLane.HandOverItem),
            new[] { typeof(IBeltItem), typeof(Ticks) }, typeof(void));
        MethodInfo ordinaryUpdate = PatchGuard.RequireMethod(ordinary, nameof(BeltPortTransferSimulation.Update),
            new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
        MethodInfo spaceUpdate = PatchGuard.RequireMethod(space, nameof(SpaceBeltPortReceiverSimulation.Update),
            new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
        MethodInfo ordinaryClear = PatchGuard.RequireMethod(ordinary, nameof(BeltPortTransferSimulation.ClearContent),
            Type.EmptyTypes, typeof(void));
        MethodInfo spaceClear = PatchGuard.RequireMethod(space, nameof(SpaceBeltPortReceiverSimulation.ClearContent),
            Type.EmptyTypes, typeof(void));

        PatchGuard.RequireBody(ordinaryCtor, "FastBeltPathLane", "JumpLaneState");
        PatchGuard.RequireBody(spaceCtor, "FastBeltPathLane", "PathLaneState", "InputLaneState");
        PatchGuard.RequireBody(fastUpdate, "IItemReceiver.CanAcceptItem", "IItemReceiver.HandOverItem", "RemoveLastItem");
        PatchGuard.RequireBody(fastHandover, "IItemReceiver.CanAcceptItem", "IItemReceiver.HandOverItem",
            "get_Length_S");
        PatchGuard.RequireBody(ordinaryUpdate, "FastBeltPathLane.Update");
        PatchGuard.RequireBody(spaceUpdate, "FastBeltPathLane.Update", "SingleItemLane.Update", "SingleItemLane.CanAcceptItem");
        PatchGuard.RequireBody(ordinaryClear, "State", "ClearContent");
        PatchGuard.RequireBody(spaceClear, "State", "Clear");

        batch.Patch(ordinaryCtor, postfix: Hook(nameof(RegisterJump)));
        batch.Patch(spaceCtor, postfix: Hook(nameof(RegisterSpace)));
        batch.Patch(fastUpdate,
            transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        batch.Patch(fastHandover,
            transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        batch.Patch(ordinaryUpdate, prefix: Hook(nameof(BeginJumpStep)));
        batch.Patch(spaceUpdate, prefix: Hook(nameof(BeginSpaceStep)));
        batch.Patch(ordinaryClear, postfix: Hook(nameof(ClearJump)));
        batch.Patch(spaceClear, postfix: Hook(nameof(ClearSpace)));
    }

    private static void RegisterJump(BeltPortTransferSimulation __instance) => Clocks.Add(__instance.JumpLane, new ExitClock());

    private static void RegisterSpace(SpaceBeltPortReceiverSimulation __instance) => Clocks.Add(__instance.PathLane, new ExitClock());

    private static void BeginJumpStep(BeltPortTransferSimulation __instance, Ticks __0, Ticks __1) => BeginStep(__instance.JumpLane, __0, __1);

    private static void BeginSpaceStep(SpaceBeltPortReceiverSimulation __instance, Ticks __0, Ticks __1) => BeginStep(__instance.PathLane, __0, __1);

    private static void ClearJump(BeltPortTransferSimulation __instance) => Reset(__instance.JumpLane);

    private static void ClearSpace(SpaceBeltPortReceiverSimulation __instance) => Reset(__instance.PathLane);

    private static void Reset(FastBeltPathLane lane)
    {
        if (Clocks.TryGetValue(lane, out var clock))
            clock.Reset();
    }

    private static void BeginStep(FastBeltPathLane lane, Ticks start, Ticks delta)
    {
        if (!Clocks.TryGetValue(lane, out var clock))
            return;
        if (start < clock.End)
            clock.Reset();
        clock.HasStep = true;
        clock.Start = start;
        clock.End = start + delta;

        var next = lane.NextLane;
        if (!ReferenceEquals(clock.Receiver, next))
        {
            clock.Receiver = next;
            clock.BackPressureUntil = null;
        }
        // With downstream-first updates, MaxStep describes occupancy at the end of the step.
        Steps free = next?.MaxStep_S ?? Steps.Zero;
        if (free < Steps.Zero)
            clock.BackPressureUntil = clock.End + (-free / (lane.StepsPerTick_ / JumpSpeedMultiplier));
    }

    private static IEnumerable<CodeInstruction> PaceHandover(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var accept = PatchGuard.RequireMethod(typeof(IItemReceiver), nameof(IItemReceiver.CanAcceptItem),
            new[] { typeof(IBeltItem) }, typeof(bool));
        var deliver = PatchGuard.RequireMethod(typeof(IItemReceiver), nameof(IItemReceiver.HandOverItem),
            new[] { typeof(IBeltItem), typeof(Ticks) }, typeof(void));
        int check = body.FindIndex(op => op.Calls(accept));
        int handover = body.FindIndex(op => op.Calls(deliver));
        if (check < 0 || handover <= check || body.Count(op => op.Calls(accept)) != 1 || body.Count(op => op.Calls(deliver)) != 1)
            throw new InvalidOperationException("找不到跳板出口的接收判断和交付调用。");

        ReplaceCall(handover, nameof(Deliver));
        ReplaceCall(check, nameof(CanDeliver));
        return body;

        void ReplaceCall(int index, string name)
        {
            var call = body[index];
            var loadLane = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(call).MoveBlocksFrom(call);
            call.opcode = OpCodes.Call;
            call.operand = PatchGuard.RequireOwnedHook(typeof(BeltPortPacing), name);
            body.Insert(index, loadLane);
        }
    }

    private static bool CanDeliver(IItemReceiver next, IBeltItem item, FastBeltPathLane lane) =>
        (!Clocks.TryGetValue(lane, out var clock) || (clock.HasStep && clock.EarliestDelivery(lane) <= clock.End)) &&
        next.CanAcceptItem(item);

    private static void Deliver(IItemReceiver next, IBeltItem item, Ticks remaining, FastBeltPathLane lane)
    {
        if (Clocks.TryGetValue(lane, out var clock))
        {
            remaining = Ticks.Min(remaining, clock.End - clock.EarliestDelivery(lane));
            clock.LastDelivery = clock.End - remaining;
        }
        next.HandOverItem(item, remaining);
    }

    private sealed class ExitClock
    {
        internal Ticks End;
        internal Ticks Start;
        internal bool HasStep;
        internal IItemReceiver? Receiver;
        internal Ticks? BackPressureUntil;
        internal Ticks? LastDelivery;

        internal void Reset()
        {
            HasStep = false;
            Receiver = null;
            BackPressureUntil = null;
            LastDelivery = null;
        }

        internal Ticks EarliestDelivery(FastBeltPathLane lane)
        {
            Ticks earliest = Ticks.Max(Start, BackPressureUntil ?? Start);
            return LastDelivery is Ticks last
                ? Ticks.Max(earliest, last + LaneConstants.ItemSpacing / (lane.StepsPerTick_ / JumpSpeedMultiplier))
                : earliest;
        }
    }
}
