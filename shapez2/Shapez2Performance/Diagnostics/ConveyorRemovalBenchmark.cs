using System;
using System.Collections.Generic;
using System.Linq;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;

namespace Shapez2Performance;

internal static class ConveyorRemovalBenchmark
{
    internal static void Check(MapModel map, PlayerActionManager actions, Player player, Simulator simulator,
        GameMode mode, ShapeItem item, PerformanceLog log)
    {
        int initialIslands = map.IslandCount;
        int initialBuildings = map.BuildingCount;
        var origin = new GlobalChunkCoordinate(256, 256, 0);
        var transform = new GlobalChunkTransform(origin, GridRotation.NoRotate);
        var platform = mode.Islands.AllDefinitions.First(definition => definition.CustomData.Has<CanHoldBuildingsIslandTag>() &&
            definition.Layout.GetChunkPositions().Count == 1 && definition.Layout.GetChunkPositions()[0].Equals(ChunkVector.Zero) &&
            HasPlayableRow(new IslandLayoutQuery(definition, transform, mode.MaxBuildingLayer)));
        IslandModel removed = CreatePlatform(origin);
        IslandModel partialIsland = CreatePlatform(origin + new ChunkVector(2, 0, 0));
        IslandModel retained = CreatePlatform(origin + new ChunkVector(3, 0, 0));
        var targets = DeleteGroup(removed.Id);

        var belt = mode.Buildings.ForwardBelt;
        var outlet = belt.CustomData.Get<IBuildingConnectorData>().BuildingConnectorsOfType<BuildingItemOutput>()[0];
        GridRotation rotation = GridRotation.RotationsInClockwiseOrder.First(orientation =>
        {
            var basis = new GlobalTileTransform(GlobalTileCoordinate.Origin, orientation);
            return ((TileVector)outlet.Pivot(in basis).Direction).Equals(new TileVector(1, 0, 0));
        });
        GlobalTileCoordinate originTile = origin.ToOrigin_G();
        var whole = originTile + new TileVector(3, 6, 0);
        var partial = partialIsland.Position.ToOrigin_G() + new TileVector(17, 3, 0);
        var retainedTile = partial + new TileVector(4, 0, 0);
        using (map.StartBunchEdit())
        {
            for (int i = 0; i < 8; i++)
                PlaceBelt(whole + new TileVector(i, 0, 0));
            for (int i = 0; i < 6; i++)
                PlaceBelt(partial + new TileVector(i, 0, 0));
        }
        RequirePath(whole, 8);
        RequirePath(retainedTile, 6);
        Cargo(whole).Item = item;
        Cargo(partial).Item = item;
        Cargo(retainedTile).Item = item;

        var action = new ActionModifyIsland(map, player, new ActionModifyIsland.Payload(targets));
        int before = ConveyorPathRemoval.BatchedPaths;
        Execute(action, out IPlayerAction undo);
        int batched = ConveyorPathRemoval.BatchedPaths - before;
        bool original = Environment.GetCommandLineArgs().Contains(ConveyorPathRemoval.DisableArgument, StringComparer.Ordinal);
        if (batched != (original ? 0 : 1) || simulator.TryFindTileSimulation(in whole, out _))
            throw new InvalidOperationException($"整拆传送带的路径注销记录不符。批量注销 {batched} 条路径。");

        Execute(undo, out IPlayerAction redo);
        RequirePath(whole, 8);
        RequireCargo(whole);
        Execute(redo, out _);
        before = ConveyorPathRemoval.BatchedPaths;
        Execute(new ActionModifyIsland(map, player, new ActionModifyIsland.Payload(DeleteGroup(partialIsland.Id))), out _);
        if (ConveyorPathRemoval.BatchedPaths != before || simulator.TryFindTileSimulation(in partial, out _))
            throw new InvalidOperationException("跨平台传送带的被拆除端未走正常的部分拆除。");
        RequirePath(retainedTile, 3);
        RequireCargo(retainedTile);
        // The fixture crosses platform-edge tiles placed directly through the map API.
        var rebuilt = CreatePlatform(partialIsland.Position);
        using (map.StartBunchEdit())
        {
            for (int i = 0; i < 3; i++)
                PlaceBelt(partial + new TileVector(i, 0, 0));
        }
        RequirePath(partial, 6);
        RequireCargo(retainedTile);
        map.DeleteIsland(rebuilt.Id);
        map.DeleteIsland(retained.Id);
        if (map.IslandCount != initialIslands || map.BuildingCount != initialBuildings)
            throw new InvalidOperationException("传送带拆除样本没有恢复地图的原有数量。");
        log.LogInfo($"[blueprint benchmark] 整条路径批量注销 {batched} 条。跨平台传送带的保留端、重新接回与货物均通过核对。");

        List<ActionModifyIsland.DeletePayload> DeleteGroup(IslandId island)
        {
            var group = new List<ActionModifyIsland.DeletePayload> { new(island) };
            for (int i = 0; i < 31; i++)
                group.Add(new ActionModifyIsland.DeletePayload(CreatePlatform(origin + new ChunkVector(i, 2, 0)).Id));
            return group;
        }

        static bool HasPlayableRow(IslandLayoutQuery layout)
        {
            for (short x = 3; x < 11; x++)
            {
                var tile = new IslandTileCoordinate(x, 6, 0);
                if (!layout.IsValidAndBuildableTile_I(in tile) || layout.GetNotchFlag_I(in tile).HasValue)
                    return false;
            }
            return true;
        }

        IslandModel CreatePlatform(GlobalChunkCoordinate position) =>
            map.CreateIsland(platform, new GlobalChunkTransform(position, GridRotation.NoRotate), null!);

        void PlaceBelt(GlobalTileCoordinate position)
        {
            var transform = new GlobalTileTransform(position, rotation);
            map.CreateBuilding(belt, in transform, null!);
        }

        void RequirePath(GlobalTileCoordinate position, int count)
        {
            if (!simulator.TryFindTileSimulation(in position, out var simulation) ||
                simulation is not ConnectableConveyorSimulation path || path.Buildings.Count != count)
                throw new InvalidOperationException($"传送带位置 {position} 应属于一条 {count} 格长的路径。");
        }

        BeltSlotState Cargo(GlobalTileCoordinate position)
        {
            if (!map.TryGetBuilding(position, out var value))
                throw new InvalidOperationException($"找不到传送带 {position}。");
            return value.State.Cast<ConveyorSimulationState>().Slot0;
        }

        void RequireCargo(GlobalTileCoordinate position)
        {
            if (!item.Equals(Cargo(position).Item))
                throw new InvalidOperationException($"传送带 {position} 的货物不一致。");
        }

        void Execute(IPlayerAction current, out IPlayerAction reverse)
        {
            if (!actions.ExecuteActionImmediately_INTERNAL(current, out reverse))
                throw new InvalidOperationException("传送带拆除样本的操作失败。");
        }
    }
}
