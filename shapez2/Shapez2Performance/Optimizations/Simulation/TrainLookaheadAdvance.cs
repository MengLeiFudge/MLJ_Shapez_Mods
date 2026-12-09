using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Trains;
using HarmonyLib;

namespace Shapez2Performance;

internal static class TrainLookaheadAdvance
{
    internal const string DisableArgument = "--mlj-perf-original-train-lookahead-advance";
    private static MethodInfo _advance = null!;
    private static FieldInfo _length = null!;

    internal static void Install(PatchBatch batch)
    {
        _advance = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(TrainSimulationData), nameof(TrainSimulationData.Advance),
            new[] { typeof(WagonNavigationData).MakeByRefType() }, typeof(void)), "Wagons", "set_Item");
        _length = PatchGuard.RequireField(typeof(TrainMovementResult), nameof(TrainMovementResult.Length), typeof(int));
        MethodInfo lookahead = PatchGuard.RequireMethod(typeof(TrainsNavigationSimulator), "LookaheadTargetVelocity",
            new[] { typeof(TrainSimulationData).MakeByRefType(), typeof(TrainId) }, typeof(void));
        PatchGuard.RequireBody(lookahead, "DeepCopy", "AdjustLookaheadSpeed");
        batch.Patch(PatchGuard.RequireBody(lookahead, "virtualTrain.Advance 循环", body => FindLoop(body) >= 0),
            transpiler: new HarmonyMethod(typeof(TrainLookaheadAdvance), nameof(ReplaceAdvance)));
    }

    private static int FindLoop(IReadOnlyList<CodeInstruction> body)
    {
        int at = -1;
        for (int i = 0; i < body.Count; i++)
        {
            if (!body[i].Calls(_advance))
                continue;
            if (at >= 0)
                return -1;
            at = i;
        }
        if (at < 4 || at + 8 >= body.Count || body[at - 2].opcode != OpCodes.Ldflda ||
            body[at - 2].operand is not FieldInfo copy || copy.Name != "virtualTrain" || copy.FieldType != typeof(TrainSimulationData) ||
            !body[at + 1].IsLdloc() || body[at + 2].opcode != OpCodes.Ldc_I4_1 || body[at + 3].opcode != OpCodes.Add ||
            !body[at + 4].IsStloc() || !body[at + 5].IsLdloc() || !body[at + 6].IsLdloc() || !Equals(body[at + 7].operand, _length) ||
            (body[at + 8].opcode != OpCodes.Blt && body[at + 8].opcode != OpCodes.Blt_S) ||
            body[at + 8].operand is not Label repeat || !body.Take(at).Any(op => op.labels.Contains(repeat)))
            return -1;
        return at;
    }

    private static IEnumerable<CodeInstruction> ReplaceAdvance(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int at = FindLoop(body);
        if (at < 0 || body.Skip(at + 1).Take(4).Any(op => op.labels.Count != 0 || op.blocks.Count != 0))
            throw new InvalidOperationException("列车前瞻的虚拟车厢循环已改变。");
        var loadResult = new CodeInstruction(body[at + 6].opcode, body[at + 6].operand)
            .MoveLabelsFrom(body[at]).MoveBlocksFrom(body[at]);
        body[at].opcode = OpCodes.Call;
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(TrainLookaheadAdvance), nameof(Advance));
        // The helper returns the final index, so the original loop exits after one call.
        body.RemoveRange(at + 1, 3);
        body.InsertRange(at, new[] { loadResult, new CodeInstruction(OpCodes.Ldfld, _length) });
        return body;
    }

    private static int Advance(ref TrainSimulationData train, in WagonNavigationData head, int length)
    {
        var wagons = train.Wagons;
        int shift = Math.Min(length, wagons.Length);
        for (int i = wagons.Length - 1; i >= shift; i--)
            wagons[i] = wagons[i - shift];
        for (int i = 0; i < shift; i++)
            wagons[i] = head;
        return length;
    }
}
