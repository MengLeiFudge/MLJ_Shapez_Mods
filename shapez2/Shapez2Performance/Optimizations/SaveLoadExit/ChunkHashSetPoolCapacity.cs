using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ChunkHashSetPoolCapacity
{
    internal const string DisableArgument = "--mlj-perf-original-chunk-hashset-pool";
    private const int MaximumRetainedBuckets = 4096;

    internal static void Install(PatchBatch batch)
    {
        Type poolable = typeof(ScopedHashSet<GlobalChunkCoordinate>);
        Type set = typeof(HashSet<GlobalChunkCoordinate>);
        PatchGuard.RequireBody(PatchGuard.RequireMethod(set, nameof(HashSet<GlobalChunkCoordinate>.EnsureCapacity),
            new[] { typeof(int) }, typeof(int)), "_buckets", "SetCapacity");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(set, nameof(HashSet<GlobalChunkCoordinate>.TrimExcess),
            Type.EmptyTypes, typeof(void)), "_count", "_buckets", "_slots");
        MethodInfo dispose = PatchGuard.RequireMethod(poolable, nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void));
        MethodInfo release = PatchGuard.RequireMethod(poolable, nameof(ScopedHashSet<GlobalChunkCoordinate>.Return),
            new[] { poolable }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(dispose, "_Pool", "Return"),
            prefix: new HarmonyMethod(typeof(ChunkHashSetPoolCapacity), nameof(TrimOnDispose)) { priority = Priority.Last });
        batch.Patch(PatchGuard.RequireBody(release, "_Pool", "Return"),
            prefix: new HarmonyMethod(typeof(ChunkHashSetPoolCapacity), nameof(TrimOnReturn)) { priority = Priority.Last });
    }

    private static void TrimOnDispose(ScopedHashSet<GlobalChunkCoordinate> __instance) => Trim(__instance);

    private static void TrimOnReturn(ScopedHashSet<GlobalChunkCoordinate>? __0)
    {
        if (__0 != null)
            Trim(__0);
    }

    private static void Trim(HashSet<GlobalChunkCoordinate> set)
    {
        if (set.EnsureCapacity(0) <= MaximumRetainedBuckets)
            return;
        set.Clear();
        set.TrimExcess();
        // 原版 Return 继续完成归还与 NumPendingInstances 的递减。
    }
}
