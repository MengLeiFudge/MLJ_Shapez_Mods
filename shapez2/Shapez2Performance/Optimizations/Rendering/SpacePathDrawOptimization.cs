using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Content.AtomicIslands.Conveyors;
using Game.Content.AtomicIslands.Mergers;
using Game.Content.AtomicIslands.Splitter;
using Game.Content.Features.SpacePaths;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using HarmonyLib;
using Unity.Mathematics;

namespace Shapez2Performance;

internal static class SpacePathDrawOptimization
{
    internal const string DisableArgument = "--mlj-perf-original-space-path-draw";

    private static readonly Action<SpaceConveyorSimulation, short, short, ICollection<SpacePathTravellingItemData>> ConveyorItems = SpaceConveyorSimulationRenderer.GetAllItemData;
    private static readonly Action<SpaceMergerSimulation, short, short, ICollection<SpacePathTravellingItemData>> MergerItems = SpaceMergerSimulationRenderer.GetAllItemData;
    private static readonly Action<SpaceSplitterSimulation, short, short, ICollection<SpacePathTravellingItemData>> SplitterItems = SpaceSplitterSimulationRenderer.GetAllItemData;
    [ThreadStatic] private static List<SpacePathTravellingItemData>? _scratchItems;
    private static ConditionalWeakTable<IConnectableSimulation, CachedEndpoints>? _cache;

    internal static void Install(PatchBatch batch)
    {
        // Mono 共享引用类型闭泛型的方法体，只需打一处入口并在内部按运行时模拟类型分发。
        Hooks.Install(batch);
        MapDrawerCacheLifetime.Register(batch, () => _cache = new(), () => _cache = null);
    }

    private abstract class Hooks : SpacePathSimulationRenderer<SpaceConveyorSimulation, ISpacePathInputConnector, ISpacePathOutputConnector>
    {
        private Hooks() : base(null!) { }

        internal static void Install(PatchBatch batch)
        {
            Type baseType = typeof(SpacePathSimulationRenderer<SpaceConveyorSimulation, ISpacePathInputConnector, ISpacePathOutputConnector>);
            MethodInfo draw = PatchGuard.RequireMethod(baseType, "OnDrawDynamic",
                new[] { typeof(Entity).MakeByRefType(), typeof(FrameDrawOptions) }, typeof(void));
            PatchGuard.RequireBody(draw, "ShouldRenderPlatformContentsAtLayer", "GetItems", "DrawItems");
            batch.Patch(draw, prefix: new HarmonyMethod(typeof(Hooks).GetMethod(nameof(DrawPrefix), BindingFlags.NonPublic | BindingFlags.Static)!));
        }

        private static bool DrawPrefix(in Entity __0, FrameDrawOptions __1)
        {
            if (_cache == null)
                return true;

            // Mono 共享方法体下，__0.Simulation 的运行时类型可能是任意子类模拟。
            object sim = __0.Simulation;
            if (sim is SpaceConveyorSimulation conveyor)
                return DrawShared(__0.LocalizedSimulation, conveyor, __0.Transform.Position.z, __1, ConveyorItems);
            if (sim is SpaceMergerSimulation merger)
                return DrawShared(__0.LocalizedSimulation, merger, __0.Transform.Position.z, __1, MergerItems);
            if (sim is SpaceSplitterSimulation splitter)
                return DrawShared(__0.LocalizedSimulation, splitter, __0.Transform.Position.z, __1, SplitterItems);
            return true;
        }
    }

    private static bool DrawShared<TSimulation>(
        IConnectableSimulation localized,
        TSimulation simulation,
        short layerZ,
        FrameDrawOptions options,
        Action<TSimulation, short, short, ICollection<SpacePathTravellingItemData>> getItems)
    {
        if (!options.ShouldRenderPlatformContentsAtLayer(layerZ))
            return false;

        CachedEndpoints endpoints = _cache!.GetValue(localized, static sim => BuildEndpoints(sim));
        if (!endpoints.HasShape && !endpoints.HasFluid)
            return false;

        var items = _scratchItems ??= new List<SpacePathTravellingItemData>(32);
#pragma warning disable CS0618
        SpacePathItemRenderingConfig? shapeConfig = endpoints.HasShape ? options.Theme.BaseResources.SpaceBelts.ItemRenderingConfig : null;
        SpacePathItemRenderingConfig? fluidConfig = endpoints.HasFluid ? options.Theme.BaseResources.SpacePipes.ItemRenderingConfig : null;
#pragma warning restore CS0618

        for (short lane = 0; lane < 4; lane++)
        {
            for (short layer = 0; layer < 3; layer++)
            {
                items.Clear();
                getItems(simulation, lane, layer, items);
                if (items.Count == 0)
                    continue;
                if (shapeConfig != null)
                    DrawItems<ShapeSpacePathBeltItemRendererAdapter, ShapeItem>(options, default, shapeConfig, endpoints.ShapePairs, endpoints.ShapeOutputCount, items, lane, layer);
                if (fluidConfig != null)
                    DrawItems<FluidSpacePathBeltItemRendererAdapter, FluidPackageItem>(options, default, fluidConfig, endpoints.FluidPairs, endpoints.FluidOutputCount, items, lane, layer);
            }
        }
        items.Clear();
        return false;
    }

    private static void DrawItems<TAdapter, TItem>(
        FrameDrawOptions options,
        TAdapter adapter,
        SpacePathItemRenderingConfig config,
        PairGeometry[] pairs,
        int outputCount,
        List<SpacePathTravellingItemData> items,
        int columnIndex,
        int layerIndex)
        where TAdapter : struct, ISpacePathBeltItemRendererAdapter<TItem>
        where TItem : IBeltItem
    {
        float lateral = ((float)layerIndex - 1f) * config.TracksSpacing + ((float)columnIndex - 1.5f) * config.TrackItemsSpacing;
        WorldVector vertical = new WorldVector(0f, 0f, config.LayerOffset * layerIndex + config.Height);

        for (int i = 0; i < items.Count; i++)
        {
            SpacePathTravellingItemData data = items[i];
            int pairIndex = data.InputIndex * outputCount + data.OutputIndex;
            if ((uint)pairIndex >= (uint)pairs.Length)
                continue;
            ref readonly PairGeometry pair = ref pairs[pairIndex];
            WorldCoordinate p1 = pair.StartBase + lateral * pair.StartRight + vertical;
            WorldCoordinate translation;
            if (pair.IsTurn)
            {
                WorldCoordinate center = pair.TurnCenterBase + vertical;
                float radius = math.distance(p1, center);
                math.sincos(data.Progress * MathF.PI * 0.5f, out float s, out float c);
                translation = center + pair.TurnDirIn * (s * radius) + pair.TurnDirOut * (c * radius);
            }
            else
            {
                WorldCoordinate p2 = pair.EndBase + lateral * pair.EndRight + vertical;
                translation = math.lerp(p1, p2, data.Progress);
            }
            adapter.RenderItem(options, (TItem)data.BeltItem, FastMatrix.Translate(in translation));
        }
    }

    private static CachedEndpoints BuildEndpoints(IConnectableSimulation sim)
    {
        List<GlobalChunkPivot>? shapeIn = null, shapeOut = null, fluidIn = null, fluidOut = null;
        int count = sim.NumConnectors;
        for (int i = 0; i < count; i++)
        {
            ISimulationConnector connector = sim.GetConnector(i);
            if (connector is IItemInputChunkConnector<ShapeItem> si)
                (shapeIn ??= new List<GlobalChunkPivot>(2)).Add(si.Pivot);
            else if (connector is IItemOutputChunkConnector<ShapeItem> so)
                (shapeOut ??= new List<GlobalChunkPivot>(2)).Add(so.Pivot);
            else if (connector is IItemInputChunkConnector<FluidPackageItem> fi)
                (fluidIn ??= new List<GlobalChunkPivot>(2)).Add(fi.Pivot);
            else if (connector is IItemOutputChunkConnector<FluidPackageItem> fo)
                (fluidOut ??= new List<GlobalChunkPivot>(2)).Add(fo.Pivot);
        }

        PairGeometry[] shapePairs = BuildPairs(shapeIn, shapeOut, out int shapeOutCount);
        PairGeometry[] fluidPairs = BuildPairs(fluidIn, fluidOut, out int fluidOutCount);
        return new CachedEndpoints(shapePairs, shapeOutCount, fluidPairs, fluidOutCount);
    }

    private static PairGeometry[] BuildPairs(List<GlobalChunkPivot>? inputs, List<GlobalChunkPivot>? outputs, out int outputCount)
    {
        if (inputs == null || outputs == null || inputs.Count == 0 || outputs.Count == 0)
        {
            outputCount = 0;
            return Array.Empty<PairGeometry>();
        }
        outputCount = outputs.Count;
        var pairs = new PairGeometry[inputs.Count * outputCount];
        for (int i = 0; i < inputs.Count; i++)
        {
            GlobalChunkPivot pIn = inputs[i];
            GlobalChunkCoordinate cIn = pIn.Position + pIn.Direction;
            WorldCoordinate startBase = WorldCoordinate.Lerp(cIn.ToCenter_W(), pIn.Position.ToCenter_W(), 0.5f);
            WorldVector startRight = WorldVector.ByDirection(pIn.Direction.Opposite.ToTileDirection().Rotate(GridRotation.RotateCW));
            WorldVector turnDirIn = TileVector.ByDirection(pIn.Direction.Opposite.ToTileDirection()).ToWorld();
            for (int o = 0; o < outputCount; o++)
            {
                GlobalChunkPivot pOut = outputs[o];
                GlobalChunkCoordinate cOut = pOut.Position + pOut.Direction;
                WorldCoordinate endBase = WorldCoordinate.Lerp(pIn.Position.ToCenter_W(), cOut.ToCenter_W(), 0.5f);
                WorldVector endRight = WorldVector.ByDirection(pOut.Direction.ToTileDirection().Rotate(GridRotation.RotateCW));
                bool isTurn = pIn.Direction.Opposite != pOut.Direction;
                WorldCoordinate turnCenter = isTurn ? WorldCoordinate.Lerp(cIn.ToCenter_W(), cOut.ToCenter_W(), 0.5f) : default;
                WorldVector turnDirOut = isTurn ? TileVector.ByDirection(pOut.Direction.Opposite.ToTileDirection()).ToWorld() : default;
                pairs[i * outputCount + o] = new PairGeometry(startBase, endBase, startRight, endRight, isTurn, turnCenter, turnDirIn, turnDirOut);
            }
        }
        return pairs;
    }

    private readonly struct PairGeometry
    {
        internal readonly WorldCoordinate StartBase;
        internal readonly WorldCoordinate EndBase;
        internal readonly WorldVector StartRight;
        internal readonly WorldVector EndRight;
        internal readonly bool IsTurn;
        internal readonly WorldCoordinate TurnCenterBase;
        internal readonly WorldVector TurnDirIn;
        internal readonly WorldVector TurnDirOut;

        internal PairGeometry(WorldCoordinate startBase, WorldCoordinate endBase, WorldVector startRight, WorldVector endRight,
            bool isTurn, WorldCoordinate turnCenterBase, WorldVector turnDirIn, WorldVector turnDirOut)
        {
            StartBase = startBase;
            EndBase = endBase;
            StartRight = startRight;
            EndRight = endRight;
            IsTurn = isTurn;
            TurnCenterBase = turnCenterBase;
            TurnDirIn = turnDirIn;
            TurnDirOut = turnDirOut;
        }
    }

    private sealed class CachedEndpoints
    {
        internal readonly PairGeometry[] ShapePairs;
        internal readonly int ShapeOutputCount;
        internal readonly PairGeometry[] FluidPairs;
        internal readonly int FluidOutputCount;
        internal bool HasShape => ShapePairs.Length != 0;
        internal bool HasFluid => FluidPairs.Length != 0;

        internal CachedEndpoints(PairGeometry[] shapePairs, int shapeOutputCount, PairGeometry[] fluidPairs, int fluidOutputCount)
        {
            ShapePairs = shapePairs;
            ShapeOutputCount = shapeOutputCount;
            FluidPairs = fluidPairs;
            FluidOutputCount = fluidOutputCount;
        }
    }
}
