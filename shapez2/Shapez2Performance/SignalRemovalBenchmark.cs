using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx.Logging;
using Game.Core.Coordinates;

namespace Shapez2Performance;

internal static class SignalRemovalBenchmark
{
    internal static void Check(MapModel map, PlayerActionManager actions, Player player, Simulator simulator, GameMode mode, ManualLogSource log)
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
        CheckBuildingSelection(map, actions, player, simulator, mode, platform, transform);
        log.LogInfo("[blueprint benchmark] 已核对大线路仅拆一部分时保留末端，以及框选拆除和撤销。");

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

    internal static void MeasureConnectedSelection(MapModel map, IslandId island, ManualLogSource log)
    {
        var buildings = new List<BuildingModel>();
        map.GetIslandBuildings(island, buildings);
        if (buildings.Count < 128)
            return;
        var cross = new BuildingDefinitionId("WireDefaultCrossInternalVariant");
        if (buildings.Any(building => !building.Definition.Id.Equals(cross)))
            return;

        BuildingModel start = default;
        ConnectableSignalNetwork? largest = null;
        foreach (BuildingModel wire in buildings)
        {
            if (map.Simulator.TryFindTileSimulation(wire.Tile_G, out var simulation) &&
                simulation is ConnectableSignalNetwork network && network.Junctions.Count > (largest?.Junctions.Count ?? 0))
            {
                start = wire;
                largest = network;
            }
        }
        if (largest == null || largest.Junctions.Count < 128)
            throw new InvalidOperationException("样本未找到大电线网络。");

        var positions = largest.Junctions.Select(junction => junction.Building.Transform.Position).ToHashSet();
        var expected = buildings.Where(building => positions.Contains(building.Tile_G) && building.DefinitionGroup().Selectable)
            .Select(building => building.Id);
        var timer = Stopwatch.StartNew();
        var selected = BuildingSelectionUtils.FindConnectedBuildings(new[] { start }, map, map.Simulator,
            building => building.DefinitionGroup().Selectable).Select(building => building.Id).ToHashSet();
        timer.Stop();
        if (!selected.SetEquals(expected))
            throw new InvalidOperationException("选中相连建筑所得的电线与样本不一致。");
        log.LogInfo($"[blueprint benchmark] 选中 {selected.Count} 段相连电线，耗时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
    }

    private static void CheckBuildingSelection(MapModel map, PlayerActionManager actions, Player player, Simulator simulator,
        GameMode mode, IIslandDefinition platform, GlobalChunkTransform transform)
    {
        const int width = 12;
        const int count = width * width;
        var island = map.CreateIsland(platform, transform, null!);
        var origin = transform.Position.ToOrigin_G() + new TileVector(4, 4, 0);
        var wire = mode.Buildings.GetDefinition(new BuildingDefinitionId("WireDefaultCrossInternalVariant"));
        var wires = new List<DeleteBuildingPayload>(count);
        for (int j = 0; j < width; j++)
        {
            for (int i = 0; i < width; i++)
            {
                var pose = new GlobalTileTransform(origin + new TileVector(i, j, 0), GridRotation.NoRotate);
                var building = map.CreateBuilding(wire, in pose, null!);
                wires.Add(new DeleteBuildingPayload(building, forceAllowDelete: true));
            }
        }
        var retained = origin + new TileVector(width - 1, width - 1, 0);
        RequireJunctions(count);
        var partial = wires.GetRange(0, count - 1);
        Execute(new ActionModifyBuildings(map, player, new ModifyBuildingsPayload(partial), useBunchEditMode: true), out var undo);
        RequireJunctions(1);
        if (simulator.TryFindTileSimulation(in origin, out _))
            throw new InvalidOperationException("框选拆除后仍能找到已删除的信号节点。");
        Execute(undo, out _);
        RequireJunctions(count);
        Execute(new ActionModifyBuildings(map, player, new ModifyBuildingsPayload(wires), useBunchEditMode: true), out undo);
        if (simulator.TryFindTileSimulation(in origin, out _) || simulator.TryFindTileSimulation(in retained, out _))
            throw new InvalidOperationException("框选整网拆除后仍留有信号节点。");
        Execute(undo, out _);
        RequireJunctions(count);
        map.DeleteIsland(island.Id);

        void RequireJunctions(int expected)
        {
            if (!simulator.TryFindTileSimulation(in retained, out var simulation) || simulation is not ConnectableSignalNetwork network ||
                network.Junctions.Count != expected)
                throw new InvalidOperationException($"保留端的信号线路应有 {expected} 个节点。");
            var tiles = new HashSet<GlobalTileCoordinate>();
            for (int i = 0; i < network.NumOccupiedTiles; i++)
                tiles.Add(network.GetOccupiedTile(i));
            if (tiles.Count != expected || !tiles.Contains(retained) || tiles.Contains(origin) != (expected == count))
                throw new InvalidOperationException("拆线或撤销后的电线占地与样本不一致。");
        }

        void Execute(IPlayerAction action, out IPlayerAction reverse)
        {
            if (!actions.ExecuteActionImmediately_INTERNAL(action, out reverse))
                throw new InvalidOperationException("信号线路框选拆除样本的操作失败。");
        }
    }
}
