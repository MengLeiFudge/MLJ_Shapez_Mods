using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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
        PatchGuard.RequireBody(ordinaryCtor, "FastBeltPathLane construction assigned to JumpLane",
            body => FindLaneAllocation(body, ordinary, nameof(BeltPortTransferSimulation.JumpLane)) >= 0);
        PatchGuard.RequireBody(spaceCtor, "FastBeltPathLane construction assigned to PathLane",
            body => FindLaneAllocation(body, space, nameof(SpaceBeltPortReceiverSimulation.PathLane)) >= 0);
        PatchGuard.RequireBody(fastUpdate, "IItemReceiver.CanAcceptItem", "IItemReceiver.HandOverItem", "RemoveLastItem");
        PatchGuard.RequireBody(fastHandover, "IItemReceiver.CanAcceptItem", "IItemReceiver.HandOverItem",
            "get_Length_S");
        PatchGuard.RequireBody(ordinaryUpdate, "FastBeltPathLane.Update");
        PatchGuard.RequireBody(spaceUpdate, "FastBeltPathLane.Update", "SingleItemLane.Update", "SingleItemLane.CanAcceptItem");
        PatchGuard.RequireBody(ordinaryClear, "State", "ClearContent");
        PatchGuard.RequireBody(spaceClear, "State", "Clear");

        batch.Patch(ordinaryCtor, transpiler: Hook(nameof(CreatePacedLane)));
        batch.Patch(spaceCtor, transpiler: Hook(nameof(CreatePacedLane)));
        batch.Patch(fastUpdate,
            transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        batch.Patch(fastHandover,
            transpiler: new HarmonyMethod(patch, nameof(PaceHandover)) { priority = Priority.Last });
        batch.Patch(ordinaryUpdate, prefix: Hook(nameof(BeginJumpStep)));
        batch.Patch(spaceUpdate, prefix: Hook(nameof(BeginSpaceStep)));
        batch.Patch(ordinaryClear, postfix: Hook(nameof(ClearJump)));
        batch.Patch(spaceClear, postfix: Hook(nameof(ClearSpace)));
    }

    private static readonly Type[] LaneParameters =
        { typeof(IBeltSpeed), typeof(FastBeltPathLaneState), typeof(IItemReceiver) };

    private static int FindLaneAllocation(IReadOnlyList<CodeInstruction> body, Type owner, string fieldName)
    {
        var constructor = PatchGuard.RequireConstructor(typeof(FastBeltPathLane), LaneParameters);
        var laneField = PatchGuard.RequireField(owner, fieldName, typeof(FastBeltPathLane));
        int index = -1;
        for (int i = 0; i < body.Count - 1; i++)
        {
            if (body[i].opcode != OpCodes.Newobj || !Equals(body[i].operand, constructor) ||
                body[i + 1].opcode != OpCodes.Stfld || !Equals(body[i + 1].operand, laneField))
                continue;
            if (index >= 0)
                return -1;
            index = i;
        }
        return index;
    }

    private static IEnumerable<CodeInstruction> CreatePacedLane(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var body = instructions.ToList();
        Type owner = original.DeclaringType!;
        string fieldName = owner == typeof(BeltPortTransferSimulation) ? nameof(BeltPortTransferSimulation.JumpLane)
            : nameof(SpaceBeltPortReceiverSimulation.PathLane);
        int index = FindLaneAllocation(body, owner, fieldName);
        if (index < 0)
            throw new InvalidOperationException($"找不到唯一的跳板车道构造指令 {owner.Name}.{fieldName}。");
        body[index].operand = PatchGuard.RequireConstructor(typeof(PacedLane), LaneParameters);
        return body;
    }

    private static void BeginJumpStep(BeltPortTransferSimulation __instance, Ticks __0, Ticks __1) =>
        (__instance.JumpLane as PacedLane)?.BeginStep(__0, __1);

    private static void BeginSpaceStep(SpaceBeltPortReceiverSimulation __instance, Ticks __0, Ticks __1) =>
        (__instance.PathLane as PacedLane)?.BeginStep(__0, __1);

    private static void ClearJump(BeltPortTransferSimulation __instance) => (__instance.JumpLane as PacedLane)?.Reset();

    private static void ClearSpace(SpaceBeltPortReceiverSimulation __instance) => (__instance.PathLane as PacedLane)?.Reset();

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
        (lane is not PacedLane paced || paced.CanDeliver) && next.CanAcceptItem(item);

    private static void Deliver(IItemReceiver next, IBeltItem item, Ticks remaining, FastBeltPathLane lane)
    {
        if (lane is PacedLane paced)
            remaining = paced.LimitDelivery(remaining);
        next.HandOverItem(item, remaining);
    }

    // Only jump exits carry these fields. Other fast lanes bypass pacing with a type check.
    private sealed class PacedLane : FastBeltPathLane
    {
        private Ticks _end;
        private Ticks _start;
        private bool _hasStep;
        private WeakReference<IItemReceiver>? _blockedReceiver;
        private Ticks? _backPressureUntil;
        private Ticks? _lastDelivery;

        internal PacedLane(IBeltSpeed speed, FastBeltPathLaneState state, IItemReceiver? next) : base(speed, state, next)
        {
        }

        internal bool CanDeliver => _hasStep && EarliestDelivery <= _end;

        internal void BeginStep(Ticks start, Ticks delta)
        {
            if (start < _end)
                Reset();
            _hasStep = true;
            _start = start;
            _end = start + delta;

            var next = NextLane;
            bool sameReceiver = _backPressureUntil.HasValue && _blockedReceiver!.TryGetTarget(out var blocked) &&
                ReferenceEquals(blocked, next);
            if (!sameReceiver)
                _backPressureUntil = null;

            // With downstream-first updates, MaxStep describes occupancy at the end of the step.
            Steps free = next?.MaxStep_S ?? Steps.Zero;
            if (free >= Steps.Zero)
                return;

            if (!sameReceiver)
            {
                if (_blockedReceiver == null)
                    _blockedReceiver = new WeakReference<IItemReceiver>(next!);
                else
                    _blockedReceiver.SetTarget(next!);
            }
            _backPressureUntil = _end + (-free / (StepsPerTick_ / JumpSpeedMultiplier));
        }

        internal void Reset()
        {
            _hasStep = false;
            _backPressureUntil = null;
            _lastDelivery = null;
        }

        internal Ticks LimitDelivery(Ticks remaining)
        {
            remaining = Ticks.Min(remaining, _end - EarliestDelivery);
            _lastDelivery = _end - remaining;
            return remaining;
        }

        private Ticks EarliestDelivery
        {
            get
            {
                Ticks earliest = Ticks.Max(_start, _backPressureUntil ?? _start);
                return _lastDelivery is Ticks last
                    ? Ticks.Max(earliest, last + LaneConstants.ItemSpacing / (StepsPerTick_ / JumpSpeedMultiplier))
                    : earliest;
            }
        }
    }
}
