using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Events;
using Core.Localization;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class OnDemandBlueprintLibrary
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-library";
    private const int MaxDepth = 3;
    private static readonly ConditionalWeakTable<BlueprintLibraryFolder, Folder> Folders = new();
    private static readonly ConditionalWeakTable<IEnumerable<IBlueprintLibraryEntry>, Folder> ChildLists = new();
    private static readonly ConditionalWeakTable<GroupToolbarElement, ToolbarFolder> ToolbarFolders = new();
    private static readonly ConditionalWeakTable<IBlueprintStarter, WeakReference<HUDBlueprintLibrary>> SelectionFeedback = new();
    private static readonly AccessTools.FieldRef<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>> Children =
        AccessTools.FieldRefAccess<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>>(
            PatchGuard.RequireField(typeof(BlueprintLibraryFolder), "_Children", typeof(List<IBlueprintLibraryEntry>)));
    private static readonly AccessTools.FieldRef<BlueprintLibraryEntryBase, MultiRegisterEvent> FolderMetadataChanged =
        AccessTools.FieldRefAccess<BlueprintLibraryEntryBase, MultiRegisterEvent>(
            PatchGuard.RequireField(typeof(BlueprintLibraryEntryBase), "_MetadataChanged", typeof(MultiRegisterEvent)));
    private static readonly AccessTools.FieldRef<BlueprintLibrary, IBlueprintImporter> Importer =
        AccessTools.FieldRefAccess<BlueprintLibrary, IBlueprintImporter>(
            PatchGuard.RequireField(typeof(BlueprintLibrary), "BlueprintImporter", typeof(IBlueprintImporter)));
    private static readonly AccessTools.FieldRef<BlueprintLibraryEntry, int> EntryVersion =
        AccessTools.FieldRefAccess<BlueprintLibraryEntry, int>(
            PatchGuard.RequireField(typeof(BlueprintLibraryEntry), "<Version>k__BackingField", typeof(int)));
    private static Action<BlueprintLibrary, BlueprintLibraryFolder> _setRoot = null!;
    private static Action<BlueprintLibrary> _restoreToolbar = null!;
    private static Action<HUDBlueprintLibrary> _rerender = null!;
    private static Action<BlueprintsToolbarBuilder, IParentToolbarElement, IEnumerable<IBlueprintLibraryEntry>, bool, bool> _buildToolbar = null!;
    private static PerformanceLog _log = null!;

    internal static void Install(PatchBatch batch, PerformanceLog log)
    {
        Type patch = typeof(OnDemandBlueprintLibrary);
        Type library = typeof(BlueprintLibrary);
        Type hud = typeof(HUDBlueprintLibrary);
        PatchGuard.RequireField(hud, "BlueprintStarter", typeof(IBlueprintStarter));
        PatchGuard.RequireField(hud, "DialogStack", typeof(IHUDDialogStack));
        PatchGuard.RequireField(hud, "UISoundPlayer", typeof(IUISoundPlayer));
        Type runner = typeof(EntityPlacementRunner);
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        MethodInfo toolbar = PatchGuard.RequireMethod(typeof(BlueprintsToolbarBuilder), "BuildSlotsForBlueprintEntry", new[]
        {
            typeof(IParentToolbarElement), typeof(IEnumerable<IBlueprintLibraryEntry>), typeof(bool), typeof(bool),
        }, typeof(void));
        PatchGuard.RequireBody(toolbar, "BlueprintEntryToolbarElement", "GroupToolbarElement");
        MethodInfo setRoot = PatchGuard.RequireMethod(library, "set_RootEntry",
            new[] { typeof(BlueprintLibraryFolder) }, typeof(void));
        PatchGuard.RequireBody(setRoot, "<RootEntry>k__BackingField");
        MethodInfo restoreToolbar = PatchGuard.RequireMethod(library, "DeserializeBlueprintToolbarUnsafe",
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(restoreToolbar, "get_ToolbarConfigFilePath", "_Shortcuts");
        MethodInfo rerender = PatchGuard.RequireMethod(hud, "Rerender", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(rerender, "ClearEntries", "UIFolderNavigators");
        MethodInfo navEntry = PatchGuard.RequireMethod(typeof(HUDBlueprintLibraryNavEntry), "RebuildView",
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(navEntry, "UIIconRenderer", "UIBlueprintVersionWarning");
        var patches = new[]
        {
            (Target(PatchGuard.RequireMethod(hud, "Run", Type.EmptyTypes, typeof(void)), "Refresh"), nameof(Initialize)),
            (Target(PatchGuard.RequireMethod(hud, "Show", Type.EmptyTypes, typeof(void)),
                "UIMainCanvasGroup", "UIBackground"), nameof(Open)),
            (Target(PatchGuard.RequireMethod(hud, "Hide", Type.EmptyTypes, typeof(void)),
                "DOFade", "UIBackground"), nameof(CancelPendingPlacement)),
            (Target(PatchGuard.RequireMethod(library, "Dispose", Type.EmptyTypes, typeof(void)),
                "_OnChanged"), nameof(CancelPendingPlacement)),
            (Target(PatchGuard.RequireMethod(runner, "StopCurrentPlacement", Type.EmptyTypes, typeof(void)),
                "TryGetCurrentPlacer", "StopPlacement"), nameof(CancelPendingPlacement)),
            (Target(PatchGuard.RequireMethod(runner, "StartPlacement",
                new[] { typeof(IEntityPlacer), typeof(bool), typeof(GridRotation) }, typeof(void)),
                "ClearSelection", "OnStartPlacement"), nameof(CancelPendingPlacement)),
            (Target(PatchGuard.RequireMethod(runner, "Update",
                new[] { typeof(InputDownstreamContext), typeof(FrameDrawOptions) }, typeof(void)),
                "UpdateCurrentPlacer", "OnPlacementDataChange"), nameof(CancelOnEscape)),
            (rerender, nameof(MarkRendered)),
            (Target(PatchGuard.RequireMethod(hud, "OnBlueprintAddToLibraryRequest",
                new[] { typeof(IAnnotatedBlueprint), typeof(int) }, typeof(void)),
                "ShowBlueprintAddRequest"), nameof(Open)),
            (Target(PatchGuard.RequireMethod(hud, "RequestDelete",
                new[] { typeof(IBlueprintLibraryEntry) }, typeof(void)),
                "DoDelete", "get_Children"), nameof(PrepareDelete)),
            (Target(PatchGuard.RequireMethod(hud, "RequestEdit",
                new[] { typeof(IBlueprintLibraryEntry) }, typeof(void)),
                "InitForExisting", "get_OnEdited"), nameof(PrepareEdit)),
            (Target(PatchGuard.RequireMethod(library, "TryScanDirectory",
                new[] { typeof(string), typeof(int), typeof(BlueprintLibraryFolder).MakeByRefType() }, typeof(bool)),
                "TryImport", "TryScanDirectory"), nameof(ScanRoot)),
            (Target(PatchGuard.RequireMethod(library, "TryFindEntryByRelativePath",
                new[] { typeof(BlueprintLibraryFolder), typeof(string), typeof(IBlueprintLibraryEntry).MakeByRefType() }, typeof(bool)),
                "get_RelativePath", "TryFindEntryByRelativePath"), nameof(FindShortcut)),
            (Target(PatchGuard.RequireMethod(library, "TrySaveEntry", new[]
                {
                    typeof(string), typeof(IAnnotatedBlueprint), typeof(BlueprintLibraryFolder), typeof(bool), typeof(int),
                }, typeof(bool)), "SanitizeName", "HandleNewChild"), nameof(PrepareSave)),
            (Target(PatchGuard.RequireMethod(library, "TryMoveEntry",
                new[] { typeof(IBlueprintLibraryEntry), typeof(BlueprintLibraryFolder) }, typeof(bool)),
                "TryFindParentFolder", "TrySaveEntry"), nameof(PrepareMove)),
            (Target(PatchGuard.RequireMethod(typeof(HUDBlueprintLibraryFolderNavigator), "set_Folder",
                new[] { typeof(BlueprintLibraryFolder) }, typeof(void)),
                "RefreshChildList", "UpdateFolderMetadata"), nameof(OpenFolder)),
            (Target(PatchGuard.RequireMethod(typeof(HUDEditBlueprintLibraryEntryDialog), "UpdateFolderDropdown",
                Type.EmptyTypes, typeof(void)), "get_AllChildren", "UIFolderDropdown"), nameof(IndexForEditDialog)),
            (Target(PatchGuard.RequireMethod(typeof(HUDEditBlueprintLibraryEntryDialog), "HandleSaveAs",
                Type.EmptyTypes, typeof(void)),
                "UIDialogSimpleSelectPrefab", "HUDDialogSimpleSelect.Init"), nameof(IndexForEditDialog)),
            (Target(PatchGuard.RequireMethod(typeof(BlueprintLibraryEntry), "get_BlueprintIcon",
                Type.EmptyTypes, typeof(BlueprintIcon)), "_BlueprintIcon"), nameof(ReadIcon)),
            (toolbar, nameof(DeferToolbarFolder)),
            (Target(PatchGuard.RequireMethod(typeof(GroupToolbarElement), "get_IsUnlocked",
                Type.EmptyTypes, typeof(bool)), "get_Children", "Any"), nameof(AllowToolbarFolderSelection)),
            (Target(PatchGuard.RequireMethod(typeof(GroupToolbarElement), "Select",
                Type.EmptyTypes, typeof(void)), "PreferredIndex", "IsUnlocked"), nameof(OpenToolbarFolder)),
            (Target(PatchGuard.RequireMethod(starter, "StartBlueprintPlacement",
                new[] { typeof(IAnnotatedBlueprint), typeof(GridRotation?) }, typeof(void)),
                "CreateBlueprintPlacer", "StartPlacement"), nameof(SelectBlueprint)),
        };
        foreach (var (target, prefix) in patches)
            batch.Patch(target, prefix: new HarmonyMethod(patch, prefix));
        batch.Patch(navEntry, postfix: new HarmonyMethod(patch, nameof(ShowUnlistedFolderIcon)));

        _setRoot = AccessTools.MethodDelegate<Action<BlueprintLibrary, BlueprintLibraryFolder>>(setRoot);
        _restoreToolbar = AccessTools.MethodDelegate<Action<BlueprintLibrary>>(restoreToolbar);
        _rerender = AccessTools.MethodDelegate<Action<HUDBlueprintLibrary>>(rerender);
        _buildToolbar = AccessTools.MethodDelegate<
            Action<BlueprintsToolbarBuilder, IParentToolbarElement, IEnumerable<IBlueprintLibraryEntry>, bool, bool>>(toolbar);
        _log = log;
    }

    private static MethodInfo Target(MethodInfo method, params string[] anchors)
    {
        PatchGuard.RequireBody(method, anchors);
        return method;
    }

    internal static void CheckInGame(string relativePath)
    {
        var hud = UnityEngine.Object.FindFirstObjectByType<HUDBlueprintLibrary>(UnityEngine.FindObjectsInactive.Include);
        var library = Traverse.Create(hud).Field("BlueprintLibrary").GetValue<IBlueprintLibrary>();
        if (library.RootEntry is not { } root || !Folders.TryGetValue(root, out var folder) || folder.Listed)
            throw new InvalidOperationException("进入世界时蓝图库目录应当尚未读取。");

        var timer = Stopwatch.StartNew();
        PatchGuard.RequireMethod(typeof(HUDBlueprintLibrary), "Show", Type.EmptyTypes, typeof(void)).Invoke(hud, null);
        _log.LogInfo($"[blueprint library] 打开库并生成根目录界面，用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        if (!folder.Listed || root.Children.Count == 0)
            throw new InvalidOperationException("打开蓝图库后应列出根目录中的条目。");
        var navigators = Traverse.Create(hud).Field("UIFolderNavigators").GetValue<HUDBlueprintLibraryFolderNavigator[]>();
        BlueprintLibraryFolder current = root;
        string[] parts = relativePath.Split(new[] { '/', '\\' });
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = current.Children.OfType<BlueprintLibraryFolder>().First(item => item.Filename == parts[i]);
            navigators[i + 1].Folder = current;
        }
        var entry = current.Children.OfType<BlueprintLibraryEntry>().First(item => item.Filename == parts[parts.Length - 1]);
        if (entry.Blueprint is not LibraryBlueprintFile)
            throw new InvalidOperationException("打开目录后应当尚未解析蓝图。");
        var icon = entry.BlueprintIcon;
        bool hasSeparateIcon = entry.Version >= 5;
        MethodInfo select = PatchGuard.RequireMethod(typeof(HUDBlueprintLibrary), "SelectBlueprint", new[] { typeof(BlueprintLibraryEntry) }, typeof(void));
        select.Invoke(hud, new object[] { entry });
        if (entry.Blueprint is LibraryBlueprintFile || (hasSeparateIcon && !icon.Equals(entry.BlueprintIcon)))
            throw new InvalidOperationException("选中蓝图后应导入内容并保留列表图标。");
        _log.LogInfo($"[blueprint library] 游戏内验证通过。进档未扫描，点选后导入一项。文件版本 {entry.Version}。");

        if (!library.Shortcuts.OfType<BlueprintLibraryFolder>().Any(item => item.Filename == parts[0]))
            return;
        Type toolbarType = PatchGuard.RequireType("HUDToolbarView, Game.Hud.View");
        var toolbarView = UnityEngine.Object.FindFirstObjectByType(toolbarType, UnityEngine.FindObjectsInactive.Include);
        var toolbar = Traverse.Create(toolbarView).Field("Toolbar").GetValue<IToolbar>();
        var category = toolbar.RootElement.GetChildren().OfType<BlueprintCategoryToolbarElement>().Single();
        var group = category.GetChildren().OfType<GroupToolbarElement>().First(item =>
            ToolbarFolders.TryGetValue(item, out var slot) && slot.Folder.Entry.Filename == parts[0]);
        PatchGuard.RequireMethod(toolbarType, "Select", new[] { typeof(IToolbarElement) }, typeof(void)).Invoke(toolbarView, new object[] { category });
        PatchGuard.RequireMethod(toolbarType, "Select", new[] { typeof(IToolbarElement) }, typeof(void)).Invoke(toolbarView, new object[] { group });
        if (group.GetChildren().Count == 0 || ToolbarFolders.TryGetValue(group, out _))
            throw new InvalidOperationException("点选快捷栏文件夹后应当列出其中的蓝图。");
        _log.LogInfo("[blueprint library] 快捷栏按需展开验证通过。");
    }

    private static bool Initialize(HUDBlueprintLibrary __instance, IBlueprintLibrary ___BlueprintLibrary, IBlueprintStarter ___BlueprintStarter)
    {
        if (___BlueprintLibrary is not BlueprintLibrary library)
            return true;
        SelectionFeedback.Remove(___BlueprintStarter);
        SelectionFeedback.Add(___BlueprintStarter, new WeakReference<HUDBlueprintLibrary>(__instance));
#pragma warning disable CS0618
        string path = GameEnvironmentManager.BlueprintLibraryPath;
#pragma warning restore CS0618
        try
        {
            Directory.CreateDirectory(path);
            _setRoot(library, new Folder(path, 0, Importer(library)).Entry);
            _restoreToolbar(library);
        }
        catch (Exception e)
        {
            _log.LogWarning($"[blueprint library] 无法初始化蓝图库或快捷栏。{e.GetBaseException().Message}");
            if (library.RootEntry == null)
                _setRoot(library, new BlueprintLibraryFolder("", path, Array.Empty<IBlueprintLibraryEntry>()));
        }
        return false;
    }

    private static void Open(HUDBlueprintLibrary __instance, IBlueprintLibrary ___BlueprintLibrary)
    {
        if (___BlueprintLibrary.RootEntry is { } root && Folders.TryGetValue(root, out var folder) && !folder.Rendered)
            _rerender(__instance);
    }

    private static void MarkRendered(IBlueprintLibrary ___BlueprintLibrary)
    {
        if (___BlueprintLibrary.RootEntry is { } root && Folders.TryGetValue(root, out var folder))
        {
            folder.List();
            folder.Rendered = true;
        }
    }

    private static bool ScanRoot(string __0, int __1, BlueprintLibrary __instance, ref BlueprintLibraryFolder __2, ref bool __result)
    {
        var folder = new Folder(__0, __1, Importer(__instance));
        folder.List();
        __2 = folder.Entry;
        __result = true;
        return false;
    }

    private static bool FindShortcut(BlueprintLibraryFolder __0, string __1, ref IBlueprintLibraryEntry? __2, ref bool __result)
    {
        if (!Folders.TryGetValue(__0, out var folder))
            return true;
        string[] parts = __1.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
        __2 = folder.Find(parts, 0);
        __result = __2 != null;
        return false;
    }

    private static void OpenFolder(BlueprintLibraryFolder? __0)
    {
        if (__0 != null && Folders.TryGetValue(__0, out var folder))
            folder.List();
    }

    private static void ShowUnlistedFolderIcon(IBlueprintLibraryEntry ____Entry,
        UnityEngine.UI.Image ___UIFolderIcon, UnityEngine.Sprite ___UISpriteFolder)
    {
        if (____Entry is BlueprintLibraryFolder folder && Folders.TryGetValue(folder, out var pending) && !pending.Listed)
            ___UIFolderIcon.sprite = ___UISpriteFolder;
    }

    private static bool PrepareDelete(IBlueprintLibraryEntry __0, IUISoundPlayer ___UISoundPlayer)
    {
        if (__0 is not BlueprintLibraryFolder folder || !Folders.TryGetValue(folder, out var pending) || pending.List())
            return true;
        ___UISoundPlayer.PlayError();
        return false;
    }

    private static void IndexForEditDialog(IBlueprintLibrary ___BlueprintLibrary)
    {
        if (Folders.TryGetValue(___BlueprintLibrary.RootEntry, out var folder))
            folder.ListTree();
    }

    private static bool PrepareEdit(IBlueprintLibraryEntry __0, IUISoundPlayer ___UISoundPlayer)
    {
        if (__0 is not BlueprintLibraryEntry { Blueprint: LibraryBlueprintFile file } || file.Load() != null)
            return true;
        ___UISoundPlayer.PlayError();
        return false;
    }

    private static void PrepareSave(BlueprintLibraryFolder __2) => OpenFolder(__2);

    private static bool PrepareMove(IBlueprintLibraryEntry __0, BlueprintLibraryFolder __1)
    {
        OpenFolder(__1);
        return __0 is not BlueprintLibraryEntry { Blueprint: LibraryBlueprintFile file } || file.Load() != null;
    }

    private static void ReadIcon(BlueprintLibraryEntry __instance, IAnnotatedBlueprint ____Blueprint, ref BlueprintIcon ____BlueprintIcon)
    {
        if (____Blueprint is LibraryBlueprintFile file)
            file.ReadHeader(ref ____BlueprintIcon, ref EntryVersion(__instance));
    }

    private static void CancelPendingPlacement() => BlueprintSelectionLoad.Cancel();

    private static void CancelOnEscape(InputDownstreamContext __0)
    {
        if (BlueprintSelectionLoad.IsPending && (__0.IsActivated("global.cancel") || __0.IsActivated("building-placement.cancel-placement")))
            BlueprintSelectionLoad.Cancel();
    }

    private static bool SelectBlueprint(IBlueprintStarter __instance, ref IAnnotatedBlueprint __0, GridRotation? __1)
    {
        BlueprintSelectionLoad.Cancel();
        if (__0 is not LibraryBlueprintFile file)
            return true;
        if (file.ShouldPrepareInBackground())
        {
            __instance.StopBlueprintPlacement();
            BlueprintSelectionLoad.RequestPreview(file, __instance, __1, _log);
            return false;
        }
        if (file.Load(out var failure) is not { } blueprint)
        {
            if (failure != null)
                ShowLoadError(__instance, failure);
            return false;
        }
        __0 = blueprint;
        return true;
    }

    internal static void ShowLoadError(IBlueprintStarter starter, Exception error)
    {
        if (!SelectionFeedback.TryGetValue(starter, out var reference) || !reference.TryGetTarget(out var hud) || !hud)
            return;

        var fields = Traverse.Create(hud);
        var dialogs = fields.Field("DialogStack").GetValue<IHUDDialogStack>();
        var sound = fields.Field("UISoundPlayer").GetValue<IUISoundPlayer>();
        var blueprintError = error as BlueprintException ?? new UnexpectedBlueprintException(error);
#pragma warning disable CS0618 // 沿用原版蓝图错误对话框。
        dialogs.Show(Globals.Resources.UIDialogSimpleInfoPrefab).Init(
            "blueprint-details.dialog-bp-paste-error.title".T(),
            "blueprint-details.dialog-bp-paste-error.description".T().Bind("error", blueprintError.T()));
#pragma warning restore CS0618
        sound.PlayError();
    }

    private static bool DeferToolbarFolder(BlueprintsToolbarBuilder __instance, IParentToolbarElement __0,
        IEnumerable<IBlueprintLibraryEntry> __1, bool __2, bool __3)
    {
        if (__0 is not GroupToolbarElement group || !ChildLists.TryGetValue(__1, out var folder) || folder.Listed)
            return true;
        ToolbarFolders.Add(group, new ToolbarFolder(__instance, folder, __2, __3));
        return false;
    }

    private static bool AllowToolbarFolderSelection(GroupToolbarElement __instance, ref bool __result)
    {
        if (!ToolbarFolders.TryGetValue(__instance, out _))
            return true;
        __result = true;
        return false;
    }

    private static bool OpenToolbarFolder(GroupToolbarElement __instance)
    {
        if (!ToolbarFolders.TryGetValue(__instance, out var slot))
            return true;
        ToolbarFolders.Remove(__instance);
        slot.Folder.List();
        _buildToolbar(slot.Builder, __instance, slot.Folder.Entry.Children, slot.AssignIndices, slot.IgnoreEmpty);
        IToolbarElement node = __instance;
        while (node.TryGetParent(out var parent))
        {
            if (parent is BlueprintCategoryToolbarElement category)
            {
                category.OnChangeStructure();
                break;
            }
            node = parent;
        }
        return __instance.GetChildren().Count != 0;
    }

    private sealed class ToolbarFolder
    {
        internal readonly BlueprintsToolbarBuilder Builder;
        internal readonly Folder Folder;
        internal readonly bool AssignIndices;
        internal readonly bool IgnoreEmpty;

        internal ToolbarFolder(BlueprintsToolbarBuilder builder, Folder folder, bool assignIndices, bool ignoreEmpty)
        {
            Builder = builder;
            Folder = folder;
            AssignIndices = assignIndices;
            IgnoreEmpty = ignoreEmpty;
        }
    }

    private sealed class Folder
    {
        internal BlueprintLibraryFolder Entry { get; }
        internal bool Listed { get; private set; }
        internal bool Rendered { get; set; }
        private readonly int _depth;
        private readonly IBlueprintImporter _importer;

        internal Folder(string path, int depth, IBlueprintImporter importer)
        {
            _depth = depth;
            _importer = importer;
            Entry = new BlueprintLibraryFolder(Path.GetFileName(path), path, Array.Empty<IBlueprintLibraryEntry>());
            Folders.Add(Entry, this);
            ChildLists.Add(Children(Entry), this);
        }

        internal bool List()
        {
            if (Listed)
                return true;
            var timer = Stopwatch.StartNew();
            var children = Children(Entry);
            var previous = children.ToDictionary(entry => entry.Filename, StringComparer.Ordinal);
            try
            {
                var directory = new DirectoryInfo(Entry.SourcePath);
                var listed = new List<IBlueprintLibraryEntry>();
                foreach (FileInfo file in directory.EnumerateFiles())
                {
                    if (file.Name.EndsWith(BlueprintLibrary.FilenameSuffix, StringComparison.Ordinal))
                        listed.Add(previous.TryGetValue(file.Name, out var entry) ? entry : new LibraryBlueprintFile(file.FullName, _importer, _log).Entry);
                }
                if (_depth < MaxDepth)
                {
                    foreach (DirectoryInfo subfolder in directory.EnumerateDirectories())
                    {
                        if (!subfolder.Name.StartsWith(".", StringComparison.Ordinal))
                            listed.Add(previous.TryGetValue(subfolder.Name, out var entry) ? entry : new Folder(subfolder.FullName, _depth + 1, _importer).Entry);
                    }
                }
                children.Clear();
                children.AddRange(listed);
                children.Sort();
                Listed = true;
                _log.LogInfo($"[blueprint library] 列出 {children.Count} 项，用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。{Entry.Title}");
            }
            catch (Exception e)
            {
                _log.LogWarning($"[blueprint library] 无法列出目录。{Entry.Title}。{e.GetBaseException().Message}");
                return false;
            }
            FolderMetadataChanged(Entry).Invoke();
            return true;
        }

        internal void ListTree()
        {
            List();
            foreach (var entry in Entry.Children)
            {
                if (entry is BlueprintLibraryFolder child && Folders.TryGetValue(child, out var folder))
                    folder.ListTree();
            }
        }

        internal IBlueprintLibraryEntry? Find(string[] parts, int index)
        {
            string name = parts[index];
            if (string.IsNullOrEmpty(name) || name[0] == '.' || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return null;
            bool last = index == parts.Length - 1;
            var children = Children(Entry);
            var entry = children.Find(child => child.Filename.Equals(name, StringComparison.Ordinal));
            if (entry == null && !Listed)
            {
                string path = Path.Join(Entry.SourcePath, name);
                if (last && name.EndsWith(BlueprintLibrary.FilenameSuffix, StringComparison.Ordinal) && File.Exists(path))
                    entry = new LibraryBlueprintFile(path, _importer, _log).Entry;
                else if (_depth < MaxDepth && Directory.Exists(path))
                    entry = new Folder(path, _depth + 1, _importer).Entry;
                if (entry != null)
                {
                    children.Add(entry);
                    children.Sort();
                }
            }
            return last ? entry : entry is BlueprintLibraryFolder childFolder && Folders.TryGetValue(childFolder, out var folder)
                ? folder.Find(parts, index + 1) : null;
        }
    }
}
