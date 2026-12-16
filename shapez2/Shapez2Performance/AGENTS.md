# Shapez2Performance 插件开发

性能补丁、读档和蓝图采样由 BepInEx 和游戏原生入口共用。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 补丁注册和适配版本 | [PerformancePlugin.cs](PerformancePlugin.cs) | `Start` 注册测点，`InstallOptimizations`、`InstallBugFixes` 分别安装两组补丁 |
| 加载和卸载 | [PerformanceEntrypoints.cs](PerformanceEntrypoints.cs) | BepInEx 和游戏 `IMod` 生命周期 |
| 游戏程序集和构建 | [Shapez2Performance.csproj](Shapez2Performance.csproj)、[Workshop 构建](../README.md#发布到-steam-创意工坊) | 两套构建分别引用各渠道的 HarmonyX |
| 蓝图库、解析、预览 | [Optimizations/Blueprints/](Optimizations/Blueprints) | `OnDemandBlueprintLibrary`、`BlueprintEntryJson`、`PlatformFootprintPreview`、`BuildingBlueprintPreview` |
| 批量放置、拆除和撤销 | [Optimizations/BulkEdits/](Optimizations/BulkEdits) | `PlatformActionOverhead`、`BuildingRemovalTargets`、`PlatformBuildingBatches`、`TrainIslandEditIndex`，以及传送带、信号、管网和渲染索引 |
| 世界和预测模拟 | [Optimizations/Simulation/](Optimizations/Simulation) | `MegaClusterPlan`、`MegaClusterParallel`、`ClusterTraversal`、`SimulationGraphFastDispatch`、`ShapeOperationCacheLock`、`LazyPredictionBatches`、`FluidTickAllocation`、`MergerPredictions`、`TrainExchangeOptimization` |
| 大型选区、裁剪、小行星、路标、存档列表绘制 | [Optimizations/Rendering/](Optimizations/Rendering) | `BuildingSelectionArea`、`BuildingSelectionRendering`、`MapCullCache`、`SuperChunkDrawCache`、`InstancedMeshRendering`、`StaticBuildingDrawBatching`、`ConveyorDrawOptimization`、`SpacePathDrawOptimization`、`BuildingAnimationDrawOptimization`、`TrainWagonIndex`、`CargoExchangerDrawIndex`、`IslandNotchDrawRange`、`IslandShadowDrawCache`、`IslandFrameDrawCache`、`AsteroidMapPreview`、`AsteroidGeneration`、`AsteroidRendering`、`WaypointDrawOrder`、`SavegameListRendering` |
| 读档、存档和退出 | [Optimizations/SaveLoadExit/](Optimizations/SaveLoadExit) | `WorldLoadBatches`、`MapDrawerInitialization`、`PredictionsDrawerInitialization`、`ChunkHashSetPoolCapacity`、`PredictionLayoutCopy`、`SaveMapBundles`、`SaveSerialization`、`SaveArchiveBuffers`、`SaveCompression`、`SaveDecompression`、`SaveArchiveWorkers`、`SessionExitCollection`、`AnalyticsExitWait` |
| 原版 Bug 修复 | [BugFixes/](BugFixes) | `SimulationClusterIntegrate`、`PlacementRotation`、`BeltPortPacing`、`RandomSeedRange`、`SpaceBeltTurnAnimation`、`BlueprintReplaceVersion`、`BlueprintToolbarIdentity`、`BlueprintNameInput`、`BlueprintLibraryRenameOrder`、`BlueprintWireConnections`、`BlueprintCurrencyFormatting`、`SpaceBeltReceiverFifo`、`FastBeltMaxStepTraversal`、`MainMenuSpacePathIndicators`、`StackerVanishLayers`、`ClearIslandContentsTooltip`、`SpacePipePlatformCountLabel`、`DisplayVSyncFpsLimit`、`DisplayInputLatency`，以及采矿机、流体、图标、存档与退出 |
| 计时和实机对照 | [Diagnostics/](Diagnostics) | `TimingProbe`、`LoadBenchmark`、`BlueprintBenchmark`、`RuntimeBenchmark` |
| 日志和原版回退开关 | [排障与开发说明](DIAGNOSTICS.md#优化选项) | 采样操作、[Bug 修复开关](DIAGNOSTICS.md#bug-修复开关) |

## 约定

- 用 [PatchGuard](PatchGuard.cs) 核对游戏目标签名、字段类型和原始 IL。每个模块通过 `PatchBatch` 一次登记全部 Harmony 补丁，提交期失败时只撤回该模块。Transpiler 保留指令位置、数量和分支校验。适配时对照两个受支持的游戏版本，避免把整段 IL 绑定到单一构建。
- 同步阶段用 `TimingProbe` 的线程局部状态记录。在 finalizer 收尾，`自身`扣除直接子阶段，用主线程等待时间衡量异步模拟。
- 列表只读路径、版本与可独立读取的图标。`LibraryBlueprintFile.ReadHeader` 中尾部长度按 UTF-16 字符计，文件定位仍以字节计。
- `Prepare` 先拆出文件内容，后台解析候选。迁移、校验、生成游戏对象与启动预览由 `BlueprintSelectionLoad.Update` 在主线程接续。取消使过期请求失效，后续请求接在当前任务结束后。
- 剪贴板解码或按需打开条目失败时，在主线程使用原版错误对话框与提示音。玩家取消后忽略对应请求的错误。
- `BlueprintAutoCopy` 允许后台编码，主线程只写入仍有效且剪贴板未变化的结果。
- 平台蓝图少于 128 个平台且少于 10,000 座建筑时沿用原版预览和确认。达到任一门槛时，按起终点、旋转与两轴镜像跟踪位姿。未拖拽且位姿稳定约 200 ms，并且总建筑数至多 100,000 时运行一次完整预览，按空间分桶裁剪建筑和接口。鼠标像素位置和镜头参数不参与展开缓存失效。占地阶段保留静态建筑警告与强制覆盖接驳规则。简化预览跳过预测暂存，并要求已有平台预览后才按下确认。实际放置重新执行原版校验。
- `BuildingBlueprintPreview` 只简化至少 10,000 座建筑的单份纯建筑蓝图。位姿变化时绘制分桶模型并清空旧预测暂存，停稳约 180 ms 或确认时跑完整放置处理器。多份铺设使用原版流程。
- 新平台建筑在恢复序列化状态前提交批次。整平台拆除应保留建筑移除通知与撤销数据。布局先校验建筑的全部占地，再发出移除通知和删除占地键。
- 读档与预测初始化保留原有合批边界、簇拓扑与节点顺序。预测布局使用独立字典，存在增删覆盖或底图索引曾移除条目时沿用原版枚举。
- 小行星资源保留原版随机调用顺序、`DefaultMapGenerator.Generate` 的 `while (k > 100)`、占地和预生成范围。流体装饰沿用原版每格独立种子。预览清理或热卸载时释放图集和区块图像。仍打开的预览在卸载补丁后由原版重建。
- 流体跳板在液包成功落地后仅把同一模拟步的余量交给下一包。等待接收空间时从重新放行的时点起算，沿用原版模拟图调度。
- 太空管道发射器和受控全局信号发射器分别使用 `shapez2-performance-bugfix/space-fluid-port-buffers-v1.bin` 和 `shapez2-performance-bugfix/controlled-signal-inputs-v1.bin`。保留原版建筑状态数据块和版本。先完整读取可选条目，再把状态复制到地图与模拟图共用的缓冲实例。
- 采矿机保留原版加工速度与出口车道。出口受阻时最多缓存三件，后续交接沿用接收端的接收条件。缓存随建筑清空，存档只同步原版两条车道。
- 放置朝向补丁保留三参放置入口的蓝图库和剪贴板取消前缀。蓝图朝向独立于普通建筑和平台偏好，普通工具切换前先保存旧工具的朝向。
- 跳板节拍只登记普通和太空带接收口的快车道，在原版接收判断和交付调用处限制节拍。保留 `NextLane` 对象、反压查询、`FastBeltCargo` 停货逻辑及原版在途货物序列化。
- 太空带弯道调整 `SpacePathPlatformDrawer.Draw` 选出的带面材质副本。同步近景曲线相位时保留 Shader 的直道、远景与蓝图绘制分支，不修改运货模拟和物品绘制。
- 图形图标沿用原版材质、投影、尺寸和抗锯齿设置，生成时释放命令缓冲。路标距离相同时沿用原版 `OrderBy(...).Reverse()` 的倒序规则。
- 簇排序按原节点位置验证索引和相连节点。遍历成功后才提交更新顺序。分裂时按旧列表顺序填充原版剩余节点集合。
- 保存状态数据块保留原版检查点、长度编码与回调顺序。直接回填仅用于原版二进制写入器与内存流。
- 传送带待建路径在读货物状态、查询待建格或结束批次时提交。环路与接入旧带的路径沿用原版逐段处理。
- 模拟和预测渲染从 `SimulationsDrawer`、`PredictionsDrawer` 分发，按实际渲染器绑定独立委托。Mono 会共享部分闭泛型方法的机器码。
- 平台动作负责撤销记录与建筑状态恢复。建筑子动作保留放置权限检查，渲染失效和计数通知共享外层批次。
- 独立建筑动作使用游戏分配或载荷指定的建筑 ID 生成撤销条目。状态恢复先按原序提交待建传送带，空状态仅在目标建筑也没有状态时省略反序列化。
- `FluidConnectorIndex` 在世界图与预测图上删除端口时均须使用 `RemoveAt` 并顺序回写受平移端口的索引，禁止用尾元素交换破坏同权流体端口的整数余数分配顺序。
- `BlueprintNameInput` 仅在命名对话框输入组件满足 `isActiveAndEnabled && Focused` 时过滤非 `global.` 玩法按键，禁用或失焦后立即放行。
- `AnalyticsExitWait` 在原版 1.5 秒退出等待内取消超时的统计请求，并阻止 `GAState` 终结器在 Mono 清理时再次发送统计事件。`Stopped` 只能在 `GAThreading.Run` 返回且已请求停止时置位。退出保存继续依赖原版静态串行写盘任务。
- `WindowsAccessibilityLayout` 从已加载的 Windows x64 PE 校验 UI Automation 导入与注册、注销指令，解析窗口和注册字段地址。未知结构沿用原版，勿按版本固定 Unity 偏移或直接调用私有函数。`WindowsAccessibilityOnExit` 仅在有效窗口的所有者线程处理 `Application.quitting`，热卸载解除订阅。
- **改动范围与回归核查（强制流程）**：任何优化或 Bug 修复改完后，必须对照游戏反编译源码交叉核查实际作用范围，确认未误伤非目标阈值、常规 UI/悬停预览、操作快捷键或常规模拟顺序，并跑通开启与回退两组的实机对照。凡有意改变原版显示、操作、物流、存档或退出流程的改动，须在 [README](README.md#体验变化与-bug-修复) 中如实声明。
- **Bug 判定与结论核实（强制流程）**：下结论前必须层层排查、彻底查清。从反编译源码发现局部边界条件时，必须把下游完整结果（吞吐、状态、玩家可见表现）推演到底并核对真实游戏常数，未在目标版本纯原版下实机复现前，只能标注为“源码推测、未经实测证实”。引用历史实测日志作证前必须核对日志头部游戏版本号，一旦游戏更新涉及相关模拟类，旧版本复现结论自动作废，须在目标版本纯原版重测；对外给出复现步骤前须先排除正常物理延迟并确认纯原版可稳定复现。
- 裁剪列表和地图区块在批量拆除后保留幸存对象的原始顺序。
- 存档列表只暂停视口外固定高度卡片的 Graphic，保留原版布局和遮罩。在禁用任何组件前记录整行的原始状态，恢复时先启用原本启用的组件，再还原原本禁用的组件，防止 TMP 父级切换状态时连带启用子网格。增删、菜单停用和卸载时恢复组件状态。用隔离数据目录的存档副本验证导入和删除。
- `DisplayInputLatency` 在启动时保存关闭「降低输入延迟」的偏好。工坊入口在显示设置应用后同步引擎队列深度。玩家仍可在设置页手动切换，启动回退参数见 [Bug 修复开关](DIAGNOSTICS.md#bug-修复开关)。
- 建筑框选通过地图增删事件失效锚点与跨块占格。事件数与字典版本对不上或编辑批量过大时重建。完整区块用建筑顺序，边界和锁层区块用首次占格命中顺序。
- 建筑选区和纯建筑蓝图按集合版本刷新绘制索引。已确认选区复用可见模型、占地及原版箭头集合顺序，箭头仍由原版实时绘制。接口帽遮挡继续检查镜头外的占格。
- 批量拆除的空闲端口按原顺序回填。在模拟图读端口索引前刷新，节点被拆除时撤销待登记项。
- 性能优化须保持相同输入下的模拟结果，包括电路时序、图形运动路径和加工逻辑。调度变更应逐信号 tick 对照原版，核对信号读取、输出和缓冲状态。拆建优化还须保留幸存电路的断开、重接与撤销行为。涉及输送或加工时，对照交接时点、路径位置、加工顺序和产物。
- 大簇可将相互独立的主干分支放到额外阶段。跨簇缓冲端、全局节点和先于它们运行的主干信号前驱留在原阶段。阶段之间仅允许单向信号，全部已启动任务汇合后才提交簇时钟。
- `SimulationGraphFastDispatch` 与 `ShapeOperationCacheLock` 在多线程模拟热路径上禁止使用 Mono 全局锁的 `ConditionalWeakTable`，分别改用按图存储的扁平数组/无锁原子批量领取与单槽快指针 + 双代 `ConcurrentDictionary`；Mono 下引用类型闭泛型补丁（如 `SpacePathDrawOptimization`、`ShapeOperationCacheLock`）须按共享机器码规范签名去重并在入口按运行时类型分发。
- 图形操作单槽缓存一次发布操作实例与缓存。17 个及以上流体端口包含同权重时使用 Mono 排序。外部补丁接入 `SimulationCluster.Update` 或内置策略的 `EvaluateUpdateNeed` 时，保留对应原版调用和图级批量领取。
- 读档只读元数据与整档读取均取最后一个同名 ZIP 条目。建筑状态的直接读取沿用外层和内层检查点及旧数据块跳读。建筑索引预扩容仅用于空地图，并按元数据数量和布局记录最少字节数核对范围。
- 预测初始化按建筑锚点区块揭示，先登记建筑再揭示，同一时刻只保留当前区块的已揭示锚点。普通空传送带仍刷新下游反压，路径编辑、状态清空、交接和独立车槽反序列化均使空态缓存失效。列车前瞻只前移虚拟副本中的车厢。
- 信号渲染缓存随接点集合版本刷新，信号材质仍按当前输出选择。岛屿地面的自定义空洞网格只在失效后重建。列车生产平台缓存随生产者和车厢工厂的增删刷新。异常实例矩阵沿用通用求逆。
- 异步保存通过原写盘任务确认成功，由主线程通知失败或清理旧备份。恢复列车被拒绝后，反序列化器释放仍由自己持有的车厢数组。
- 对照采样使用存档副本，保持游戏版本、模组、样本与相机条件一致。入口与各场景步骤见 [对照采样](DIAGNOSTICS.md#对照采样)。
- **真机测试环境与存档隔离（强制流程）**：性能复现与验收测试必须使用用户真实游玩状态——**画质开到最高、垂直同步开启**（直接沿用用户真实的 `Local/Graphics.json` 与 `Local/Display.json`，且窗口必须真实渲染，不得用 `windowsHide: true` 等隐藏窗口或降画质/关垂直同步跑出与真机体感脱节的失真数据；游戏在前后台帧率一致，不强制独占前台，但必须复现到用户实际看到的帧率后再做归因与优化）。后续常规测试仅在**隔离数据目录**中使用**少数几个固定测试存档**，严禁向用户真实 `savegames` 目录新增或写入任何测试存档。
- **验收后同步本地工坊 DLL（强制流程）**：每次完成一轮改动并通过双目标编译与真机验收后，在确认 `shapez 2.exe` 已退出且不干扰运行的前提下，必须将最新编译通过的 Workshop Release `Shapez2Performance.Workshop.dll` 覆盖同步到本机 Steam 创意工坊已订阅目录（`D:\Steam\steamapps\workshop\content\2162800\3846106096\Shapez2Performance.Workshop.dll`）并核对 SHA-256 一致，确保用户随时启动游戏亲自验证到的就是最新已验收版本。

## 禁止事项

- 签名或 IL 模式变化时停止对应补丁，核对目标程序集后再调整。
- 后台解析不直接写 Unity 剪贴板、HUD 或放置状态。游戏对象写入在主线程接续。
- 移动时省略的建筑展开和接驳仍须在确认时执行。纯建筑蓝图保留原版放置与接驳判定。
- 性能优化补丁不得在未经必要性评估且未于 [README](README.md#体验变化与-bug-修复) 声明的情况下，扩大影响面到低于门槛的原版路径或改变无关 UI、预览、提示与交互逻辑。
- 禁止把未经完整推演和实机验证的局部源码分支当成已复现 Bug，禁止跨游戏版本套用旧测试日志证明新版本仍存在问题，禁止未经纯原版复现核实就对外输出“必现复现步骤”。
- 禁止使用隐藏窗口、偷偷关闭垂直同步或降低画质后的失真跑分冒充真机验收结果，禁止在测试过程中向用户真实 `savegames` 目录新增测试存档。
