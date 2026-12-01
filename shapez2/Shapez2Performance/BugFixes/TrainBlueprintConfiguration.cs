using Game.Placement.Data;
using Game.Core.Coordinates;
using Game.Core.Blueprint;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Factory;
using Game.Interaction.EntitiesPlacement.BlueprintPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class TrainBlueprintConfiguration
{
    internal const string DisableArgument = "--mlj-perf-original-train-blueprint-configuration";

    internal static void Install(PatchBatch batch)
    {
        Type processor = typeof(IslandBlueprintProcessor);
        MethodInfo build = PatchGuard.RequireBody(PatchGuard.RequireMethod(processor, "AddIslandBlueprintToPlacementData", new[] { typeof(IPlacementData), typeof(IslandBlueprint), typeof(IReadOnlyMapLayoutModel), typeof(GlobalChunkTransform), typeof(bool), typeof(bool), typeof(ICachedBuildingBlueprintData<PlacementAllowability>), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() }, typeof(void)), "IslandConfigurationCachedConverter", "TryGetConfig", "AddIslandPlacement");
        batch.Patch(build, transpiler: new HarmonyMethod(typeof(TrainBlueprintConfiguration), nameof(UseStationDefaults)));
    }

    private static IEnumerable<CodeInstruction> UseStationDefaults(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        Type converter = typeof(BlueprintProcessorConfigCachedConverter<IIslandConfiguration>);
        MethodInfo read = PatchGuard.RequireMethod(converter, nameof(BlueprintProcessorConfigCachedConverter<IIslandConfiguration>.TryGetConfig), new[] { typeof(GameVersion), typeof(IEntityDefinition), typeof(int), typeof(byte[]), typeof(IIslandConfiguration).MakeByRefType() }, typeof(bool));
        int index = body.FindIndex(op => op.Calls(read));
        if (index < 0 || body.Count(op => op.Calls(read)) != 1)
            throw new InvalidOperationException("找不到平台蓝图读取车站配置的位置。");

        body[index].opcode = OpCodes.Call;
        body[index].operand = PatchGuard.RequireOwnedHook(typeof(TrainBlueprintConfiguration), nameof(ReadConfiguration));
        return body;
    }

    private static bool ReadConfiguration(BlueprintProcessorConfigCachedConverter<IIslandConfiguration> converter,
        GameVersion version, IEntityDefinition definition, int index, byte[]? serialized, out IIslandConfiguration? configuration)
    {
        if ((serialized == null || serialized.Length == 0) &&
            definition.CustomData.TryGet<IFactory<IIslandConfiguration>>(out var factory) &&
            factory is IFactory<ExchangeLayerFilterConfig> trainFactory)
        {
            configuration = trainFactory.Produce();
            return true;
        }

        return converter.TryGetConfig(version, definition, index, serialized, out configuration);
    }
}
