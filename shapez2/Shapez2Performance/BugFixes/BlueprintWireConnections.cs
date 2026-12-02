using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Blueprint;
using Game.Interaction.EntitiesPlacement;
using Game.Interaction.EntitiesPlacement.PlacerBuilders.Processors;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintWireConnections
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-wire-connections";
    internal static void Install(PatchBatch batch)
    {
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        MethodInfo create = PatchGuard.RequireMethod(starter, "CreateBlueprintPlacer", new[] { typeof(IAnnotatedBlueprint) },
            typeof(IEntityPlacer));
        PatchGuard.RequireBody(create, "WirePathDefinitionFinder", "NeighborPathUpgradeProcessor`13");
        batch.Patch(create, transpiler: new HarmonyMethod(typeof(BlueprintWireConnections), nameof(UseSignalJunction)));
    }

    private static IEnumerable<CodeInstruction> UseSignalJunction(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int construction = -1;
        for (int i = 0; i < body.Count; i++)
        {
            if (body[i].opcode != OpCodes.Newobj || body[i].operand is not ConstructorInfo constructor ||
                constructor.DeclaringType is not { IsGenericType: true } declaring ||
                declaring.GetGenericTypeDefinition() != typeof(NeighborPathUpgradeProcessor<,,,,,,,,,,,,>))
                continue;
            Type[] arguments = declaring.GetGenericArguments();
            // 电线升级器的出入端口都应是信号接线器，流体端口类型只属于管网升级器。
            if (arguments.Length != 13 || arguments[8] != typeof(BuildingSignalJunction) || arguments[9] != typeof(BuildingFluidJunction))
                continue;
            if (construction >= 0)
                throw new InvalidOperationException("蓝图放置处理器中出现多处电线升级连接器。");
            construction = i;
        }
        if (construction < 0)
            throw new InvalidOperationException("找不到蓝图放置的电线升级连接器。");

        var corrected = (ConstructorInfo)body[construction].operand;
        Type[] fixedArguments = corrected.DeclaringType!.GetGenericArguments();
        fixedArguments[9] = fixedArguments[8];
        Type fixedType = corrected.DeclaringType!.GetGenericTypeDefinition().MakeGenericType(fixedArguments);
        ConstructorInfo replacement = PatchGuard.RequireConstructor(fixedType,
            corrected.GetParameters().Select(parameter => parameter.ParameterType).ToArray());

        body[construction].operand = replacement;
        return body;
    }
}
