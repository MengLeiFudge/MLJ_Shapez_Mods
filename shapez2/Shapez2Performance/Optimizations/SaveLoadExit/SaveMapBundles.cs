using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveMapBundles
{
    private const int MaxInitialCapacity = 8 * 1024 * 1024;
    private static readonly uint IslandCheckpoint = SerializationUtils.StringToCheckpoint("island");
    private static readonly uint BuildingsCheckpoint = SerializationUtils.StringToCheckpoint("buildings");
    private static readonly uint BuildingCheckpoint = SerializationUtils.StringToCheckpoint("building");
    private static MethodInfo _getBuildings = null!;
    private static MethodInfo _getIslandBuildings = null!;
    private static MethodInfo _serializeLayout = null!;
    private static MethodInfo _serializeBuildings = null!;

    internal static void Install(PatchBatch batch)
    {
        var map = typeof(MapSerializer);
        var layout = typeof(IslandLayoutSerializer);
        PatchGuard.RequireField(map, "SaveGameWriter", typeof(ISavegameBlobWriter));
        MethodInfo bundle = PatchGuard.RequireMethod(map, "SerializeIslandBundle", new[] { typeof(List<IslandModel>), typeof(int) }, typeof(void));
        PatchGuard.RequireBody(bundle, "两次 Write，顺序为布局、状态", instructions =>
            instructions.Where(op => op.opcode == System.Reflection.Emit.OpCodes.Ldstr)
                .Select(op => op.operand).SequenceEqual(new object[] { "maps/main/islands//%0.bin", "%0", "maps/main/buildings//%0.bin", "%0" }) &&
            instructions.Count(op => op.operand is MethodInfo m && m.DeclaringType == typeof(ISavegameBlobWriter) && m.Name == "Write") == 2);
        _getBuildings = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(IslandModel), nameof(IslandModel.GetBuildings),
            new[] { typeof(List<BuildingModel>) }, typeof(void)), "GetIslandBuildings");
        _getIslandBuildings = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapModel), nameof(MapModel.GetIslandBuildings),
            new[] { typeof(IslandId), typeof(ICollection<BuildingModel>) }, typeof(void)), "GetBuilding", "Add");
        _serializeLayout = PatchGuard.RequireMethod(layout, nameof(IslandLayoutSerializer.Serialize),
            new[] { typeof(IslandModel), typeof(ISerializationVisitor) }, typeof(void));
        PatchGuard.RequireBody(_serializeLayout, "Checkpoint", "get_Position", "get_DefinitionId", "get_Rotation", "WriteBlob");
        _serializeBuildings = PatchGuard.RequireMethod(layout, "SerializeBuildings",
            new[] { typeof(ISerializationVisitor), typeof(IEnumerable<BuildingModel>) }, typeof(void));
        PatchGuard.RequireBody(_serializeBuildings,
            "GetSerializer", "Checkpoint", "WriteInt_4", "get_Tile_I", "get_Rotation_G", "get_Definition", "get_Configuration", "WriteBool_1", "WriteBlob");
        batch.Patch(bundle, prefix: new HarmonyMethod(typeof(SaveMapBundles), nameof(WriteBundle)) { priority = Priority.Last });
    }

    private static bool WriteBundle(List<IslandModel> __0, int __1, ISavegameBlobWriter ___SaveGameWriter)
    {
        if (___SaveGameWriter.GetType() != typeof(DeferredSavegameBlobWriter) && ___SaveGameWriter is not SaveArchiveBuffers.BlobWriter)
            return true;
        if (PerformanceRuntime.HasExternalPatches(_serializeLayout) || PerformanceRuntime.HasExternalPatches(_serializeBuildings) ||
            PerformanceRuntime.HasExternalPatches(_getBuildings) || PerformanceRuntime.HasExternalPatches(_getIslandBuildings) ||
            SaveSerialization.HasExternalStatePatches() || __0.Exists(static island => island.Map.GetType() != typeof(MapModel)))
            return true;

        using var buildings = ScopedList<BuildingRecord>.Get();
        string suffix = __1.ToString() + ".bin";
        long islandStateBytes = 0;
        SaveArchiveBuffers.Write(___SaveGameWriter, "maps/main/islands//" + suffix, EstimateCapacity(384L * __0.Count), visitor =>
        {
            var chunk = visitor.GetSerializer<GlobalChunkCoordinate>();
            var islandId = visitor.GetSerializer<IslandDefinitionId>();
            var rotation = visitor.GetSerializer<GridRotation>();
            var tile = visitor.GetSerializer<IslandTileCoordinate>();
            var buildingId = visitor.GetSerializer<BuildingDefinitionId>();
            var blob = new SaveSerialization.BlobWriter(visitor);

            using var models = ScopedList<BuildingModel>.Get();
            visitor.WriteInt_4(__0.Count);
            foreach (IslandModel island in __0)
            {
                visitor.Checkpoint(IslandCheckpoint);
                chunk.Serialize(island.Position);
                islandId.Serialize(island.DefinitionId);
                rotation.Serialize(island.Rotation);

                int islandBlob = blob.Begin();
                var configuration = island.Configuration;
                visitor.WriteBool_1(configuration != null);
                if (configuration != null)
                    visitor.WriteBlob(configuration.Sync);

                models.Clear();
                island.GetBuildings(models);
                int buildingsBlob = blob.Begin();
                visitor.Checkpoint(BuildingsCheckpoint);
                visitor.WriteInt_4(models.Count);
                foreach (BuildingModel building in models)
                {
                    buildings.Add(new BuildingRecord(in building));
                    visitor.Checkpoint(BuildingCheckpoint);
                    tile.Serialize(building.Tile_I);
                    rotation.Serialize(building.Rotation_G);
                    buildingId.Serialize(building.Definition.Id);
                    var buildingConfiguration = building.Configuration;
                    visitor.WriteBool_1(buildingConfiguration != null);
                    if (buildingConfiguration != null)
                        visitor.WriteBlob(buildingConfiguration.Sync);
                }
                blob.End(buildingsBlob);
                blob.End(islandBlob);
                islandStateBytes += EstimateIslandState(island.DefinitionId.Name);
            }
        });

        // 分段刚超过估算值就会触发 MemoryStream 容量翻倍，给动态货物状态预留余量。
        long estimate = islandStateBytes + 72L * buildings.Count;
        int stateCapacity = EstimateCapacity(estimate + estimate / 8);
        SaveArchiveBuffers.Write(___SaveGameWriter, "maps/main/buildings//" + suffix, stateCapacity, visitor =>
        {
            var chunk = visitor.GetSerializer<GlobalChunkCoordinate>();
            var tile = visitor.GetSerializer<GlobalTileCoordinate>();
            var buildingId = visitor.GetSerializer<BuildingDefinitionId>();
            var islandId = visitor.GetSerializer<IslandDefinitionId>();
            var state = new SaveSerialization.StateWriter(visitor);

            visitor.WriteInt_4(__0.Count);
            foreach (IslandModel island in __0)
            {
                chunk.Serialize(island.Position);
                islandId.Serialize(island.Definition.Id);
                state.Write(island.State);
            }

            visitor.WriteInt_4(buildings.Count);
            foreach (BuildingRecord building in buildings)
            {
                tile.Serialize(building.Tile_G);
                buildingId.Serialize(building.Definition.Id);
                state.Write(building.State);
            }
        });
        return false;
    }

    // 每座岛屿复用同一份模型列表，状态写入阶段只需按原顺序访问这三个值。
    private readonly struct BuildingRecord
    {
        internal GlobalTileCoordinate Tile_G { get; }
        internal readonly IBuildingDefinition Definition;
        internal readonly SimulationStateContainer State;

        internal BuildingRecord(in BuildingModel building) =>
            (Tile_G, Definition, State) = (building.Tile_G, building.Definition, building.State);
    }

    private static int EstimateCapacity(long bytes) => (int)Math.Min(MaxInitialCapacity, bytes);

    private static int EstimateIslandState(string name)
    {
        // 太空运输段的在途货物通常占一个状态分段的大部分空间。
        if (name.StartsWith("SpaceBelt_", StringComparison.Ordinal))
            return 2560;
        if (name.StartsWith("SpacePipe_", StringComparison.Ordinal))
            return 1536;
        return 512;
    }
}
