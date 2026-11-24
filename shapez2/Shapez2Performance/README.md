# Shapez 2 性能计时

BepInEx 插件使用 Harmony 记录读档、大蓝图预览、放置和拆除的耗时。安装后从 r2modman 启动游戏，在当前 profile 的 `BepInEx/LogOutput.log` 中查找 `Shapez 2 Performance` 和 `[perf`。插件启动时会输出游戏版本、命中方法和程序集 MVID。遇到 `跳过` 或 `接入失败` 时，保留该行和对应程序集版本，核对测点是否适用于当前游戏版本。

## 构建和安装

需要 .NET SDK、本机 Shapez 2 的 `Managed` 目录，以及安装了 BepInEx 5 的 Shapez 2 r2modman profile。编译引用通过 `BepInEx.Core` NuGet 包取得。可在 PowerShell 从仓库根目录执行以下命令，把路径替换为实际安装目录。

```powershell
dotnet build shapez2/Shapez2Performance/Shapez2Performance.csproj -c Release '-p:Shapez2ManagedDir=D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
```

也可在启动编辑器或语言服务器前，将 `Shapez2ManagedDir` 环境变量设为同一个 `Managed` 路径。

将 `shapez2/Shapez2Performance/bin/Release/netstandard2.1/Shapez2Performance.dll` 放入该 profile 的 `BepInEx/plugins/`。结束采样后可从 profile 移除该 DLL。

## 读日志

| 记录 | 包含的测点 |
|---|---|
| `ReadFile` | 存档读取、ZIP 解压 |
| `InitWorld` | 游戏模式、资源区块、平台与建筑、模拟图、火车和货物 |
| `InitHud` | HUD 初始化与蓝图库刷新 |
| `Tick` | 每局每 240 次更新输出一次。包含模拟收尾、地图绘制、预览计算与绘制、提交放置、执行增删 |

`总计` 包含同线程内的子阶段。`自身` 已扣除记录到的直接子阶段。`单次最大` 是这一行对应方法的最长一次调用。`Tick` 的 `总计` 和 `单次最大` 分别是游戏更新方法的累计耗时和最长一次调用耗时。渲染初始化跨异步等待，查看原游戏 `Player.log` 中的 `Init_7_Rendering`。可另行记录点击到可操作的时间，和日志中的 `Prepare` 阶段对照。

## 对照采样

1. 保持游戏版本、模组清单和相机条件相同。分别打开新档和同一个旧快照，再比较同进程重读与退出游戏后重读。每种条件取多次。
2. 用存档副本在相同位置预览同一张大蓝图。分开记录移动预览、点击落地、拆除。每个动作后等到相应的 `Tick` 汇总出现。
3. 在拆除后记录同会话的表现。将世界保存到副本后重启再读，比较 `InitWorld`、`FinishLogic` 和 `DrawMap`，以及原版性能图上的帧耗时。控制台命令 `debug.performance-chart` 可切换原版性能图。
