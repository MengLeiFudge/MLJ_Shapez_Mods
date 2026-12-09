using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Logging;
using Game.Core.Serialization;
using Game.Core.Simulation;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class DirectBuildingStateRead
{
    internal const string DisableArgument = "--mlj-perf-original-building-state-read";

    private static AccessTools.FieldRef<BinarySerializationVisitor, Stream> _stream = null!;
    private static AccessTools.FieldRef<BinarySerializationVisitor, Core.Logging.ILogger> _logger = null!;
    private static AccessTools.FieldRef<uint> _start = null!;
    private static AccessTools.FieldRef<uint> _end = null!;
    private static MethodInfo _read = null!;
    private static MethodInfo _readAction = null!;
    private static MethodInfo _readInterface = null!;
    [ThreadStatic] private static bool _direct;

    internal static void Install(PatchBatch batch)
    {
        Type binary = typeof(BinarySerializationVisitor);
        Type[] visitor = { typeof(ISerializationVisitor) };
        Type[] callback = { typeof(Action<ISerializationVisitor>) };
        _read = PatchGuard.RequireBody(PatchGuard.RequireMethod(binary, "ReadBlob", callback, typeof(void)), "ReadBlob");
        _readAction = PatchGuard.RequireBody(PatchGuard.RequireMethod(binary, "ReadBlob", new[] { typeof(Action) }, typeof(void)),
            "CheckpointBlobStart", "ReadInt_4", "Invoke", "SkipBlob", "CheckpointBlobEnd");
        _readInterface = PatchGuard.RequireMethod(typeof(IPrimitiveSerializationVisitor), "ReadBlob", callback, typeof(void));
        _stream = AccessTools.FieldRefAccess<BinarySerializationVisitor, Stream>(PatchGuard.RequireField(binary, "Stream", typeof(Stream)));
        _logger = AccessTools.FieldRefAccess<BinarySerializationVisitor, Core.Logging.ILogger>(PatchGuard.RequireField(binary, "Logger", typeof(Core.Logging.ILogger)));
        _start = AccessTools.StaticFieldRefAccess<uint>(PatchGuard.RequireField(binary, "CheckpointBlobStart", typeof(uint)));
        _end = AccessTools.StaticFieldRefAccess<uint>(PatchGuard.RequireField(binary, "CheckpointBlobEnd", typeof(uint)));

        Type serializer = typeof(PolymorphicSerializer<ISimulationState>);
        MethodInfo inner = PatchGuard.RequireMethod(serializer, "Deserialize", new[] { typeof(ISimulationState), visitor[0] }, typeof(void));
        MethodInfo sync = PatchGuard.RequireMethod(typeof(ISyncable), nameof(ISyncable.Sync), visitor, typeof(void));
        MethodInfo syncContainer = PatchGuard.RequireMethod(typeof(SimulationStateContainer), nameof(SimulationStateContainer.Sync), visitor, typeof(void));
        MethodInfo outer = PatchGuard.RequireOwnedHook(typeof(WorldLoadBatches), "RestoreBuildingState");
        MethodInfo bundle = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(MapSerializer), "<Deserialize_NEW>b__19_1",
            new[] { typeof(BinaryStringLUTSerializationVisitor) }, typeof(void)), "TryGetBuilding", "ReadBlob", "SkipBlob");
        batch.Patch(bundle, prefix: new HarmonyMethod(typeof(DirectBuildingStateRead), nameof(BeginBundle)),
            finalizer: new HarmonyMethod(typeof(DirectBuildingStateRead), nameof(EndBundle)));
        batch.Patch(PatchGuard.RequireBody(outer, "两处容器 Sync 回调", code => FindSites(code, _read, syncContainer).Length == 2),
            transpiler: new HarmonyMethod(typeof(DirectBuildingStateRead), nameof(UseDirectRead)));
        batch.Patch(PatchGuard.RequireBody(inner, "匹配类型后的 ISyncable.Sync 回调", code => FindSites(code, _readInterface, sync).Length == 1),
            transpiler: new HarmonyMethod(typeof(DirectBuildingStateRead), nameof(UseDirectRead)));
    }

    private static int[] FindSites(IReadOnlyList<CodeInstruction> body, MethodInfo read, MethodInfo sync) =>
        Enumerable.Range(2, Math.Max(0, body.Count - 3)).Where(i =>
            (body[i].opcode == OpCodes.Ldftn || body[i].opcode == OpCodes.Ldvirtftn) && Equals(body[i].operand, sync) &&
            (body[i].opcode != OpCodes.Ldvirtftn || body[i - 1].opcode == OpCodes.Dup) &&
            body[i + 1].opcode == OpCodes.Newobj && body[i + 1].operand is ConstructorInfo ctor &&
            ctor.DeclaringType == typeof(Action<ISerializationVisitor>) && body[i + 2].Calls(read)).ToArray();

    private static IEnumerable<CodeInstruction> UseDirectRead(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var body = instructions.ToList();
        bool outer = original.DeclaringType == typeof(WorldLoadBatches);
        Type target = outer ? typeof(SimulationStateContainer) : typeof(ISyncable);
        MethodInfo sync = PatchGuard.RequireMethod(target, "Sync", new[] { typeof(ISerializationVisitor) }, typeof(void));
        int[] sites = FindSites(body, outer ? _read : _readInterface, sync);
        if (sites.Length != (outer ? 2 : 1))
            throw new InvalidOperationException("建筑状态的 Sync 回调位置已改变。");
        MethodInfo hook = PatchGuard.RequireOwnedHook(typeof(DirectBuildingStateRead), outer ? nameof(ReadContainer) : nameof(ReadState));
        for (int i = sites.Length - 1; i >= 0; i--)
        {
            int at = sites[i];
            int start = body[at].opcode == OpCodes.Ldvirtftn ? at - 1 : at;
            if (body.Skip(start).Take(at + 3 - start).Any(op => op.labels.Count != 0 || op.blocks.Count != 0))
                throw new InvalidOperationException("建筑状态的 Sync 回调涉及新的分支或异常边界。");
            body.RemoveRange(start, at + 3 - start);
            body.Insert(start, new CodeInstruction(OpCodes.Call, hook));
        }
        return body;
    }

    private static void BeginBundle(out bool __state)
    {
        __state = _direct;
        _direct = !PerformanceRuntime.HasExternalPatches(_read) && !PerformanceRuntime.HasExternalPatches(_readAction);
    }

    private static void EndBundle(bool __state) => _direct = __state;

    private static bool CanReadDirect(ISerializationVisitor visitor) => _direct &&
        (visitor.GetType() == typeof(BinaryStringLUTSerializationVisitor) || visitor.GetType() == typeof(BinarySerializationVisitor));

    private static void ReadContainer(BinarySerializationVisitor visitor, SimulationStateContainer container)
    {
        if (container == null || !CanReadDirect(visitor))
        {
            visitor.ReadBlob(container!.Sync);
            return;
        }
        long position = Begin(visitor);
        try { container.Sync(visitor); }
        catch (OutdatedBlobSkipRemainingBytesException) { SkipOutdated(visitor, position); return; }
        visitor.Checkpoint(_end());
    }

    private static void ReadState(ISerializationVisitor visitor, ISyncable state)
    {
        if (state == null || !CanReadDirect(visitor))
        {
            visitor.ReadBlob(state!.Sync);
            return;
        }
        var binary = (BinarySerializationVisitor)visitor;
        long position = Begin(binary);
        try { state.Sync(visitor); }
        catch (OutdatedBlobSkipRemainingBytesException) { SkipOutdated(binary, position); return; }
        binary.Checkpoint(_end());
    }

    private static long Begin(BinarySerializationVisitor visitor)
    {
        long position = _stream(visitor).Position;
        visitor.Checkpoint(_start());
        visitor.ReadInt_4();
        _ = _stream(visitor).Position;
        return position;
    }

    private static void SkipOutdated(BinarySerializationVisitor visitor, long position)
    {
        if (Application.isEditor)
            _logger(visitor).Info?.Log($"Skipping outdated blob @{position}");
        _stream(visitor).Position = position;
        visitor.SkipBlob();
    }
}
