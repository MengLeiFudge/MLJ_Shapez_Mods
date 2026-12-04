using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using Core.Localization;
using HarmonyLib;
using Unity.Core.Preferences;
using UnityEngine;

namespace Shapez2Performance;

internal static class DisplayVSyncFpsLimit
{
    internal const string DisableArgument = "--mlj-perf-original-vsync-fps-limit";
    private static readonly ConditionalWeakTable<DisplaySettings, LinkedSettings> Links = new();
    private static AccessTools.FieldRef<EnumGameSetting<DisplayFPSLimit>, IGamePreferences> _preferences = null!;

    internal static void Install(PatchBatch batch)
    {
        Type display = typeof(DisplaySettings);
        var vsync = PatchGuard.RequireField(display, nameof(DisplaySettings.VSync), typeof(EnumGameSetting<DisplayVSyncMode>));
        var fps = PatchGuard.RequireField(display, nameof(DisplaySettings.FPSLimit), typeof(EnumGameSetting<DisplayFPSLimit>));
        var preferences = PatchGuard.RequireField(fps.FieldType, "GamePreferences", typeof(IGamePreferences));
        _preferences = AccessTools.FieldRefAccess<EnumGameSetting<DisplayFPSLimit>, IGamePreferences>(preferences);
        var constructor = PatchGuard.RequireConstructor(display, new[] { typeof(IGamePreferences) });
        PatchGuard.RequireBody(constructor, vsync.Name, fps.Name, "GameSettingsGroup.Register");
        batch.Patch(constructor, postfix: Hook(nameof(AfterConstruct)));

        var uniTask = PatchGuard.RequireType("Cysharp.Threading.Tasks.UniTask, UniTask");
        var init = PatchGuard.RequireMethod(display, nameof(DisplaySettings.InitDisplay), Type.EmptyTypes, uniTask);
        Type stateMachine = init.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
            ?? throw new InvalidOperationException("找不到显示设置初始化状态机。");
        PatchGuard.RequireBody(init, "AsyncUniTaskMethodBuilder.Start");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(stateMachine, "MoveNext", Type.EmptyTypes, typeof(void)),
            "DisplaySettings.Apply", "DisplaySettings.Resolution");
        batch.Patch(init, prefix: Hook(nameof(BeforeInitDisplay)));

        Type group = typeof(GameSettingsGroup);
        var copy = PatchGuard.RequireMethod(group, nameof(GameSettingsGroup.CopyFrom), new[] { group }, typeof(void));
        PatchGuard.RequireBody(copy, "GameSettingsGroup.Settings", "GameSetting.CopyFrom");
        batch.Patch(copy, prefix: Hook(nameof(BeforeCopy)), finalizer: Hook(nameof(AfterCopy)));

        var description = PatchGuard.RequireProperty(typeof(GameSetting), nameof(GameSetting.Description), typeof(IText)).GetMethod!;
        PatchGuard.RequireBody(description, "setting.*.description", body =>
            body.Any(op => op.opcode == OpCodes.Ldstr && Equals(op.operand, "setting.")) &&
            body.Any(op => op.opcode == OpCodes.Ldstr && Equals(op.operand, ".description")));
        batch.Patch(description, postfix: Hook(nameof(ReplaceDescription)));

        var globals = PatchGuard.RequireField(typeof(Globals), "Data", typeof(GlobalsData));
        PatchGuard.RequireField(typeof(GlobalsData), nameof(GlobalsData.Settings), typeof(IGameSettings));
        batch.OnCommit(() =>
        {
            // 原生工坊模组在 InitDisplay 之后加载。若已应用冲突配置，只重设帧率相关状态。
            if (globals.GetValue(null) is GlobalsData data)
            {
                DisplaySettings settings = data.Settings.Display;
                AfterConstruct(settings);
                if (NormalizeSavedSettings(settings))
                {
                    QualitySettings.vSyncCount = (int)settings.VSync.Value;
                    Application.targetFrameRate = (int)DisplayFPSLimit.Disabled;
                }
            }
        }, Detach);
    }

    internal static void Detach()
    {
        foreach (var pair in Links)
            pair.Value.Detach();
        Links.Clear();
    }

    private static HarmonyMethod Hook(string name) => new(PatchGuard.RequireOwnedHook(typeof(DisplayVSyncFpsLimit), name));

    private static void AfterConstruct(DisplaySettings __instance) => Links.GetValue(__instance, settings => new LinkedSettings(settings));

    private static void BeforeInitDisplay(DisplaySettings __instance) => NormalizeSavedSettings(__instance);

    private static bool NormalizeSavedSettings(DisplaySettings settings)
    {
        if (settings.VSync.Value == DisplayVSyncMode.Off || settings.FPSLimit.Value == DisplayFPSLimit.Disabled ||
            _preferences(settings.FPSLimit) is not JsonGamePreferences preferences)
            return false;

        settings.FPSLimit.Value = DisplayFPSLimit.Disabled;
        preferences.Save();
        return true;
    }

    private static void BeforeCopy(GameSettingsGroup __instance, out LinkedSettings? __state)
    {
        __state = null;
        if (__instance is DisplaySettings settings && Links.TryGetValue(settings, out __state))
            __state.CopyDepth++;
    }

    private static void AfterCopy(LinkedSettings? __state)
    {
        if (__state != null)
            __state.CopyDepth--;
    }

    private static void ReplaceDescription(GameSetting __instance, ref IText __result)
    {
        if (__instance is EnumGameSetting<DisplayVSyncMode> && __instance.Id == "vsync")
            __result = new DisplayDescription(__result, isVSync: true);
        else if (__instance is EnumGameSetting<DisplayFPSLimit> && __instance.Id == "fps-limit")
            __result = new DisplayDescription(__result, isVSync: false);
    }

    private sealed class LinkedSettings
    {
        private readonly DisplaySettings _settings;
        internal int CopyDepth;

        internal LinkedSettings(DisplaySettings settings)
        {
            _settings = settings;
            settings.VSync.OnChange.Register(OnVSyncChanged);
            settings.FPSLimit.OnChange.Register(OnLimitChanged);
        }

        internal void Detach()
        {
            _settings.VSync.OnChange.Unregister(OnVSyncChanged);
            _settings.FPSLimit.OnChange.Unregister(OnLimitChanged);
        }

        // 只响应启用事件。把另一项关闭触发的通知只负责刷新原版界面。
        private void OnVSyncChanged()
        {
            if (CopyDepth == 0 && _settings.VSync.Value != DisplayVSyncMode.Off)
                _settings.FPSLimit.Value = DisplayFPSLimit.Disabled;
        }

        private void OnLimitChanged()
        {
            if (CopyDepth == 0 && _settings.FPSLimit.Value != DisplayFPSLimit.Disabled)
                _settings.VSync.Value = DisplayVSyncMode.Off;
        }
    }

    private sealed class DisplayDescription : IText
    {
        private readonly IText _original;

        private readonly bool _isVSync;

        internal DisplayDescription(IText original, bool isVSync)
        {
            _original = original;
            _isVSync = isVSync;
        }

        public void Build(StringBuilder sb, ILocalizationResolver resolver, ITextStyleProvider textStyle)
        {
            if (resolver.Database.LanguageCode != "zh-Hans")
            {
                _original.Build(sb, resolver, textStyle);
                return;
            }

            if (_isVSync)
            {
                sb.Append("将帧率与显示器的刷新率同步。");
                Bold(sb, textStyle, "强烈建议");
                sb.Append("。例如，也可以将帧率同步到刷新率的一半。");
            }
            else
            {
                sb.Append("限制每秒的最大帧数，但可能会导致卡顿。");
                Bold(sb, textStyle, "强烈");
                sb.Append("建议");
                Bold(sb, textStyle, "改用");
                textStyle.BeginGlossary(sb);
                sb.Append("垂直同步");
                textStyle.EndGlossary(sb);
                sb.Append('！');
            }
        }

        public IText Bind(string placeholder, IText value) => new DisplayDescription(_original.Bind(placeholder, value), _isVSync);

        private static void Bold(StringBuilder sb, ITextStyleProvider textStyle, string text)
        {
            textStyle.BeginBold(sb);
            sb.Append(text);
            textStyle.EndBold(sb);
        }
    }
}
