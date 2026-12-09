using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Map.Serialization;
using Game.Core.Serialization;
using Game.Core.Trains;
using HarmonyLib;

namespace Shapez2Performance;

internal static class RejectedTrainRestore
{
    internal const string DisableArgument = "--mlj-perf-original-rejected-train-restore";

    private static MethodInfo _restore = null!;

    internal static void Install(PatchBatch batch)
    {
        Type serializer = typeof(TrainsSerializer);
        _restore = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(TrainsSimulation), nameof(TrainsSimulation.RestoreTrainFromState),
            new[] { typeof(TrainState), typeof(TrainId).MakeByRefType() }, typeof(bool)), "RestoreTrainNavigationFromState", "RestoreTrainProductionFromState");
        MethodInfo deserialize = PatchGuard.RequireBody(PatchGuard.RequireMethod(serializer, nameof(TrainsSerializer.Deserialize),
            new[] { typeof(TrainsSimulation), typeof(ISerializationVisitor) }, typeof(void)), "ReadBlob", "Checkpoint");
        MethodInfo target = PatchProcessor.GetOriginalInstructions(deserialize)
            .Where(op => op.opcode == OpCodes.Ldftn && op.operand is MethodInfo)
            .Select(op => (MethodInfo)op.operand)
            .Single(method => FindRestore(PatchProcessor.GetOriginalInstructions(method)) >= 0);
        PatchGuard.RequireMethod(target.DeclaringType!, target.Name, Type.EmptyTypes, typeof(void));
        batch.Patch(PatchGuard.RequireBody(target, "RestoreTrainFromState", "SkipBlob"),
            transpiler: new HarmonyMethod(typeof(RejectedTrainRestore), nameof(ReplaceRestore)));
    }

    private static int FindRestore(IReadOnlyList<CodeInstruction> body)
    {
        int found = -1;
        for (int i = 0; i < body.Count; i++)
        {
            if (!body[i].Calls(_restore))
                continue;
            if (found >= 0)
                return -1;
            found = i;
        }
        return found;
    }

    private static IEnumerable<CodeInstruction> ReplaceRestore(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int restore = FindRestore(body);
        if (restore < 0)
            throw new InvalidOperationException("找不到列车反序列化的恢复调用。");
        body[restore].opcode = OpCodes.Call;
        body[restore].operand = PatchGuard.RequireOwnedHook(typeof(RejectedTrainRestore), nameof(RestoreOrDispose));
        return body;
    }

    private static bool RestoreOrDispose(TrainsSimulation simulator, TrainState state, out TrainId trainId)
    {
        if (simulator.RestoreTrainFromState(state, out trainId))
            return true;
        // On rejection the serialized array still belongs to the loader.
        TrainSimulationData train = state.NavigationState.TrainSimulationData;
        train.Dispose();
        return false;
    }
}
