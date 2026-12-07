using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Deserialization;
using Game.Core.Coordinates;
using Game.HUD.BlueprintPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ClipboardBlueprintLoad
{
    internal const string DisableArgument = "--mlj-perf-original-clipboard-paste";
    private const string DisableCacheArgument = "--mlj-perf-no-clipboard-cache";
    private static (HUDBlueprintHistory Owner, IBlueprintImporter Importer, string Text, AnnotatedIslandBlueprint Blueprint, int Version)? _lastPaste;
    private static bool _cacheEnabled;
    private static Request? _pending;
    private static Request? _working;
    private static Request? _replay;
    private static Action<HUDBlueprintHistory, string> _paste = null!;
    private static Func<HUDPart, Player> _player = null!;

    internal static void Install(PatchBatch batch)
    {
        _cacheEnabled = !Environment.GetCommandLineArgs().Contains(DisableCacheArgument, StringComparer.Ordinal);
        Type patch = typeof(ClipboardBlueprintLoad);
        Type runner = typeof(EntityPlacementRunner);
        MethodInfo paste = PatchGuard.RequireMethod(typeof(HUDBlueprintHistory), "HandleBlueprintPaste",
            new[] { typeof(string) }, typeof(void));
        PatchGuard.RequireBody(paste, "AllowBlueprints", "TryImport");
        MethodInfo dispose = PatchGuard.RequireMethod(typeof(HUDBlueprintHistory), "OnDispose", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(dispose, "get_OnStartPlacement", "RequestStartPastedBlueprintPlacement");
        MethodInfo start = PatchGuard.RequireMethod(runner, nameof(EntityPlacementRunner.StartPlacement),
            new[] { typeof(IEntityPlacer), typeof(bool), typeof(GridRotation) }, typeof(void));
        PatchGuard.RequireBody(start, "ClearSelection", "OnStartPlacement");
        MethodInfo stop = PatchGuard.RequireMethod(runner, nameof(EntityPlacementRunner.StopCurrentPlacement),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(stop, "TryGetCurrentPlacer", "StopPlacement");
        MethodInfo update = PatchGuard.RequireMethod(runner, nameof(EntityPlacementRunner.Update),
            new[] { typeof(InputDownstreamContext), typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(update, "UpdateCurrentPlacer", "OnPlacementDataChange");
        PropertyInfo player = PatchGuard.RequireProperty(typeof(HUDPart), "Player", typeof(Player));
        MethodInfo getter = player.GetGetMethod(nonPublic: true) ??
            throw new MissingMethodException(typeof(HUDPart).FullName, "get_Player");
        batch.Patch(paste, prefix: new HarmonyMethod(patch, nameof(QueuePaste)),
            transpiler: new HarmonyMethod(patch, nameof(UsePreparedImport)));
        batch.Patch(dispose, prefix: new HarmonyMethod(patch, nameof(Release)));
        batch.Patch(start, prefix: new HarmonyMethod(patch, nameof(Cancel)));
        batch.Patch(stop, prefix: new HarmonyMethod(patch, nameof(Cancel)));
        batch.Patch(update, prefix: new HarmonyMethod(patch, nameof(CancelOnEscape)));

        _paste = AccessTools.MethodDelegate<Action<HUDBlueprintHistory, string>>(paste);
        _player = AccessTools.MethodDelegate<Func<HUDPart, Player>>(getter);
    }

    private static bool QueuePaste(HUDBlueprintHistory __instance, string __0, IBlueprintImporter ___BlueprintImporter,
        IInteractionMode ___InteractionMode, IBlueprintStarter ___BlueprintStarter)
    {
        if (_replay != null)
            return true;
        Cancel();
        if (__0.Length < LibraryBlueprintFile.BackgroundLoadBytes || !__0.StartsWith("SHAPEZ2-", StringComparison.Ordinal) ||
            ___BlueprintImporter.GetType() != typeof(BlueprintImporter) || ___BlueprintImporter.Deserializer.GetType() != typeof(BlueprintDeserializer) ||
            !___InteractionMode.AllowBlueprints(_player(__instance)))
            return true;

        if (_lastPaste is { } cached && ReferenceEquals(cached.Owner, __instance) &&
            ReferenceEquals(cached.Importer, ___BlueprintImporter) && string.Equals(cached.Text, __0, StringComparison.Ordinal))
        {
            BlueprintSelectionLoad.Cancel();
            return true;
        }

        BlueprintSelectionLoad.Cancel();
        ___BlueprintStarter.StopBlueprintPlacement();
        _pending = new Request(__instance, ___BlueprintImporter, __0);
        StartPending();
        return false;
    }

    internal static void Cancel()
    {
        _pending = null;
        if (_working is { } working)
            working.Cancelled = true;
    }

    internal static void Release()
    {
        Cancel();
        _lastPaste = null;
    }

    private static void CancelOnEscape(InputDownstreamContext __0)
    {
        if ((_pending != null || _working is { Cancelled: false }) &&
            (__0.IsActivated("global.cancel") || __0.IsActivated("building-placement.cancel-placement")))
            Cancel();
    }

    private static void StartPending()
    {
        if (_working != null || _pending is not { } request)
            return;
        _pending = null;
        _working = request;
        request.Parse = Task.Run(request.Read);
    }

    internal static void Update()
    {
        if (_working is not { Parse.IsCompleted: true } request)
            return;
        _working = null;
        try
        {
            if (request.Parse!.Exception is { } parseError)
            {
                Exception error = parseError.GetBaseException();
                request.Candidate = null;
                request.Error = error as BlueprintException ?? new UnexpectedBlueprintException(error);
            }
            if (request.Cancelled || request.Owner == null)
                return;
            _replay = request;
            _paste(request.Owner, request.Text);
        }
        catch (Exception error)
        {
            TimingProbe.Log?.LogWarning($"[blueprint clipboard] 粘贴蓝图失败。{error.GetBaseException().Message}");
        }
        finally
        {
            _replay = null;
            StartPending();
        }
    }

    private static IEnumerable<CodeInstruction> UsePreparedImport(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo import = PatchGuard.RequireMethod(typeof(IBlueprintImporter), nameof(IBlueprintImporter.TryImport), new[] { typeof(string), typeof(IAnnotatedBlueprint).MakeByRefType(), typeof(int).MakeByRefType(), typeof(BlueprintException).MakeByRefType() }, typeof(bool));
        int index = body.FindIndex(op => op.Calls(import));
        if (index < 0 || body.Count(op => op.Calls(import)) != 1)
            throw new InvalidOperationException("找不到游戏内粘贴蓝图的导入调用。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = PatchGuard.RequireOwnedHook(typeof(ClipboardBlueprintLoad), nameof(Import));
        return body;
    }

    private static bool Import(IBlueprintImporter importer, string text, out IAnnotatedBlueprint? blueprint, out int version,
        out BlueprintException? exception)
    {
        if (_lastPaste is { } cached && ReferenceEquals(cached.Importer, importer) && string.Equals(cached.Text, text, StringComparison.Ordinal))
        {
            blueprint = cached.Blueprint;
            version = cached.Version;
            exception = null;
            return true;
        }

        if (_replay is not { } request || !ReferenceEquals(importer, request.Importer) || !ReferenceEquals(text, request.Text))
            return importer.TryImport(text, out blueprint, out version, out exception);

        var timer = Stopwatch.StartNew();
        blueprint = null;
        version = request.Version;
        exception = request.Error;
        if (request.Candidate is not { } candidate || !importer.Migrator.TryMigrate(candidate, out exception) ||
            !importer.Sanitizer.TrySanitize(candidate, out exception))
            return false;
        if (!importer.Deserializer.TryDeserializeMetadata(request.Metadata, out var metadata, out exception))
            metadata = EmptyBlueprintMetadata.Instance;
        blueprint = PlatformBlueprintWriter.Write(importer.Writer, candidate, metadata);
        if (_cacheEnabled && exception == null && blueprint is AnnotatedIslandBlueprint platformBlueprint)
            _lastPaste = (request.Owner, importer, text, platformBlueprint, version);
        TimingProbe.Log?.LogInfo($"[blueprint clipboard] 粘贴到生成蓝图 {request.Timer.Elapsed.TotalMilliseconds:F2} 毫秒，后台解析 {request.ReadMilliseconds:F2} 毫秒（{(request.UsedEntryReader ? "快速条目读取" : "通用 JSON 读取")}），主线程生成 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        return true;
    }

    private sealed class Request
    {
        internal readonly HUDBlueprintHistory Owner;
        internal readonly IBlueprintImporter Importer;
        internal readonly string Text;
        internal readonly Stopwatch Timer = Stopwatch.StartNew();
        internal Task? Parse;
        internal bool Cancelled;
        internal string Metadata = "";
        internal int Version;
        internal BlueprintCandidate? Candidate;
        internal BlueprintException? Error;
        internal double ReadMilliseconds;
        internal bool UsedEntryReader;

        internal Request(HUDBlueprintHistory owner, IBlueprintImporter importer, string text)
        {
            Owner = owner;
            Importer = importer;
            Text = text;
        }

        internal void Read()
        {
            var timer = Stopwatch.StartNew();
            BlueprintCodec.UsedEntryReader = false;
            try
            {
                if (Importer.Disassembler.TryDisassembleBlueprint(Text, out string content, out Metadata, out Version, out Error))
                    Candidate = LibraryBlueprintFile.ReadCandidate(Importer.Deserializer, content);
            }
            catch (Exception error)
            {
                Error = error as BlueprintException ?? new UnexpectedBlueprintException(error);
            }
            finally
            {
                UsedEntryReader = BlueprintCodec.UsedEntryReader;
                ReadMilliseconds = timer.Elapsed.TotalMilliseconds;
            }
        }
    }
}
