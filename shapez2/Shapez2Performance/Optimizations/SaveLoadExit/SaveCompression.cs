using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveCompression
{
    internal const string DisableArgument = "--mlj-perf-original-save-compression";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo write = PatchGuard.RequireMethod(typeof(SaveFileAccessor), "WriteToStream",
            new[] { typeof(Stream), typeof(IReadOnlyDictionary<string, byte[]>) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(write, "PutNextEntry", "CloseEntry", "Finish"),
            prefix: new HarmonyMethod(typeof(SaveCompression), nameof(WriteArchive)));
    }

    private static bool WriteArchive(Stream __0, IReadOnlyDictionary<string, byte[]> __1)
    {
        if (!__0.CanWrite)
            return true;

        using var archive = new ZipArchive(__0, ZipArchiveMode.Create, leaveOpen: false, SerializationSettings.Encoding);
        foreach (var (name, data) in __1)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
            using Stream output = entry.Open();
            output.Write(data, 0, data.Length);
        }
        return false;
    }
}
