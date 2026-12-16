using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Core.Serialization;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveSerialization
{
    internal const string DisableArgument = "--mlj-perf-original-save-blob-writing";
    private static readonly uint BlobStart = SerializationUtils.StringToCheckpoint("blob:start");
    private static readonly uint BlobEnd = SerializationUtils.StringToCheckpoint("blob:end");
    private static AccessTools.FieldRef<BinarySerializationVisitor, Stream> _stream = null!;
    private static AccessTools.FieldRef<BinarySerializationVisitor, IReadOnlyDictionary<Type, IDataSerializer>> _serializers = null!;
    private static AccessTools.FieldRef<SimulationStateContainer, ISimulationState?> _state = null!;
    private static AccessTools.FieldRef<PolymorphicSerializer<ISimulationState>, Dictionary<Type, string>> _ids = null!;
    private static AccessTools.FieldRef<BinaryStringLUTSerializationVisitor, SavegameStringLUT> _strings = null!;
    private static MethodInfo _writeString = null!;
    private static MethodInfo _writeInt = null!;
    private static MethodInfo _resolve = null!;
    private static MethodInfo _syncState = null!;
    private static MethodInfo _polySerialize = null!;
    private static MethodInfo _polySync = null!;

    internal static void Install(PatchBatch batch)
    {
        MethodInfo write = PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.WriteBlob),
            new[] { typeof(Action<ISerializationVisitor>) }, typeof(void));
        MethodInfo writeBlob = PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.WriteBlob),
            new[] { typeof(Action) }, typeof(void));
        _strings = AccessTools.FieldRefAccess<BinaryStringLUTSerializationVisitor, SavegameStringLUT>(
            PatchGuard.RequireField(typeof(BinaryStringLUTSerializationVisitor), "StringLUT", typeof(SavegameStringLUT)));
        _resolve = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SavegameStringLUT), nameof(SavegameStringLUT.Resolve),
            new[] { typeof(string) }, typeof(int)), "StringToIndex", "TryGetValue", "Strings", "Add");
        _writeString = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(BinaryStringLUTSerializationVisitor), "WriteString_4",
            new[] { typeof(string) }, typeof(void)), "StringLUT", "Resolve", "BinaryWriter.Write");
        _writeInt = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), "WriteInt_4",
            new[] { typeof(int) }, typeof(void)), "BinaryWriter.Write");
        _stream = AccessTools.FieldRefAccess<BinarySerializationVisitor, Stream>(
            PatchGuard.RequireField(typeof(BinarySerializationVisitor), "Stream", typeof(Stream)));
        _serializers = AccessTools.FieldRefAccess<BinarySerializationVisitor, IReadOnlyDictionary<Type, IDataSerializer>>(
            PatchGuard.RequireField(typeof(BinarySerializationVisitor), "DataSerializers", typeof(IReadOnlyDictionary<Type, IDataSerializer>)));
        _state = AccessTools.FieldRefAccess<SimulationStateContainer, ISimulationState?>(
            PatchGuard.RequireField(typeof(SimulationStateContainer), "State", typeof(ISimulationState)));
        _ids = AccessTools.FieldRefAccess<PolymorphicSerializer<ISimulationState>, Dictionary<Type, string>>(
            PatchGuard.RequireField(typeof(PolymorphicSerializer<ISimulationState>), "IdsByType", typeof(Dictionary<Type, string>)));
        _syncState = PatchGuard.RequireMethod(typeof(SimulationStateContainer), nameof(SimulationStateContainer.Sync),
            new[] { typeof(ISerializationVisitor) }, typeof(void));
        PatchGuard.RequireBody(_syncState, "State", "Sync");
        _polySerialize = PatchGuard.RequireMethod(typeof(PolymorphicSerializer<ISimulationState>), nameof(PolymorphicSerializer<ISimulationState>.Serialize),
            new[] { typeof(ISimulationState), typeof(ISerializationVisitor) }, typeof(void));
        PatchGuard.RequireBody(_polySerialize, "IdsByType", "TryGetValue", "SkipBlob", "WriteString_4", "Sync", "WriteBlob");
        _polySync = PatchGuard.RequireMethod(typeof(PolymorphicSerializer<ISimulationState>), nameof(PolymorphicSerializer<ISimulationState>.Sync),
            new[] { typeof(ISimulationState).MakeByRefType(), typeof(ISerializationVisitor) }, typeof(void));
        PatchGuard.RequireBody(_polySync, "get_Writing", "Serialize", "Deserialize");
        PatchGuard.RequireBody(writeBlob, "Checkpoint", "get_Position", "set_Position", "WriteInt_4", "Invoke");
        batch.Patch(PatchGuard.RequireBody(write, "只转调 WriteBlob(Action)",
                instructions => instructions.Count(instruction => instruction.Calls(writeBlob)) == 1),
            prefix: new HarmonyMethod(typeof(SaveSerialization), nameof(WriteBlob)) { priority = Priority.Last });
        SaveMapBundles.Install(batch);
    }

    internal static bool HasExternalStatePatches() =>
        PerformanceRuntime.HasExternalPatches(_syncState) ||
        PerformanceRuntime.HasExternalPatches(_polySync) ||
        PerformanceRuntime.HasExternalPatches(_polySerialize);

    private static bool WriteBlob(BinarySerializationVisitor __instance, Action<ISerializationVisitor> __0, Stream ___Stream)
    {
        if (__instance.GetType() != typeof(BinaryStringLUTSerializationVisitor) || !__instance.Writing ||
            ___Stream is not MemoryStream stream || stream.GetType() != typeof(MemoryStream))
            return true;

        var blob = new BlobWriter((BinaryStringLUTSerializationVisitor)__instance, stream);
        int header = blob.Begin();
        __0(__instance);
        blob.End(header);
        return false;
    }

    internal readonly struct BlobWriter
    {
        private readonly BinaryStringLUTSerializationVisitor _visitor;
        private readonly MemoryStream _output;

        internal BlobWriter(BinaryStringLUTSerializationVisitor visitor) : this(visitor, (MemoryStream)_stream(visitor)) { }

        internal BlobWriter(BinaryStringLUTSerializationVisitor visitor, MemoryStream output)
        {
            _visitor = visitor;
            _output = output;
        }

        internal int Begin()
        {
            _visitor.Checkpoint(BlobStart);
            int header = (int)_output.Position;
            _visitor.WriteInt_4(0);
            return header;
        }

        internal void End(int header)
        {
            int end = (int)_output.Position;
            int length = end - header - sizeof(int);
            // 回调可能扩容，写完负载后再取底层数组。
            if (_output.TryGetBuffer(out ArraySegment<byte> bytes) && header <= bytes.Count - sizeof(int))
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(header, sizeof(int)), length);
            else
            {
                _output.Position = header;
                _visitor.WriteInt_4(length);
                _output.Position = end;
            }
            _visitor.Checkpoint(BlobEnd);
        }

        internal void Sync(ISyncable value)
        {
            int header = Begin();
            value.Sync(_visitor);
            End(header);
        }
    }

    internal sealed class StateWriter
    {
        private static readonly Assembly Content = typeof(BeltLaneState).Assembly;
        private static readonly Assembly GameContent = typeof(GameMode).Assembly;
        private static readonly Assembly CoreContent = typeof(SimulationStateContainer).Assembly;
        private readonly BinaryStringLUTSerializationVisitor _visitor;
        private readonly BlobWriter _blob;
        private readonly Dictionary<Type, string>? _registeredIds;
        private readonly Dictionary<Type, int?> _stockIndices = new();

        internal StateWriter(BinaryStringLUTSerializationVisitor visitor)
        {
            _visitor = visitor;
            _blob = new BlobWriter(visitor);
            if (visitor.GetType() != typeof(BinaryStringLUTSerializationVisitor) || !visitor.Writing ||
                PerformanceRuntime.HasExternalPatches(_writeString) || PerformanceRuntime.HasExternalPatches(_writeInt) ||
                PerformanceRuntime.HasExternalPatches(_resolve))
                return;
            if (_serializers(visitor).TryGetValue(typeof(ISimulationState), out var serializer) &&
                serializer.GetType() == typeof(PolymorphicSerializer<ISimulationState>))
                _registeredIds = _ids((PolymorphicSerializer<ISimulationState>)serializer);
        }

        internal void Write(SimulationStateContainer container)
        {
            int header = _blob.Begin();
            ISimulationState? state = _state(container);
            if (_registeredIds == null)
                container.Sync(_visitor);
            else if (state == null)
                _visitor.WriteString_4(null!);
            else if (GetStockIndex(state.GetType()) is int index)
            {
                _visitor.WriteInt_4(index);
                _blob.Sync(state);
            }
            else
                container.Sync(_visitor);
            _blob.End(header);
        }

        private int? GetStockIndex(Type type)
        {
            if (_stockIndices.TryGetValue(type, out int? index))
                return index;
            // 字符串表在本次保存中只追加。首次遇到类型时仍由原版分配编号，缓存随分段写入器释放。
            Assembly assembly = type.Assembly;
            if ((assembly == Content || assembly == GameContent || assembly == CoreContent ||
                assembly == typeof(BeltPortSenderBlockedState).Assembly) &&
                _registeredIds!.TryGetValue(type, out var id) && id != null)
                index = _strings(_visitor).Resolve(id);
            _stockIndices.Add(type, index);
            return index;
        }
    }
}
