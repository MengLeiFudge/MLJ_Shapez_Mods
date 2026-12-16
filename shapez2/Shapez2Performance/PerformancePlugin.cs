using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using UnityEngine;

namespace Shapez2Performance;

internal sealed class PerformanceRuntime : IDisposable
{
    private const string PluginId = "mlj.shapez2.performance";
    private const string Session = "GameSessionOrchestrator, Game.Orchestration";
    private const string Placement = "EntityPlacementRunner, Game.Interaction";
    private const string Graph = "Game.Core.Map.Simulation.Clustering.SimulationGraph, Game.Core.Map.Simulation";
    private const string Cluster = "Game.Core.Map.Simulation.Clustering.SimulationCluster, Game.Core.Map.Simulation";
    private const string BlueprintNamespace = "Game.Interaction.EntitiesPlacement.BlueprintPlacement.";
    private const BindingFlags DeclaredMethods = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly (Stage Stage, string Type, string Method, int Parameters)[] Targets =
    {
        (Stage.ReadFile, "SaveFileAccessor, SPZGameAssembly", "Read", 2),
        (Stage.InflateZip, "SaveFileAccessor, SPZGameAssembly", "ReadBlobsFromZipStream", 2),
        (Stage.SaveCurrent, Session, "TrySaveCurrent", 1),
        (Stage.SerializeSave, "SavegameSerializer, SPZGameAssembly", "SerializeSavegame", 5),
        (Stage.SerializeMap, "MapSerializer, SPZGameAssembly", "Serialize", 2),
        (Stage.SaveSimulationUpdate, "Simulator, Game.Core.Map.Simulation", "SynchronousUpdate", 3),
        (Stage.WriteSaveArchive, "SaveFileAccessor, SPZGameAssembly", "WriteToStream", 2),
        (Stage.InitWorld, Session, "Init_3_SavegameAndMode", 3),
        (Stage.RestoreSave, Session, "Init_3_1_ExistingSavegame", 3),
        (Stage.LoadGameMode, "SavegameSerializationUtils, SPZGameAssembly", "Load", 14),
        (Stage.RestoreResources, "GameResourcesMap, SPZGameAssembly", "Deserialize", 1),
        (Stage.RestoreMap, "MapSerializer, SPZGameAssembly", "Deserialize", 1),
        (Stage.RestorePlatform, "IslandLayoutSerializer, SPZGameAssembly", "Deserialize", 2),
        (Stage.RestorePlatformBuildings, "IslandLayoutSerializer, SPZGameAssembly", "DeserializeBuildings", 3),
        (Stage.RestoreTrainsAndCargo, "MapSimulationSerializer, SPZGameAssembly", "Deserialize", 1),
        (Stage.FinishSimulatorBatch, "Simulator, Game.Core.Map.Simulation", "FinalizeBunchEditMode", 0),
        (Stage.FinishGraphBatch, Graph, "FinalizeBunchEditMode", 0),
        (Stage.PrepareNeighborClusters, Graph, "PrepareClustersConnectableToNewNodeForModification", 1),
        (Stage.ReindexCluster, Cluster, "IndexUpdateOrderAndSetCluster", 1),
        (Stage.FindConnectableNodes, Graph, "FindConnectableNodes", 2),
        (Stage.RecomputeClusterOrder, Cluster, "RecomputeUpdateOrder", 1),
        (Stage.RecomputeClusterChunks, Cluster, "RecomputeChunks", 0),
        (Stage.InitHud, Session, "Init_8_HUD", 0),
        (Stage.RefreshBlueprintLibrary, "BlueprintLibrary, SPZGameAssembly", "Refresh", 0),
        (Stage.ImportLibraryBlueprint, "Game.Core.Blueprint.Importer.BlueprintImporter, Game.Core.Blueprint.Importer", "TryImport", 4),
        (Stage.ParseBlueprintContent, "Game.Core.Blueprint.Importer.Deserialization.BlueprintDeserializer, Game.Core.Blueprint.Importer", "TryDeserialize", 3),
        (Stage.ResolveBlueprintDefinitions, "Game.Core.Blueprint.Importer.Writing.BlueprintWriter, Game.Core.Blueprint.Importer", "Write", 2),
        (Stage.Tick, Session, "Tick", 1),
        (Stage.FinishLogic, Session, "FinalizeLogicUpdate", 0),
        (Stage.QuitCallback, "Game.Orchestration.EngineShutdownCallback+ShutdownCallbackListenerBehavior, Game.Orchestration", "OnApplicationQuit", 0),
        (Stage.PrepareForShutdown, Session, "PrepareForShutdown", 0),
        (Stage.DisposeSession, Session, "Dispose", 0),
        (Stage.DisposeGraph, Graph, "Dispose", 0),
        (Stage.DisposeMap, "Map, Game.Core.Map", "Dispose", 0),
        (Stage.DisposeDraw, "DrawManager, SPZGameAssembly", "Dispose", 0),
        (Stage.DisposeExpiringResources, "ExpiringResourceManager, SPZGameAssembly", "Dispose", 0),
        (Stage.AnalyticsQuit, AnalyticsExitWait.CallbackType, "OnApplicationQuit", 0),
        (Stage.SetupPredictions, Session, "SetupPredictions", 3),
        (Stage.StartPredictionUpdate, Session, "StartPredictionUpdate", 2),
        (Stage.ApplyPredictionChanges, "Game.Interaction.EntitiesPlacement.LazyEventMapLayout, Game.Interaction", "ExecuteLazily", 1),
        (Stage.TickHud, "HUD, SPZGameAssembly", "OnGameUpdate", 2),
        (Stage.DrawMap, "DrawManager, SPZGameAssembly", "DrawMap", 0),
        (Stage.UpdatePlacement, Placement, "Update", 2),
        (Stage.ProcessBuildingBlueprint, "BuildingBlueprintProcessor, Game.Interaction", "Process", 5),
        (Stage.ProcessIslandBlueprint, BlueprintNamespace + "IslandBlueprintProcessor, Game.Interaction", "Process", 5),
        (Stage.ReadBlueprintCache, BlueprintNamespace + "BlueprintCachedDataProcessor, Game.Interaction", "Process", 5),
        (Stage.StagePreview, Placement, "ModifyLayoutWithPlacementData", 1),
        (Stage.RebuildPreviewDrawData, "EntityPlacementDrawer, Game.Interaction", "UpdatePlacementDataForAllDrawers", 2),
        (Stage.DrawPreview, "EntityPlacementDrawer, Game.Interaction", "Draw", 2),
        (Stage.QueuePlacement, Placement, "ExecutePlacementAction", 0),
        (Stage.ExecuteActions, "PlayerActionManager, SPZGameAssembly", "ExecuteScheduledActions", 0),
        (Stage.ModifyPlatforms, "ActionModifyIsland, SPZGameAssembly", "ExecuteInternal", 2),
        (Stage.PlacePlatforms, "ActionModifyIsland, SPZGameAssembly", "ExecutePlace", 2),
        (Stage.DeletePlatforms, "ActionModifyIsland, SPZGameAssembly", "ExecuteDelete", 2),
        (Stage.ModifyBuildings, "ActionModifyBuildings, SPZGameAssembly", "ExecuteInternal", 2),
        (Stage.RemoveMapIsland, "Map, Game.Core.Map", "DeleteIsland", 1),
        (Stage.RemoveMapBuilding, "Map, Game.Core.Map", "DeleteBuilding", 1),
        (Stage.RemoveLayoutBuilding, "MapLayout, Game.Core.Map", "RemoveBuilding", 1),
        (Stage.NotifyRemovedBuilding, "MapModel, Game.Core.Map.Model", "OnBeforeBuildingInstanceRemoved", 2),
        (Stage.UnregisterBuildingSimulation, "Simulator, Game.Core.Map.Simulation", "UnregisterBuilding", 2),
        (Stage.RemoveSimulationNode, Graph, "ExecuteRemove", 1),
        (Stage.SyncEntityState, "SimulationStateContainer, Game.Core.Map.Simulation", "Sync", 1),
        (Stage.AddMapBuilding, "Map, Game.Core.Map", "CreateBuilding", 4),
        (Stage.ValidateBuildingAction, "ActionModifyBuildings, SPZGameAssembly", "IsPossible", 1),
        (Stage.RestoreBuildingActionState, "ActionModifyBuildings, SPZGameAssembly", "ApplySerializedState", 2),
        (Stage.RegisterSignalBuilding, "SignalNetworkSystem, Game.Content", "BuildingWasAdded", 2),
        (Stage.UnregisterSignalBuilding, "SignalNetworkSystem, Game.Content", "BuildingWillBeRemoved", 2),
        (Stage.CommitSimulationEdits, "Simulator, Game.Core.Map.Simulation", "FinishBunchEdit", 0),
        (Stage.NotifyMapDrawer, "MapDrawer, SPZGameAssembly", "UnregisterBuilding", 1),
        (Stage.NotifyBuildingConflicts, "HUDBuildingConflictIndicatorsVisualization, SPZGameAssembly", "OnBuildingRemoved", 1),
        (Stage.UnregisterNotches, "Game.Core.Rendering.Islands.Notches.IslandNotchesDrawer, SPZGameAssembly", "UnregisterBuilding", 1),
        (Stage.UnregisterStaticBuildings, "Game.Core.Rendering.Islands.Chunks.IslandStaticBuildingsDrawer, SPZGameAssembly", "UnregisterBuilding", 1),
        (Stage.UnregisterBuildingAnimations, "Game.Core.Rendering.Buildings.BuildingSimpleAnimationDrawer, SPZGameAssembly", "UnregisterBuilding", 1),
        (Stage.TerminateBuildingOffer, "Simulator, Game.Core.Map.Simulation", "TerminateBuildingOffer", 3),
        (Stage.ConcealBuilding, "Simulator, Game.Core.Map.Simulation", "ConcealBuilding", 2),
        (Stage.UnregisterSimulationRendering, "SimulationsDrawer, SPZGameAssembly", "RemoveSimulation", 1),
        (Stage.UnregisterPredictionRendering, "PredictionsDrawer, SPZGameAssembly", "RemoveSimulation", 1),
    };

    private const string OriginalExitUnpatchArgument = "--mlj-perf-original-exit-unpatch";

    private readonly PerformanceLog Logger;
    private Harmony? _harmony;
    private LoadBenchmark? _benchmark;
    private bool _keepExitUnpatch;
    private bool _quitting;

    internal PerformanceRuntime(PerformanceLog log) => Logger = log;

    internal void Start()
    {
        if (AppDomain.CurrentDomain.GetData(PluginId) != null)
        {
            Logger.LogWarning("Shapez 2 Performance 已由另一个入口加载。");
            return;
        }

        _harmony = new Harmony(PluginId);
        AppDomain.CurrentDomain.SetData(PluginId, this);
        TimingProbe.Log = Logger;
        Logger.LogInfo($"Shapez 2 {Application.version}.");
        string[] args = Environment.GetCommandLineArgs();
        bool profile = !args.Contains("--mlj-perf-no-profile", StringComparer.Ordinal) &&
            args.Any(arg => arg is "--mlj-perf-profile" or "--mlj-perf-edit-details" ||
                arg.StartsWith(LoadBenchmark.SaveArgument, StringComparison.Ordinal));
        ExitTiming.Enabled = args.Contains(ExitTiming.Argument, StringComparer.Ordinal);
        _keepExitUnpatch = args.Contains(OriginalExitUnpatchArgument, StringComparer.Ordinal);
        if (profile || ExitTiming.Enabled)
            InstallTimingProbes(_harmony, args, exitOnly: !profile);

        InstallOptimizations(args, profile);
        InstallBugFixes(args);
        Application.quitting += OnQuitting;
        _benchmark = LoadBenchmark.TryStart(_harmony, Logger);
    }

    private void InstallOptimizations(string[] args, bool profile)
    {
        if (args.Contains(LargeBlueprintPreview.Argument, StringComparer.Ordinal))
            InstallPatch(LargeBlueprintPreview.Install, "大蓝图轻量预览");
        if (!args.Contains(ClearTraversalSet.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ClearTraversalSet.Install, "模拟图遍历优化");
        if (!args.Contains(OnDemandBlueprintLibrary.DisableArgument, StringComparer.Ordinal))
            InstallPatch(batch => OnDemandBlueprintLibrary.Install(batch, Logger), "蓝图库按需读取");
        else if (args.Contains(ParallelBlueprintParsing.Argument, StringComparer.Ordinal))
            InstallPatch(batch => ParallelBlueprintParsing.Install(batch, Logger), "蓝图库并行解析");
        InstallPatch(BuildingRemovalTargets.Install, "批量拆除共享建筑预扫描");
        if (!args.Contains(BlueprintRemoval.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BlueprintRemoval.Install, "蓝图拆除优化");
        if (!args.Contains(BlueprintRemoval.DisableArgument, StringComparer.Ordinal) &&
            !args.Contains(FreeConnectorRegistration.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FreeConnectorRegistration.Install, "批量拆除空闲端口登记");
        if (!args.Contains(ConveyorPathRemoval.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ConveyorPathRemoval.Install, "整条传送带批量拆除");
        if (!args.Contains(ConveyorPathPlacement.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ConveyorPathPlacement.Install, "传送带路径批量建造");
        if (!args.Contains(RenderRemovalIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(RenderRemovalIndex.Install, "模拟和动画渲染批量注销索引");
        if (!args.Contains(MapBuildingModels.DisableArgument, StringComparer.Ordinal))
            InstallPatch(MapBuildingModels.Install, "地图建筑模型快速包装");
        if (!args.Contains(PlatformRenderInvalidation.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlatformRenderInvalidation.Install, "批量编辑渲染缓存优化");
        if (!args.Contains(SaveCompression.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SaveCompression.Install, "存档快速压缩");
        if (!args.Contains(SaveDecompression.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SaveDecompression.Install, "存档快速并行解压");
        if (!args.Contains(SaveSerialization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SaveSerialization.Install, "存档状态数据块写入");
        if (!args.Contains(AnalyticsExitWait.OriginalArgument, StringComparer.Ordinal))
            InstallPatch(AnalyticsExitWait.Install, "等待 GameAnalytics 完成退出收尾");
        bool skipExitCollect = !args.Contains(SessionExitCollection.OriginalArgument, StringComparer.Ordinal);
        if (skipExitCollect || profile || ExitTiming.Enabled)
            InstallPatch(patcher => SessionExitCollection.Install(patcher, skipExitCollect),
                skipExitCollect ? "退出进程时省略会话强制回收" : "会话强制回收计时");
        if (!args.Contains(WorldLoadBatches.DisableArgument, StringComparer.Ordinal))
            InstallPatch(WorldLoadBatches.Install, "读档和预测模拟合批");
        if (!args.Contains(PredictionBuildingReveal.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PredictionBuildingReveal.Install, "预测布局按锚点区块揭示建筑");
        if (!args.Contains(WorldBuildingCapacity.DisableArgument, StringComparer.Ordinal))
            InstallPatch(WorldBuildingCapacity.Install, "读档建筑索引预扩容");
        if (!args.Contains(MapDrawerInitialization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(MapDrawerInitialization.Install, "大型地图初始渲染注册");
        if (!args.Contains(PredictionsDrawerInitialization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PredictionsDrawerInitialization.Install, "模拟和预测绘制器单区块实体初始注册");
        if (!args.Contains(ChunkHashSetPoolCapacity.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ChunkHashSetPoolCapacity.Install, "区块坐标集合池大数组回收");
        if (!args.Contains(PredictionLayoutCopy.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PredictionLayoutCopy.Install, "预测地图初始复制");
        if (!args.Contains(WorldLoadBatches.RestoreModelDisableArgument, StringComparer.Ordinal))
            InstallPatch(WorldLoadBatches.InstallRestorePlacement, "存档建筑恢复");
        if (!args.Contains(DirectBuildingStateRead.DisableArgument, StringComparer.Ordinal))
            InstallPatch(DirectBuildingStateRead.Install, "建筑状态数据块直接恢复");
        if (!args.Contains(PlatformFootprintPreview.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlatformFootprintPreview.Install, "平台占地预览");
        if (!args.Contains(BuildingBlueprintPreview.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingBlueprintPreview.Install, "大型纯建筑蓝图移动预览");
        if (!args.Contains(ClipboardBlueprintLoad.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ClipboardBlueprintLoad.Install, "剪贴板蓝图后台解析");
        InstallPatch(batch => BlueprintAutoCopy.Install(batch, Logger), "蓝图自动复制优化");
        if (!args.Contains(SignalBuildingChanges.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalBuildingChanges.Install, "信号网络建筑过滤");
        if (!args.Contains(SignalTickLoop.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalTickLoop.Install, "信号网络空循环清理");
        if (!args.Contains(MergerPredictions.DisableArgument, StringComparer.Ordinal))
            InstallPatch(MergerPredictions.Install, "合流器预测减少临时列表");
        if (!args.Contains(NetworkBuildingObservers.DisableArgument, StringComparer.Ordinal))
            InstallPatch(NetworkBuildingObservers.Install, "信号与管网建筑通知预筛选");
        if (!args.Contains(SignalNetworkRemoval.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalNetworkRemoval.Install, "整网信号线路拆除");
        if (!args.Contains(SignalNetworkPlacement.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalNetworkPlacement.Install, "新信号线路合并");
        if (!args.Contains(SignalConnectorIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalConnectorIndex.Install, "大型信号网端口索引");
        if (!args.Contains(SignalNetworkTiles.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalNetworkTiles.Install, "信号线路占地索引");
        if (!args.Contains(FluidNetworkBatchEdits.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidNetworkBatchEdits.Install, "管网批量放置和拆除");
        if (!args.Contains(FluidConnectorIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidConnectorIndex.Install, "大型管网端口索引");
        if (!args.Contains(NetworkOccupancy.DisableArgument, StringComparer.Ordinal))
            InstallPatch(NetworkOccupancy.Install, "管网和传送带占地索引");
        if (!args.Contains(CullingIslandIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(CullingIslandIndex.Install, "平台裁剪索引");
        if (!args.Contains(MapCullCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(MapCullCache.Install, "静止镜头地图裁剪复用");
        if (!args.Contains(SuperChunkDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SuperChunkDrawCache.Install, "超区块与资源绘制缓存");
        if (!args.Contains(InstancedMeshRendering.DisableArgument, StringComparer.Ordinal))
            InstallPatch(InstancedMeshRendering.Install, "实例化网格原生属性块复用");
        if (!args.Contains(InstancedMeshTransforms.DisableArgument, StringComparer.Ordinal))
            InstallPatch(InstancedMeshTransforms.Install, "实例矩阵快速求逆与静态属性复用");
        if (!args.Contains(SignalNetworkDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SignalNetworkDrawCache.Install, "信号网分区绘制与矩阵缓存");
        if (!args.Contains(IslandPlayingfieldDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(IslandPlayingfieldDrawCache.Install, "平台地面绘制与世界包围盒缓存");
        if (!args.Contains(BuildingConflictFrameBudget.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingConflictFrameBudget.Install, "建筑冲突指示逐帧刷新");
        if (!args.Contains(StaticBuildingDrawBatching.DisableArgument, StringComparer.Ordinal))
            InstallPatch(StaticBuildingDrawBatching.Install, "近景静态建筑按网格分组绘制");
        if (!args.Contains(ConveyorDrawOptimization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ConveyorDrawOptimization.Install, "传送带物品快速绘制");
        if (!args.Contains(SpacePathDrawOptimization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SpacePathDrawOptimization.Install, "太空路径物品绘制缓存");
        if (!args.Contains(BuildingAnimationDrawOptimization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingAnimationDrawOptimization.Install, "建筑简单动画矩阵预计算");
        if (!args.Contains(TrainWagonIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainWagonIndex.Install, "列车车厢索引查找优化");
        if (!args.Contains(TrainProducerDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainProducerDrawCache.Install, "列车与车厢生产平台绘制缓存");
        if (!args.Contains(TrainLookaheadAdvance.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainLookaheadAdvance.Install, "列车前瞻批量前移虚拟车厢");
        if (!args.Contains(EmptyBeltPathUpdate.DisableArgument, StringComparer.Ordinal))
            InstallPatch(EmptyBeltPathUpdate.Install, "普通传送带空带更新");
        if (!args.Contains(TrainIslandEditIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainIslandEditIndex.Install, "平台编辑列车区块索引");
        if (!args.Contains(CargoExchangerDrawIndex.DisableArgument, StringComparer.Ordinal))
            InstallPatch(CargoExchangerDrawIndex.Install, "列车装卸站绘制空间索引");
        if (!args.Contains(IslandNotchDrawRange.DisableArgument, StringComparer.Ordinal))
            InstallPatch(IslandNotchDrawRange.Install, "平台卡口绘制提前距离裁剪");
        if (!args.Contains(IslandShadowDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(IslandShadowDrawCache.Install, "平台阴影绘制缓存");
        if (!args.Contains(IslandFrameDrawCache.DisableArgument, StringComparer.Ordinal))
            InstallPatch(IslandFrameDrawCache.Install, "平台边框绘制缓存");
        if (!args.Contains(FrustumBounds.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FrustumBounds.Install, "完整视锥检测");
        if (!args.Contains(AsteroidMapPreview.DisableArgument, StringComparer.Ordinal))
            InstallPatch(AsteroidMapPreview.Install, "小行星地图预览");
        if (!args.Contains(AsteroidGeneration.DisableArgument, StringComparer.Ordinal))
            InstallPatch(AsteroidGeneration.Install, "小行星矿簇生成");
        if (!args.Contains(AsteroidRendering.DisableArgument, StringComparer.Ordinal))
            InstallPatch(AsteroidRendering.Install, "小行星网格和渲染");
        if (!args.Contains(WaypointDrawOrder.DisableArgument, StringComparer.Ordinal))
            InstallPatch(WaypointDrawOrder.Install, "路标按距离排序复用缓冲");
        if (!args.Contains(SavegameListRendering.DisableArgument, StringComparer.Ordinal) && PluginConfig.Load(Logger).OptimizeSavegameList)
            InstallPatch(SavegameListRendering.Install, "存档列表视口外绘制裁剪");
        if (!args.Contains(BuildingSelectionRendering.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingSelectionRendering.Install, "大型建筑选区与蓝图绘制");
        if (!args.Contains(BuildingSelectionArea.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingSelectionArea.Install, "大范围建筑框选");
        if (!args.Contains(IslandBuildingRemoval.DisableArgument, StringComparer.Ordinal))
            InstallPatch(IslandBuildingRemoval.Install, "整平台拆除的区块建筑索引");
        if (!args.Contains(BuildingEditOverhead.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingEditOverhead.Install, "建筑动画队列和放置条件");
        if (!args.Contains(PlatformActionOverhead.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlatformActionOverhead.Install, "平台放置与拆除的撤销数据");
        if (!args.Contains(BuildingCountNotifications.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BuildingCountNotifications.Install, "批量建筑计数通知");
        if (!args.Contains(FluidTickAllocation.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidTickAllocation.Install, "管网模拟排序与分配优化");
        if (!args.Contains(ShapeOperationCacheLock.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ShapeOperationCacheLock.Install, "图形操作无锁读取缓存");
        if (!args.Contains(LazyPredictionBatches.DisableArgument, StringComparer.Ordinal))
            InstallPatch(LazyPredictionBatches.Install, "预测延迟更新合批");
        if (!args.Contains(TrainExchangeOptimization.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainExchangeOptimization.Install, "列车停站装卸优化");
        if (!args.Contains(ClusterUpdateSnapshots.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ClusterUpdateSnapshots.Install, "模拟区块快照");
        if (!args.Contains(ClusterUpdateSnapshots.DisableArgument, StringComparer.Ordinal) &&
            !args.Contains(SimulationGraphFastDispatch.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SimulationGraphFastDispatch.Install, "模拟图无锁批量分发与簇更新加速");
        if (!args.Contains(MegaClusterParallel.DisableArgument, StringComparer.Ordinal))
            InstallPatch(patcher => MegaClusterParallel.Install(patcher, Logger,
                args.Contains(MegaClusterParallel.OriginalPlanArgument, StringComparer.Ordinal),
                !args.Contains(MegaClusterParallel.OriginalNodeLoopArgument, StringComparer.Ordinal),
                !args.Contains(MegaClusterParallel.OriginalMainStagesArgument, StringComparer.Ordinal)), "大型世界模拟簇并行");
        if (!args.Contains(SaveArchiveBuffers.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SaveArchiveBuffers.Install, "存档分段缓冲");
        if (!args.Contains(BlueprintCodec.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BlueprintCodec.Install, "蓝图流式读取和快速导出");
        if (!args.Contains(BlueprintBuildingChecks.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BlueprintBuildingChecks.Install, "蓝图建筑占地检查缓存");
        if (!args.Contains(PlatformClusterSplit.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlatformClusterSplit.Install, "模拟图连通分量拆分");
        if (!args.Contains(PlatformBuildingBatches.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlatformBuildingBatches.Install, "平台建筑合批");
    }

    private void InstallBugFixes(string[] args)
    {
        if (!args.Contains(PendingSaveOnExit.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PendingSaveOnExit.Install, "退出时等待已提交的保存");
        if (!args.Contains(ModMenuEntryIcon.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ModMenuEntryIcon.Install, "模组列表异步图标与占位动画");
        if (!args.Contains(AsyncAutosaveCompletion.DisableArgument, StringComparer.Ordinal))
            InstallPatch(AsyncAutosaveCompletion.Install, "异步保存完成通知与备份清理");
        if (!args.Contains(ShapeItemMeshGarbageCollection.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ShapeItemMeshGarbageCollection.Install, "图形物品网格回收列表归还");
        if (!args.Contains(NotchConnectionRemoval.DisableArgument, StringComparer.Ordinal))
            InstallPatch(NotchConnectionRemoval.Install, "平台卡口反向连接清理");
        if (!args.Contains(RejectedTrainRestore.DisableArgument, StringComparer.Ordinal))
            InstallPatch(RejectedTrainRestore.Install, "列车恢复被拒绝时释放车厢");
        if (WindowsAccessibilityOnExit.IsApplicable && !args.Contains(WindowsAccessibilityOnExit.OriginalArgument, StringComparer.Ordinal))
            InstallPatch(WindowsAccessibilityOnExit.Install, "Windows 辅助功能退出修复");
        if (!args.Contains(TrainBlueprintConfiguration.DisableArgument, StringComparer.Ordinal))
            InstallPatch(TrainBlueprintConfiguration.Install, "蓝图车站默认配置修复");
        if (!args.Contains(FastBeltCargo.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FastBeltCargo.Install, "太空传送带堵塞时保留货物");
        if (!args.Contains(FluidPortTiming.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidPortTiming.Install, "流体跳板发射计时");
        if (!args.Contains(FluidPortRendering.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidPortRendering.Install, "流体跳板远景绘制");
        if (!args.Contains(SpaceFluidPortBufferSave.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SpaceFluidPortBufferSave.Install, "太空管道流体发射器缓冲存档");
        if (!args.Contains(MeshPreviewResources.DisableArgument, StringComparer.Ordinal))
            InstallPatch(MeshPreviewResources.Install, "图形图标命令缓冲释放");
        if (!args.Contains(ControlledSignalInputSave.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ControlledSignalInputSave.Install, "受控全局信号发射器控制端存档");
        if (!args.Contains(FluidPortDiscardClear.DisableArgument, StringComparer.Ordinal))
            InstallPatch(FluidPortDiscardClear.Install, "流体排废口清空在途液包");
        if (!args.Contains(ExtractorOutputBuffer.DisableArgument, StringComparer.Ordinal))
            InstallPatch(ExtractorOutputBuffer.Install, "采矿机堵塞时暂存产出");
        if (!args.Contains(PlacementRotation.DisableArgument, StringComparer.Ordinal))
            InstallPatch(PlacementRotation.Install, "蓝图切换与吸管放置朝向");
        if (!args.Contains(BeltPortPacing.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BeltPortPacing.Install, "传送带跳板出口交付节拍");
        if (!args.Contains(RandomSeedRange.DisableArgument, StringComparer.Ordinal))
            InstallPatch(RandomSeedRange.Install, "地图随机种子范围和输入回退");
        if (!args.Contains(SpaceBeltTurnAnimation.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SpaceBeltTurnAnimation.Install, "太空传送带弯道动画同步");
        if (!args.Contains(BlueprintReplaceVersion.DisableArgument, StringComparer.Ordinal))
            InstallPatch(BlueprintReplaceVersion.Install, "蓝图库替换的导入版本");
        if (!args.Contains(BlueprintToolbarIdentity.DisableArgument))
            InstallPatch(BlueprintToolbarIdentity.Install, "蓝图快捷栏条目身份");
        if (!args.Contains(BlueprintNameInput.DisableArgument))
            InstallPatch(BlueprintNameInput.Install, "蓝图命名时暂停建造快捷键");
        if (!args.Contains(BlueprintWireConnections.DisableArgument))
            InstallPatch(BlueprintWireConnections.Install, "建筑蓝图电线自动接线");
        if (!args.Contains(FastBeltMaxStepTraversal.DisableArgument))
            InstallPatch(FastBeltMaxStepTraversal.Install, "太空带空车道迭代查询");
        if (!args.Contains(BlueprintCurrencyFormatting.DisableArgument))
            InstallPatch(BlueprintCurrencyFormatting.Install, "蓝图积分 64 位显示");
        if (!args.Contains(SpaceBeltReceiverFifo.DisableArgument))
            InstallPatch(SpaceBeltReceiverFifo.Install, "太空带接收口缓冲读档顺序");
        if (!args.Contains(MainMenuSpacePathIndicators.DisableArgument))
            InstallPatch(MainMenuSpacePathIndicators.Install, "主菜单太空路径图标");
        if (!args.Contains(StackerVanishLayers.DisableArgument))
            InstallPatch(StackerVanishLayers.Install, "堆叠淡出楼层裁剪");
        if (!args.Contains(BlueprintLibraryRenameOrder.DisableArgument))
            InstallPatch(BlueprintLibraryRenameOrder.Install, "蓝图库重命名排序");
        if (!args.Contains(ClearIslandContentsTooltip.DisableArgument))
            InstallPatch(ClearIslandContentsTooltip.Install, "平台选区清空范围提示");
        if (!args.Contains(SpacePipePlatformCountLabel.DisableArgument))
            InstallPatch(SpacePipePlatformCountLabel.Install, "星际管道所需平台数的简体中文提示");
        if (!args.Contains(DisplayVSyncFpsLimit.DisableArgument))
            InstallPatch(DisplayVSyncFpsLimit.Install, "垂直同步与帧率限制联动及简体中文提示");
        if (!args.Contains(DisplayInputLatency.DisableArgument))
            InstallPatch(DisplayInputLatency.Install, "启动时关闭降低输入延迟");
        if (!args.Contains(SimulationClusterIntegrate.DisableArgument, StringComparer.Ordinal))
            InstallPatch(SimulationClusterIntegrate.Install, "模拟簇增量插入邻居索引修复");
    }

    private void InstallTimingProbes(Harmony harmony, string[] args, bool exitOnly)
    {
        bool editDetails = args.Contains("--mlj-perf-edit-details", StringComparer.Ordinal);
        var assemblies = new HashSet<Assembly>();
        foreach (var target in Targets)
        {
            if (exitOnly && target.Stage is < Stage.QuitCallback or > Stage.AnalyticsQuit)
                continue;
            string label = $"{target.Type}.{target.Method}/{target.Parameters}";
            if (target.Stage >= Stage.RemoveMapIsland && !editDetails)
                continue;
            try
            {
                MethodInfo[]? matches = Type.GetType(target.Type, throwOnError: false)?.GetMethods(DeclaredMethods)
                    .Where(method => method.Name == target.Method && !method.IsGenericMethod &&
                        method.GetParameters().Length == target.Parameters)
                    .ToArray();
                if (matches is not { Length: 1 })
                {
                    Logger.LogWarning($"跳过 {target.Stage}。未找到唯一方法 {label}。");
                    continue;
                }

                MethodInfo original = matches[0];
                string prefix = target.Stage == Stage.Tick ? nameof(TimingProbe.StartTick) : nameof(TimingProbe.Start);
                harmony.Patch(original, prefix: new HarmonyMethod(typeof(TimingProbe), prefix),
                    finalizer: new HarmonyMethod(typeof(TimingProbe), nameof(TimingProbe.Finish)));
                TimingProbe.Stages.Add(original, target.Stage);
                assemblies.Add(original.Module.Assembly);
                Logger.LogInfo($"{target.Stage} 已接入 {original.DeclaringType?.FullName}.{original}");
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"接入 {target.Stage} 失败。{label}。{exception.Message}");
            }
        }

        foreach (Assembly assembly in assemblies)
            Logger.LogInfo($"{assembly.GetName()} MVID={assembly.ManifestModule.ModuleVersionId}");
    }

    private void InstallPatch(Action<PatchBatch> install, string name)
    {
        if (_harmony == null)
            return;
        try
        {
            PatchBatch.Install(_harmony, install);
            Logger.LogInfo($"[performance] 已启用{name}。");
        }
        catch (Exception e)
        {
            Logger.LogError($"[performance] {name}未能启用。{e}");
        }
    }

    internal void Update()
    {
        if (_harmony == null)
            return;

        _benchmark?.CheckDeadline();
        BlueprintAutoCopy.Update();
        BlueprintSelectionLoad.Update();
        ClipboardBlueprintLoad.Update();
        AsyncAutosaveCompletion.Update();
    }

    private void OnQuitting()
    {
        _quitting = true;
        ExitTiming.Mark("Application.quitting");
    }

    internal static bool HasExternalPatches(MethodBase method)
    {
        // HarmonyX 的补丁数组直接保留 owner，绘制时无需创建 Patches 快照。
        var info = PatchManager.GetPatchInfo(method);
        return info != null && (HasExternalOwner(info.prefixes) || HasExternalOwner(info.postfixes) ||
            HasExternalOwner(info.transpilers) || HasExternalOwner(info.finalizers) || HasExternalOwner(info.ilmanipulators));
    }

    private static bool HasExternalOwner(Patch[] patches)
    {
        foreach (var patch in patches)
            if (patch.owner != PluginId)
                return true;
        return false;
    }

    public void Dispose()
    {
        if (_harmony == null)
            return;

        if (_quitting && !_keepExitUnpatch)
        {
            // Unity 仍在关停。保留补丁和它们依赖的状态，直到运行时结束。
            ExitTiming.Mark("退出进程，保留 Harmony 补丁");
            return;
        }

        ExitTiming.Mark("PerformanceRuntime.Dispose 开始");
        try
        {
            PendingSaveOnExit.Uninstall();
            BlueprintAutoCopy.Cancel();
            BlueprintSelectionLoad.Cancel();
            ClipboardBlueprintLoad.Release();
            WindowsAccessibilityOnExit.Uninstall();
            Application.quitting -= OnQuitting;
            DisplayVSyncFpsLimit.Detach();
            SavegameListRendering.Detach();
            BuildingSelectionRendering.DetachConfirmedDraw();
            BuildingBlueprintPreview.Detach();
            MapDrawerCacheLifetime.ReleaseCaches();
            var activeMapPreviews = AsteroidMapPreview.Detach();
            ExitTiming.Mark("Harmony.UnpatchSelf 开始");
            _harmony.UnpatchSelf();
            ExitTiming.Mark("Harmony.UnpatchSelf 结束");
            if (!_quitting)
            {
                foreach (var preview in activeMapPreviews)
                    preview.Rebuild();
            }
            _benchmark?.Dispose();
        }
        finally
        {
            _harmony = null;
            SimulationGraphFastDispatch.Release();
            ShapeOperationCacheLock.Release();
            RenderRemovalIndex.Clear();
            MapBuildingModels.Clear();
            TrainExchangeOptimization.Release();
            SpaceBeltTurnAnimation.Release();
            ExitTiming.Mark("PerformanceRuntime.Dispose 结束");
            ExitTiming.Enabled = false;
            TimingProbe.Log = null;
            TimingProbe.Stages.Clear();
            AppDomain.CurrentDomain.SetData(PluginId, null);
        }
    }
}
