# Shapez 2 模组

本目录包含 Shapez 2 Performance 的 C# 源码，以及发布到 Thunderstore 和 Steam 创意工坊的脚本。在 r2modman 中使用 BepInEx 安装性能模组。[安装与使用](Shapez2Performance/README.md)

## 发布到 Thunderstore

在仓库根目录运行。准备 Node.js 22.18.0 或更高版本和 .NET SDK，把 `Shapez2ManagedDir` 设为游戏的 `Managed` 目录。用 `dotnet tool install -g tcli` 安装 Thunderstore CLI，并确认 `tcli` 位于 `PATH`。[Thunderstore CLI](https://github.com/thunderstore-io/thunderstore-cli)

```powershell
node shapez2/publish.mjs pack-thunderstore --team MyTeam
node shapez2/publish.mjs publish-thunderstore --team MyTeam
```

`pack-thunderstore` 生成 ZIP。`publish-thunderstore` 还会上传，运行前将所选团队的服务账号令牌设为 `TCLI_AUTH_TOKEN`。两条命令都从项目文件读取版本并执行 Release 构建，输出到 `build/shapez2-publish/thunderstore-*/out/`。可用 `--icon` 换成自备的 256×256 PNG。上传成功后，TCLI 会输出下载地址。

## 发布到 Steam 创意工坊

创意工坊包由游戏的 `IMod` 加载器启动。设置 `Shapez2ManagedDir` 指向游戏的 `Managed` 目录，设置 `Shapez2HarmonyXPath` 指向订阅得到的 `0Harmony.dll`，然后运行 `pack-workshop`。输出的 `content/` 只包含模组 DLL 和游戏清单，玩家的 HarmonyX 由创意工坊前置提供。[HarmonyX](https://steamcommunity.com/sharedfiles/filedetails/?id=3720742050)

发布时安装 SteamCMD 并加入 `PATH`，或用 `SHAPEZ2_STEAMCMD` 指定可执行文件的完整路径。在 `SHAPEZ2_STEAM_USER` 中设置 Steam 登录名。首次登录按 SteamCMD 提示验证。[SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD)

```powershell
node shapez2/publish.mjs pack-workshop
node shapez2/publish.mjs publish-workshop --content '打包输出的content目录' --item 3846106096 --notes '本次更新说明'
```

Shapez 2 Performance 的 Workshop 条目 ID 为 `3846106096`。更新时保留网站侧标题、描述和可见性。为其他模组新建条目时使用 `--item 0` 和 `--preview` 创建私密条目，并登记清单对应的必需物品。上传结果不明确时先核对页面和 `build/shapez2-publish/workshop-*/item.vdf`，已有条目继续用原 ID。[Shapez 2 Performance 条目](https://steamcommunity.com/sharedfiles/filedetails/?id=3846106096)
