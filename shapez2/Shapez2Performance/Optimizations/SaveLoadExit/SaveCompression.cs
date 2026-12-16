using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Game.Core.Serialization;
using HarmonyLib;
using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip;

namespace Shapez2Performance;

internal static class SaveCompression
{
    internal const string DisableArgument = "--mlj-perf-original-save-compression";
    internal const string SerialArgument = "--mlj-perf-original-parallel-save-compression";
    private const int MinimumParallelEntries = 8;
    private const long MinimumParallelBytes = 32L * 1024 * 1024;
    private const long MaximumParallelBytes = 1024L * 1024 * 1024;
    [ThreadStatic] private static bool _synchronousWrite;

    internal static void Install(PatchBatch batch)
    {
        MethodInfo write = PatchGuard.RequireMethod(typeof(SaveFileAccessor), "WriteToStream",
            new[] { typeof(Stream), typeof(IReadOnlyDictionary<string, byte[]>) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(write, "PutNextEntry", "CloseEntry", "Finish"),
            prefix: new HarmonyMethod(typeof(SaveCompression), nameof(WriteArchive)));
        MethodInfo synchronous = PatchGuard.RequireMethod(typeof(SaveFileAccessor), nameof(SaveFileAccessor.WriteSynchronously),
            new[] { typeof(string), typeof(IReadOnlyDictionary<string, byte[]>) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(synchronous, "LockAndExecute"),
            prefix: new HarmonyMethod(typeof(SaveCompression), nameof(BeginSynchronousWrite)),
            finalizer: new HarmonyMethod(typeof(SaveCompression), nameof(EndSynchronousWrite)));
    }

    private static void BeginSynchronousWrite(out bool __state)
    {
        __state = _synchronousWrite;
        _synchronousWrite = true;
    }

    private static void EndSynchronousWrite(bool __state) => _synchronousWrite = __state;

    private static bool WriteArchive(Stream __0, IReadOnlyDictionary<string, byte[]> __1)
    {
        if (!__0.CanWrite)
            return true;

        if (__1 is SaveArchiveBuffers.BlobContents views && TryWriteParallel(__0, views))
            return false;

        using var archive = new ZipArchive(__0, ZipArchiveMode.Create, leaveOpen: false, SerializationSettings.Encoding);
        if (__1 is SaveArchiveBuffers.BlobContents blobs)
        {
            foreach (var (name, data) in blobs.Views())
                WriteEntry(archive, name, data.Array!, data.Offset, data.Count);
        }
        else
        {
            foreach (var (name, data) in __1)
                WriteEntry(archive, name, data, 0, data.Length);
        }
        return false;
    }

    private static bool TryWriteParallel(Stream output, SaveArchiveBuffers.BlobContents blobs)
    {
        if (_synchronousWrite || !blobs.AllowParallelCompression || !output.CanSeek || output.Position != 0 ||
            blobs.Count < MinimumParallelEntries || Environment.ProcessorCount < 2)
            return false;
        if (SaveArchiveWorkers.SerialCompression)
            return false;

        var entries = blobs.Views().Select(blob => new ArchiveEntry(blob.Key, blob.Value)).ToArray();
        long rawBytes = entries.Sum(entry => (long)entry.Raw.Count);
        if (rawBytes < MinimumParallelBytes || rawBytes > MaximumParallelBytes)
            return false;

        var queue = entries.OrderByDescending(entry => entry.Raw.Count).ToArray();
        SaveArchiveWorkers.Run(queue.Length, index => queue[index].Compress());

        // 原游戏的 ZIP 库按原条目顺序写头和目录，工作线程只处理各自的内容。
        using var archive = new ZipOutputStream(output, StringCodec.FromEncoding(SerializationSettings.Encoding))
        {
            // 地图分包名称本身含有双斜杠，沿用现有存档里的原始条目名。
            NameTransform = null
        };
        foreach (var entry in entries)
            entry.Write(archive);
        archive.Finish();
        return true;
    }

    private sealed class ArchiveEntry
    {
        private readonly string _name;
        internal readonly ArraySegment<byte> Raw;
        private byte[]? _compressed;
        private int _compressedLength;
        private long _crc;

        internal ArchiveEntry(string name, ArraySegment<byte> raw) => (_name, Raw) = (name, raw);

        internal void Compress()
        {
            if (Raw.Count == 0)
                return;
            // 状态分段压缩后通常比布局分段更小。这里只预留空间，超出时仍由流自动扩容。
            int capacity = _name.StartsWith("maps/main/buildings/", StringComparison.Ordinal) ? Raw.Count / 12 :
                _name.StartsWith("maps/main/islands/", StringComparison.Ordinal) ? Raw.Count / 5 : 0;
            using var stream = new MemoryStream(Math.Min(capacity, 512 * 1024));
            using (var deflate = new DeflateStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                deflate.Write(Raw.Array!, Raw.Offset, Raw.Count);
            var checksum = new Crc32();
            checksum.Update(Raw);
            _crc = checksum.Value;
            _compressed = stream.GetBuffer();
            _compressedLength = (int)stream.Length;
        }

        internal void Write(ZipOutputStream archive)
        {
            var entry = new ZipEntry(_name)
            {
                IsUnicodeText = true,
                Size = Raw.Count,
                CompressedSize = _compressedLength,
                Crc = _crc,
                CompressionMethod = CompressionMethod.Deflated
            };
            if (_compressed == null)
                archive.PutNextEntry(entry);
            else
            {
                archive.PutNextPassthroughEntry(entry);
                archive.Write(_compressed, 0, _compressedLength);
                _compressed = null;
            }
            archive.CloseEntry();
        }
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes, int offset, int length)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
        using Stream output = entry.Open();
        output.Write(bytes, offset, length);
    }
}
