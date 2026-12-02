using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintNameInput
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-name-input";

    private static HUDInputField? _nameInput;

    internal static void Install(PatchBatch batch)
    {
        var patch = typeof(BlueprintNameInput);
        MethodInfo init = PatchGuard.RequireMethod(typeof(HUDEditBlueprintLibraryEntryDialog), "Init", new[]
        {
            typeof(string), typeof(BlueprintLibraryFolder), typeof(BlueprintIcon), typeof(bool),
        }, typeof(void));
        MethodInfo update = PatchGuard.RequireMethod(typeof(InputDownstreamContext), "Update", new[]
        {
            typeof(IEnumerable<(Keybinding, KeySet)>), typeof(IEnumerable<(Keybinding, KeySet)>), typeof(Unity.Mathematics.float2),
            typeof(Unity.Mathematics.float2), typeof(float), typeof(UnityEngine.GameObject),
        }, typeof(void));
        batch.Patch(PatchGuard.RequireBody(init, "UINameInput", "set_Value", "Select"),
            postfix: new HarmonyMethod(patch, nameof(TrackNameInput)));
        batch.Patch(PatchGuard.RequireBody(update, "LastBindings", "ActiveBindings"),
            prefix: new HarmonyMethod(patch, nameof(KeepTypingKeysOutOfGameplay)));
    }

    private static void TrackNameInput(HUDInputField ___UINameInput) => _nameInput = ___UINameInput;

    private static void KeepTypingKeysOutOfGameplay(ref IEnumerable<(Keybinding, KeySet)> __0,
        ref IEnumerable<(Keybinding, KeySet)> __1)
    {
        if (_nameInput == null || !_nameInput.isActiveAndEnabled || !_nameInput.Focused)
            return;
        __0 = __0.Where(IsGlobal);
        __1 = __1.Where(IsGlobal);
    }

    private static bool IsGlobal((Keybinding Binding, KeySet Keys) entry) =>
        entry.Binding.Id.StartsWith("global.", StringComparison.Ordinal);
}
