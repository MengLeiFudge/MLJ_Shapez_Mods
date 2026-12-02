using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Core.Localization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SpacePipePlatformCountLabel
{
    internal const string DisableArgument = "--mlj-perf-original-space-pipe-platform-count-label";
    private const string TitleKey = "side-panel-stat.platforms-per-full-space-pipe";
    private static readonly IText Title = new PlatformCountTitle();

    internal static void Install(PatchBatch batch)
    {
        MethodInfo target = PatchGuard.RequireMethod(typeof(StructureStatPlatformsPerSpacePipe),
            nameof(StructureStatPlatformsPerSpacePipe.GetTooltipTitle), Type.EmptyTypes, typeof(IText));
        PatchGuard.RequireBody(target, TitleKey, body => body.Count == 3 &&
            body[0].opcode == OpCodes.Ldstr && Equals(body[0].operand, TitleKey) &&
            body[1].opcode == OpCodes.Call && body[1].operand is MethodInfo call && call.Name == "T" &&
            body[2].opcode == OpCodes.Ret);
        batch.Patch(target, postfix: new HarmonyMethod(typeof(SpacePipePlatformCountLabel), nameof(ReplaceTitle)));
    }

    private static void ReplaceTitle(ref IText __result) => __result = Title;

    private sealed class PlatformCountTitle : IText
    {
        private static readonly IText Original = TitleKey.T();

        public void Build(StringBuilder sb, ILocalizationResolver resolver, ITextStyleProvider textStyle)
        {
            if (resolver.Database.LanguageCode == "zh-Hans")
                sb.Append("饱和星际管道所需平台数");
            else
                Original.Build(sb, resolver, textStyle);
        }

        public IText Bind(string placeholder, IText value) => this;
    }
}
