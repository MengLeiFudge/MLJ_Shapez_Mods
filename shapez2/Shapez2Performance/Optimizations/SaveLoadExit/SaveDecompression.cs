using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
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

        List<EntrySpec> specs;
        long totalUncompressed = 0;
        using (var probeStream = new MemoryStream(rawArchive, 0, archiveLength, writable: false))
        using (var probeArchive = new ZipArchive(probeStream, ZipArchiveMode.Read, leaveOpen: false, SerializationSettings.Encoding))
        {
            var entries = probeArchive.Entries;
            specs = new List<EntrySpec>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (IsDirectoryEntry(entry))
                    continue;
                if (entry.Length < 0 || entry.Length > int.MaxValue)
                    return false;
                specs.Add(new EntrySpec(i, entry.FullName, (int)entry.Length));
                totalUncompressed += entry.Length;
            }
        }

        var output = new byte[specs.Count][];
        bool parallel = specs.Count >= MinimumParallelEntries && totalUncompressed >= MinimumParallelBytes && Environment.ProcessorCount >= 2;
        if (parallel)
        {
            // 按未压缩大小降序调度，避免大条目尾拖。
            var order = Enumerable.Range(0, specs.Count).OrderByDescending(i => specs[i].Length).ToArray();
            string[] args = Environment.GetCommandLineArgs();
            bool performanceOnly = args.LastOrDefault(arg => arg == SaveArchiveWorkers.PerformanceCoresArgument || arg == SaveArchiveWorkers.AllCoresArgument)
                == SaveArchiveWorkers.PerformanceCoresArgument;
            using var threadArchive = new System.Threading.ThreadLocal<ZipArchive>(
                () => new ZipArchive(new MemoryStream(rawArchive, 0, archiveLength, writable: false), ZipArchiveMode.Read, leaveOpen: false, SerializationSettings.Encoding),
                trackAllValues: true);
            try
            {
                SaveArchiveWorkers.Run(order.Length, slot =>
                {
                    int specIndex = order[slot];
                    var spec = specs[specIndex];
                    var archive = threadArchive.Value!;
                    output[specIndex] = ReadExact(archive.Entries[spec.ArchiveIndex], spec.Length);
                }, performanceOnly);
            }
            finally
            {
                foreach (var archive in threadArchive.Values)
                    archive.Dispose();
            }
        }
        else
        {
            using var stream = new MemoryStream(rawArchive, 0, archiveLength, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false, SerializationSettings.Encoding);
            for (int i = 0; i < specs.Count; i++)
                output[i] = ReadExact(archive.Entries[specs[i].ArchiveIndex], specs[i].Length);
        }

        var dict = new Dictionary<string, byte[]>(specs.Count);
        for (int i = 0; i < specs.Count; i++)
            dict[specs[i].Name] = output[i];

        inputStream.Dispose();
        result = dict;
        return true;
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry) =>
        entry.Length == 0 && (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal));

    private static byte[] ReadExact(ZipArchiveEntry entry) => ReadExact(entry, (int)entry.Length);

    private static byte[] ReadExact(ZipArchiveEntry entry, int expectedLength)
    {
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

    private readonly struct EntrySpec
    {
        internal readonly int ArchiveIndex;
        internal readonly string Name;
        internal readonly int Length;

        internal EntrySpec(int archiveIndex, string name, int length)
        {
            ArchiveIndex = archiveIndex;
            Name = name;
            Length = length;
        }
    }
}
