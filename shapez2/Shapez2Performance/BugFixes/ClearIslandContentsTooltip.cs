using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using Core.Localization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClearIslandContentsTooltip
{
    internal const string DisableArgument = "--mlj-perf-original-clear-island-contents-tooltip";
    private const string Binding = "mass-selection.clear-selection-contents";
    private static readonly IText Description = new SelectionDescription();

    internal static void Install(PatchBatch batch)
    {
        Type details = typeof(HUDIslandSelectionDetails);
        var postfix = new HarmonyMethod(typeof(ClearIslandContentsTooltip), nameof(CorrectDescription));
        foreach (string name in new[] { "GetActions", "GetKeybindingHints" })
        {
            MethodInfo target = PatchGuard.RequireMethod(details, name, Type.EmptyTypes,
                typeof(IEnumerable<PlacementKeybindingHintData>));
            Type iterator = target.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType
                ?? throw new InvalidOperationException($"找不到 {name} 的选区提示迭代器。");
            var constructor = PatchGuard.RequireConstructor(iterator, new[] { typeof(int) });
            var moveNext = PatchGuard.RequireMethod(iterator, "MoveNext", Type.EmptyTypes, typeof(bool));
            PatchGuard.RequireBody(target, "选区提示迭代器", body => body.Count(op => op.opcode == OpCodes.Newobj && Equals(op.operand, constructor)) == 1);
            PatchGuard.RequireBody(moveNext, Binding, body => body.Count(op => op.opcode == OpCodes.Ldstr && Equals(op.operand, Binding)) == 1);
            batch.Patch(target, postfix: postfix);
        }
    }

    private static void CorrectDescription(ref IEnumerable<PlacementKeybindingHintData> __result) =>
        __result = WithCorrectDescription(__result);

    private static IEnumerable<PlacementKeybindingHintData> WithCorrectDescription(IEnumerable<PlacementKeybindingHintData> hints)
    {
        foreach (PlacementKeybindingHintData hint in hints)
        {
            if (hint.KeybindingId == Binding && hint.OverrideDescription == null)
                hint.OverrideDescription = Description;
            yield return hint;
        }
    }

    private sealed class SelectionDescription : IText
    {
        private static readonly IText Original = ("keybinding." + Binding + ".description").T();

        public void Build(StringBuilder sb, ILocalizationResolver resolver, ITextStyleProvider textStyle)
        {
            switch (resolver.Database.LanguageCode)
            {
                case "en-US":
                    sb.Append("Clears all items and fluids within the selected structures.");
                    break;
                case "zh-Hans":
                    sb.Append("清空当前选中造物的所有物品和流体。");
                    break;
                default:
                    Original.Build(sb, resolver, textStyle);
                    break;
            }
        }

        public IText Bind(string placeholder, IText value) => this;
    }
}
