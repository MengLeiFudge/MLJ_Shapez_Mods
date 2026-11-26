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

    internal static void Install(Harmony harmony)
    {
        MethodInfo write = AccessTools.DeclaredMethod(typeof(SaveFileAccessor), "WriteToStream")
            ?? throw new MissingMethodException(nameof(SaveFileAccessor), "WriteToStream");
        harmony.Patch(write, prefix: new HarmonyMethod(typeof(SaveCompression), nameof(WriteArchive)));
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
