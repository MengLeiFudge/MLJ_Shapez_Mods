using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Belts.BeltPath;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BeltPortPacing
{
    internal const string DisableArgument = "--mlj-perf-original-belt-port-pacing";

    // Both port systems derive their jump speed from the live conveyor speed.
    private const int JumpSpeedMultiplier = 4;

    private static readonly ConditionalWeakTable<FastBeltPathLane, ExitClock> Clocks = new();

    internal static void Install(Harmony harmony)
    {
        var patch = typeof(BeltPortPacing);
        HarmonyMethod Hook(string name) => new(patch, name);
        var fast = typeof(FastBeltPathLane);
        var ordinary = typeof(BeltPortTransferSimulation);
        var space = typeof(SpaceBeltPortReceiverSimulation);
        harmony.Patch(AccessTools.Constructor(ordinary, new[] { typeof(BeltPortSenderTransferSimulationState), typeof(IBeltSpeed) }),
            postfix: Hook(nameof(RegisterJump)));
        harmony.Patch(AccessTools.Constructor(space, new[] { typeof(SpacePathToBeltPortReceiverSimulationState), typeof(BeltSpeed),
            typeof(IBeltSpeed), typeof(Game.Core.Simulation.Buffers.ISimulationBufferOutput<IBeltItem>) }), postfix: Hook(nameof(RegisterSpace)));
        harmony.Patch(AccessTools.DeclaredMethod(fast, nameof(FastBeltPathLane.Update)), transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        harmony.Patch(AccessTools.DeclaredMethod(fast, nameof(FastBeltPathLane.HandOverItem)), transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        harmony.Patch(AccessTools.DeclaredMethod(ordinary, nameof(BeltPortTransferSimulation.Update)), prefix: Hook(nameof(BeginJumpStep)));
        harmony.Patch(AccessTools.DeclaredMethod(space, nameof(SpaceBeltPortReceiverSimulation.Update)), prefix: Hook(nameof(BeginSpaceStep)));
        harmony.Patch(AccessTools.DeclaredMethod(ordinary, nameof(BeltPortTransferSimulation.ClearContent)), postfix: Hook(nameof(ClearJump)));
        harmony.Patch(AccessTools.DeclaredMethod(space, nameof(SpaceBeltPortReceiverSimulation.ClearContent)), postfix: Hook(nameof(ClearSpace)));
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
        var accept = AccessTools.DeclaredMethod(typeof(IItemReceiver), nameof(IItemReceiver.CanAcceptItem));
        var deliver = AccessTools.DeclaredMethod(typeof(IItemReceiver), nameof(IItemReceiver.HandOverItem));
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
            call.operand = AccessTools.DeclaredMethod(typeof(BeltPortPacing), name);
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
