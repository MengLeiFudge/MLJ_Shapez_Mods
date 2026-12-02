using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Belts.BeltPath;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

// 原版 FastBeltPathLane.UpdateMaxStep 沿 NextLane 递归累加空车道的 MaxStep_S。
// 连续空车道的递归深度等于车道数，长太空带会栈溢出。这里换成显式栈。
internal static class FastBeltMaxStepTraversal
{
    internal const string DisableArgument = "--mlj-perf-original-fast-belt-max-step";

    private static FieldInfo _maxStep = null!;
    private static FieldInfo _modified = null!;
    private static AccessTools.FieldRef<FastBeltPathLane, Steps> _maxStepRef = null!;
    private static AccessTools.FieldRef<FastBeltPathLane, FastBeltPathLaneState> _stateRef = null!;
    private static AccessTools.FieldRef<FastBeltPathLaneState, bool> _modifiedRef = null!;

    [ThreadStatic] private static List<FastBeltPathLane>? _chain;

    internal static void Install(PatchBatch batch)
    {
        Type lane = typeof(FastBeltPathLane);
        _maxStep = PatchGuard.RequireField(lane, "_MaxStep_S", typeof(Steps));
        FieldInfo state = PatchGuard.RequireField(lane, "State", typeof(FastBeltPathLaneState));
        _modified = PatchGuard.RequireField(typeof(FastBeltPathLaneState), "HasBeenModifiedExternally", typeof(bool));
        _maxStepRef = AccessTools.FieldRefAccess<FastBeltPathLane, Steps>(_maxStep);
        _stateRef = AccessTools.FieldRefAccess<FastBeltPathLane, FastBeltPathLaneState>(state);
        _modifiedRef = AccessTools.FieldRefAccess<FastBeltPathLaneState, bool>(_modified);

        MethodInfo getMaxStep = PatchGuard.RequireMethod(lane, "get_MaxStep_S", Type.EmptyTypes, typeof(Steps));
        PatchGuard.RequireBody(getMaxStep, "State", "HasBeenModifiedExternally", "UpdateMaxStep", "_MaxStep_S");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(lane, "UpdateMaxStep", Type.EmptyTypes, typeof(void)),
            "Length_S + NextLane.MaxStep_S + set_MaxStep_S", IsRecursiveUpdateMaxStep);

        batch.Patch(getMaxStep, transpiler: new HarmonyMethod(typeof(FastBeltMaxStepTraversal), nameof(ReplaceUpdate)));
    }

    // UpdateMaxStep 的递归点：Length_S + NextLane.MaxStep_S 写回 set_MaxStep_S。
    private static bool IsRecursiveUpdateMaxStep(IReadOnlyList<CodeInstruction> body)
    {
        if (body.Count < 2 || body[body.Count - 1].opcode != OpCodes.Ret)
            return false;
        int[] calls = Enumerable.Range(0, body.Count).Where(i => body[i].opcode == OpCodes.Callvirt &&
            body[i].operand is MethodInfo member && member.Name == "get_MaxStep_S" &&
            member.DeclaringType == typeof(IItemReceiver)).ToArray();
        if (calls.Length != 1)
            return false;
        int call = calls[0];
        return call >= 2 && call + 3 < body.Count &&
            body[call - 1].opcode == OpCodes.Call && Equals(body[call - 1].operand,
                PatchGuard.RequireMethod(typeof(FastBeltPathLane), "get_NextLane", Type.EmptyTypes, typeof(IItemReceiver))) &&
            body[call - 2].opcode == OpCodes.Ldarg_0 &&
            body[call + 1].opcode == OpCodes.Call && body[call + 1].operand is MethodInfo add && add.Name == "op_Addition" &&
            body[call + 2].opcode == OpCodes.Call && body[call + 2].operand is MethodInfo setter &&
            setter.Name == "set_MaxStep_S" &&
            body[call + 3].opcode == OpCodes.Ret;
    }

    private static IEnumerable<CodeInstruction> ReplaceUpdate(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo update = PatchGuard.RequireMethod(typeof(FastBeltPathLane), "UpdateMaxStep", Type.EmptyTypes, typeof(void));
        int[] sites = Enumerable.Range(0, body.Count).Where(i => body[i].opcode == OpCodes.Call &&
            Equals(body[i].operand, update)).ToArray();
        // 原版是先清脏标记再调 UpdateMaxStep，随后直接读缓存字段。替换点必须落在清标记之后。
        if (sites.Length != 1 || sites[0] < 3 || sites[0] + 2 >= body.Count ||
            body[sites[0] - 1].opcode != OpCodes.Ldarg_0 ||
            body[sites[0] - 2].opcode != OpCodes.Stfld || !Equals(body[sites[0] - 2].operand, _modified) ||
            body[sites[0] - 3].opcode != OpCodes.Ldc_I4_0 ||
            body[sites[0] + 1].opcode != OpCodes.Ldarg_0 ||
            body[sites[0] + 2].opcode != OpCodes.Ldfld || !Equals(body[sites[0] + 2].operand, _maxStep))
            throw new InvalidOperationException("FastBeltPathLane.MaxStep_S 的清脏标记与读缓存顺序已改变。");

        int site = sites[0];
        var replacement = new CodeInstruction(OpCodes.Call,
            PatchGuard.RequireOwnedHook(typeof(FastBeltMaxStepTraversal), nameof(Traverse)));
        replacement.labels.AddRange(body[site].labels);
        replacement.blocks.AddRange(body[site].blocks);
        body[site] = replacement;
        return body;
    }

    // 三个分支与原版 UpdateMaxStep 逐一对应：有货、无下游、空车道链。
    private static void Traverse(FastBeltPathLane lane)
    {
        if (lane.HasItem)
        {
            Publish(lane, lane.FirstItemDistance_S - FastBeltPathLaneState.ItemSpacing_S);
            return;
        }
        IItemReceiver? next = lane.NextLane;
        if (next == null)
        {
            Publish(lane, lane.Length_S - LaneConstants.ItemSpacingHalf);
            return;
        }

        List<FastBeltPathLane> chain = _chain ??= new List<FastBeltPathLane>(4);
        int start = chain.Count;
        FastBeltPathLane current = lane;
        try
        {
            Steps tail;
            while (true)
            {
                chain.Add(current);
                IItemReceiver nextLane = current.NextLane!;
                if (nextLane is not FastBeltPathLane node || node.HasItem || node.NextLane == null || !IsDirty(node))
                {
                    tail = nextLane.MaxStep_S;
                    break;
                }
                // 模拟 getter 进入下一段时清除脏标记，回环会读取尚未回填的缓存。
                _modifiedRef(_stateRef(node)) = false;
                current = node;
            }

            for (int i = chain.Count - 1; i >= start; i--)
            {
                tail = chain[i].Length_S + tail;
                Publish(chain[i], tail);
            }
        }
        finally
        {
            chain.RemoveRange(start, chain.Count - start);
        }
    }

    private static bool IsDirty(FastBeltPathLane lane) => _modifiedRef(_stateRef(lane));

    // 复刻 FastBeltPathLane.set_MaxStep_S：先写缓存，再清脏标记。
    private static void Publish(FastBeltPathLane lane, Steps maxStep)
    {
        _maxStepRef(lane) = maxStep;
        _modifiedRef(_stateRef(lane)) = false;
    }
}
