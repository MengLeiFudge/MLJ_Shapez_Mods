using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx.Logging;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Deserialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ParallelBlueprintParsing
{
    internal const string Argument = "--mlj-perf-parallel-blueprint-parsing";
    private const long MaxInputBytes = 8 * 1024 * 1024;
    private const long MinFileBytes = 16 * 1024;
    private const int MaxWorkers = 4;
    [ThreadStatic] private static PreparedDirectory? _prepared;
    private static ManualLogSource? _log;

    private sealed class PreparedDirectory
    {
        internal readonly BlueprintDeserializer Deserializer;
        internal readonly ConcurrentDictionary<string, BlueprintCandidate> Candidates = new(StringComparer.Ordinal);

        internal PreparedDirectory(BlueprintDeserializer deserializer) => Deserializer = deserializer;
    }

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        MethodInfo scan = AccessTools.DeclaredMethod(typeof(BlueprintLibrary), "TryScanDirectory",
            new[] { typeof(string), typeof(int), typeof(BlueprintLibraryFolder).MakeByRefType() })
            ?? throw new MissingMethodException(nameof(BlueprintLibrary), "TryScanDirectory");
        MethodInfo parse = AccessTools.DeclaredMethod(typeof(BlueprintDeserializer), nameof(BlueprintDeserializer.TryDeserialize),
            new[] { typeof(string), typeof(BlueprintCandidate), typeof(BlueprintException).MakeByRefType() })
            ?? throw new MissingMethodException(nameof(BlueprintDeserializer), nameof(BlueprintDeserializer.TryDeserialize));
        _log = log;
        harmony.Patch(parse, prefix: new HarmonyMethod(typeof(ParallelBlueprintParsing), nameof(UsePreparedContent)));
        harmony.Patch(scan, prefix: new HarmonyMethod(typeof(ParallelBlueprintParsing), nameof(Prepare)),
            finalizer: new HarmonyMethod(typeof(ParallelBlueprintParsing), nameof(Restore)));
        log.LogInfo($"[library parsing] 已启用。每个目录最多用 {MaxWorkers} 个线程解析蓝图内容。");
    }

    private static void Prepare(string __0, int __1, IBlueprintImporter ___BlueprintImporter, out PreparedDirectory? __state)
    {
        __state = _prepared;
        _prepared = null;
        if (__1 > 3 || ___BlueprintImporter.Deserializer.GetType() != typeof(BlueprintDeserializer))
            return;

        try
        {
            var content = new HashSet<string>(StringComparer.Ordinal);
            long remainingBytes = MaxInputBytes;
            foreach (FileInfo file in new DirectoryInfo(__0).EnumerateFiles()
                         .Where(f => f.Name.EndsWith(".spz2bp", StringComparison.Ordinal) && f.Length >= MinFileBytes)
                         .OrderByDescending(f => f.Length))
            {
                if (file.Length > remainingBytes)
                    continue;
                remainingBytes -= file.Length;
                if (___BlueprintImporter.Disassembler.TryDisassembleBlueprint(File.ReadAllText(file.FullName),
                    out string serializedContent, out _, out _, out _))
                    content.Add(serializedContent);
            }
            if (content.Count < 2)
                return;

            var entries = new PreparedDirectory((BlueprintDeserializer)___BlueprintImporter.Deserializer);
            Parallel.ForEach(content, new ParallelOptions { MaxDegreeOfParallelism = MaxWorkers }, serializedContent =>
            {
                var candidate = new BlueprintCandidate(new List<IslandCandidateData>(), new List<BuildingCandidateData>(), 0);
                if (entries.Deserializer.TryDeserialize(serializedContent, candidate, out _))
                    entries.Candidates.TryAdd(serializedContent, candidate);
            });
            _prepared = entries;
        }
        catch (Exception e)
        {
            _log?.LogWarning($"[library parsing] 此目录改用原版解析。{e.GetBaseException().Message}");
        }
    }

    private static bool UsePreparedContent(BlueprintDeserializer __instance, string __0, BlueprintCandidate __1,
        ref BlueprintException? __2, ref bool __result)
    {
        if (_prepared is not { } entries || !ReferenceEquals(entries.Deserializer, __instance) ||
            __1.Islands.Count != 0 || __1.Buildings.Count != 0 ||
            !entries.Candidates.TryRemove(__0, out BlueprintCandidate candidate))
            return true;

        __1.UpgradeVersion(candidate.Version);
        __1.Islands.AddRange(candidate.Islands);
        __1.Buildings.AddRange(candidate.Buildings);
        __2 = null;
        __result = true;
        return false;
    }

    private static void Restore(PreparedDirectory? __state) => _prepared = __state;
}
