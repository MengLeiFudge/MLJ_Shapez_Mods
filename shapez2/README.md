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

创意工坊包由游戏的 `IMod` 加载器启动。设置 `Shapez2ManagedDir` 指向游戏的 `Managed` 目录，设置 `Shapez2HarmonyXPath` 指向订阅得到的 `0Harmony.dll`，然后运行 `pack-workshop`。输出的 `content/` 只包含模组 DLL 和游戏清单，玩家的 HarmonyX 由创意工坊前置提供。[HarmonyX](https://steamcommunity.com/sharedfiles/filedetails/?id=3720742050)

发布时安装 SteamCMD 并加入 `PATH`，或用 `SHAPEZ2_STEAMCMD` 指定可执行文件的完整路径。在 `SHAPEZ2_STEAM_USER` 中设置 Steam 登录名。首次登录按 SteamCMD 提示验证。[SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD)

```powershell
node shapez2/publish.mjs pack-workshop
node shapez2/publish.mjs publish-workshop --content '打包输出的content目录' --item 3846106096 --notes '本次更新说明'
```

更新创意工坊封面时，在发布命令中加 `--preview ./shapez2/workshop-preview.png`。[横版封面](workshop-preview.png)

创意工坊页面的英文和简体中文介绍均使用 Steam BBCode，分别保存在 [英文介绍](Shapez2Performance/workshop-description.en.txt) 和 [简体中文介绍](Shapez2Performance/workshop-description.zh-CN.txt)（每份均控制在 Steam 8,000 UTF-8 字节上限内，与 [README](Shapez2Performance/README.md) 保持一致的双表结构，供更新版本时手动粘贴到创意工坊网页的对应语言分页）。游戏内模组列表的短介绍来自 [Workshop 清单](Shapez2Performance/workshop-manifest.json)。

Shapez 2 Performance 的 Workshop 条目 ID 为 `3846106096`。`publish-workshop` 只上传模组程序集与清单，保留网站侧标题、分语言介绍和可见性。为其他模组新建条目时使用 `--item 0` 和 `--preview` 创建私密条目，并登记清单对应的必需物品。上传结果不明确时先核对页面和 `build/shapez2-publish/workshop-*/item.vdf`，已有条目继续用原 ID。[Shapez 2 Performance 条目](https://steamcommunity.com/sharedfiles/filedetails/?id=3846106096)
