# Shapez 2 模组

本目录包含 Shapez 2 Performance 的 C# 源码，以及交付 QQ 群、Thunderstore 和 Steam 创意工坊的脚本。[安装与使用](Shapez2Performance/README.md)

## QQ群交付

在 Windows 上准备 Node.js 22.18.0 或更高版本、.NET SDK 和本机 QQBot。提交改动后，从仓库根执行：

```powershell
$env:Shapez2ManagedDir = 'D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
node shapez2/publish.mjs deliver-qq
```

命令用 Release 构建 BepInEx 插件，将 `Shapez2Performance-<版本>.zip` 发到 QQ 群 `1163635014` 的 `s2-萌泪开发的模组` 文件夹，并用当前提交的标题和正文发送更新说明。相同内容会跳过重复上传。ZIP 和本次回执留在 `build/shapez2-publish/qq-*/`；交付失败时仍可取用 ZIP。超时先核对群文件和通知，再决定是否重试。

只需要生成 ZIP 时用 `node shapez2/publish.mjs pack-qq`。群包供 BepInEx 用户手动安装；Git 推送、Thunderstore 和创意工坊各走独立流程。

## 发布到 Thunderstore

在 Windows 上从仓库根目录运行。准备 Node.js 22.18.0 或更高版本和 .NET SDK，把 `Shapez2ManagedDir` 设为游戏的 `Managed` 目录。用 `dotnet tool install tcli --version 0.2.4 --tool-path build/shapez2-publish/tools` 安装项目本地的 Thunderstore CLI。脚本也支持 `PATH` 中的 `tcli`。[Thunderstore CLI](https://github.com/thunderstore-io/thunderstore-cli)

```powershell
node shapez2/publish.mjs pack-thunderstore --team MengLei
node shapez2/publish.mjs publish-thunderstore --team MengLei
```

两条命令都从项目文件读取版本并执行 Release 构建，ZIP 在 `build/shapez2-publish/thunderstore-*/out/`。可用 `--icon` 指定 256×256 PNG 图标。

`publish-thunderstore` 和 DSP 的 `AfterBuildEvent` 共用 Windows 环境变量 `THUNDERSTORE_API_TOKEN`。脚本优先读用户环境，再读系统环境，并把令牌传给 TCLI 子进程。上传前检查精确版本是否已存在，并沿用现有的 Shapez 2 社区分类。上传后核对版本激活状态和社区分类。脱敏回执保存在同一构建目录的 `receipt.json`。

## 发布到 Steam 创意工坊

创意工坊包由游戏的 `IMod` 加载器启动，`content/` 只包含模组 DLL 和游戏清单，玩家的 HarmonyX 由创意工坊前置提供。[HarmonyX](https://steamcommunity.com/sharedfiles/filedetails/?id=3720742050)

在 Windows x64 上准备 Node.js 22.18.0 或更高版本和 .NET 10 SDK，并登录拥有条目的 Steam 客户端。`Shapez2ManagedDir` 指向游戏的 `Managed` 目录，打包时用 `Shapez2HarmonyXPath` 指向订阅所得的 `0Harmony.dll`。

Steam 创意工坊更新日志（`--notes` / Change Notes）必须遵守以下固定格式：首行写版本号 `vx.x.x`，空一行用 `- ` 列表写英文改动，再空一行用 `- ` 列表写内容一致的简体中文改动。

```powershell
$env:Shapez2ManagedDir = 'D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
$env:Shapez2HarmonyXPath = 'D:/Steam/steamapps/workshop/content/2162800/3720742050/0Harmony.dll'
$notes = @'
v1.0.5

- English change 1.
- English change 2.

- 中文改动 1。
- 中文改动 2。
'@
node shapez2/publish.mjs publish-workshop --notes $notes
```

命令默认重新打包、上传到条目 `3846106096`，并把英文和简体中文介绍一起更新。`--content` 复用 `pack-workshop` 已生成的目录直接上传，`--item` 指定其他已有条目，`--preview` 顺带更换封面，`--notes` 写创意工坊更新说明。只需要内容目录时仍可单独运行 `node shapez2/publish.mjs pack-workshop`。[横版封面](workshop-preview.png)

首次发布前可加 `--dry-run`。它会编译上传工具、校验包和双语文件，再通过 Steam 客户端只读查询两种语言的标题、可见性和必需物品。两份介绍都须使用 UTF-8、LF 换行，Steam 对每份文件的上限为 8,000 UTF-8 字节。

介绍有变化时，工具会把该语言的标题和介绍一并提交，随后无缓存回读核对两页的全文、标题、可见性和必需物品。标题默认沿用线上内容，可用 `--title-en` 或 `--title-zh` 补填或修改。

只更新介绍时运行 `node shapez2/publish.mjs update-workshop-descriptions`。该命令也支持 `--item`、`--dry-run`、`--title-en` 和 `--title-zh`，只编译上传工具。

创意工坊介绍使用 Steam BBCode，分别维护在 [英文介绍](Shapez2Performance/workshop-description.en.txt) 和 [简体中文介绍](Shapez2Performance/workshop-description.zh-CN.txt)。游戏内模组列表的短介绍来自 [Workshop 清单](Shapez2Performance/workshop-manifest.json)。

`build/shapez2-publish/workshop-*/receipt.json` 记录包文件、上传确认与回读结果。结果不明确时，先核对工坊页面与回执。模组内容已上传时，可用 `update-workshop-descriptions` 补齐介绍。[Shapez 2 Performance 条目](https://steamcommunity.com/sharedfiles/filedetails/?id=3846106096)

### 改用 SteamCMD

使用 SteamCMD 时加 `--steamcmd`，更新日志沿用上面的双语 `$notes`。

```powershell
$env:SHAPEZ2_STEAM_USER = 'Steam 登录名'
node shapez2/publish.mjs publish-workshop --steamcmd --content '打包输出的content目录' --item 3846106096 --notes $notes
```

这条路径用 `SHAPEZ2_STEAM_USER` 指定 Steam 登录名，`SHAPEZ2_STEAMCMD` 可选地指定可执行文件完整路径，否则使用 `PATH` 中的 `steamcmd`。这条路径负责上传模组内容与更新说明。分语言介绍用 `update-workshop-descriptions` 或网页分页更新。为其他模组新建条目时用 `--item 0` 和 `--preview` 创建私密条目，并登记清单对应的必需物品。首次登录按 SteamCMD 提示验证。[SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD)
