# Shapez2Performance 插件开发

性能补丁、读档和蓝图采样由 BepInEx 和游戏原生入口共用。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 补丁目标、开关和适配版本 | `PerformancePlugin.cs` 的 `Targets`、`PerformanceRuntime.Start` | 测点按声明类型、方法名与参数个数唯一匹配 |
| 加载与卸载 | `PerformanceEntrypoints.cs` | 分别接 BepInEx 和游戏 `IMod` 生命周期 |
| 游戏程序集引用与编译 | `Shapez2Performance.csproj`、[Workshop 构建](../README.md#发布到-steam-创意工坊) | 两套构建分别引用各渠道的 HarmonyX |
| 读档和对照采样 | `LoadBenchmark.cs`、`BlueprintBenchmark.cs`、`RuntimeBenchmark.cs` | 会话调度、蓝图操作和持续运行计时 |
| 蓝图库打开与快捷栏 | `OnDemandBlueprintLibrary.cs` | 延迟列目录，按需读取条目或展开绑定路径 |
| 蓝图文件与后台点选 | `LibraryBlueprintFile.cs`、`BlueprintSelectionLoad.cs`、`PlatformBlueprintWriter.cs` | 列表图标、解析候选、生成游戏对象 |
| 蓝图编码 | `BlueprintCodec.cs`、`BlueprintEntryJson.cs` | 流式 GZip、原版类型包装、旧版内嵌图标与通用 JSON 回退 |
| 存档编码 | `SaveSerialization.cs`、`SaveCompression.cs`、`SaveArchiveBuffers.cs` | 状态数据块长度回填、ZIP 压缩与分段缓冲 |
| 平台预览与停稳细节 | `PlatformFootprintPreview.cs`、`PlatformDetailPreview.cs`、`PlatformPreviewResearch.cs` | 占地、绘制细节、科技可用性缓存 |
| 大型建筑选区与纯建筑蓝图绘制 | `BuildingSelectionArea.cs`、`BuildingSelectionRendering.cs`、`BuildingSelectionSpatialIndex.cs`、`ConfirmedBuildingSelection.cs` | 区块命中、分桶绘制与已确认选区缓存 |
| 编辑、读档与预测合批 | `PlatformBuildingBatches.cs`、`WorldLoadBatches.cs` | 模拟图批次提交和状态恢复 |
| 预测地图初始化 | `PredictionLayoutCopy.cs` | 从仅追加的原版底图复制占地字典，保留地图实例与枚举顺序 |
| 模拟簇排序 | `ClearTraversalSet.cs`、`ClusterTraversal.cs` | 临时集合归还、无连接单节点快路径与数组遍历 |
| 地图建筑事件和按 ID 查询 | `MapBuildingModels.cs` | 用已知建筑实例构造模型，复用所在平台 |
| 整拆与渲染缓存 | `BlueprintRemoval.cs`、`PlatformRenderInvalidation.cs`、`RenderRemovalIndex.cs` | 占用格删除、渲染失效与密集区块注销 |
| 平台动作与批量建筑重建 | `PlatformActionOverhead.cs` | 子动作执行、撤销数据、选区与独立建筑状态恢复 |
| 大批量建筑编辑 | `BulkMapEdits.cs`、`BuildingEditOverhead.cs`、`BuildingCountNotifications.cs`、`IslandBuildingRemoval.cs` | 动作范围、放置检查、通知与局部拆除 |
| 纯建筑拆除预扫描 | `BuildingRemovalTargets.cs` | 一次按 ID 读取建筑，供区块列表、传送带和信号拆除共用 |
| 裁剪和模拟调度 | `CullingIslandIndex.cs`、`PlatformClusterSplit.cs`、`ClusterUpdateSnapshots.cs` | 裁剪顺序、模拟图连通分量和区块枚举 |
| 大型世界模拟簇并行 | `MegaClusterPlan.cs`、`MegaClusterParallel.cs` | 跨节点依赖、按原顺序缓存更新对象与阶段划分 |
| 信号线路拆分与整网注销 | `SignalBuildingChanges.cs`、`SignalNetworkRemoval.cs` | 拆线邻接搜索与批量拆除 |
| 信号、管网和传送带索引 | `SignalConnectorIndex.cs`、`FluidConnectorIndex.cs`、`NetworkOccupancy.cs` | 端口、收发对象和占地缓存 |
| 模拟端口和网络建筑通知 | `FreeConnectorRegistration.cs`、`NetworkBuildingObservers.cs` | 拆除时省掉短暂端口登记，按建筑定义筛选网络观察器 |
| 传送带建造和拆除 | `ConveyorPathPlacement.cs`、`ConveyorPathRemoval.cs` | 独立链一次建成、整路径注销及货物恢复 |
| 原版对照开关与日志 | [排障与开发说明](DIAGNOSTICS.md#优化选项) | 默认条件、启动参数与采样操作 |

## 约定

- 匹配缺失或歧义时看测点日志、游戏版本和程序集 MVID。Transpiler 先核对实际指令的位置、数量与分支模式。
- 同步阶段用 `TimingProbe` 的线程局部状态记录。在 finalizer 收尾，`自身`扣除直接子阶段，用主线程等待时间衡量异步模拟。
- 列表只读路径、版本与可独立读取的图标。`LibraryBlueprintFile.ReadHeader` 中尾部长度按 UTF-16 字符计，文件定位仍以字节计。
- `Prepare` 先拆出文件内容，后台解析候选。迁移、校验、生成游戏对象与启动预览由 `BlueprintSelectionLoad.Update` 在主线程接续。取消使过期请求失效，后续请求接在当前任务结束后。
- `BlueprintAutoCopy` 允许后台编码，主线程只写入仍有效且剪贴板未变化的结果。
- 平台预览区分占地、停稳细节和确认放置。显示警告与实际校验分别保留，确认前须有可见预览及新点击。强制覆盖保留预览阶段的接驳与替换规则。
- 新平台建筑在恢复序列化状态前提交批次。整平台拆除应保留建筑移除通知与撤销数据。
- 读档与预测初始化保留原有合批边界、簇拓扑与节点顺序。预测布局使用独立字典，存在增删覆盖或底图索引曾移除条目时沿用原版枚举。
- 簇排序按原节点位置验证索引和相连节点。遍历成功后才提交更新顺序。分裂时按旧列表顺序填充原版剩余节点集合。
- 保存状态数据块保留原版检查点、长度编码与回调顺序。直接回填仅用于原版二进制写入器与内存流。
- 传送带待建路径在读货物状态、查询待建格或结束批次时提交。环路与接入旧带的路径沿用原版逐段处理。
- 模拟和预测渲染从 `SimulationsDrawer`、`PredictionsDrawer` 分发，按实际渲染器绑定独立委托。Mono 会共享部分闭泛型方法的机器码。
- 平台动作负责撤销记录与建筑状态恢复。建筑子动作保留放置权限检查，渲染失效和计数通知共享外层批次。
- 独立建筑动作使用游戏分配或载荷指定的建筑 ID 生成撤销条目。状态恢复先按原序提交待建传送带，空状态仅在目标建筑也没有状态时省略反序列化。
- 裁剪列表和地图区块在批量拆除后保留幸存对象的原始顺序。
- 建筑框选通过地图增删事件失效锚点与跨块占格。事件数与字典版本对不上或编辑批量过大时重建。完整区块用建筑顺序，边界和锁层区块用首次占格命中顺序。
- 建筑选区和纯建筑蓝图按集合版本刷新绘制索引。已确认选区复用可见模型、占地及原版箭头集合顺序，箭头仍由原版实时绘制。接口帽遮挡继续检查镜头外的占格。
- 批量拆除的空闲端口按原顺序回填。在模拟图读端口索引前刷新，节点被拆除时撤销待登记项。
- 性能优化须保持原版电路时序。调度变更应逐信号 tick 对照原版，核对信号读取、输出和缓冲状态；拆建优化还须保留幸存电路的断开、重接与撤销行为。
- 大簇可将相互独立的主干分支放到额外阶段。跨簇缓冲端、全局节点和先于它们运行的主干信号前驱留在原阶段。阶段之间仅允许单向信号，全部已启动任务汇合后才提交簇时钟。
- 对照采样使用存档副本，保持游戏版本、模组、样本与相机条件一致。入口与各场景步骤见 [对照采样](DIAGNOSTICS.md#对照采样)。

## 禁止事项

- 签名或 IL 模式变化时停止对应补丁，核对目标程序集后再调整。
- 后台解析不直接写 Unity 剪贴板、HUD 或放置状态。游戏对象写入在主线程接续。
- 移动时省略的建筑展开和接驳仍须在确认时执行。纯建筑蓝图保留原版放置与接驳判定。
