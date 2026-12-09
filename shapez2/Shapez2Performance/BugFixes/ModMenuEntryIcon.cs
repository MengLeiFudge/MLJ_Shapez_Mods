using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Shapez2Performance;

internal static class ModMenuEntryIcon
{
    internal const string DisableArgument = "--mlj-perf-original-mod-menu-entry-icon";

    private static Func<object, Task<Sprite>> _getIcon = null!;

    internal static void Install(PatchBatch batch)
    {
        Type target = typeof(HUDModMenuEntry);
        Type provider = PatchGuard.RequireType("Game.Core.Modding.IIconProvider, Game.Core.Modding");
        MethodInfo getIcon = PatchGuard.RequireMethod(provider, "GetIcon", Type.EmptyTypes, typeof(Task<Sprite>));
        MethodInfo setImage = PatchGuard.RequireBody(PatchGuard.RequireMethod(target, "SetImage", new[] { provider }, typeof(void)),
            "Create", "Start");
        MethodInfo update = PatchGuard.RequireBody(PatchGuard.RequireMethod(target, "OnUpdate",
            new[] { typeof(InputDownstreamContext) }, typeof(void)), "UIIconPlaceholderAnimatedImage", "set_rotation");
        var iconProvider = Expression.Parameter(typeof(object), "provider");
        _getIcon = Expression.Lambda<Func<object, Task<Sprite>>>(
            Expression.Call(Expression.Convert(iconProvider, provider), getIcon), iconProvider).Compile();

        batch.Patch(setImage, prefix: new HarmonyMethod(typeof(ModMenuEntryIcon), nameof(SetImage)));
        batch.Patch(update, prefix: new HarmonyMethod(typeof(ModMenuEntryIcon), nameof(AnimatePlaceholder)));
    }

    private static bool SetImage(HUDModMenuEntry __instance, object __0, Image ___UIIconImage, GameObject ___UIIconPlaceholderHolder)
    {
        SetImageAsync(__instance, __0, ___UIIconImage, ___UIIconPlaceholderHolder);
        return false;
    }

    private static async void SetImageAsync(HUDModMenuEntry entry, object provider, Image image, GameObject placeholder)
    {
        Sprite sprite;
        try { sprite = await _getIcon(provider); }
        catch (Exception) when (entry == null || image == null) { return; }
        // 等图标时，返回上级或重建列表可能销毁这一行及其子对象。
        if (entry == null || image == null)
            return;
        image.sprite = sprite;
        if (placeholder != null)
            placeholder.SetActive(false);
        image.gameObject.SetActive(true);
    }

    private static bool AnimatePlaceholder(GameObject ___UIIconPlaceholderHolder, Image ___UIIconPlaceholderAnimatedImage) =>
        ___UIIconPlaceholderHolder != null && ___UIIconPlaceholderHolder.activeInHierarchy &&
        ___UIIconPlaceholderAnimatedImage != null;
}
