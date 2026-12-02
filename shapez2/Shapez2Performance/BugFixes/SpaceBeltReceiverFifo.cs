using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SpaceBeltReceiverFifo
{
    internal const string DisableArgument = "--mlj-perf-original-space-belt-receiver-fifo";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo sync = PatchGuard.RequireBody(PatchGuard.RequireMethod(
                typeof(SpacePathToBeltPortReceiverSimulationState), "Sync", new[] { typeof(ISerializationVisitor) },
                typeof(void)),
            "OutdatedBlobSkipRemainingBytesException", "InputLaneState", "PathLaneState", "BufferState");
        batch.Patch(sync, postfix: new HarmonyMethod(typeof(SpaceBeltReceiverFifo), nameof(RestoreSavedOrder)));
    }

    // SimulationBufferState.Sync 写入按队首到队尾，读档时却反转到队首，接收口缓冲顺序会被读档翻转。
    // 补丁只在太空带接收口读档后恢复写入顺序，其他共用该状态类型的缓冲保持原版行为，存档字节不变。
    private static void RestoreSavedOrder(SpacePathToBeltPortReceiverSimulationState __instance,
        ISerializationVisitor visitor)
    {
        if (visitor.Writing)
            return;
        ReverseQueue(__instance.BufferState.Queue);
    }

    private static void ReverseQueue<T>(Queue<T> queue)
    {
        if (queue.Count < 2)
            return;
        T[] items = queue.ToArray();
        queue.Clear();
        Array.Reverse(items);
        foreach (T item in items)
            queue.Enqueue(item);
    }
}
