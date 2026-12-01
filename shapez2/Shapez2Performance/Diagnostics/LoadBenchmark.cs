using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class LoadBenchmark : IDisposable
{
    internal const string SaveArgument = "--mlj-perf-save=";
    private const string BlueprintArgument = "--mlj-perf-blueprint=";
    private const string LibraryArgument = "--mlj-perf-blueprint-library=";
    private const string StayArgument = "--mlj-perf-stay";
    private const string SaveCheckArgument = "--mlj-perf-save-check";
    private const int MenuSettleFrames = 30;
    private const int SessionFrames = 300;
    private const int TransitionTimeoutSeconds = 300;
    private static LoadBenchmark? _active;

    private enum Phase { Menu, Loading, Sampling, Blueprint, Saving, Returning, Complete }

    private readonly PerformanceLog _log;
    private readonly List<string> _savePaths;
    private readonly Queue<string> _blueprintPaths;
    private BlueprintBenchmark? _blueprint;
    private readonly RuntimeBenchmark? _runtime;
    private readonly bool _stayInLastSession;
    private readonly bool _saveCheck = Environment.GetCommandLineArgs().Contains(SaveCheckArgument, StringComparer.Ordinal);
    private int _savedIslands;
    private int _savedBuildings;
    private string? _removedSave;
    private readonly Stopwatch _timer = Stopwatch.StartNew();
    private Phase _phase;
    private int _menuFrames;
    private int _sessionFrames;
    private int _index;
    private string? _sessionUid;

    private LoadBenchmark(PerformanceLog log, string[] savePaths, string[] blueprintPaths, bool stayInLastSession, RuntimeBenchmark? runtime)
    {
        _stayInLastSession = stayInLastSession;
        _log = log;
        _savePaths = new(savePaths);
        _blueprintPaths = new(blueprintPaths);
        _runtime = runtime;
        if (_blueprintPaths.TryDequeue(out string? blueprintPath))
            _blueprint = new BlueprintBenchmark(log, blueprintPath);
    }

    internal static LoadBenchmark? TryStart(Harmony harmony, PerformanceLog log)
    {
        string[] arguments = Environment.GetCommandLineArgs()
            .Where(arg => arg.StartsWith(SaveArgument, StringComparison.Ordinal))
            .Select(arg => arg.Substring(SaveArgument.Length)).ToArray();
        if (arguments.Length == 0)
            return null;

        try
        {
            string[] paths = arguments.Select(Path.GetFullPath).ToArray();
            foreach (string path in paths)
            {
                if (!string.Equals(Path.GetExtension(path), ".spz2", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                    throw new ArgumentException($"存档副本不存在或扩展名不是 .spz2。{path}");
            }

            string[] blueprintPaths = Environment.GetCommandLineArgs()
                .Where(arg => arg.StartsWith(BlueprintArgument, StringComparison.Ordinal))
                .Select(arg => Path.GetFullPath(arg.Substring(BlueprintArgument.Length))).ToArray();
            if (blueprintPaths.Length > 0 && (paths.Length != 1 || blueprintPaths.Any(path => !File.Exists(path) ||
                !string.Equals(Path.GetExtension(path), ".spz2bp", StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("蓝图采样需要一个 .spz2 存档副本和有效的 .spz2bp 蓝图文件。");
            if (blueprintPaths.Length > 1 && !Environment.GetCommandLineArgs().Contains(BlueprintBenchmark.PreviewOnlyArgument, StringComparer.Ordinal))
                throw new ArgumentException("测多个蓝图时需启用近景预览采样。");
            if (Environment.GetCommandLineArgs().Contains(SaveCheckArgument, StringComparer.Ordinal) &&
                (paths.Length != 1 || blueprintPaths.Length != 0))
                throw new ArgumentException("保存采样只接受一个 .spz2 存档副本。");
            bool runtimeSample = Environment.GetCommandLineArgs().Contains(RuntimeBenchmark.Argument, StringComparer.Ordinal);
            if (runtimeSample && (paths.Length != 1 || blueprintPaths.Length != 0 ||
                Environment.GetCommandLineArgs().Any(arg => arg == SaveCheckArgument || arg.StartsWith(LibraryArgument, StringComparison.Ordinal))))
                throw new ArgumentException("持续运行采样只接受一个 .spz2 存档副本。");
            var runtime = runtimeSample ? new RuntimeBenchmark(harmony, log) : null;

            Type menu = typeof(MainMenuOrchestrator);
            Type session = typeof(GameSessionOrchestrator);
            MethodInfo menuTick = AccessTools.DeclaredMethod(menu, "Tick", new[] { typeof(float) })
                ?? throw new MissingMethodException(menu.FullName, "Tick");
            MethodInfo sessionTick = AccessTools.DeclaredMethod(session, "Tick", new[] { typeof(float) })
                ?? throw new MissingMethodException(session.FullName, "Tick");

            harmony.Patch(menuTick, postfix: new HarmonyMethod(typeof(LoadBenchmark), nameof(ObserveMenu)));
            harmony.Patch(sessionTick, postfix: new HarmonyMethod(typeof(LoadBenchmark), nameof(ObserveSession)));
            bool stay = Environment.GetCommandLineArgs().Contains(StayArgument, StringComparer.Ordinal);
            _active = new LoadBenchmark(log, paths, blueprintPaths, stay, runtime);
            log.LogInfo($"[load benchmark] 已安排 {paths.Length} 次读档。");
            return _active;
        }
        catch (Exception e)
        {
            log.LogError($"[load benchmark] 无法启动。{e.GetBaseException().Message}");
            return null;
        }
    }

    private static void ObserveMenu(bool ___IsInitialized, bool ___IsDisposed, Core.Logging.ILogger ___Logger,
        GameSessionOrchestrator ___BackgroundGameOrchestrator, IGameFlowNavigator ___FlowNavigator)
    {
        if (___IsInitialized && !___IsDisposed)
            _active?.AdvanceMenu(___Logger, ___BackgroundGameOrchestrator, ___FlowNavigator);
    }

    private static void ObserveSession(GameSessionOrchestrator __instance, bool ___IsInitialized, bool ___IsDisposed,
        SavegameOptionsManager? ___SavegameOptionsManager, IGameFlowNavigator ___GameFlowNavigator)
    {
        if (___IsInitialized && !___IsDisposed && ___SavegameOptionsManager != null &&
            _active is { } benchmark && ___SavegameOptionsManager.Uid == benchmark._sessionUid)
            benchmark.AdvanceSession(__instance, ___GameFlowNavigator, ___SavegameOptionsManager.Uid);
    }

    private void AdvanceMenu(Core.Logging.ILogger logger, GameSessionOrchestrator backgroundGame, IGameFlowNavigator navigator)
    {
        if (_phase == Phase.Returning)
        {
            _phase = Phase.Menu;
            _menuFrames = 0;
            _timer.Restart();
        }
        if (_phase != Phase.Menu || ++_menuFrames < MenuSettleFrames)
            return;

        if (_index == _savePaths.Count)
        {
            _phase = Phase.Complete;
            _log.LogInfo($"[load benchmark] 完成 {_index} 次采样，已返回主菜单。");
            return;
        }

        string path = _savePaths[_index];
        _sessionUid = Guid.NewGuid().ToString("D");
        _phase = Phase.Loading;
        _log.LogInfo($"[load benchmark {_index + 1}] 开始 {Path.GetFileName(path)}，会话 {_sessionUid}。");
        _timer.Restart();
        try
        {
            SavegameBlobReader reader = new SaveFileAccessor(logger).Read(path, backgroundGame.DataSerializers);
            _ = navigator.LoadSession(new GameStartOptionsContinueExisting(reader, menuMode: false, _sessionUid));
        }
        catch (Exception e)
        {
            Stop(e.GetBaseException().Message);
        }
    }

    private void AdvanceSession(GameSessionOrchestrator session, IGameFlowNavigator navigator, string uid)
    {
        if (_phase == Phase.Loading)
        {
            string seconds = _timer.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture);
            var map = Traverse.Create(session).Field("MapModel").GetValue<MapModel>();
            if (_saveCheck && _index > 0 && (map.IslandCount != _savedIslands || map.BuildingCount != _savedBuildings))
            {
                Stop("重读后的平台或建筑数量与保存前不符。");
                return;
            }
            _log.LogInfo($"[load benchmark {_index + 1}] 首次游戏更新 {seconds} 秒。平台 {map.IslandCount}，建筑 {map.BuildingCount}。");
            _sessionFrames = 0;
            _phase = Phase.Sampling;
            _timer.Restart();
        }
        if (_phase == Phase.Blueprint)
        {
            try
            {
                _removedSave = _blueprint!.Advance(session, uid);
                if (_removedSave != null)
                {
                    _savePaths.Add(_removedSave);
                    ReturnToMenu(navigator);
                }
                else if (_blueprint.PreviewOnlyCompleted)
                {
                    if (_blueprintPaths.TryDequeue(out string? next))
                    {
                        _blueprint = new BlueprintBenchmark(_log, next);
                        _sessionFrames = 0;
                        _phase = Phase.Sampling;
                        _timer.Restart();
                    }
                    else
                    {
                        _phase = Phase.Complete;
                        _log.LogInfo("[load benchmark] 近景预览采样完成。");
                    }
                }
            }
            catch (Exception e)
            {
                Stop(e.GetBaseException().Message);
            }
            return;
        }

        if (_phase == Phase.Saving)
        {
            CheckSavedFiles(session, navigator, uid);
            return;
        }

        if (_phase != Phase.Sampling)
            return;
        if (_runtime != null)
        {
            try
            {
                if (_runtime.Advance(session))
                {
                    if (_stayInLastSession)
                        _phase = Phase.Complete;
                    else
                        ReturnToMenu(navigator);
                }
            }
            catch (Exception error)
            {
                Stop(error.GetBaseException().Message);
            }
            return;
        }
        if (++_sessionFrames < SessionFrames)
            return;

        string? libraryEntry = _index == 0 ? Environment.GetCommandLineArgs()
            .FirstOrDefault(arg => arg.StartsWith(LibraryArgument, StringComparison.Ordinal)) : null;
        if (libraryEntry != null)
        {
            try
            {
                OnDemandBlueprintLibrary.CheckInGame(libraryEntry.Substring(LibraryArgument.Length));
            }
            catch (Exception e)
            {
                Stop(e.GetBaseException().Message);
                return;
            }
        }

        if (_saveCheck && _index == 0)
        {
            var map = Traverse.Create(session).Field("MapModel").GetValue<MapModel>();
            _savedIslands = map.IslandCount;
            _savedBuildings = map.BuildingCount;
            _timer.Restart();
            if (!session.TrySaveCurrentAsync())
            {
                Stop("手动保存失败。");
                return;
            }
            _log.LogInfo($"[save benchmark] 手动保存提交 {_timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
            TimingProbe.ReportTick("手动保存");
            _phase = Phase.Saving;
        }
        else if (_saveCheck && _index == _savePaths.Count - 1)
        {
            _phase = Phase.Complete;
            _timer.Restart();
            if (!session.TrySaveCurrentAsync())
            {
                Stop("退出前保存提交失败。");
                return;
            }
            TimingProbe.ReportTick("退出前保存");
            _log.LogInfo($"[save benchmark] 两个存档均已重读，退出前保存提交 {_timer.Elapsed.TotalMilliseconds:F2} 毫秒，会话 {uid}。");
            var menu = UnityEngine.Object.FindFirstObjectByType<HUDPauseMenu>(UnityEngine.FindObjectsInactive.Include);
            if (menu != null)
                AccessTools.MethodDelegate<Action<HUDPauseMenu>>(AccessTools.DeclaredMethod(typeof(HUDPauseMenu), "StartReturnToDesktop"))(menu);
            else
                Stop("找不到退出游戏的暂停菜单。");
        }
        else if (_blueprint != null && _index == 0)
        {
            _phase = Phase.Blueprint;
            _timer.Restart();
        }
        else if ((_removedSave != null || _stayInLastSession) && _index == _savePaths.Count - 1)
        {
            _phase = Phase.Complete;
            _log.LogInfo(_removedSave != null
                ? "[load benchmark] 已重读撤销后的存档，当前停留在游戏内。"
                : "[load benchmark] 采样完成，当前停留在最后一个存档。");
        }
        else
        {
            ReturnToMenu(navigator);
        }
    }

    private void CheckSavedFiles(GameSessionOrchestrator session, IGameFlowNavigator navigator, string uid)
    {
        try
        {
            var savegames = Traverse.Create(session).Field("SavegamesManager").GetValue<SavegameManager>();
            string? manualSave = savegames.FindMostRecentSavegameEntryByUid(uid)?.FullPath;
            if (manualSave == null)
                return;

            _log.LogInfo($"[save benchmark] 手动保存落盘 {_timer.Elapsed.TotalMilliseconds:F2} 毫秒，{new FileInfo(manualSave).Length} 字节。{manualSave}");
            _timer.Restart();
            if (!session.TrySaveCurrentSync())
                throw new IOException("同步保存失败。");
            string? syncSave = savegames.FindMostRecentSavegameEntryByUid(uid)?.FullPath;
            if (syncSave == null || syncSave == manualSave)
                throw new IOException("未找到同步保存所写的快照。");
            _log.LogInfo($"[save benchmark] 同步保存完成 {_timer.Elapsed.TotalMilliseconds:F2} 毫秒，{new FileInfo(syncSave).Length} 字节。{syncSave}");
            TimingProbe.ReportTick("同步保存");
            _savePaths.Add(manualSave);
            _savePaths.Add(syncSave);
            ReturnToMenu(navigator);
        }
        catch (Exception error)
        {
            Stop(error.GetBaseException().Message);
        }
    }

    private void ReturnToMenu(IGameFlowNavigator navigator)
    {
        _index++;
        _sessionUid = null;
        _phase = Phase.Returning;
        _timer.Restart();
        _ = navigator.LoadMainMenu();
    }

    internal void CheckDeadline()
    {
        if (_phase == Phase.Blueprint)
        {
            if (_blueprint!.IsOverdue)
                Stop($"第 {_index + 1} 次采样的蓝图操作超时。");
        }
        else if (_phase != Phase.Complete && _timer.Elapsed.TotalSeconds >= TransitionTimeoutSeconds)
        {
            Stop($"第 {_index + 1} 次采样在 {_phase} 阶段超时。");
        }
    }

    private void Stop(string message)
    {
        _phase = Phase.Complete;
        _blueprint?.Stop();
        _runtime?.Stop();
        _log.LogError($"[load benchmark] {message}");
    }

    public void Dispose()
    {
        _runtime?.Stop();
        _active = null;
    }
}
