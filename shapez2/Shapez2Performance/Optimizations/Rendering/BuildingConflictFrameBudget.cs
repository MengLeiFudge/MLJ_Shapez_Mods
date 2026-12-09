using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class BuildingConflictFrameBudget
{
    internal const string DisableArgument = "--mlj-perf-original-building-conflict-frame-budget";
    private const int StepsPerFrame = 2048;

    private static readonly ConditionalWeakTable<HUDBuildingConflictIndicatorsVisualization, Dictionary<IslandId, Scan>> Runs = new();
    private static MethodInfo _draw = null!;

    internal static void Install(PatchBatch batch)
    {
        Type target = typeof(HUDBuildingConflictIndicatorsVisualization);
        Type patch = typeof(BuildingConflictFrameBudget);
        _draw = PatchGuard.RequireBody(PatchGuard.RequireMethod(target, "Draw",
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(IMapModel), typeof(MapCullResult) }, typeof(void)), "Alpha", "GetEntry", "BillboardMesh", "PulseAnimation");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(Map), "GetIslandBuildings",
            new[] { typeof(IslandId), typeof(List<BuildingId>) }, typeof(void)), "IslandChunksMap", "GetChunkBuildings");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(target, "ComputeCacheEntry",
            new[] { typeof(IslandModel) }, PatchGuard.RequireType("HUDBuildingConflictIndicatorsVisualization+CacheEntry, SPZGameAssembly")),
            "GetBuildings", "get_NumConnectors", "GetConnection", "get_IsConflicting");
        var building = new HarmonyMethod(patch, nameof(InvalidateBuilding));
        foreach (string method in new[] { "OnBuildingAdded", "OnBuildingRemoved" })
            batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(target, method,
                new[] { typeof(BuildingModel) }, typeof(void)), "Remove", "Dispose"), prefix: building);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(target, "OnIslandRemoved",
            new[] { typeof(IslandModel) }, typeof(void)), "Remove", "Dispose"), prefix: new HarmonyMethod(patch, nameof(InvalidateIsland)));
        batch.Patch(_draw, prefix: new HarmonyMethod(patch, nameof(Draw)) { priority = Priority.Last });
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(target, nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void)),
            "Unregister", "Cache"), prefix: new HarmonyMethod(patch, nameof(Dispose)));
    }

    private static void InvalidateBuilding(HUDBuildingConflictIndicatorsVisualization __instance, BuildingModel __0) =>
        InvalidateIsland(__instance, __0.Island);

    private static void InvalidateIsland(HUDBuildingConflictIndicatorsVisualization __instance, IslandModel __0)
    {
        if (Runs.TryGetValue(__instance, out var scans) && scans.Remove(__0.Id, out var scan))
            scan.Dispose();
    }

    private static void Dispose(HUDBuildingConflictIndicatorsVisualization __instance)
    {
        if (Runs.TryGetValue(__instance, out var scans))
        {
            foreach (var scan in scans.Values)
                scan.Dispose();
            Runs.Remove(__instance);
        }
    }

    private static bool Draw(HUDBuildingConflictIndicatorsVisualization __instance, FrameDrawOptionsNoLOD __0,
        IMapModel __1, MapCullResult __2, float ___Alpha)
    {
        if (__1.GetType() != typeof(MapModel) || PerformanceRuntime.HasExternalPatches(_draw))
            return true;
        if (___Alpha < 0.01f || __0.Viewport.Zoom > 5000f)
            return false;

        var scans = Runs.GetValue(__instance, static _ => new Dictionary<IslandId, Scan>());
        IMeshReference mesh = GeometryHelpers.BillboardMesh;
#pragma warning disable CS0618 // 保留原版主题的提示图标材质。
        var material = __0.Theme.BaseResources.UXBuildingConflictVisualizationIndicatorMaterial;
#pragma warning restore CS0618
        Quaternion rotation = __0.Viewport.MainCamera.transform.rotation;
        Vector3 scale = Vector3.one * (math.clamp(__0.Viewport.Zoom / 50f, 0.5f, 10f) * (1f + HUDTheme.PulseAnimation() * 0.3f) * ___Alpha);
        int remaining = StepsPerFrame;
        foreach (var island in __2.Islands)
        {
            if (!scans.TryGetValue(island.IslandId, out var scan))
            {
                if (remaining == 0)
                    continue;
                scans.Add(island.IslandId, scan = new Scan(__1.GetIsland(island.IslandId)));
            }
            scan.Advance(ref remaining);
            foreach (var pivot in scan.Indicators)
            {
                if (!__0.ShouldRenderPlatformContentsAtLayer(pivot.Position.ToChunkCoordinate().z))
                    continue;
                WorldCoordinate position = pivot.Position.ToCenter_W() + 0.35f * WorldVector.ByDirection(pivot.Direction) + 0.35f * WorldVector.Up;
                __0.Renderers.UI.Add(mesh, material, Matrix4x4.TRS((Vector3)position, rotation, scale));
            }
        }
        return false;
    }

    private sealed class Scan : IDisposable
    {
        private IEnumerator<GlobalTilePivot?>? _iterator;
        internal readonly List<GlobalTilePivot> Indicators = new();

        internal Scan(IslandModel island) => _iterator = Steps(island).GetEnumerator();

        internal void Advance(ref int remaining)
        {
            while (_iterator != null && remaining > 0)
            {
                remaining--;
                if (!_iterator.MoveNext())
                {
                    Dispose();
                    return;
                }
                if (_iterator.Current is { } pivot)
                    Indicators.Add(pivot);
            }
        }

        public void Dispose()
        {
            _iterator?.Dispose();
            _iterator = null;
        }

        private static IEnumerable<GlobalTilePivot?> Steps(IslandModel island)
        {
            // Each chunk, building and connector consumes a step, including those without indicators.
            foreach (var chunk in island.Definition.Layout.GetChunkPositions())
            {
                yield return null;
                foreach (var id in island.GetChunkBuildings(chunk.ToGlobal(island.Transform)))
                {
                    yield return null;
                    var building = island.Map.GetBuilding(id);
                    var group = building.DefinitionGroup();
                    if (!group.RenderConflictIndicatorMeshes || !group.RenderConflictIndicatorVisualization)
                        continue;
                    int count = building.NumConnectors;
                    for (int i = 0; i < count; i++)
                    {
                        var connection = building.GetConnection(i);
                        yield return connection.IsConflicting ? connection.FromConnector.Pivot : null;
                    }
                }
            }
        }
    }
}
