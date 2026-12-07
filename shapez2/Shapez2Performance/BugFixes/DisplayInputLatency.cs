using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Core.Preferences;
using UnityEngine;

namespace Shapez2Performance;

internal static class DisplayInputLatency
{
    internal const string DisableArgument = "--mlj-perf-original-input-latency";
    private static AccessTools.FieldRef<BoolGameSetting, IGamePreferences> _preferences = null!;

    internal static void Install(PatchBatch batch)
    {
        Type display = typeof(DisplaySettings);
        PatchGuard.RequireField(display, nameof(DisplaySettings.ReduceInputLatency), typeof(BoolGameSetting));
        _preferences = AccessTools.FieldRefAccess<BoolGameSetting, IGamePreferences>(
            PatchGuard.RequireField(typeof(BoolGameSetting), "Preferences", typeof(IGamePreferences)));

        var init = PatchGuard.RequireMethod(display, nameof(DisplaySettings.InitDisplay), Type.EmptyTypes,
            PatchGuard.RequireType("Cysharp.Threading.Tasks.UniTask, UniTask"));
        Type stateMachine = init.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
            ?? throw new InvalidOperationException("找不到显示设置初始化状态机。");
        PatchGuard.RequireBody(init, "AsyncUniTaskMethodBuilder.Start");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(stateMachine, "MoveNext", Type.EmptyTypes, typeof(void)),
            "DisplaySettings.Apply", "DisplaySettings.Resolution");
        batch.Patch(init, prefix: new HarmonyMethod(PatchGuard.RequireOwnedHook(typeof(DisplayInputLatency), nameof(BeforeInitDisplay))));

        var globals = PatchGuard.RequireField(typeof(Globals), "Data", typeof(GlobalsData));
        PatchGuard.RequireField(typeof(GlobalsData), nameof(GlobalsData.Settings), typeof(IGameSettings));
        batch.OnCommit(() =>
        {
            // 工坊入口在原版显示设置生效后运行，仅补齐队列深度。
            if (globals.GetValue(null) is GlobalsData data && DisableSavedSetting(data.Settings.Display))
                QualitySettings.maxQueuedFrames = 2;
        }, static () => { });
    }

    private static void BeforeInitDisplay(DisplaySettings __instance) => DisableSavedSetting(__instance);

    private static bool DisableSavedSetting(DisplaySettings settings)
    {
        var setting = settings.ReduceInputLatency;
        if (!setting.Value || _preferences(setting) is not JsonGamePreferences preferences)
            return false;

        setting.Value = false;
        preferences.Save();
        return true;
    }
}
