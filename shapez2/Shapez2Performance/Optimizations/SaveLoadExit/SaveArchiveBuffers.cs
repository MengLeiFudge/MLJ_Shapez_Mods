using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveArchiveBuffers
{
    internal const string DisableArgument = "--mlj-perf-original-save-archive-buffers";
    private const int MaximumPreallocatedEntryBytes = 64 * 1024 * 1024;

    internal static void Install(PatchBatch batch)
    {
        MethodInfo read = PatchGuard.RequireMethod(typeof(SaveFileAccessor), "ReadBlobsFromZipStream",
            new[] { typeof(Stream), typeof(bool) }, typeof(Dictionary<string, byte[]>));
        MethodInfo write = PatchGuard.RequireMethod(typeof(DeferredSavegameBlobWriter), "Write",
            new[] { typeof(string), typeof(Action<BinaryStringLUTSerializationVisitor>) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(read, "GetBuffer", "GetInputStream", "Copy"),
            prefix: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(ReadArchive)));
        batch.Patch(PatchGuard.RequireBody(write, "TryAdd", "GetBuffer"),
            transpiler: new HarmonyMethod(typeof(SaveArchiveBuffers), nameof(TrimBlobs)));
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
        MethodInfo toArray = PatchGuard.RequireMethod(typeof(MemoryStream), nameof(MemoryStream.ToArray), Type.EmptyTypes, typeof(byte[]));
        var calls = body.Where(op => op.Calls(get)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到存档分段的缓冲区读取调用。");
        calls[0].opcode = OpCodes.Callvirt;
        calls[0].operand = toArray;
        return body;
    }
}
