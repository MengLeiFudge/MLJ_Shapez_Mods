# Shapez 2 模组开发

## 概览

C# 性能模组共用 Harmony 补丁和采样逻辑，由 BepInEx 或游戏原生加载器启动。Node.js 脚本负责发行包。

## 结构

```text
shapez2/
├── Shapez2Performance/     同一程序集内的补丁与采样
├── workshop-uploader/      本地 Steam 客户端上传工坊条目的 C# 辅助程序
├── publish.mjs
├── qq-publish.mjs          QQBot 目录查询、请求与回执
└── thunderstore-icon.png
```

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 插件补丁与性能测点 | [性能插件指引](Shapez2Performance/AGENTS.md) | 蓝图库、平台编辑、采样 |
| QQ 群交付 | `publish.mjs` 的 `packQq`、`qq-publish.mjs`、[群交付命令](README.md#qq群交付) | Release 包和提交说明发群；从回执确认文件及通知 |
| Thunderstore 打包与发布 | `publish.mjs` 的 `thunderstore` | Release 编译，MSBuild 读取 `Version` 与 `TargetPath`，TCLI 生成安装包 |
| Steam 创意工坊打包与发布 | `publish.mjs` 的 `packWorkshop`、`workshop`、`workshop-uploader/` | 构建原生入口，经本机 Steam 客户端上传内容并同步分语言标题与介绍 |
| 渠道命令与环境变量 | [发布说明](README.md#发布到-thunderstore) | 从仓库根运行，按渠道准备相应工具 |

## 代码地图

| 符号 | 类型 | 位置 | 引用 | 作用 |
| --- | --- | --- | --- | --- |
| `PerformanceRuntime` | 生命周期 | `Shapez2Performance/PerformancePlugin.cs` | `PerformancePlugin`、`WorkshopMod` | 安装补丁，推进主线程工作并释放资源 |
| `TimingProbe` | 计时类 | `Shapez2Performance/Diagnostics/TimingProbe.cs` | `PerformanceRuntime.Start` | 记录阶段耗时 |
| `LoadBenchmark` | 采样类 | `Shapez2Performance/Diagnostics/LoadBenchmark.cs` | `PerformanceRuntime.Start` | 驱动读档和蓝图对照流程 |
| `PlatformFootprintPreview` | 补丁类 | `Shapez2Performance/Optimizations/Blueprints/PlatformFootprintPreview.cs` | `PerformanceRuntime.InstallOptimizations`、`PlatformDetailPreview` | 管理占地预览与确认边界 |
| `BlueprintSelectionLoad` | 调度类 | `Shapez2Performance/Optimizations/Blueprints/BlueprintSelectionLoad.cs` | `OnDemandBlueprintLibrary`、`PerformanceRuntime.Update` | 接回后台解析完成的蓝图 |
| `thunderstore`、`workshop` | 函数 | `publish.mjs` | 同文件命令分发 | 处理两个渠道的产物格式与工坊回执 |

## 约定

- 收到优化或审核清单后，逐项处理并验证后再交付。任何补丁或逻辑改动完成后，必须复核实际作用范围（对照阈值、常规路径、原版 UI/预览/快捷键与下游行为），确认未误伤原本正常的功能；确有必要调整原版行为的改动须同步写明到 `Shapez2Performance/README.md` 的「原版修改与 Bug 修复」表。提交后用 `deliver-qq` 发群，推送和商店发布按当轮要求执行。
- Thunderstore 包供 BepInEx 使用，版本取自项目配置。`pack-thunderstore` 生成 ZIP，`publish-thunderstore` 随后上传。
- Workshop 由 `pack-workshop` 生成游戏原生模组目录，清单声明游戏加载所需的前置。创建条目时还需登记 Steam 页面上的必需物品，订阅时 Steam 据此提示安装。
- 创意工坊使用仓库的 `publish-workshop` 发布模组并更新双语介绍，禁止临时编写上传脚本。介绍源文件、8,000 UTF-8 字节上限和环境配置见 [发布说明](README.md#发布到-steam-创意工坊)。上传失败或结果不明确时先核对条目与 `build/shapez2-publish/workshop-*/receipt.json`，只补介绍用 `update-workshop-descriptions`。
- Steam 创意工坊更新日志（`--notes` / Change Notes）必须采用固定模板：首行写版本号 `vx.x.x`，空一行后用 `- ` 列表写英文改动，再空一行后用 `- ` 列表写内容一致的简体中文改动（见 [发布说明](README.md#发布到-steam-创意工坊)）。

## 禁止事项

- BepInEx DLL 不能直接作为官方 Workshop 模组上传。先核对官方清单与加载器。
- SteamCMD 兼容路径必须显式加 `--steamcmd`，分语言介绍用 `update-workshop-descriptions`。回执或 VDF 未确认时先核对创意工坊条目，再决定是否重试。

## 独特风格

- 游戏程序集通过 `Shapez2ManagedDir` 作为编译引用，插件包只带需要安装的插件及说明等发行文件。
- `PerformanceRuntime.Start` 分别调用 `InstallOptimizations` 与 `InstallBugFixes` 注册优化和修复。两个渠道的发布清单和 BepInEx 插件版本统一取 `Shapez2Performance/Shapez2Performance.csproj` 的 `Version`。

## 命令

从仓库根运行。编译与 Thunderstore 打包前配置 `Shapez2ManagedDir`。

| 用途 | 命令或入口 |
| --- | --- |
| 编译 | `dotnet build shapez2/Shapez2Performance/Shapez2Performance.csproj -c Release` |
| Thunderstore 包 | `node shapez2/publish.mjs pack-thunderstore --team <团队名>` |
| 工坊上传（含分语言介绍） | `node shapez2/publish.mjs publish-workshop --notes <英中双语更新日志>`，先加 `--dry-run` 试跑 |
| 只更新工坊分语言介绍 | `node shapez2/publish.mjs update-workshop-descriptions` |
| 本地构建、打包并发 QQ 群 | `node shapez2/publish.mjs deliver-qq` |
| 发布 | [Thunderstore](README.md#发布到-thunderstore)、[Steam 创意工坊](README.md#发布到-steam-创意工坊) |
| 安装和启动 | [插件安装](Shapez2Performance/README.md#安装)、[手动构建](Shapez2Performance/DIAGNOSTICS.md#构建和安装) |

## 注意

- 补丁使用游戏内部方法和私有字段。Steam 更新后，先核对安装程序集和反编译快照是否对应。

## 游戏反编译源码

本机的 C# 反编译源码位于 `D:\project\shapez\DecompiledSource`，与本仓库同级，按程序集名分目录。例如 `Game.Content.Features.dll` 对应 `Game.Content.Features/`。核对游戏内部类型、方法签名或 Harmony 补丁时，使用与 `Shapez2ManagedDir` 指向的程序集同版本的源码。

Steam 更新游戏后，用 Git Bash 从安装目录重新导出。已验证的 `ilspycmd` 版本为 `9.1.0.7988`。Steam 库在其他位置时，将 `managed` 改为实际的 `Managed` 目录。

```bash
(
  set -e
  shopt -s nullglob
  managed='D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
  stage='D:/project/shapez/DecompiledSource.refresh'
  dlls=("$managed"/*.dll)
  if ((${#dlls[@]} == 0)); then
    printf '在 %s 找不到程序集\n' "$managed" >&2
    exit 1
  fi

  mkdir -- "$stage"
  for dll in "${dlls[@]}"; do
    name=${dll##*/}
    name=${name%.dll}
    ilspycmd --disable-updatecheck -p -r "$managed" -o "$stage/$name" "$dll"
    test -s "$stage/$name/$name.csproj"
  done
)
```

导出成功后，把旧 `DecompiledSource` 移到本仓库的 `.codex/trash/`，再把 `DecompiledSource.refresh` 改名为 `DecompiledSource`。如果旧目录里有 `_TextAssets`，将它移入新目录。其中的 JSON 来自游戏的 `resources.assets`。
