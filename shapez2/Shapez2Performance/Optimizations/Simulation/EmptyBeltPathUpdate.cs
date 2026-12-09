using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Game.Core.Serialization;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class EmptyBeltPathUpdate
{
    internal const string DisableArgument = "--mlj-perf-original-empty-belt-path-update";
    private const int MinimumSlots = 16;
    private static readonly ConditionalWeakTable<BeltPathLaneState, EmptyState> Empty = new();
    private static AccessTools.FieldRef<BeltPathLane, bool> _canMoveUnsafe = null!;
    private static AccessTools.FieldRef<BeltPathLaneState, bool> _modified = null!;
    private static AccessTools.FieldRef<List<BeltSlotState>, int> _slotVersion = null!;
    private static Action<BeltPathLane> _refresh = null!;
    private static MethodInfo _update = null!;
    private static MethodInfo _refreshEmpty = null!;
    private static long _slotReadVersion;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(EmptyBeltPathUpdate);
        Type lane = typeof(BeltPathLane);
        Type state = typeof(BeltPathLaneState);
        _canMoveUnsafe = AccessTools.FieldRefAccess<BeltPathLane, bool>(PatchGuard.RequireField(lane, "_CanMoveUnsafe", typeof(bool)));
        _modified = AccessTools.FieldRefAccess<BeltPathLaneState, bool>(PatchGuard.RequireField(state, "HasBeenModifiedExternally", typeof(bool)));
        _slotVersion = AccessTools.FieldRefAccess<List<BeltSlotState>, int>(
            PatchGuard.RequireField(typeof(List<BeltSlotState>), "_version", typeof(int)));
        _refreshEmpty = PatchGuard.RequireBody(PatchGuard.RequireMethod(lane, "UpdateMaxStepWhenEmpty", Type.EmptyTypes, typeof(void)),
            "get_NextLane", "get_MaxStep_S", "set_MaxStep_S");
        _refresh = AccessTools.MethodDelegate<Action<BeltPathLane>>(_refreshEmpty);
        _update = PatchGuard.RequireBody(PatchGuard.RequireMethod(lane, nameof(BeltPathLane.Update), new[] { typeof(Ticks) }, typeof(void)),
            "Slots", "MoveItem_SAFE", "MoveItem_UNSAFE", "DetermineCanMoveUnsafe", "UpdateMaxStepWhenEmpty");
        batch.Patch(_update, prefix: new HarmonyMethod(patch, nameof(SkipEmptyUpdate)) { priority = Priority.Last },
            transpiler: new HarmonyMethod(patch, nameof(RememberEmptyExit)));
        var invalidateLane = new HarmonyMethod(patch, nameof(ForgetLane));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(lane, nameof(BeltPathLane.HandOverItem),
            new[] { typeof(IBeltItem), typeof(Ticks) }, typeof(void)), "Slots", "Clear", "Item", "MoveItem_SAFE"), prefix: invalidateLane);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(lane, nameof(BeltPathLane.RemoveItemAt),
            new[] { typeof(int) }, typeof(void)), "Slots", "Clear"), prefix: invalidateLane);

        var invalidateState = new HarmonyMethod(patch, nameof(ForgetState));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(state, nameof(BeltPathLaneState.Clear), Type.EmptyTypes, typeof(void)),
            "Slots", "Clear", "HasBeenModifiedExternally"), prefix: invalidateState);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(state, nameof(BeltPathLaneState.Deserialize),
            new[] { typeof(ISerializationVisitor) }, typeof(void)), "Slots", "Clear", "Add", "HasBeenModifiedExternally"), prefix: invalidateState);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(state, nameof(BeltPathLaneState.InvalidateIntegrity), Type.EmptyTypes, typeof(void)),
            "HasBeenModifiedExternally"), prefix: invalidateState);
        // Building saves restore the individual slot objects shared by the conveyor's current path.
        MethodInfo sync = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(BeltSlotState), nameof(BeltSlotState.Sync),
            new[] { typeof(ISerializationVisitor) }, typeof(void)), "get_Writing", "ReadBool_1", "Item");
        batch.Patch(sync, prefix: new HarmonyMethod(patch, nameof(InvalidateSharedSlots)));
        batch.OnCommit(Empty.Clear, Empty.Clear);
    }

    private static void ForgetLane(BeltPathLane __instance)
    {
        if (__instance.State.Slots.Count >= MinimumSlots)
            Empty.Remove(__instance.State);
    }

    private static void ForgetState(BeltPathLaneState __instance) => Empty.Remove(__instance);

    private static void InvalidateSharedSlots(ISerializationVisitor __0)
    {
        if (!__0.Writing)
            Interlocked.Increment(ref _slotReadVersion);
    }

    private static bool SkipEmptyUpdate(BeltPathLane __instance, Ticks __0)
    {
        var state = __instance.State;
        var slots = state.Slots;
        if (slots.Count < MinimumSlots || _modified(state) || !Empty.TryGetValue(state, out var entry) || !ReferenceEquals(entry.Slots, slots) ||
            entry.ListVersion != _slotVersion(slots) || entry.ReadVersion != Volatile.Read(ref _slotReadVersion) ||
            PerformanceRuntime.HasExternalPatches(_update))
            return true;

        _ = __0 * __instance.StepsPerTick_S;
        _canMoveUnsafe(__instance) = true;
        // Even an empty path inherits back pressure from the lane connected to its end.
        _refresh(__instance);
        return false;
    }

    private static IEnumerable<CodeInstruction> RememberEmptyExit(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int at = body.FindIndex(op => op.Calls(_refreshEmpty));
        if (at < 1 || body.FindLastIndex(op => op.Calls(_refreshEmpty)) != at || at + 1 >= body.Count ||
            body[at - 1].opcode != OpCodes.Ldarg_0 || body[at + 1].opcode != OpCodes.Ret)
            throw new InvalidOperationException("普通传送带的空带更新出口已改变。");
        body[at].opcode = OpCodes.Call;
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(EmptyBeltPathUpdate), nameof(RefreshAndRemember));
        return body;
    }

    private static void RefreshAndRemember(BeltPathLane lane)
    {
        _refresh(lane);
        var state = lane.State;
        var slots = state.Slots;
        if (slots.Count < MinimumSlots)
            return;
        long version = Volatile.Read(ref _slotReadVersion);
        // An accept hook can re-enter a lane while the original update is moving its last item.
        if (lane.HasItem || version != Volatile.Read(ref _slotReadVersion))
            return;
        var entry = Empty.GetValue(state, static _ => new EmptyState());
        entry.Slots = slots;
        entry.ListVersion = _slotVersion(slots);
        entry.ReadVersion = version;
    }

    private sealed class EmptyState
    {
        internal List<BeltSlotState>? Slots;
        internal int ListVersion;
        internal long ReadVersion;
    }
}
