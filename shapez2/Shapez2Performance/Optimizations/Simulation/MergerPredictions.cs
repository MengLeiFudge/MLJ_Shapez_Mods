using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Game.Content.AtomicBuildings.Mergers.Prediction;
using Game.Content.Features.Predictions;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MergerPredictions
{
    internal const string DisableArgument = "--mlj-perf-original-merger-predictions";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo update = PatchGuard.RequireMethod(typeof(MergerPredictionSimulation), nameof(MergerPredictionSimulation.Update),
            new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(update, "CombinePredictions", "Push", "PopPrediction"),
            transpiler: new HarmonyMethod(typeof(MergerPredictions), nameof(RemoveTemporaryList)));
    }

    private static IEnumerable<CodeInstruction> RemoveTemporaryList(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var original = SymbolExtensions.GetMethodInfo(() => PredictionCombinationExtensions.CombinePredictions((ScopedList<PredictedItem>)null!));
        MethodInfo combine = PatchGuard.RequireMethod(typeof(MergerPredictions), nameof(Combine),
            new[] { typeof(ScopedList<PredictedItem>) }, typeof(PredictedItem));
        var calls = body.Where(op => op.Calls(original)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到合流器的预测合并调用。");

        calls[0].opcode = OpCodes.Call;
        calls[0].operand = combine;
        return body;
    }

    private static PredictedItem Combine(ScopedList<PredictedItem> inputs)
    {
        IItem? first = null, second = null, third = null;
        var equality = EqualityComparer<IItem>.Default;
        foreach (var prediction in inputs)
        {
            if (prediction.IsDegenerated())
                continue;
            int count = prediction.Count;
            for (int i = 0; i < count; i++)
            {
                IItem item = prediction[i];
                if (first == null)
                    first = item;
                else if (equality.Equals(first, item))
                    continue;
                else if (second == null)
                    second = item;
                else if (equality.Equals(second, item))
                    continue;
                else if (third == null)
                    third = item;
                else if (!equality.Equals(third, item))
                    return new PredictedItem(first, second, third, item);
            }
        }

        // 保留输入顺序及最先出现的四种物品。
        return third != null ? new PredictedItem(first!, second!, third) :
            second != null ? new PredictedItem(first!, second) :
            first != null ? new PredictedItem(first) : PredictedItem.None;
    }
}
