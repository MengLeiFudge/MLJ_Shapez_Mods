using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Logging;
using Game.Core;
using Game.Core.Blueprint.Importer;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintBuildingChecks
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-building-checks";
    [ThreadStatic] private static Dictionary<BuildingDefinitionId, bool>? _overlaps;

    internal static void Install(Harmony harmony)
    {
        var sanitizer = AccessTools.TypeByName("Game.Blueprints.BlueprintSanitizer")
            ?? throw new TypeLoadException("Game.Blueprints.BlueprintSanitizer");
        var remove = AccessTools.DeclaredMethod(sanitizer, "RemoveOverlappingEntries");
        var check = sanitizer.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Single(method => method.Name.StartsWith("<RemoveOverlappingEntries>g__BuildingEntryOverlaps|", StringComparison.Ordinal));
        Type patch = typeof(BlueprintBuildingChecks);
        harmony.Patch(remove, prefix: new HarmonyMethod(patch, nameof(Begin)), finalizer: new HarmonyMethod(patch, nameof(End)));
        harmony.Patch(check, prefix: new HarmonyMethod(patch, nameof(Find)), postfix: new HarmonyMethod(patch, nameof(Remember)));
        var processor = typeof(BuildingBlueprintProcessor).GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Single(method => method.Name == "AddBuildingBlueprintToPlacementData" && method.GetParameters().Length == 9);
        harmony.Patch(processor, transpiler: new HarmonyMethod(patch, nameof(SkipEmptyConfiguration)));
    }

    private static void Begin(BlueprintCandidate __0, out Dictionary<BuildingDefinitionId, bool>? __state)
    {
        __state = _overlaps;
        _overlaps = __0.Buildings.Count >= 128 ? new() : null;
    }

    private static void End(Dictionary<BuildingDefinitionId, bool>? __state) => _overlaps = __state;

    private static bool Find(BuildingCandidateData __0, ref bool __result) =>
        _overlaps == null || !_overlaps.TryGetValue(__0.DefinitionId, out __result);

    private static void Remember(BuildingCandidateData __0, bool __result) => _overlaps?.TryAdd(__0.DefinitionId, __result);

    private static IEnumerable<CodeInstruction> SkipEmptyConfiguration(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var calls = body.Where(op => op.operand is MethodInfo method && method.DeclaringType == typeof(BuildingBlueprintProcessor) &&
            method.Name == nameof(BuildingBlueprintProcessor.TryGetConfig) && method.IsGenericMethod &&
            method.GetGenericArguments()[0] == typeof(IBuildingConfiguration)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到纯建筑蓝图的配置读取调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(BlueprintBuildingChecks), nameof(ReadConfiguration));
        return body;
    }

    private static bool ReadConfiguration(GameVersion version, IEntityDefinition definition, byte[]? data,
        out IBuildingConfiguration? configuration, ILogger logger)
    {
        if ((data == null || data.Length == 0) && definition.GetType() == typeof(BuildingDefinition))
        {
            configuration = null;
            return false;
        }
        return BuildingBlueprintProcessor.TryGetConfig(version, definition, data, out configuration, logger);
    }
}
