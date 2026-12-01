using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Content.Features.Signals.Conductor;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalTickLoop
{
    internal const string DisableArgument = "--mlj-perf-original-signal-tick-loop";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo update = PatchGuard.RequireMethod(typeof(SignalNetworkSimulation), nameof(SignalNetworkSimulation.Update),
            new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(update, "GetAmountOfSignalsThisUpdate", "TryPopSignal", "GetMergedValue"),
            transpiler: new HarmonyMethod(typeof(SignalTickLoop), nameof(RemoveEmptyLoop)));
    }

    private static IEnumerable<CodeInstruction> RemoveEmptyLoop(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int start = body.Count - 13;
        FieldInfo receivers = PatchGuard.RequireField(typeof(SignalNetworkSimulation), "ReceiverConductors",
            typeof(List<SignalConductorInput>));
        MethodInfo count = PatchGuard.RequireMethod(typeof(List<SignalConductorInput>), "get_Count", Type.EmptyTypes, typeof(int));
        if (start < 0 || !body[start].LoadsConstant(0) || !body[start + 1].IsStloc() ||
            (body[start + 2].opcode != OpCodes.Br_S && body[start + 2].opcode != OpCodes.Br) || body[start + 2].operand is not Label test ||
            !body[start + 3].IsLdloc() || !body[start + 4].LoadsConstant(1) || body[start + 5].opcode != OpCodes.Add ||
            !body[start + 6].IsStloc() || !body[start + 7].IsLdloc() || !body[start + 7].labels.Contains(test) ||
            !body[start + 8].IsLdarg(0) || !body[start + 9].LoadsField(receivers) || !body[start + 10].Calls(count) ||
            (body[start + 11].opcode != OpCodes.Blt_S && body[start + 11].opcode != OpCodes.Blt) || body[start + 11].operand is not Label loop ||
            !body[start + 3].labels.Contains(loop) || body[start + 12].opcode != OpCodes.Ret ||
            body.Skip(start).Any(op => op.blocks.Count != 0))
            throw new InvalidOperationException("找不到信号网络更新末尾的空循环。");

        body[start + 12].labels.AddRange(body[start].labels);
        body.RemoveRange(start, 12);
        return body;
    }
}
