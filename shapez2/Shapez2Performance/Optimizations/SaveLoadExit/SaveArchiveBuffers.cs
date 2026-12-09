using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Core.Logging;
using Game.Core;
using Game.Core.Savegame;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveArchiveBuffers
{
    internal const string DisableArgument = "--mlj-perf-original-save-archive-buffers";
    private const int MaximumPreallocatedEntryBytes = 64 * 1024 * 1024;
    private static AccessTools.FieldRef<DeferredSavegameBlobWriter, ConcurrentDictionary<string, byte[]>> _fileContents = null!;
    private static MethodInfo _write = null!;

    internal static void Install(PatchBatch batch)
    {
        MethodInfo read = PatchGuard.RequireMethod(typeof(SaveFileAccessor), "ReadBlobsFromZipStream",
            new[] { typeof(Stream), typeof(bool) }, typeof(Dictionary<string, byte[]>));
        MethodInfo write = PatchGuard.RequireMethod(typeof(DeferredSavegameBlobWriter), "Write",
            new[] { typeof(string), typeof(Action<BinaryStringLUTSerializationVisitor>) }, typeof(void));
        _write = write;
        batch.Patch(PatchGuard.RequireBody(read, "GetBuffer", "GetInputStream", "Copy"),
            prefix: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(ReadArchive)));
        batch.Patch(PatchGuard.RequireBody(write, "TryAdd", "GetBuffer"),
            transpiler: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(TrimBlobs)));

        var writer = typeof(DeferredSavegameBlobWriter);
        var map = typeof(MapSerializer);
        _fileContents = AccessTools.FieldRefAccess<DeferredSavegameBlobWriter, ConcurrentDictionary<string, byte[]>>(
            PatchGuard.RequireField(writer, "FileContents", typeof(ConcurrentDictionary<string, byte[]>)));
        ConstructorInfo create = PatchGuard.RequireConstructor(writer, new[]
        {
            typeof(bool), typeof(SavegameStringLUT), typeof(IReadOnlyDictionary<Type, IDataSerializer>), typeof(ILogger)
        });
        MethodInfo contents = PatchGuard.RequireProperty(writer, nameof(DeferredSavegameBlobWriter.SerializedFileContents),
            typeof(IReadOnlyDictionary<string, byte[]>)).GetMethod!;
        batch.Patch(PatchGuard.RequireBody(contents, "FileContents"),
            prefix: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(GetContents)) { priority = Priority.Last });
        MethodInfo serializeMap = PatchGuard.RequireMethod(map, nameof(MapSerializer.Serialize),
            new[] { typeof(ISavegameBlobWriter), typeof(int) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(serializeMap, "SaveGameWriter", "Serialize"),
            prefix: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(CaptureThreadCount)) { priority = Priority.Last });
        MethodInfo serialize = PatchGuard.RequireMethod(typeof(SavegameSerializer), nameof(SavegameSerializer.SerializeSavegame), new[]
        {
            typeof(Savegame), typeof(SavegameSerializer.GameContext), typeof(MapSerializer), typeof(SimulationStateSerializer), typeof(Viewport)
        }, typeof(IReadOnlyDictionary<string, byte[]>));
        batch.Patch(PatchGuard.RequireBody(serialize, "按多线程保存设置序列化地图，再返回分段内容", body =>
                body.Count(op => op.opcode == OpCodes.Newobj && Equals(op.operand, create)) == 1 &&
                body.Count(op => op.Calls(serializeMap)) == 1 && body.Any(op => op.operand is FieldInfo field && field.Name == "MultiThreadedSaving") &&
                body.Count(op => op.Calls(contents)) == 1 && body[^2].Calls(contents) && body[^1].opcode == OpCodes.Ret),
            transpiler: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(UseBlobViews)));
    }

    private static bool ReadArchive(Stream __0, bool __1, ref Dictionary<string, byte[]> __result)
    {
        if (!__0.CanSeek)
            return true;
        long start = __0.Position;
        var entries = new Dictionary<string, byte[]>();
        try
        {
            using var archive = new ZipArchive(__0, ZipArchiveMode.Read, leaveOpen: true, SerializationSettings.Encoding);
            foreach (var entry in archive.Entries)
            {
                if (entry.Name.Length == 0 || (__1 && entry.FullName != Savegame.MetaFileName))
                    continue;
                if (entry.Length > MaximumPreallocatedEntryBytes)
                    throw new InvalidDataException("存档分段超出预分配上限。");

                var data = new byte[(int)entry.Length];
                using Stream input = entry.Open();
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = input.Read(data, offset, data.Length - offset);
                    if (read == 0)
                        throw new InvalidDataException("存档分段提前结束。");
                    offset += read;
                }
                if (input.ReadByte() != -1)
                    throw new InvalidDataException("存档分段的长度和目录记录不符。");
                entries[entry.FullName] = data;
            }
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
        {
            __0.Position = start;
            return true;
        }
        __0.Dispose();
        __result = entries;
        return false;
    }

    private static IEnumerable<CodeInstruction> TrimBlobs(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo get = PatchGuard.RequireMethod(typeof(MemoryStream), nameof(MemoryStream.GetBuffer), Type.EmptyTypes, typeof(byte[]));
        int index = body.FindIndex(op => op.Calls(get));
        if (index < 0 || body.FindLastIndex(op => op.Calls(get)) != index)
            throw new InvalidOperationException("找不到存档分段的缓冲区读取调用。");
        var call = body[index];
        body.Insert(index, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(call).MoveBlocksFrom(call));
        call.opcode = OpCodes.Call;
        call.operand = PatchGuard.RequireOwnedHook(typeof(SaveArchiveBuffers), nameof(GetWrittenBuffer));
        return body;
    }

    private static byte[] GetWrittenBuffer(MemoryStream stream, DeferredSavegameBlobWriter writer) =>
        writer is BlobWriter blobs ? blobs.Contents.RecordSegment(stream) : stream.ToArray();

    private static IEnumerable<CodeInstruction> UseBlobViews(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var create = body.Single(op => op.opcode == OpCodes.Newobj && op.operand is ConstructorInfo ctor &&
            ctor.DeclaringType == typeof(DeferredSavegameBlobWriter));
        create.operand = PatchGuard.RequireConstructor(typeof(BlobWriter), ((ConstructorInfo)create.operand).GetParameters()
            .Select(parameter => parameter.ParameterType).ToArray());
        return body;
    }

    private static bool GetContents(DeferredSavegameBlobWriter __instance, ref IReadOnlyDictionary<string, byte[]> __result)
    {
        if (__instance is not BlobWriter writer)
            return true;
        __result = writer.Contents;
        return false;
    }

    private static void CaptureThreadCount(ISavegameBlobWriter __0, int __1)
    {
        if (__0 is BlobWriter writer)
            writer.Contents.AllowParallelCompression = __1 > 0;
    }

    internal static void Write(ISavegameBlobWriter writer, string name, int capacity, Action<BinaryStringLUTSerializationVisitor> handler)
    {
        if (writer is BlobWriter blobs && !PerformanceRuntime.HasExternalPatches(_write))
            blobs.Write(name, capacity, handler);
        else
            writer.Write(name, handler);
    }

    internal sealed class BlobWriter : DeferredSavegameBlobWriter
    {
        private readonly bool _checkpoints;
        private readonly SavegameStringLUT _strings;
        private readonly IReadOnlyDictionary<Type, IDataSerializer> _serializers;
        private readonly ILogger _logger;
        internal readonly BlobContents Contents;

        internal BlobWriter(bool checkpoints, SavegameStringLUT strings, IReadOnlyDictionary<Type, IDataSerializer> serializers, ILogger logger)
            : base(checkpoints, strings, serializers, logger)
        {
            _checkpoints = checkpoints;
            _strings = strings;
            _serializers = serializers;
            _logger = logger;
            Contents = new BlobContents(_fileContents(this));
        }

        internal void Write(string name, int capacity, Action<BinaryStringLUTSerializationVisitor> handler)
        {
            using var stream = new MemoryStream(capacity);
            var visitor = new BinaryStringLUTSerializationVisitor(true, _checkpoints, GameVersionEnvironment.CurrentVersion,
                stream, _strings, _serializers, _logger);
            handler(visitor);
            Contents.Add(name, stream, _logger);
        }
    }

    internal sealed class BlobContents : IReadOnlyDictionary<string, byte[]>
    {
        private sealed class Blob
        {
            private readonly ArraySegment<byte> _written;
            private byte[]? _bytes;

            internal Blob(ArraySegment<byte> written) => _written = written;

            internal byte[] Bytes => LazyInitializer.EnsureInitialized(ref _bytes, _written.ToArray)!;

            // 字节数组调用方拿到可修改的数组，归档也读取同一份内容。
            internal ArraySegment<byte> View => Volatile.Read(ref _bytes) is byte[] bytes ? new ArraySegment<byte>(bytes) : _written;
        }

        private readonly ConcurrentDictionary<string, byte[]> _entries;
        private readonly ConditionalWeakTable<byte[], Blob> _segments = new();
        internal bool AllowParallelCompression { get; set; }

        internal BlobContents(ConcurrentDictionary<string, byte[]> entries) => _entries = entries;

        internal byte[] RecordSegment(MemoryStream stream)
        {
            byte[] buffer = stream.GetBuffer();
            int length = (int)stream.Length;
            // 条目和重名判定都在原版字典。这里只记录预分配数组的有效范围。
            if (length != buffer.Length)
                _segments.Add(buffer, new Blob(new ArraySegment<byte>(buffer, 0, length)));
            return buffer;
        }

        internal void Add(string name, MemoryStream stream, ILogger logger)
        {
            if (!_entries.TryAdd(name, RecordSegment(stream)))
                logger.Error?.Log("File " + name + " already exists in savegame.");
        }

        internal IEnumerable<KeyValuePair<string, ArraySegment<byte>>> Views()
        {
            foreach (var (name, buffer) in _entries)
                yield return new KeyValuePair<string, ArraySegment<byte>>(name,
                    _segments.TryGetValue(buffer, out var blob) ? blob.View : new ArraySegment<byte>(buffer));
        }

        private byte[] GetBytes(byte[] buffer) => _segments.TryGetValue(buffer, out var blob) ? blob.Bytes : buffer;

        public byte[] this[string key] => GetBytes(_entries[key]);
        public IEnumerable<string> Keys => _entries.Keys;
        public IEnumerable<byte[]> Values => _entries.Values.Select(GetBytes);
        public int Count => _entries.Count;
        public bool ContainsKey(string key) => _entries.ContainsKey(key);

        public bool TryGetValue(string key, out byte[] value)
        {
            if (_entries.TryGetValue(key, out var buffer))
            {
                value = GetBytes(buffer);
                return true;
            }
            value = null!;
            return false;
        }

        public IEnumerator<KeyValuePair<string, byte[]>> GetEnumerator()
        {
            foreach (var (name, buffer) in _entries)
                yield return new KeyValuePair<string, byte[]>(name, GetBytes(buffer));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
