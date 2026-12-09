using System;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Islands.Notches;
using HarmonyLib;

namespace Shapez2Performance;

internal static class IslandNotchDrawRange
{
    internal const string DisableArgument = "--mlj-perf-original-island-notch-draw-range";
    private const int MaxDistanceSquared = 810000;

    internal static void Install(PatchBatch batch)
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), DisableArgument) >= 0)
            return;

        var draw = PatchGuard.RequireMethod(typeof(IslandNotchesDrawer), nameof(IslandNotchesDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        var drawNotch = PatchGuard.RequireMethod(typeof(IslandNotchDrawer), nameof(IslandNotchDrawer.DrawNotch),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(NotchChunkCacheEntry<IslandNotchDrawer.TileDrawCache>),
                typeof(NotchCacheEntry<IslandNotchDrawer.TileDrawCache>), typeof(LODRenderConfig), typeof(float) }, typeof(void));
        PatchGuard.RequireBody(draw, "get_InOverviewMode", "GetNotchCacheEntry", "get_Values", "DrawNotch");
        PatchGuard.RequireBody(drawNotch, "凹口距离上限", body => body.Count >= 4 &&
            (Equals(body[0].operand, MaxDistanceSquared) || Equals(body[0].operand, (float)MaxDistanceSquared)));
        batch.Patch(draw, prefix: new HarmonyMethod(typeof(IslandNotchDrawRange), nameof(Draw)) { priority = Priority.Low });
    }

    private static bool Draw(FrameDrawOptionsNoLOD __0, MapCullResult __1,
        MapNotchesCache<IslandNotchDrawer.TileDrawCache> ___Cache, IslandNotchDrawer ___NotchDrawer)
    {
        if (__0.InOverviewMode)
            return false;

        var chunks = __1.Chunks;
        for (int i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            // 距离判断先于原版插值更新，远处凹口依旧停在当时的动画相位。
            if (chunk.CameraDistanceSquare > MaxDistanceSquared || !__0.ShouldRenderPlatformContentsAtLayer(chunk.Chunk_G.z))
                continue;
            var entry = ___Cache.GetNotchCacheEntry(chunk.Chunk_G);
            if (!entry.SupportsNotches)
                continue;
            foreach (var notch in entry.NotchCacheEntriesByDirection.Values)
                ___NotchDrawer.DrawNotch(__0, entry, notch, chunk.LOD, chunk.CameraDistanceSquare);
        }
        return false;
    }
}
