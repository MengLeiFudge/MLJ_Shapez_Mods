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

    internal static void Install(Harmony harmony)
    {
        Type processor = typeof(IslandBlueprintProcessor);
        MethodInfo build = processor.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(method => method.Name == "AddIslandBlueprintToPlacementData" && method.GetParameters().Length == 10);
        harmony.Patch(build, transpiler: new HarmonyMethod(typeof(TrainBlueprintConfiguration), nameof(UseStationDefaults)));
    }

    private static IEnumerable<CodeInstruction> UseStationDefaults(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        Type converter = typeof(BlueprintProcessorConfigCachedConverter<IIslandConfiguration>);
        MethodInfo read = AccessTools.DeclaredMethod(converter, nameof(BlueprintProcessorConfigCachedConverter<IIslandConfiguration>.TryGetConfig));
        int index = body.FindIndex(op => op.Calls(read));
        if (index < 0 || body.Count(op => op.Calls(read)) != 1)
            throw new InvalidOperationException("找不到平台蓝图读取车站配置的位置。");

        body[index].opcode = OpCodes.Call;
        body[index].operand = AccessTools.DeclaredMethod(typeof(TrainBlueprintConfiguration), nameof(ReadConfiguration));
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
