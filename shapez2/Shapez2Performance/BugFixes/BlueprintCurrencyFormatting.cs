using Core.Localization;
using Game.Core.Blueprint;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintCurrencyFormatting
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-currency-format";

    internal static void Install(PatchBatch batch)
    {
        var format = PatchGuard.RequireMethod(typeof(StringFormattingExtensions), nameof(StringFormattingExtensions.Format),
            new[] { typeof(BlueprintCurrency) }, typeof(IText));
        PatchGuard.RequireBody(format, "get_TotalMain", "FormatIntegerMax4Digits");
        batch.Patch(format, prefix: new HarmonyMethod(typeof(BlueprintCurrencyFormatting), nameof(FormatWide)));
    }

    private static bool FormatWide(BlueprintCurrency __0, ref IText __result)
    {
        long amount = __0.Main;
        __result = amount >= 0 ? StringFormatting.FormatIntegerMax4Digits((ulong)amount)
            : new RawText(amount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture));
        return false;
    }
}
