using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalBuildingChanges
{
    internal const string DisableArgument = "--mlj-perf-original-signal-building-changes";

    internal static void Install(Harmony harmony)
    {
        Type system = typeof(SignalNetworkSystem);
        MethodInfo add = AccessTools.DeclaredMethod(system, nameof(SignalNetworkSystem.BuildingWasAdded));
        MethodInfo remove = AccessTools.DeclaredMethod(system, nameof(SignalNetworkSystem.BuildingWillBeRemoved));
        MethodInfo split = AccessTools.DeclaredMethod(system, "SplitNetwork");
        Type patch = typeof(SignalBuildingChanges);
        MethodInfo hasJunctions = AccessTools.DeclaredMethod(patch, nameof(HasJunctions));
        MethodInfo skip = AccessTools.DeclaredMethod(patch, nameof(SkipEmptySearches));
        Type network = typeof(ConnectableSignalNetwork);
        MethodInfo compute = AccessTools.DeclaredMethod(network, "ComputeOccupiedChunks");
        MethodInfo dispose = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Dispose));
        MethodInfo keepChunks = AccessTools.DeclaredMethod(patch, nameof(KeepOccupiedChunks));
        MethodInfo clearChunks = AccessTools.DeclaredMethod(patch, nameof(ClearOccupiedChunks));
        try
        {
            harmony.Patch(add, prefix: new HarmonyMethod(hasJunctions));
            harmony.Patch(remove, prefix: new HarmonyMethod(hasJunctions));
            harmony.Patch(split, transpiler: new HarmonyMethod(skip));
            harmony.Patch(compute, postfix: new HarmonyMethod(keepChunks));
            harmony.Patch(dispose, prefix: new HarmonyMethod(clearChunks));
        }
        catch
        {
            if (add != null)
                harmony.Unpatch(add, hasJunctions);
            if (remove != null)
                harmony.Unpatch(remove, hasJunctions);
            if (split != null)
                harmony.Unpatch(split, skip);
            if (compute != null)
                harmony.Unpatch(compute, keepChunks);
            if (dispose != null)
                harmony.Unpatch(dispose, clearChunks);
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> SkipEmptySearches(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo find = AccessTools.DeclaredMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.TryGetConnectedJunction));
        MethodInfo search = AccessTools.DeclaredMethod(typeof(SignalNetworkSystem), "FindNetworkParts");
        int findAt = body.FindIndex(op => op.Calls(find));
        int searchAt = body.FindIndex(op => op.Calls(search));
        if (findAt < 0 || findAt + 1 >= body.Count || searchAt < 0 ||
            body.Count(op => op.Calls(find)) != 1 || body.Count(op => op.Calls(search)) != 1)
            throw new InvalidOperationException("找不到信号线路拆分中的邻接查找。");

        CodeInstruction missing = body[findAt + 1];
        if ((missing.opcode != OpCodes.Brfalse_S && missing.opcode != OpCodes.Brfalse) || missing.operand is not Label empty)
            throw new InvalidOperationException("找不到信号线路拆分中的空端口分支。");
        int emptyAt = body.FindIndex(op => op.labels.Contains(empty));
        if (emptyAt <= findAt + 2 || emptyAt >= searchAt)
            throw new InvalidOperationException("空端口分支没有指向原版的搜索步骤。");

        CodeInstruction covered = body[emptyAt - 1];
        if ((covered.opcode != OpCodes.Brtrue_S && covered.opcode != OpCodes.Brtrue) || covered.operand is not Label next ||
            body.FindIndex(op => op.labels.Contains(next)) <= searchAt)
            throw new InvalidOperationException("找不到信号线路拆分的下一端口位置。");

        missing.operand = next;
        return body;
    }

    private static bool HasJunctions(in BuildingInstance __0) =>
        __0.Definition is not BuildingDefinition definition ||
        definition.ConnectorData.BuildingConnectorsOfType<BuildingSignalJunction>().Count != 0;

    private static void KeepOccupiedChunks(ref bool ___HasValidChunks) => ___HasValidChunks = true;

    private static void ClearOccupiedChunks(ref bool ___HasValidChunks) => ___HasValidChunks = false;
}
