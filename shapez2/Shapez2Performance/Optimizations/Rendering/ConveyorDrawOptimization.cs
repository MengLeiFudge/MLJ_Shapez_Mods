using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;
using Game.Core.Simulation;
using HarmonyLib;
using Unity.Mathematics;

namespace Shapez2Performance;

internal static class ConveyorDrawOptimization
{
    internal const string DisableArgument = "--mlj-perf-original-conveyor-draw";

    private static ConditionalWeakTable<ConnectableConveyorSimulation, PathCache>? _cache;
    private static FieldInfo _defsMapField = null!;

    internal static void Install(PatchBatch batch)
    {
        Type renderer = typeof(ConveyorSimulationRenderer);
        MethodInfo draw = PatchGuard.RequireMethod(renderer, "OnDrawDynamic",
            new[] { Hooks.EntityType.MakeByRefType(), typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireField(renderer, "Data", typeof(ConveyorSimulationRenderer.DrawData));
        _defsMapField = PatchGuard.RequireField(typeof(ConveyorSimulationRenderer.DrawData),
            "ConveyorBeltRenderingDefinitionsMap",
            typeof(IReadOnlyDictionary<BuildingDefinitionId, ConveyorSimulationRenderer.DrawData.BeltRenderingTuple>));
        PatchGuard.RequireBody(draw, "Buildings", "Draw");

        batch.Patch(draw, prefix: new HarmonyMethod(Hooks.DrawFastMethod));
        MapDrawerCacheLifetime.Register(batch, () => _cache = new(), () => _cache = null);
    }

    private abstract class Hooks : StatelessTileSimulationRenderer<ConnectableConveyorSimulation, ConveyorPathSimulation>
    {
        internal static MethodInfo DrawFastMethod => typeof(Hooks).GetMethod(nameof(DrawFast), BindingFlags.NonPublic | BindingFlags.Static)!;

        private static bool DrawFast(
            in Entity __0,
            FrameDrawOptions __1,
            ConveyorSimulationRenderer.DrawData ___Data)
        {
            if (_cache is not { } cache)
                return true;

            var localized = __0.LocalizedSimulation;
            var buildings = localized.Buildings;
            int buildingCount = buildings.Count;
            if (buildingCount == 0)
                return false;

            var slots = __0.Simulation.Lane.State.Slots;
            if (slots.Count < buildingCount * 2)
                return true;

            if (!cache.TryGetValue(localized, out var entry))
                entry = CachePath(cache, localized, ___Data);
            if (!entry.Valid || entry.Items.Length != buildingCount)
                return true;

            IBeltItemRenderer beltItems = __1.Renderers.BeltItems;
            InstancedMeshManager shapes = __1.Renderers.Shapes;
            float3 up = beltItems.BeltShapeHeight * WorldVector.Up;
            int shapeLod = __1.LOD.ShapeLOD;
            Steps slotLength = __0.Simulation.Lane.SlotLength_S;
            CachedSegment[] items = entry.Items;

            for (int i = 0; i < buildingCount; i++)
            {
                int secondIndex = (i << 1) + 1;
                BeltSlotState second = slots[secondIndex];
                if (second.Item != null)
                {
                    ref readonly CachedSegment seg = ref items[i];
                    LocalVector lv = seg.SecondHalf.GetPosFromProgress(Steps.Ratio(second.Progress_S, slotLength)).Rotate(seg.Rotation);
                    shapes.Add(beltItems.GetDrawData(second.Item, shapeLod),
                        FastMatrix.Translate(new float3(up.x + (lv.x + seg.X), up.y + seg.Z, up.z - (lv.y + seg.Y))));
                }

                BeltSlotState first = slots[secondIndex - 1];
                if (first.Item != null)
                {
                    ref readonly CachedSegment seg = ref items[i];
                    LocalVector lv = seg.FirstHalf.GetPosFromProgress(Steps.Ratio(first.Progress_S, slotLength)).Rotate(seg.Rotation);
                    shapes.Add(beltItems.GetDrawData(first.Item, shapeLod),
                        FastMatrix.Translate(new float3(up.x + (lv.x + seg.X), up.y + seg.Z, up.z - (lv.y + seg.Y))));
                }
            }
            return false;
        }

        internal static Type EntityType => typeof(Entity);
    }

    // 只在首次绘制路径时捕获渲染定义，命中缓存的每一帧都直接读取当前车槽。
    private static PathCache CachePath(ConditionalWeakTable<ConnectableConveyorSimulation, PathCache> cache,
        ConnectableConveyorSimulation path, ConveyorSimulationRenderer.DrawData data) =>
        cache.GetValue(path, key => BuildCache(key.Buildings, data));

    private static PathCache BuildCache(IReadOnlyList<BuildingInstance> buildings, ConveyorSimulationRenderer.DrawData data)
    {
        int count = buildings.Count;
        var result = new CachedSegment[count];
        var map = (IReadOnlyDictionary<BuildingDefinitionId, ConveyorSimulationRenderer.DrawData.BeltRenderingTuple>)_defsMapField.GetValue(data);
        for (int i = 0; i < count; i++)
        {
            BuildingInstance building = buildings[i];
            if (!map.TryGetValue(building.Definition.Id, out var tuple))
                return PathCache.Invalid;
            GlobalTileCoordinate pos = building.Transform.Position;
            result[i] = new CachedSegment(tuple.FirstHalf, tuple.SecondHalf, pos.x, pos.y, pos.z, building.Transform.Rotation);
        }
        return new PathCache(result);
    }

    private readonly struct CachedSegment
    {
        internal readonly IBeltLaneRendererDefinition FirstHalf;
        internal readonly IBeltLaneRendererDefinition SecondHalf;
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;
        internal readonly GridRotation Rotation;

        internal CachedSegment(IBeltLaneRendererDefinition firstHalf, IBeltLaneRendererDefinition secondHalf,
            int x, int y, int z, GridRotation rotation)
        {
            FirstHalf = firstHalf;
            SecondHalf = secondHalf;
            X = x;
            Y = y;
            Z = z;
            Rotation = rotation;
        }
    }

    private sealed class PathCache
    {
        internal static readonly PathCache Invalid = new(Array.Empty<CachedSegment>(), valid: false);
        internal readonly CachedSegment[] Items;
        internal readonly bool Valid;

        internal PathCache(CachedSegment[] items, bool valid = true)
        {
            Items = items;
            Valid = valid;
        }
    }
}
