using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Core.Logging;
using Game.Core;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Buildings;
using Game.Core.GameMode;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintBuildingChecks
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-building-checks";
    [ThreadStatic] private static Dictionary<BuildingDefinitionId, bool>? _overlaps;
    [ThreadStatic] private static Dictionary<(IBuildingsCatalog Catalog, BuildingDefinitionId Id), bool>? _known;
    private static MethodInfo _overlapCheck = null!;
    private static Func<IList<BuildingBlueprint.Entry>, LocalTileBounds> _stockBounds = null!;

    internal static void Install(Harmony harmony)
    {
        var sanitizer = AccessTools.TypeByName("Game.Blueprints.BlueprintSanitizer")
            ?? throw new TypeLoadException("Game.Blueprints.BlueprintSanitizer");
        var remove = AccessTools.DeclaredMethod(sanitizer, "RemoveOverlappingEntries");
        _overlapCheck = sanitizer.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Single(method => method.Name.StartsWith("<RemoveOverlappingEntries>g__BuildingEntryOverlaps|", StringComparison.Ordinal));
        Type patch = typeof(BlueprintBuildingChecks);
        harmony.Patch(sanitizer.GetMethod("TrySanitize"), prefix: new HarmonyMethod(patch, nameof(Begin)), finalizer: new HarmonyMethod(patch, nameof(End)));
        harmony.Patch(remove, transpiler: new HarmonyMethod(patch, nameof(CacheBuildingOverlaps)));
        harmony.Patch(AccessTools.DeclaredMethod(sanitizer, "TryRemoveUnknownEntries"), transpiler: new HarmonyMethod(patch, nameof(CacheKnownBuildings)));
        var blueprint = typeof(BuildingBlueprint);
        _stockBounds = AccessTools.MethodDelegate<Func<IList<BuildingBlueprint.Entry>, LocalTileBounds>>(AccessTools.DeclaredMethod(blueprint, "ComputeBounds"));
        harmony.Patch(AccessTools.DeclaredConstructor(blueprint, new[] { typeof(IEnumerable<BuildingBlueprint.Entry>) }),
            transpiler: new HarmonyMethod(patch, nameof(VisitBuildingTilesOnce)));
        var processor = typeof(BuildingBlueprintProcessor).GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Single(method => method.Name == "AddBuildingBlueprintToPlacementData" && method.GetParameters().Length == 9);
        harmony.Patch(processor, transpiler: new HarmonyMethod(patch, nameof(SkipEmptyConfiguration)));
    }

    private static void Begin(BlueprintCandidate __0, out (Dictionary<BuildingDefinitionId, bool>? Overlaps,
        Dictionary<(IBuildingsCatalog, BuildingDefinitionId), bool>? Known) __state)
    {
        __state = (_overlaps, _known);
        bool large = __0.Buildings.Count >= 128;
        _overlaps = large ? new() : null;
        _known = large ? new() : null;
    }

    private static void End((Dictionary<BuildingDefinitionId, bool>? Overlaps,
        Dictionary<(IBuildingsCatalog, BuildingDefinitionId), bool>? Known) __state) => (_overlaps, _known) = __state;

    private static IEnumerable<CodeInstruction> CacheKnownBuildings(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var hasBuilding = AccessTools.DeclaredMethod(typeof(IBuildingsCatalog), nameof(IBuildingsCatalog.HasBuilding));
        var calls = body.Where(op => op.Calls(hasBuilding)).ToArray();
        if (calls.Length != 2)
            throw new InvalidOperationException("找不到蓝图校验的建筑目录查询。");
        foreach (var call in calls)
        {
            call.opcode = OpCodes.Call;
            call.operand = AccessTools.DeclaredMethod(typeof(BlueprintBuildingChecks), nameof(HasBuilding));
        }
        return body;
    }

    private static bool HasBuilding(IBuildingsCatalog catalog, BuildingDefinitionId id)
    {
        if (_known == null || catalog is not (BuildingsCatalog or ContentFilteredBuildingCatalog))
            return catalog.HasBuilding(id);
        if (!_known.TryGetValue((catalog, id), out bool known))
            _known.Add((catalog, id), known = catalog.HasBuilding(id));
        return known;
    }

    private static IEnumerable<CodeInstruction> CacheBuildingOverlaps(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        int call = body.FindIndex(op => op.Calls(_overlapCheck));
        if (call < 2 || !body[call - 2].IsLdloc() || body[call + 1].blocks.Count != 0 ||
            _overlapCheck.GetParameters().Length != 2 || _overlapCheck.GetParameters()[0].ParameterType != typeof(BuildingCandidateData))
            throw new InvalidOperationException("找不到蓝图的建筑占地自重叠检查。");
        var entry = body[call - 2];
        var result = generator.DeclareLocal(typeof(bool));
        var original = generator.DefineLabel();
        var after = generator.DefineLabel();
        var check = new CodeInstruction(entry.opcode, entry.operand).MoveLabelsFrom(body[call]);
        body[call].labels.Add(original);
        body[call + 1].labels.Add(after);
        var patch = typeof(BlueprintBuildingChecks);
        body.InsertRange(call + 1, new[] { new CodeInstruction(OpCodes.Dup), new CodeInstruction(entry.opcode, entry.operand),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(patch, nameof(Remember))) });
        body.InsertRange(call, new[]
        {
            check, new CodeInstruction(OpCodes.Ldloca, result),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(patch, nameof(TryGetOverlap))),
            new CodeInstruction(OpCodes.Brfalse, original),
            new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Pop),
            new CodeInstruction(OpCodes.Ldloc, result), new CodeInstruction(OpCodes.Br, after),
        });
        return body;
    }

    private static bool TryGetOverlap(BuildingCandidateData entry, out bool result)
    {
        result = false;
        return _overlaps != null && _overlaps.TryGetValue(entry.DefinitionId, out result);
    }

    private static void Remember(bool result, BuildingCandidateData entry) => _overlaps?.TryAdd(entry.DefinitionId, result);

    private static IEnumerable<CodeInstruction> VisitBuildingTilesOnce(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var blueprint = typeof(BuildingBlueprint);
        var stockBounds = AccessTools.DeclaredMethod(blueprint, "ComputeBounds");
        var stockOverlap = AccessTools.DeclaredMethod(blueprint, nameof(BuildingBlueprint.ContainsOverlappingEntries));
        int bounds = body.FindIndex(op => op.Calls(stockBounds));
        int overlap = body.FindIndex(op => op.Calls(stockOverlap));
        if (bounds < 0 || overlap <= bounds || body[bounds].blocks.Count != 0 || body[overlap].blocks.Count != 0)
            throw new InvalidOperationException("找不到建筑蓝图构造中的边界和重叠检查。");

        var checkedOverlap = generator.DeclareLocal(typeof(bool?));
        Type patch = typeof(BlueprintBuildingChecks);
        body[overlap].operand = AccessTools.DeclaredMethod(patch, nameof(ContainsOverlap));
        body.Insert(overlap, new CodeInstruction(OpCodes.Ldloc, checkedOverlap).MoveLabelsFrom(body[overlap]));
        body[bounds].operand = AccessTools.DeclaredMethod(patch, nameof(ComputeBoundsAndOverlap));
        body.Insert(bounds, new CodeInstruction(OpCodes.Ldloca, checkedOverlap).MoveLabelsFrom(body[bounds]));
        return body;
    }

    private static LocalTileBounds ComputeBoundsAndOverlap(IList<BuildingBlueprint.Entry> entries, out bool? overlap)
    {
        overlap = null;
        if (!PlatformBlueprintWriter.WritingBuildings)
            return _stockBounds(entries);

        using var occupied = ScopedHashSet<TileVector>.Get();
        var min = new TileVector(int.MaxValue, int.MaxValue, short.MaxValue);
        var max = new TileVector(int.MinValue, int.MinValue, short.MinValue);
        bool overlaps = false;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Definition is not BuildingDefinition definition)
                return _stockBounds(entries);
            foreach (var tile in definition.ConnectorData.Tiles)
            {
                var position = entry.Tile_L + tile.Rotate(entry.Rotation);
                min.x = Math.Min(min.x, position.x);
                min.y = Math.Min(min.y, position.y);
                min.z = Math.Min(min.z, position.z);
                max.x = Math.Max(max.x, position.x);
                max.y = Math.Max(max.y, position.y);
                max.z = Math.Max(max.z, position.z);
                overlaps |= !occupied.Add(position);
            }
        }
        overlap = overlaps;
        return new LocalTileBounds(min, max);
    }

    private static bool ContainsOverlap(IList<BuildingBlueprint.Entry> entries, bool? checkedOverlap) =>
        checkedOverlap ?? BuildingBlueprint.ContainsOverlappingEntries(entries);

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
