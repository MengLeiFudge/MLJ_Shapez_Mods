using System;
using System.Linq;
using BepInEx.Logging;
using Game.Core.Coordinates;

namespace Shapez2Performance;

internal static class SignalRemovalBenchmark
{
    internal static void Check(MapModel map, Simulator simulator, GameMode mode, ManualLogSource log)
    {
        int initialIslands = map.IslandCount;
        int initialBuildings = map.BuildingCount;
        var origin = new GlobalChunkCoordinate(256, 256, 0);
        var transform = new GlobalChunkTransform(origin, GridRotation.NoRotate);
        var platform = mode.Islands.AllDefinitions.First(definition => definition.CustomData.Has<CanHoldBuildingsIslandTag>() &&
            definition.Layout.GetChunkPositions().Count == 1 && definition.Layout.GetChunkPositions()[0].Equals(ChunkVector.Zero) &&
            HasPlayableRow(new IslandLayoutQuery(definition, transform, mode.MaxBuildingLayer)));
        var island = map.CreateIsland(platform, transform, null!);
        var wire = mode.Buildings.WireForward;
        var junctions = wire.CustomData.Get<IBuildingConnectorData>().BuildingConnectorsOfType<BuildingSignalJunction>();
        var rotation = GridRotation.RotationsInClockwiseOrder.First(orientation =>
        {
            var basis = new GlobalTileTransform(GlobalTileCoordinate.Origin, orientation);
            return junctions.Any(junction => ((TileVector)junction.Pivot(in basis).Direction).Equals(new TileVector(1, 0, 0)));
        });
        var left = origin.ToOrigin_G() + new TileVector(3, 6, 0);
        var middle = left + new TileVector(1, 0, 0);
        var right = middle + new TileVector(1, 0, 0);
        PlaceWire(left);
        var centerWire = PlaceWire(middle);
        PlaceWire(right);
        RequireJoin(joined: true);

        map.DeleteBuilding(centerWire.Id);
        if (simulator.TryFindTileSimulation(in middle, out _))
            throw new InvalidOperationException("拆线后仍能找到已删除的信号节点。");
        RequireJoin(joined: false);

        PlaceWire(middle);
        RequireJoin(joined: true);
        map.DeleteIsland(island.Id);
        if (map.IslandCount != initialIslands || map.BuildingCount != initialBuildings ||
            simulator.TryFindTileSimulation(in left, out _) || simulator.TryFindTileSimulation(in middle, out _) ||
            simulator.TryFindTileSimulation(in right, out _))
            throw new InvalidOperationException("整平台删除后仍留有信号节点或世界对象。");
        log.LogInfo("[blueprint benchmark] 已核对信号线路的断开、重新接通与整平台注销。");

        BuildingModel PlaceWire(GlobalTileCoordinate position)
        {
            var pose = new GlobalTileTransform(position, rotation);
            return map.CreateBuilding(wire, in pose, null!);
        }

        void RequireJoin(bool joined)
        {
            if (!simulator.TryFindTileSimulation(in left, out var first) || first is not ConnectableSignalNetwork leftNetwork ||
                !simulator.TryFindTileSimulation(in right, out var second) || second is not ConnectableSignalNetwork rightNetwork ||
                ReferenceEquals(first, second) != joined)
                throw new InvalidOperationException("拆线或接线后的信号线路拓扑不符。");
            if (leftNetwork.NumOccupiedChunks != 1 || leftNetwork.GetOccupiedChunk(0) != origin ||
                rightNetwork.NumOccupiedChunks != 1 || rightNetwork.GetOccupiedChunk(0) != origin)
                throw new InvalidOperationException("拆线或接线后的信号线路区块不符。");
        }

        static bool HasPlayableRow(IslandLayoutQuery layout)
        {
            for (short x = 3; x <= 5; x++)
            {
                var tile = new IslandTileCoordinate(x, 6, 0);
                if (!layout.IsValidAndBuildableTile_I(in tile) || layout.GetNotchFlag_I(in tile).HasValue)
                    return false;
            }
            return true;
        }
    }
}
