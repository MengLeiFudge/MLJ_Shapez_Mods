using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Core.Events;
using HarmonyLib;

namespace Shapez2Performance;

internal static class RandomSeedRange
{
    internal const string DisableArgument = "--mlj-perf-original-seed-range";
    private const int SeedLimit = 1_000_000;

    internal static void Install(PatchBatch batch)
    {
        var patch = typeof(RandomSeedRange);
        var expand = new HarmonyMethod(patch, nameof(ExpandRandomRange));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDModeConfigSeed), "GenerateNewSeed", Type.EmptyTypes, typeof(void)), "RandomUtils.NextInt", "HUDInputField.SetValue", "_Seed"), transpiler: expand);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDMenuSelectScenarioState), "StartScenarioConfig", new[] { typeof(GameScenarioData) }, typeof(void)), "RandomUtils.NextInt", "GameParameters.set_Seed"), transpiler: expand);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDMenuSelectModeState), "StartTutorial", new[] { typeof(GameScenarioData) }, typeof(void)), "RandomUtils.NextInt", "GameParameters.set_Seed"), transpiler: expand);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDModeConfigSeed), "OnSeedChanged", new[] { typeof(string) }, typeof(void)), "HUDInputField.get_Value", "Int32.TryParse", "RandomUtils.NextInt", "_Seed", "_OnChanged"),
            prefix: new HarmonyMethod(patch, nameof(ApplyEditedSeed)));
    }

    private static IEnumerable<CodeInstruction> ExpandRandomRange(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var nextInt = PatchGuard.RequireMethod(typeof(RandomUtils), nameof(RandomUtils.NextInt), new[] { typeof(int) }, typeof(int));
        int call = body.FindIndex(op => op.Calls(nextInt));
        if (call <= 0 || !body[call - 1].LoadsConstant(100_000) || body.Count(op => op.Calls(nextInt)) != 1)
            throw new InvalidOperationException("找不到地图种子的原版随机上限。");

        body[call - 1].operand = SeedLimit;
        return body;
    }

    private static bool ApplyEditedSeed(HUDModeConfigSeed __instance, HUDInputField ___UISeedInput,
        ref int ____Seed, MultiRegisterEvent ____OnChanged)
    {
        if (int.TryParse(___UISeedInput.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed) &&
            (uint)seed < SeedLimit)
            ____Seed = seed;
        else
            __instance.Seed = RandomUtils.NextInt(SeedLimit);

        ____OnChanged.Invoke();
        return false;
    }
}
