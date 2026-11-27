using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Game.Core.Belts.BeltPath;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FastBeltCargo
{
    internal const string DisableArgument = "--mlj-perf-original-fast-belt-cargo";

    internal static void Install(Harmony harmony)
    {
        Type lane = typeof(FastBeltPathLane);
        Type patch = typeof(FastBeltCargo);
        harmony.Patch(AccessTools.DeclaredMethod(lane, nameof(FastBeltPathLane.Update)),
            transpiler: new HarmonyMethod(patch, nameof(WaitForSpace)));
        harmony.Patch(AccessTools.DeclaredMethod(lane, nameof(FastBeltPathLane.HandOverItem)),
            transpiler: new HarmonyMethod(patch, nameof(StopBeforeBlockedExit)));
        harmony.Patch(AccessTools.DeclaredMethod(lane, nameof(FastBeltPathLane.CanAcceptItem)),
            prefix: new HarmonyMethod(patch, nameof(CheckCapacity)));
    }

    private static bool CheckCapacity(FastBeltPathLane __instance, IBeltItem? __0, ref bool __result)
    {
        if (__0 == null || __instance.ItemCount < __instance.ItemCapacity)
            return true;
        __result = false;
        return false;
    }

    private static IEnumerable<CodeInstruction> StopBeforeBlockedExit(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var length = AccessTools.PropertyGetter(typeof(FastBeltPathLane), nameof(FastBeltPathLane.Length_S));
        var steps = AccessTools.Constructor(typeof(Steps), new[] { typeof(long) });
        var subtract = AccessTools.DeclaredMethod(typeof(Steps), "op_Subtraction", new[] { typeof(Steps), typeof(Steps) });
        var accept = AccessTools.DeclaredMethod(typeof(IItemReceiver), nameof(IItemReceiver.CanAcceptItem));
        int[] stops = Enumerable.Range(2, body.Count - 8).Where(i =>
            body[i - 2].Calls(accept) && (body[i - 1].opcode == OpCodes.Brtrue_S || body[i - 1].opcode == OpCodes.Brtrue) &&
            body[i].IsLdarg(0) &&
            body[i + 1].Calls(length) && body[i + 2].LoadsConstant(1) && body[i + 3].opcode == OpCodes.Conv_I8 &&
            body[i + 4].opcode == OpCodes.Newobj && Equals(body[i + 4].operand, steps) &&
            body[i + 5].Calls(subtract) && body[i + 6].IsStloc()).ToArray();
        if (stops.Length != 1 || body.Skip(stops[0] + 1).Take(5).Any(op => op.labels.Count != 0 || op.blocks.Count != 0))
            throw new InvalidOperationException("找不到太空传送带的末端停货位置。");

        int stop = stops[0];
        body.RemoveRange(stop + 1, 5);
        body.Insert(stop + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FastBeltCargo), nameof(LastFreePosition))));
        return body;
    }

    private static Steps LastFreePosition(FastBeltPathLane lane)
    {
        Steps distance = Steps.Max(new Steps(1), -(lane.NextLane?.MaxStep_S ?? Steps.Zero));
        return Steps.Max(Steps.Zero, lane.Length_S - distance);
    }

    private static IEnumerable<CodeInstruction> WaitForSpace(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var remove = AccessTools.DeclaredMethod(typeof(FastBeltPathLane), "RemoveLastItem");
        int[] drops = Enumerable.Range(0, body.Count).Where(i => body[i].Calls(remove)).ToArray();
        if (drops.Length != 1)
            throw new InvalidOperationException("找不到太空传送带的末件删除分支。");

        int drop = drops[0];
        int start = body.FindLastIndex(drop, op => op.Calls(AccessTools.PropertyGetter(typeof(Core.DebugLogger), "Debug")));
        if (start < 1 || drop + 2 >= body.Count || !body[drop - 1].IsLdarg(0) || body[drop + 1].opcode != OpCodes.Ret ||
            (body[start - 1].opcode != OpCodes.Brfalse_S && body[start - 1].opcode != OpCodes.Brfalse) ||
            body[start - 1].operand is not Label resume || !body[drop + 2].labels.Contains(resume) ||
            body.Skip(start).Take(drop + 1 - start).Any(op => op.blocks.Count != 0))
            throw new InvalidOperationException("太空传送带的末件删除分支已改变。");

        var removedLabels = new HashSet<Label>(body.Skip(start + 1).Take(drop + 1 - start).SelectMany(op => op.labels));
        if (body.Take(start).Concat(body.Skip(drop + 2)).Any(op => op.operand is Label label ? removedLabels.Contains(label) :
            op.operand is Label[] targets && targets.Any(removedLabels.Contains)))
            throw new InvalidOperationException("太空传送带的末件删除分支有外部跳转。");

        // 下游的可用空间可在两次更新之间缩小。冻住货物位置，等下游腾出空间再移动。
        var stop = new CodeInstruction(OpCodes.Ret);
        stop.labels.AddRange(body[start].labels);
        body.RemoveRange(start, drop + 2 - start);
        body.Insert(start, stop);
        return body;
    }
}
