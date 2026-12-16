# Shapez 2 Performance 排障与开发

安装方式和实测结果见[玩家说明](README.md)。这里收录手动构建、日志、对照采样和优化回退参数。

## 构建和安装

手动构建需要 .NET SDK 和游戏的 `Managed` 目录。在仓库根目录运行，按实际安装位置替换路径。

```powershell
$env:Shapez2ManagedDir = 'D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
dotnet build shapez2/Shapez2Performance/Shapez2Performance.csproj -c Release
```

将 `shapez2/Shapez2Performance/bin/Release/netstandard2.1/Shapez2Performance.dll` 放入启用了 BepInEx 5 的 r2modman 配置的 `BepInEx/plugins/`，并从该配置启动游戏。使用手动构建时，移出同一配置里的其他版本。

## 读日志

启动日志会先给出游戏版本。`[performance] …未能启用` 后面列出失败的目标或 IL 校验项。如果某个模块在安装中途失败，模组会撤回该模块已装入的补丁，再继续安装其他模块。反馈时请附上游戏版本和这一段完整日志。

日常启动默认关闭分段计时。手动排查时加 `--mlj-perf-profile`，现有的 `--mlj-perf-save=...` 对照采样也会自动开启。只测操作完成时间、不接入分段测点时，加 `--mlj-perf-no-profile`。

在 r2modman 配置的 `BepInEx/LogOutput.log` 搜索 `Shapez 2 Performance` 和 `[perf`。`InitWorld` 记录世界恢复，`SaveCurrent` 和 `WriteSaveArchive` 分别记录保存与 ZIP 写入，`Tick` 记录游戏更新中的预览、地图绘制和编辑。排查卡顿时看 `单次最大`。`总计` 含子阶段，`自身` 扣除了已记录的直接子阶段。

排查退出到桌面时，可加 `--mlj-perf-exit-timing` 只记录退出阶段。`QuitCallback` 记录游戏的退出回调，`DisposeSession` 记录会话清理，`AnalyticsQuit` 记录统计 SDK 的收尾等待。`[exit timing]` 带有 UTC 时间戳。对照时，每次只切换一个参数。

| 参数 | 作用 |
| --- | --- |
| `--mlj-perf-original-exit-gc` | 保留会话清理末尾的强制回收，`DisposeSessionGc` 记录耗时 |
| `--mlj-perf-original-exit-unpatch` | 退出进程时仍逐个移除 Harmony 补丁 |
| `--mlj-perf-original-exit-uia` | 恢复 Unity 的原版 Windows UI Automation 清理流程 |
| `--mlj-perf-original-exit-analytics` | 恢复 GameAnalytics 固定等待 1.5 秒、原版统计请求和终结器行为 |

Windows x64 上，模组会按实际清理指令和窗口状态识别 Unity 的 UI Automation 退出路径。识别逻辑已通过 `6000.3.19f1` 和 `6000.3.28f1` 的二进制校验，并在 `6000.3.28f1` 上通过真机退出测试。`[exit] 已提前注销` 表示补丁已执行。`清理结构未通过校验` 表示该构建仍由 Unity 清理。若退出时崩溃，请附 `Player.log` 中 `[exit]` 附近的日志及含 `UiaDisconnectAllProviders` 的堆栈。

GameAnalytics 在退出时有 1 秒完成发送。到期后模组取消未响应的请求，给统计线程留下最多约 0.5 秒收尾，并避免 Mono 终结阶段再次发起统计请求。发送失败的事件按 SDK 原有规则留在本地队列。加上 `--mlj-perf-exit-timing` 可查看取消与收尾结果。

安装后若找不到预期的测点，记录启动时输出的游戏版本、程序集 MVID，以及 `跳过` 或 `接入失败` 的消息。原版渲染初始化的耗时在 `Player.log` 的 `Init_7_Rendering`。

## 对照采样

把 `--mlj-perf-save="D:\样本\存档副本.spz2"` 加到游戏启动参数。采样器为副本分配新会话，记录到首次游戏更新的时间。比较时保持游戏版本、模组清单和相机条件一致。

| 想测什么 | 追加参数 |
| --- | --- |
| 手动保存、落盘、退出和重读 | `--mlj-perf-save-check`。只指定一个存档副本。退出后可按日志中的会话 ID 找到快照 |
| 持续运行的帧率和模拟速度 | `--mlj-perf-runtime-benchmark`、`--mlj-perf-no-profile`。用一个存档副本，保持游戏窗口和存档镜头不动。游戏以 1 倍速预热 10 秒，再采样 30 秒。在日志搜索 `[runtime benchmark]` |
| 细分持续运行耗时 | 在上一行的参数上再加 `--mlj-perf-runtime-details`。搜索 `[runtime details]`，查看世界图和预测图的准备、任务分发及等待，以及地图裁剪和各渲染层。工作线程合计会叠加并行时间，模拟渲染器耗时已计入所属地图层 |
| 打开蓝图库并点选 | `--mlj-perf-blueprint-library="目录/样本.spz2bp"`。相对蓝图库根目录，样本小于 256 KiB |
| 平台蓝图预览、放置和撤销 | `--mlj-perf-blueprint="D:\样本\平台蓝图.spz2bp"`。只指定一个沙盒副本，确保 `(80, 80, 0)` 附近有空地 |
| Ctrl+V 到首个可用预览 | 在平台蓝图采样中加 `--mlj-perf-clipboard-preview` |
| 重做、主动拆除及分段计时 | 在平台蓝图采样中加 `--mlj-perf-verify-blueprint-edits` 和 `--mlj-perf-edit-details` |

<details>
<summary>近景、连接与重复采样</summary>

- `--mlj-perf-stay` 让读档采样结束后停留在最后一个存档。平台蓝图采样会将拆除结果保存到新会话并重读。
- `--mlj-perf-preview-only` 只测近景，可传入多份平台蓝图。再加 `--mlj-perf-preview-details` 核对小蓝图移动时保留建筑，以及大蓝图停稳时显示建筑、移动后收起建筑。用 `--mlj-perf-check-platform-warning` 核对超层建筑对平台预览颜色的影响。
- `--mlj-perf-async-blueprint-preview` 用至少 256 KiB 的样本测从蓝图库点选到预览。
- `--mlj-perf-check-conveyor-delete` 核对跨平台传送带及撤销时的货物。`--mlj-perf-check-signal-delete` 核对断线、整拆和撤销。它与 `--mlj-perf-verify-blueprint-edits` 一起使用时，可测单平台纯十字电线样本的「选中相连建筑」。
- `--mlj-perf-check-blueprint-codec` 核对平台蓝图与纯建筑蓝图的导出、重读，以及原版序列化器生成的 JSON 能否直接解析。
- `--mlj-perf-check-bulk-building-delete` 测保留平台的建筑拆除与撤销。加 `--mlj-perf-check-partial-building-delete` 可核对保留建筑的顺序，并检查选区只移除已拆建筑。
- `--mlj-perf-check-platform-delete` 配合 `--mlj-perf-verify-blueprint-edits` 核对整平台拆除后的选区和蓝图积分退款。
- `[blueprint benchmark gc]` 记录各操作前后的回收次数和托管内存。`--mlj-perf-benchmark-collect` 在编辑计时前主动回收，单独记录回收耗时。`--mlj-perf-platform-batch=16`、`64` 或 `128` 可对照大蓝图的合批上限。
- 手动对照时按网络结构挑样本，分别测大型连通网、许多小网、跨平台连接和局部拆除。纯建筑和平台蓝图也分别测。控制台命令 `debug.performance-chart` 可切换原版性能图。

</details>

## 优化选项

排查卡顿时，在两次启动之间只切换所查功能的参数。

| 恢复原版的部分 | 游戏启动参数 |
| --- | --- |
| 读档与预测批次及无人订阅时的模拟对象创建通知、模拟图排序 | `--mlj-perf-original-load-batches`、`--mlj-perf-original-graph` |
| 建筑状态数据块的委托读取、预测布局逐座隐藏建筑、读档时逐步扩大建筑索引 | `--mlj-perf-original-building-state-read`、`--mlj-perf-original-prediction-building-reveal`、`--mlj-perf-original-world-building-capacity` |
| 大型地图初始渲染注册、预测绘制注册与区块集合池容量裁剪 | `--mlj-perf-original-map-drawer-initialization`、`--mlj-perf-original-predictions-drawer-registration`、`--mlj-perf-original-chunk-hashset-pool` |
| 模拟簇排序时的临时集合归还与单节点快路径 | `--mlj-perf-original-graph-scratch-disposal`、`--mlj-perf-original-graph-single-node` |
| 模拟簇使用原版哈希集合遍历 | `--mlj-perf-original-graph-traversal` |
| 预测地图逐建筑、逐平台重建占地索引 | `--mlj-perf-original-prediction-layout-copy` |
| 大型世界模拟簇的并行更新 | `--mlj-perf-original-mega-cluster-parallel` |
| 大簇从节点逐个读取更新对象 | `--mlj-perf-original-mega-node-loop` |
| 大簇保留原先的串行主干与一次并行更新 | `--mlj-perf-original-mega-main-stages` |
| 大范围框选的命中计算与区块缓存 | `--mlj-perf-original-building-selection-area` |
| 大型建筑选区与完整建筑蓝图预览的分桶绘制 | `--mlj-perf-original-building-selection-draw` |
| 局部建拆后整张重建框选缓存 | `--mlj-perf-original-building-selection-invalidation` |
| 已确认选区每帧重新整理模型与方向提示占地 | `--mlj-perf-original-confirmed-selection-draw` |
| 蓝图库、剪贴板导入、平台预览 | `--mlj-perf-original-blueprint-library`、`--mlj-perf-original-clipboard-paste`、`--mlj-perf-original-platform-preview` |
| 单份大型纯建筑蓝图移动时即时重算完整预览 | `--mlj-perf-original-building-preview`。默认从 10,000 座建筑起，移动中绘制建筑模型。停稳约 180 ms 或确认放置时，恢复完整规则、接口与预测处理。 |
| 创建地图时的小行星预览和滑块更新 | `--mlj-perf-original-asteroid-preview` |
| 开图时的流体小行星装饰数据构建 | `--mlj-perf-original-asteroid-generation` |
| 进图后的形状小行星网格生成及小行星绘制 | `--mlj-perf-original-asteroid-rendering` |
| 路标面板按距离排序 | `--mlj-perf-original-waypoint-sort` |
| 主菜单存档列表视口外卡片绘制 | `--mlj-perf-original-savegame-list` |
| 存档 ZIP 压缩、解压和缓冲 | `--mlj-perf-original-save-compression`、`--mlj-perf-original-parallel-save-compression`、`--mlj-perf-original-save-decompression`、`--mlj-perf-original-save-archive-buffers`（`--mlj-perf-save-archive-all-cores` / `--mlj-perf-save-archive-p-cores` 切换归档线程核策略） |
| 保存状态数据块的长度回填与地图分包快写 | `--mlj-perf-original-save-blob-writing` |
| 平台建筑合批、拆除及渲染缓存 | `--mlj-perf-original-platform-batches`、`--mlj-perf-original-blueprint-removal`、`--mlj-perf-original-platform-render-cache` |
| 平台放置和拆除的撤销数据、整拆时的选区 | `--mlj-perf-original-platform-action-overhead` |
| 独立批量建筑创建与撤销列表、建筑状态恢复 | `--mlj-perf-original-bulk-building-placement`、`--mlj-perf-original-bulk-building-restore` |
| 传送带批量建造和整条拆除 | `--mlj-perf-original-conveyor-placement`、`--mlj-perf-original-conveyor-removal` |
| 密集区块的模拟和预测渲染、建筑动画注销 | `--mlj-perf-original-render-removal` |
| 信号线路更新、放置、拆除、选中相连建筑 | `--mlj-perf-original-signal-building-changes`、`--mlj-perf-original-signal-network-placement`、`--mlj-perf-original-signal-network-removal`、`--mlj-perf-original-signal-network-tiles` |

`--mlj-perf-original-mega-cluster-plan` 保留并行更新，切回此前的模拟类型白名单和分块上限。

存档列表绘制优化默认开启，达到 32 张卡片时生效。BepInEx 与创意工坊共用游戏数据目录下的 `Shapez2Performance.json`。如需长期关闭此项，在与 `savegames` 同级的目录创建该文件，写入 `{"optimizeSavegameList": false}`，再重启游戏。启动参数也可单次关闭此项。

<details>
<summary>细分对照开关</summary>

| 恢复原版的部分 | 游戏启动参数 |
| --- | --- |
| 蓝图编码与解码、建筑定义占地检查 | `--mlj-perf-original-blueprint-codec`、`--mlj-perf-original-blueprint-building-checks` |
| 平台裁剪、区块建筑索引、静止镜头裁剪复用与超区块资源缓存 | `--mlj-perf-original-island-culling-index`、`--mlj-perf-original-island-building-list`、`--mlj-perf-original-map-cull-cache`、`--mlj-perf-original-super-chunk-draw-cache` |
| 实例化网格属性块、近景静态建筑分组、传送带/太空路径/动画绘制 | `--mlj-perf-original-instanced-mesh-rendering`、`--mlj-perf-original-static-building-batching`、`--mlj-perf-original-conveyor-draw`、`--mlj-perf-original-space-path-draw`、`--mlj-perf-original-building-animation-draw` |
| 列车装卸站绘制索引、列车车厢索引、平台编辑列车区块索引与停站装卸优化 | `--mlj-perf-original-cargo-exchanger-draw-index`、`--mlj-perf-original-train-wagon-index`、`--mlj-perf-original-train-island-edit-index`、`--mlj-perf-original-train-exchange` |
| 平台卡口、阴影与边框绘制优化 | `--mlj-perf-original-island-notch-draw-range`、`--mlj-perf-original-island-shadow-draw-cache`、`--mlj-perf-original-island-frame-draw-cache` |
| 放置检查、动画、撤销数据与计数通知 | `--mlj-perf-original-building-edit-overhead`、`--mlj-perf-original-building-count-notifications` |
| 建筑事件和编辑时的建筑模型查找 | `--mlj-perf-original-map-building-models` |
| 信号和管网端口、管网与传送带占地 | `--mlj-perf-original-signal-connector-index`、`--mlj-perf-original-fluid-connector-index`、`--mlj-perf-original-network-occupancy` |
| 管网合批、多端口管网排序分配、图形操作无锁缓存与预测延迟合批 | `--mlj-perf-original-fluid-networks`、`--mlj-perf-original-fluid-tick-allocation`、`--mlj-perf-original-shape-op-cache`、`--mlj-perf-original-lazy-prediction-batches` |
| 模拟分簇、模拟更新的簇快照与无锁批量分发 | `--mlj-perf-original-platform-cluster-split`、`--mlj-perf-original-cluster-update-snapshots`、`--mlj-perf-original-graph-fast-dispatch` |
| 信号网络更新末尾的空循环、完整视锥检测 | `--mlj-perf-original-signal-tick-loop`、`--mlj-perf-original-frustum-bounds` |
| 信号导线与桥、岛屿地面、列车生产平台和实例化矩阵绘制 | `--mlj-perf-original-signal-network-draw`、`--mlj-perf-original-island-playingfield-draw`、`--mlj-perf-original-train-producer-draw`、`--mlj-perf-original-instanced-mesh-transforms` |
| 普通传送带空带扫描、列车前瞻逐格移动虚拟车厢 | `--mlj-perf-original-empty-belt-path-update`、`--mlj-perf-original-train-lookahead-advance` |
| 建筑冲突图标同步计算整岛 | `--mlj-perf-original-building-conflict-frame-budget` |
| 合流器的物品流动预测 | `--mlj-perf-original-merger-predictions` |
| 模拟节点断开时的空闲端口登记 | `--mlj-perf-original-free-connector-registration` |
| 信号和管网的建筑通知筛选 | `--mlj-perf-original-network-building-observers` |

</details>

细分对照还可加 `--mlj-perf-no-clipboard-cache`、`--mlj-perf-original-building-restore`、`--mlj-perf-original-restore-building-models` 或 `--mlj-perf-original-platform-layout-delete`。`--mlj-perf-light-preview` 会在预览至少 10,000 座建筑的平台蓝图时暂停物品流动预测。

## Bug 修复开关

| 恢复原版的部分 | 游戏启动参数 |
| --- | --- |
| 太空传送带堵塞处理 | `--mlj-perf-original-fast-belt-cargo` |
| 采矿机出口受阻时暂存产出 | `--mlj-perf-original-extractor-buffer` |
| 蓝图放置时的车站默认配置 | `--mlj-perf-original-train-blueprint-configuration` |
| 退出时等待进行中的保存 | `--mlj-perf-original-pending-save-on-exit` |
| Unity 的 Windows 辅助功能清理 | `--mlj-perf-original-exit-uia` |
| 流体跳板、太空管道发射器和排废口的发射节拍 | `--mlj-perf-original-fluid-port-transfer` |
| 成对流体跳板的区块绘制 LOD | `--mlj-perf-original-fluid-port-rendering` |
| 太空管道流体发射器的缓冲存档与恢复 | `--mlj-perf-original-space-fluid-port-buffer-save` |
| 受控全局信号发射器的控制端信号缓冲存档与恢复 | `--mlj-perf-original-controlled-signal-input-save` |
| 流体排废口清空时处理在途液包 | `--mlj-perf-original-fluid-port-discard-clear` |
| 图形图标生成后的原生命令缓冲释放 | `--mlj-perf-original-mesh-preview-resources` |
| 快捷栏蓝图切换、吸管与空预览时的朝向 | `--mlj-perf-original-placement-rotation` |
| 普通传送带跳板和太空传送带接收口的出口节拍 | `--mlj-perf-original-belt-port-pacing` |
| 地图随机种子的六位范围和非法输入回退 | `--mlj-perf-original-seed-range` |
| 太空传送带近景弯道的箭头节拍 | `--mlj-perf-original-space-belt-animation` |
| 蓝图库从剪贴板替换时传递导入版本 | `--mlj-perf-original-blueprint-replace-version` |
| 蓝图快捷栏按条目身份高亮 | `--mlj-perf-original-blueprint-toolbar-identity` |
| 蓝图名称框只处理界面输入 | `--mlj-perf-original-blueprint-name-input` |
| 建筑蓝图的电线自动接线类型 | `--mlj-perf-original-blueprint-wire-connections` |
| 太空带连续空车道迭代查询 | `--mlj-perf-original-fast-belt-max-step` |
| 蓝图积分 64 位显示 | `--mlj-perf-original-blueprint-currency-format` |
| 太空带接收口按保存顺序重读缓冲 | `--mlj-perf-original-space-belt-receiver-fifo` |
| 会话退出时清除太空路径大图标 | `--mlj-perf-original-menu-space-path-indicators` |
| 按堆叠机所在楼层裁剪淡出 | `--mlj-perf-original-stacker-vanish-layers` |
| 蓝图库改名后所在目录重新排序 | `--mlj-perf-original-blueprint-rename-order` |
| 平台选区清空内容的简体中文与英文提示 | `--mlj-perf-original-clear-island-contents-tooltip` |
| 星际管道所需平台数的简体中文标题 | `--mlj-perf-original-space-pipe-platform-count-label` |
| 垂直同步与帧率限制联动及两项简体中文提示 | `--mlj-perf-original-vsync-fps-limit` |
| 启动时关闭「降低输入延迟」并保存设置 | `--mlj-perf-original-input-latency` |
| 模拟簇增量插入读取邻居拓扑索引 | `--mlj-perf-original-cluster-integrate` |
| 模组菜单的异步图标与占位动画 | `--mlj-perf-original-mod-menu-entry-icon` |
| 异步保存失败提示及旧备份清理时机 | `--mlj-perf-original-async-autosave-completion` |
| 图形物品网格回收时借用列表的处理 | `--mlj-perf-original-shape-item-gc` |
| 拆除平台时的卡口连接清理 | `--mlj-perf-original-notch-connection-removal` |
| 恢复被拒绝的列车时的车厢数组处理 | `--mlj-perf-original-rejected-train-restore` |

默认每次启动会关闭「降低输入延迟」并保存，关闭时原版渲染队列深度为 2。设置页仍可在当次游玩中手动启用。回退开关只停止启动时自动关闭。若设置已保存为关闭，请先在设置页启用并应用，再用回退参数重启对照。

达到 128 个平台或 10,000 座建筑时，平台蓝图移动期间使用占地预览。少于这两个门槛的蓝图保留原版港口、邻接预览和确认。从 10,000 到 100,000 座建筑（含上限），或平台数单独达到门槛且建筑数在上限内时，蓝图位姿稳定约 200 ms 后计算完整预览。镜头变化只影响绘制范围。超过上限时保留占地，确认时再运行完整校验。达到简化门槛的蓝图仍需在预览出现后按下确认。

太空带接收口的新读档顺序沿用相同存档格式，原版重读同一文件仍按原版倒序。

两种附加缓冲分别保存在 `.spz2` 的 `shapez2-performance-bugfix/space-fluid-port-buffers-v1.bin` 和 `shapez2-performance-bugfix/controlled-signal-inputs-v1.bin`。原版可正常打开同一份存档，原版重存时会省略这两个可选条目。

采矿机的出口缓存是运行时队列，最多保留三件已经开采的图形。出口恢复后按接收端能接收的节拍补料。清空建筑会一起清空队列，存档重读从空队列开始。

跳板出口根据当前传送带速度控制连续交付间隔。在途货物沿用原版存档数据。运行时节拍随清空操作重置，载入或重连时用下游车道的可用空间确定首件交付边界。

创建地图沿用 `DefaultMapGenerator.Generate` 的 `while (k > 100)`，因此调整密度时仍按原版规则计算簇数。同一个种子与生成参数会得到相同的地图资源。

补丁代码见 [Optimizations/](Optimizations) 和 [BugFixes/](BugFixes)，计时和对照采样入口见 [Diagnostics/](Diagnostics)。
