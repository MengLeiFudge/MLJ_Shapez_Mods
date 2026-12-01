using System;
using System.Collections.Generic;
using System.IO;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Core.Simulation;
using Game.Core.Simulation.Buffers;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SpaceFluidPortBufferSave
{
    internal const string DisableArgument = "--mlj-perf-original-space-fluid-port-buffer-save";
    private const string Filename = "shapez2-performance-bugfix/space-fluid-port-buffers-v1.bin";
    private const int Capacity = FluidPortSenderToSpacePipeSimulationState.MaxItemsOnPathLane + FluidPortSenderToSpacePipeSimulationState.BufferCapacity;

    internal static void Install(PatchBatch batch)
    {
        var patch = typeof(SpaceFluidPortBufferSave);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapSerializer), nameof(MapSerializer.Deserialize), new[] { typeof(SavegameBlobReader) }, typeof(void)), "Deserialize_PRE_1104", "Deserialize_PRE_1114", "Deserialize_NEW"),
            postfix: new HarmonyMethod(patch, nameof(RestoreBuffers)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapSerializer), nameof(MapSerializer.Serialize), new[] { typeof(ISavegameBlobWriter), typeof(int) }, typeof(void)), "ISavegameBlobWriter.Write", "MapSimulationSerializer.Serialize"),
            postfix: new HarmonyMethod(patch, nameof(WriteBuffers)));
    }

    private static void WriteBuffers(ISavegameBlobWriter writer, IMapModel ___Map)
    {
        if (___Map.Simulator is not Simulator simulator || !simulator.TryGetSystem<SpacePipePortSystem>(out var pipes))
            return;

        List<(BuildingInstance Building, BeltItemSimulationBufferState Buffer)>? pending = null;
        foreach (var entry in ((ISimulationSystem)pipes).ConnectableSimulations)
        {
            if (entry is IConnectableBuildingSimulation building && entry.Simulation is SpaceFluidPortSenderSimulation sender &&
                sender.State.BufferState.Queue.Count != 0)
                (pending ??= new()).Add((building.Building, sender.State.BufferState));
        }
        if (pending == null)
            return;

        writer.Write(Filename, visitor =>
        {
            var positions = visitor.GetSerializer<GlobalTileCoordinate>();
            var definitions = visitor.GetSerializer<BuildingDefinitionId>();
            var times = visitor.GetSerializer<Ticks>();
            var items = visitor.GetSerializer<IBeltItem>();
            visitor.WriteInt_4(pending.Count);
            foreach (var (building, buffer) in pending)
            {
                positions.Serialize(building.Transform.Position);
                definitions.Serialize(building.Definition.Id);
                visitor.WriteInt_4((int)building.Transform.Rotation.Value);
                times.Serialize(buffer.InputTicks);
                times.Serialize(buffer.OutputTicks);
                visitor.WriteInt_4(buffer.Queue.Count);
                foreach (var element in buffer.Queue)
                {
                    items.Serialize(element.Item);
                    times.Serialize(element.SelfExcess);
                    times.Serialize(element.InputTicksWhenQueued);
                }
            }
        });
    }

    private static void RestoreBuffers(SavegameBlobReader reader, IMapModel ___Map, ILogger ___Logger)
    {
        if (!reader.Blobs.TryGetValue(Filename, out var data))
            return;

        // 原版地图状态已经读完，端口模拟和地图共用同一个缓冲实例。
        var pending = new List<(BeltItemSimulationBufferState Target, BeltItemSimulationBufferState Saved)>();
        try
        {
            reader.Read(Filename, visitor =>
            {
                var positions = visitor.GetSerializer<GlobalTileCoordinate>();
                var definitions = visitor.GetSerializer<BuildingDefinitionId>();
                var times = visitor.GetSerializer<Ticks>();
                var items = visitor.GetSerializer<IBeltItem>();
                var seen = new HashSet<GlobalTileCoordinate>();
                int count = visitor.ReadInt_4();
                if (count < 0 || count > data.Length / 32)
                    throw new InvalidDataException("流体跳板缓冲数量无效。");
                for (int i = 0; i < count; i++)
                {
                    var position = positions.Deserialize();
                    var definition = definitions.Deserialize();
                    int rotation = visitor.ReadInt_4();
                    Ticks input = times.Deserialize();
                    Ticks output = times.Deserialize();
                    int length = visitor.ReadInt_4();
                    if (length < 1 || length > Capacity || !seen.Add(position))
                        throw new InvalidDataException("流体跳板缓冲长度或位置无效。");
                    var saved = new BeltItemSimulationBufferState(Capacity) { InputTicks = input, OutputTicks = output };
                    for (int j = 0; j < length; j++)
                    {
                        var item = items.Deserialize();
                        Ticks excess = times.Deserialize();
                        Ticks queuedAt = times.Deserialize();
                        if (item is not FluidPackageItem)
                            throw new InvalidDataException("流体跳板缓冲里存在无效的液包。");
                        saved.Queue.Enqueue(new SimulationTimedBufferItem<IBeltItem>(item, excess, queuedAt));
                    }

                    if (___Map.Layout.TryGetBuilding(in position, out var building) && building.Transform.Position == position &&
                        building.Definition.Id == definition && (int)building.Transform.Rotation.Value == rotation &&
                        building.State.As<FluidPortSenderToSpacePipeSimulationState>() is { } state)
                        pending.Add((state.BufferState, saved));
                }
            });
        }
        catch (Exception exception)
        {
            ___Logger.Warning?.Log($"存档的流体跳板缓冲附加数据读取失败。{exception.GetBaseException().Message}");
            return;
        }

        foreach (var (target, saved) in pending)
        {
            target.InputTicks = saved.InputTicks;
            target.OutputTicks = saved.OutputTicks;
            target.Queue.Clear();
            foreach (var element in saved.Queue)
                target.Queue.Enqueue(element);
        }
    }
}
