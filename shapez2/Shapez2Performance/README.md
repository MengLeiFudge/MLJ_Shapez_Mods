# Shapez 2 Performance

减少 Shapez 2 读档、保存、拖动大型蓝图和批量建拆时的等待，也减少大工厂运行时准备模拟图的开销。蓝图库按需读取，大型平台蓝图先画占地并保留指针附近的方向提示，密集电线和管网的建拆会合并处理。

适用版本为 Shapez 2 `1.2.0-rc3`。

- **Steam 创意工坊**：订阅模组与 [HarmonyX](https://steamcommunity.com/sharedfiles/filedetails/?id=3720742050) 及其所需前置，再启动游戏。[创意工坊订阅](https://steamcommunity.com/sharedfiles/filedetails/?id=3846106096)
- **Thunderstore**：在 r2modman 的 Shapez 2 配置中安装 `MengLei-Shapez2Performance`，与 BepInEx 一起启用，再从该配置启动游戏。[Thunderstore 下载](https://thunderstore.io/c/shapez-2/p/MengLei/Shapez2Performance/)

## 实测

使用 Shapez 2 `1.2.0-rc3` 的存档副本和固定蓝图样本采样。巨型蓝图含 7,735 个平台、439,539 座建筑，旧档 `v215` 含 415 个平台、296,902 座建筑。

| 操作 | 原版或原版路径 | 启用对应优化 |
| --- | ---: | ---: |
| 进入有大型蓝图库的沙盒，直到首次游戏更新 | 19.81–19.95 秒 | **2.57–2.73 秒** |
| 加载旧档 `v215`，直到首次游戏更新 | 63.77–76.51 秒 | **约 14–15 秒** |
| 旧档 `v215` 手动保存，直到写入磁盘 | 1.89 秒 | **1.45 秒** |
| 旧档 `v215` 同步保存 | 1.39 秒 | **0.98 秒** |
| 首次 Ctrl+V 粘贴巨型蓝图，直到预览可用 | 2.38 秒 | **0.98 秒** |
| 拖动巨型平台蓝图，最长一次游戏更新 | 2.03 秒 | **30–39 毫秒** |
| 确认放置巨型蓝图 | 142.38 秒 | **约 11 秒** |
| 导出巨型蓝图 | 4.77 秒 | **0.57 秒** |
| 放置单平台的 8,748 段十字电线 | 8.05 秒 | **0.36–0.40 秒** |
| 主动拆除同一张电线蓝图 | 65.45 秒 | **94–96 毫秒** |
| 放置 8,748 段管道的 `0010 Pipe Remove Test` | 4.99 秒 | **0.51 秒** |
| 放置 8,746 座建筑的 `0011 Color System Remove Test` | 13.03 秒 | **0.49 秒** |

旧档加载、巨型蓝图粘贴、拖动、放置和导出汇总同一样本在不同轮次的记录。粘贴对照走原版同步入口，保存、密集电线和管网使用关闭对应优化的对照。文件系统、蓝图库规模、蓝图布局、镜头和垃圾回收都会影响耗时。

持续运行另用 `v13` 存档副本（5,484 个平台、332,951 座建筑）对照。同一构建、同一镜头、1 倍速，预热 10 秒后采样 30 秒；两组只切换模拟簇快照优化。

| 指标 | 原版快照 | 复用快照 |
| --- | ---: | ---: |
| FPS / 世界模拟 UPS | 34.90 / 34.87 | **45.23 / 45.23** |
| 帧耗时 P95 | 63.37 毫秒 | **43.88 毫秒** |
| 世界图准备均值 | 6.54 毫秒 | **1.34 毫秒** |
| 预测图准备均值 | 5.73 毫秒 | **1.01 毫秒** |

同一份 `v13` 存档还用于对照大型世界模拟簇并行。保留其余优化，只切换大簇并行开关。密集近景的 30 秒采样中，约 8 万节点的大簇更新 P95 从 **36.09 毫秒降到 13.54 毫秒**，整帧 P95 从 **40.83 毫秒降到 18.35 毫秒**，平均帧率从 **53.98 升到 80.30 FPS**。

在 35.9 万建筑的 CMAM 存档中，单独对照大簇分块策略。约 12.1 万节点的簇从 8 条并行支路扩到 20 条，单簇更新 P95 从 **30.36 毫秒降到 18.25 毫秒**。

同一 CMAM 近景再单独对照主干中的独立分支。加入一个并行阶段后，整簇更新 P95 从 **18.54 毫秒降到 12.24 毫秒**，整帧 P95 从 **18.28 毫秒降到 12.88 毫秒**，平均帧率从 **99.67 升到 110.96 FPS**。

同一存档保留 35.9 万建筑的选区时，区块索引让近景从 **9.89 升到 22.89 FPS**，远景从 **13.64 升到 25.26 FPS**。连续拖动时，单层框选的整帧 P95 从 **186 降到 122 毫秒**，全层框选从 **254 降到 125 毫秒**。对照组保留此前的选区优化，两组都单独记录首次建立索引的耗时。

同一 CMAM 样本保持视角和选区时，复用绘制数据让近景选区绘制均值从 **29.23 降到 18.80 毫秒**，远景从 **16.89 降到 7.81 毫秒**。拆除一座建筑后首次框选，单层从 **290 降到 19 毫秒**，全层从 **159 降到 31 毫秒**。

<details>
<summary>其他对照与样本差异</summary>

- `v13` 单独对照模拟簇排序、预测地图初始化和状态数据块写入，读档到首次更新从 19.50 降到 18.03 秒，自动保存的主线程用时从 1.03 降到 0.32 秒。自动保存使用游戏现有流程，后台写盘另计。
- CMAM 大蓝图整片放置、只拆建筑、撤销只拆后的预测队列，累计处理耗时分别从 64.38、105.94、110.44 秒降到 32.46、50.13、36.39 秒。两组使用相同的每帧队列预算，累计耗时只计实际处理时间。
- CMAM 蓝图含 358,707 座建筑。撤销只拆建筑的动作，两轮同条件对照分别从 7.30 降到 6.81 秒、从 7.33 降到 6.86 秒。采样在编辑计时前主动回收。
- CMAM 更早一次与原版框选的对照中，单层和全层拖动的整帧 P95 分别从 880 降到 185 毫秒、从 1,996 降到 257 毫秒。保持选区时，近景从 1,599 降到 98 毫秒，远景从 432 降到 81 毫秒。
- 巨型蓝图在两组均于计时前主动回收时，放置从 13.24 秒降到 10.93 秒，重做从 11.64 秒降到 10.09 秒，只拆建筑从 5.97 秒降到 5.79 秒，整平台拆除从 6.75 秒降到 6.63 秒。对照组保留此前的优化。
- `0020 Wire Remove Test` 最大的连通电线网有 2,916 段。开启占地索引后，游戏的「选中相连建筑」从 438 毫秒降到 11.5 毫秒。
- `0021 High-frequency Circuit Stress Test` 有 25 个平台、120,000 座建筑，含许多小信号网。该轮放置从 3.03 秒降到 2.82 秒，主动拆除从 1.91 秒增到 2.07 秒。两组均通过撤销、重做和存档重读。
- 一份仅 35 KB 的蓝图有 20,000 座分散的建筑，显示全部细节时移动峰值约 178 毫秒。近景细节按平台数和建筑数判断。

</details>

## 游戏里的变化

- **蓝图库**在打开目录时读取列表，选中蓝图后再读正文。v4 及更早格式先显示通用图标。较大的蓝图在后台解析，点选或粘贴后可按 Esc 取消等待。同一局重复粘贴上一份大型平台蓝图时会复用导入结果。
- **平台蓝图**在近景移动时，小蓝图保留建筑和传送带输入、输出箭头。大蓝图在指针下的平台显示箭头，可在停稳后补画建筑；特别密集的平台只画指针所在区块的箭头。旋转或镜像时，箭头随蓝图更新。平台标红可能表示平台摆不下，也可能表示内部有超层或未解锁的建筑。确认时按游戏的规则摆放可用部分。
- **大型建筑选区与纯建筑蓝图**按区块和镜头绘制，画面边缘的接口帽仍按占用格遮挡。已确认的选区在镜头停稳时复用可见模型和方向提示占地，箭头随游戏配置、连接和动画更新。拖动框选会复用范围未变的区块，小批量建拆只刷新受影响的区块。
- **建造和拆除**会合并部分模拟更新，包括密集电线、整段传送带和密集区块内的渲染注销。撤销大批量建筑拆除时减少重建和状态查询开销。旧蓝图里的火车卸货站或转运站缺少筛选配置时，使用该站的游戏默认值。
- **工厂运行**时复用未变化的模拟簇列表，合流器预测减少临时列表。大型世界簇缓存按原顺序排列的更新对象。可切分的世界簇先更新串行主干，再并行处理单向信号分支。主干内若有足够大的独立分支，会在末端分支前增加一次并行更新。各部分沿用原来的步长，跨簇端口仍由游戏的并发缓冲处理。单线程模拟和物品流动预测沿用原版调度。
- **太空传送带**堵塞时保留已接收的货物，等下游空出来再送走。卸货站的解包频率和每次模拟时长沿用原版。
- **读档和大型编辑后的预测更新**使用可复用的数组为模拟簇排序，保留原有节点更新顺序和分裂顺序。预测地图初始化时可复用基础地图的占地索引内容。
- **保存**减少主线程写入建筑状态的开销，并使用更快的 ZIP 压缩。存档可能略大，退出时会等已提交的保存写完。
- **退出到桌面**时，模组会提前注销 Unity 的 Windows 辅助功能接口，避免窗口销毁时崩溃。此修复适用于已验证的 Windows 版 Unity 6000.3.19f1。

## 构建和安装

手动构建需要 .NET SDK 和游戏的 `Managed` 目录。在仓库根目录运行，按实际安装位置替换路径。

```powershell
$env:Shapez2ManagedDir = 'D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
dotnet build shapez2/Shapez2Performance/Shapez2Performance.csproj -c Release
```

将 `shapez2/Shapez2Performance/bin/Release/netstandard2.1/Shapez2Performance.dll` 放入启用了 BepInEx 5 的 r2modman 配置的 `BepInEx/plugins/`，并从该配置启动游戏。使用手动构建时，移出同一配置里的其他版本。

## 读日志

日常启动默认关闭分段计时。手动排查时加 `--mlj-perf-profile`，现有的 `--mlj-perf-save=...` 对照采样也会自动开启。只测操作完成时间、不接入分段测点时，加 `--mlj-perf-no-profile`。

在 r2modman 配置的 `BepInEx/LogOutput.log` 搜索 `Shapez 2 Performance` 和 `[perf`。`InitWorld` 记录世界恢复，`SaveCurrent` 和 `WriteSaveArchive` 分别记录保存与 ZIP 写入，`Tick` 记录游戏更新中的预览、地图绘制和编辑。排查卡顿时看 `单次最大`。`总计` 含子阶段，`自身` 扣除了已记录的直接子阶段。

排查退出到桌面时，可加 `--mlj-perf-exit-timing` 只记录退出阶段。`QuitCallback` 记录游戏的退出回调，`DisposeSession` 记录会话清理，`AnalyticsQuit` 记录统计 SDK 的收尾等待。`[exit timing]` 带有 UTC 时间戳。对照时，每次只切换一个参数。

| 参数 | 作用 |
| --- | --- |
| `--mlj-perf-original-exit-gc` | 保留会话清理末尾的强制回收，`DisposeSessionGc` 记录耗时 |
| `--mlj-perf-original-exit-unpatch` | 退出进程时仍逐个移除 Harmony 补丁 |
| `--mlj-perf-original-exit-uia` | 恢复 Unity 自己的 Windows 辅助功能清理，受影响的 Unity 构建可能在退出时崩溃 |
| `--mlj-perf-original-exit-analytics` | 保留 GameAnalytics 主线程固定等待 1.5 秒的行为 |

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
| 读档与预测批次、模拟图排序 | `--mlj-perf-original-load-batches`、`--mlj-perf-original-graph` |
| 模拟簇排序时的临时集合归还与单节点快路径 | `--mlj-perf-original-graph-scratch-disposal`、`--mlj-perf-original-graph-single-node` |
| 模拟簇使用原版哈希集合遍历 | `--mlj-perf-original-graph-traversal` |
| 预测地图逐建筑、逐平台重建占地索引 | `--mlj-perf-original-prediction-layout-copy` |
| 大型世界模拟簇的并行更新 | `--mlj-perf-original-mega-cluster-parallel` |
| 大簇从节点逐个读取更新对象 | `--mlj-perf-original-mega-node-loop` |
| 大簇保留原先的串行主干与一次并行更新 | `--mlj-perf-original-mega-main-stages` |
| 大范围框选的命中计算与区块缓存 | `--mlj-perf-original-building-selection-area` |
| 大型建筑选区与纯建筑蓝图的分桶绘制 | `--mlj-perf-original-building-selection-draw` |
| 局部建拆后整张重建框选缓存 | `--mlj-perf-original-building-selection-invalidation` |
| 已确认选区每帧重新整理模型与方向提示占地 | `--mlj-perf-original-confirmed-selection-draw` |
| 蓝图库、剪贴板导入、平台预览 | `--mlj-perf-original-blueprint-library`、`--mlj-perf-original-clipboard-paste`、`--mlj-perf-original-platform-preview` |
| 存档 ZIP 压缩、解压和缓冲 | `--mlj-perf-original-save-compression`、`--mlj-perf-original-save-archive-buffers` |
| 保存状态数据块的长度回填 | `--mlj-perf-original-save-blob-writing` |
| 平台建筑合批、拆除及渲染缓存 | `--mlj-perf-original-platform-batches`、`--mlj-perf-original-blueprint-removal`、`--mlj-perf-original-platform-render-cache` |
| 平台放置和拆除的撤销数据、整拆时的选区 | `--mlj-perf-original-platform-action-overhead` |
| 独立批量建筑创建与撤销列表、建筑状态恢复 | `--mlj-perf-original-bulk-building-placement`、`--mlj-perf-original-bulk-building-restore` |
| 传送带批量建造和整条拆除 | `--mlj-perf-original-conveyor-placement`、`--mlj-perf-original-conveyor-removal` |
| 密集区块的模拟和预测渲染、建筑动画注销 | `--mlj-perf-original-render-removal` |
| 信号线路更新、放置、拆除、选中相连建筑 | `--mlj-perf-original-signal-building-changes`、`--mlj-perf-original-signal-network-placement`、`--mlj-perf-original-signal-network-removal`、`--mlj-perf-original-signal-network-tiles` |

`--mlj-perf-original-mega-cluster-plan` 保留并行更新，切回此前的模拟类型白名单和分块上限。

<details>
<summary>细分对照开关</summary>

| 恢复原版的部分 | 游戏启动参数 |
| --- | --- |
| 蓝图编码与解码、建筑定义占地检查 | `--mlj-perf-original-blueprint-codec`、`--mlj-perf-original-blueprint-building-checks` |
| 平台裁剪、区块建筑索引 | `--mlj-perf-original-island-culling-index`、`--mlj-perf-original-island-building-list` |
| 放置检查、动画、撤销数据与计数通知 | `--mlj-perf-original-building-edit-overhead`、`--mlj-perf-original-building-count-notifications` |
| 建筑事件和编辑时的建筑模型查找 | `--mlj-perf-original-map-building-models` |
| 信号和管网端口、管网与传送带占地 | `--mlj-perf-original-signal-connector-index`、`--mlj-perf-original-fluid-connector-index`、`--mlj-perf-original-network-occupancy` |
| 管网合批与单端口模拟 | `--mlj-perf-original-fluid-networks`、`--mlj-perf-original-fluid-tick-allocation` |
| 模拟分簇、模拟更新的簇快照 | `--mlj-perf-original-platform-cluster-split`、`--mlj-perf-original-cluster-update-snapshots` |
| 太空传送带堵塞处理 | `--mlj-perf-original-fast-belt-cargo` |
| 信号网络更新末尾的空循环、完整视锥检测 | `--mlj-perf-original-signal-tick-loop`、`--mlj-perf-original-frustum-bounds` |
| 合流器的物品流动预测 | `--mlj-perf-original-merger-predictions` |
| 模拟节点断开时的空闲端口登记 | `--mlj-perf-original-free-connector-registration` |
| 信号和管网的建筑通知筛选 | `--mlj-perf-original-network-building-observers` |

</details>

细分对照还可加 `--mlj-perf-no-clipboard-cache`、`--mlj-perf-original-building-restore`、`--mlj-perf-original-restore-building-models` 或 `--mlj-perf-original-platform-layout-delete`。`--mlj-perf-light-preview` 会在预览至少 10,000 座建筑的平台蓝图时暂停物品流动预测。

按目录浏览蓝图、选中后再读正文的做法参考了《戴森球计划》。平台蓝图也沿用先看占地、确认时再处理完整放置的思路。
