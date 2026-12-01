using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Core.Logging;
using Game.Content.Features.Signals;
using Game.Content.Features.Signals.Conductor;
using Game.Content.Features.Signals.Tick;
using Game.Core.Coordinates;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ControlledSignalInputSave
{
    internal const string DisableArgument = "--mlj-perf-original-controlled-signal-input-save";
    private const string Filename = "shapez2-performance-bugfix/controlled-signal-inputs-v1.bin";
    private static AccessTools.FieldRef<SignalBuffer, ISignal[]> _values = null!;
    private static AccessTools.FieldRef<SignalBuffer, Ticks> _lastStartTicks = null!;
    private static AccessTools.FieldRef<SignalBuffer, SignalTicks> _lastSignalTick = null!;
    private static AccessTools.FieldRef<SignalBuffer, bool> _wasPushed = null!;

    internal static void Install(PatchBatch batch)
    {
        _values = AccessTools.FieldRefAccess<SignalBuffer, ISignal[]>(
            PatchGuard.RequireField(typeof(SignalBuffer), "Values", typeof(ISignal[])));
        _lastStartTicks = AccessTools.FieldRefAccess<SignalBuffer, Ticks>(
            PatchGuard.RequireField(typeof(SignalBuffer), "LastStartTicks_T", typeof(Ticks)));
        _lastSignalTick = AccessTools.FieldRefAccess<SignalBuffer, SignalTicks>(
            PatchGuard.RequireField(typeof(SignalBuffer), "LastSignalTick", typeof(SignalTicks)));
        _wasPushed = AccessTools.FieldRefAccess<SignalBuffer, bool>(
            PatchGuard.RequireField(typeof(SignalBuffer), "WasPushedThisStartTick", typeof(bool)));
        PatchGuard.RequireField(typeof(MapSerializer), "Map", typeof(IMapModel));
        PatchGuard.RequireField(typeof(MapSerializer), "Logger", typeof(ILogger));
        MethodInfo serialize = PatchGuard.RequireMethod(typeof(MapSerializer), nameof(MapSerializer.Serialize),
            new[] { typeof(ISavegameBlobWriter), typeof(int) }, typeof(void));
        MethodInfo deserialize = PatchGuard.RequireMethod(typeof(MapSerializer), nameof(MapSerializer.Deserialize),
            new[] { typeof(SavegameBlobReader) }, typeof(void));
        PatchGuard.RequireBody(serialize, "get_Islands", "Write", "MapSimulationSerializer.Serialize");
        PatchGuard.RequireBody(deserialize, "Deserialize_NEW", "Deserialize_PRE_1104",
            "Deserialize_PRE_1114");

        var patch = typeof(ControlledSignalInputSave);
        batch.Patch(serialize, postfix: new HarmonyMethod(patch, nameof(WriteInputs)));
        batch.Patch(deserialize, postfix: new HarmonyMethod(patch, nameof(RestoreInputs)));
    }

    private static void WriteInputs(ISavegameBlobWriter writer, IMapModel ___Map)
    {
        if (___Map.Simulator is not Simulator simulator)
            return;

        List<(BuildingInstance Building, SignalConductorInput Input)>? inputs = null;
        foreach (var system in simulator.GetSystems<AtomicStatefulBuildingSimulationSystem<ControlledSignalTransmitterSimulation, ControlledSignalTransmitterState>>())
        {
            foreach (var entry in ((ISimulationSystem)system).ConnectableSimulations)
            {
                if (entry is IConnectableBuildingSimulation building && entry.Simulation is ControlledSignalTransmitterSimulation transmitter)
                    (inputs ??= new()).Add((building.Building, transmitter.ControllingInputConductor));
            }
        }
        if (inputs == null)
            return;

        writer.Write(Filename, visitor =>
        {
            var positions = visitor.GetSerializer<GlobalTileCoordinate>();
            var definitions = visitor.GetSerializer<BuildingDefinitionId>();
            visitor.WriteInt_4(inputs.Count);
            foreach (var (building, input) in inputs)
            {
                positions.Serialize(building.Transform.Position);
                definitions.Serialize(building.Definition.Id);
                visitor.WriteInt_4((int)building.Transform.Rotation.Value);
                input.Sync(visitor);
            }
        });
    }

    private static void RestoreInputs(SavegameBlobReader reader, IMapModel ___Map, ILogger ___Logger)
    {
        if (!reader.Blobs.TryGetValue(Filename, out var data))
            return;

        var pending = new List<(SignalConductorInput Target, SignalBuffer Saved)>();
        try
        {
            reader.Read(Filename, visitor =>
            {
                var positions = visitor.GetSerializer<GlobalTileCoordinate>();
                var definitions = visitor.GetSerializer<BuildingDefinitionId>();
                var seen = new HashSet<GlobalTileCoordinate>();
                int count = visitor.ReadInt_4();
                if (count < 0 || count > data.Length / 16)
                    throw new InvalidDataException("控制端信号缓冲的数量无效。");
                for (int i = 0; i < count; i++)
                {
                    var position = positions.Deserialize();
                    var definition = definitions.Deserialize();
                    int rotation = visitor.ReadInt_4();
                    if (!seen.Add(position))
                        throw new InvalidDataException("控制端信号缓冲的位置重复。");
                    var saved = new SignalBuffer();
                    saved.Sync(visitor);

                    if (___Map.Layout.TryGetBuilding(in position, out var building) && building.Transform.Position == position &&
                        building.Definition.Id == definition && (int)building.Transform.Rotation.Value == rotation &&
                        building.State.As<ControlledSignalTransmitterState>()?.ControllingInputConductorState.InputConductor is { } target)
                        pending.Add((target, saved));
                }
            });
        }
        catch (Exception exception)
        {
            ___Logger.Warning?.Log($"存档的控制端信号附加数据读取失败。{exception.GetBaseException().Message}");
            return;
        }

        // 只复制缓冲内容，保留模拟图已经连接的控制端实例。
        foreach (var (target, saved) in pending)
        {
            var values = _values(saved);
            Array.Copy(values, _values(target), values.Length);
            _lastStartTicks(target) = _lastStartTicks(saved);
            _lastSignalTick(target) = _lastSignalTick(saved);
            _wasPushed(target) = _wasPushed(saved);
        }
    }
}
