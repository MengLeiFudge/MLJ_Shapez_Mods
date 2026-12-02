using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

/// <summary>
/// 太空路径图标透明度是进程级静态值，只由交互会话的 HUD 写入。主菜单背景会话同样创建
/// <c>SpacePathTransferVisualizationDrawer</c>，但没有 HUD 写这个值，于是沿用上一局的值在背景存档上绘制大图标。
/// 会话释放时把共享值恢复为 0，绘制器自身的 <c>Alpha &lt; 0.01f</c> 早退即可覆盖菜单背景。
/// </summary>
internal static class MainMenuSpacePathIndicators
{
    internal const string DisableArgument = "--mlj-perf-original-menu-space-path-indicators";

    private static FieldInfo? _sharedAlpha;

    internal static void Install(PatchBatch batch)
    {
        _sharedAlpha = PatchGuard.RequireField(typeof(HUDSpacePathVisualization),
            "<SingletonInstanceAlpha>k__BackingField", typeof(float));
        var dispose = PatchGuard.RequireBody(
            PatchGuard.RequireMethod(typeof(GameSessionOrchestrator), nameof(GameSessionOrchestrator.Dispose),
                System.Type.EmptyTypes, typeof(void)),
            "HUD", "Dispose");
        batch.Patch(dispose, postfix: new HarmonyMethod(typeof(MainMenuSpacePathIndicators), nameof(ResetSharedAlpha)));
    }

    private static void ResetSharedAlpha()
    {
        // 没有会话持有 HUD 时，静态透明度不再属于任何绘制器。
        _sharedAlpha!.SetValue(null, 0f);
    }
}
