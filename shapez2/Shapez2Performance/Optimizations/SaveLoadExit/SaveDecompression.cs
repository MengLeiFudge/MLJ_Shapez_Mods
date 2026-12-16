using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveDecompression
{
    internal const string DisableArgument = "--mlj-perf-original-save-decompression";
    private const int MinimumParallelEntries = 8;
    private const long MinimumParallelBytes = 4L * 1024 * 1024;
    private const long MaximumArchiveBytes = 256L * 1024 * 1024;
    private static MethodInfo _readBlobs = null!;

    internal static void Install(PatchBatch batch)
    {
        _readBlobs = PatchGuard.RequireMethod(typeof(SaveFileAccessor), "ReadBlobsFromZipStream",
            new[] { typeof(Stream), typeof(bool) }, typeof(Dictionary<string, byte[]>));
        batch.Patch(PatchGuard.RequireBody(_readBlobs, "GetInputStream", "Copy", "GetBuffer"),
            prefix: new HarmonyMethod(typeof(SaveDecompression), nameof(ReadBlobs)));
    }

    private static bool ReadBlobs(Stream __0, bool __1, ref Dictionary<string, byte[]> __result)
    {
        if (__0 == null || !__0.CanRead || !__0.CanSeek || PerformanceRuntime.HasExternalPatches(_readBlobs))
            return true;

        long startPos = __0.Position;
        long remaining = __0.Length - startPos;
        if (remaining <= 0 || remaining > MaximumArchiveBytes)
            return true;

        if (__1)
        {
            if (TryReadMetadataOnly(__0, out var metaResult))
            {
                __result = metaResult;
                return false;
            }
            __0.Position = startPos;
            return true;
        }

        if (TryReadAll(__0, (int)remaining, out var allResult))
        {
            __result = allResult;
            return false;
        }
        __0.Position = startPos;
        return true;
    }

    private static bool TryReadMetadataOnly(Stream inputStream, out Dictionary<string, byte[]> result)
    {
        result = null!;
        using var archive = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true, SerializationSettings.Encoding);
        var entries = archive.Entries;
        // 原版按归档顺序覆盖重名键，因此最后一个同名条目生效。
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (!string.Equals(entry.FullName, Savegame.MetaFileName, StringComparison.Ordinal))
                continue;
            if (entry.Length < 0 || entry.Length > int.MaxValue)
                return false;

            result = new Dictionary<string, byte[]>(1) { [entry.FullName] = ReadExact(entry) };
            inputStream.Dispose();
            return true;
        }
        return false;
    }

    private static bool TryReadAll(Stream inputStream, int archiveLength, out Dictionary<string, byte[]> result)
    {
        result = null!;
        byte[] rawArchive = new byte[archiveLength];
        int totalRead = 0;
        while (totalRead < archiveLength)
        {
            int read = inputStream.Read(rawArchive, totalRead, archiveLength - totalRead);
            if (read == 0)
                return false;
            totalRead += read;
        }

        ZipArchive OpenArchive() => new(new MemoryStream(rawArchive, writable: false), ZipArchiveMode.Read,
            leaveOpen: false, SerializationSettings.Encoding);

        using var archive = OpenArchive();
        var entries = archive.Entries;
        var indices = new List<int>(entries.Count);
        long total = 0;
        long largest = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (IsDirectoryEntry(entry))
                continue;
            if (entry.Length < 0 || entry.Length > int.MaxValue)
                return false;
            indices.Add(i);
            total += entry.Length;
            largest = Math.Max(largest, entry.Length);
        }

        var dict = new Dictionary<string, byte[]>(indices.Count);
        // 最大条目只能由一个线程处理，其余工作每满约 1 MiB 才值得再解析一份 ZIP 目录。
        const int bytesPerWorker = 1024 * 1024;
        int workers = (int)Math.Min(indices.Count, 1 + (total - largest) / bytesPerWorker);
        if (indices.Count < MinimumParallelEntries || total < MinimumParallelBytes || workers < 2 || Environment.ProcessorCount < 2)
        {
            foreach (int index in indices)
                dict[entries[index].FullName] = ReadExact(entries[index]);
        }
        else
        {
            var output = new byte[entries.Count][];
            var order = indices.OrderByDescending(i => entries[i].Length).ToArray();
            // 第一名工作线程接管已解析的目录，其他线程使用独立的流位置。
            ZipArchive? first = archive;
            using var archives = new ThreadLocal<ZipArchive>(() => Interlocked.Exchange(ref first, null) ?? OpenArchive(),
                trackAllValues: true);
            try
            {
                SaveArchiveWorkers.Run(order.Length, slot =>
                {
                    int index = order[slot];
                    output[index] = ReadExact(archives.Value!.Entries[index]);
                }, workers);
            }
            finally
            {
                foreach (var worker in archives.Values)
                    if (!ReferenceEquals(worker, archive))
                        worker.Dispose();
            }
            // 按原目录顺序覆盖重名条目。
            foreach (int index in indices)
                dict[entries[index].FullName] = output[index];
        }

        inputStream.Dispose();
        result = dict;
        return true;
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry) =>
        entry.Length == 0 && (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal));

    private static byte[] ReadExact(ZipArchiveEntry entry)
    {
        int expectedLength = (int)entry.Length;
        if (expectedLength == 0)
            return Array.Empty<byte>();
        byte[] buffer = new byte[expectedLength];
        using Stream stream = entry.Open();
        int offset = 0;
        while (offset < expectedLength)
        {
            int read = stream.Read(buffer, offset, expectedLength - offset);
            if (read == 0)
                throw new EndOfStreamException($"存档条目 {entry.FullName} 解压提前结束（已读 {offset}/{expectedLength} 字节）。");
            offset += read;
        }
        return buffer;
    }
}
