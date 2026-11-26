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

创意工坊使用游戏自带的模组加载器。准备符合官方示例的已构建模组目录，内含 `manifest.json` 和它列出的程序集。性能模组的 BepInEx 安装包见上方 Thunderstore 小节。[官方模组示例](https://github.com/tobspr-games/shapez2-mod-samples)

安装 SteamCMD 并加入 `PATH`，在 `SHAPEZ2_STEAM_USER` 中设置 Steam 登录名。首次登录按 SteamCMD 提示验证。[SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD)

```powershell
node shapez2/publish.mjs publish-workshop --content ./dist/MyMod --item 0 --preview ./MyMod.png
node shapez2/publish.mjs publish-workshop --content ./dist/MyMod --item 1234567890 --notes '本次更新说明'
```

用 `--item 0` 和 `--preview` 创建私密条目。上传后用回写的条目 ID 更新，保留已有标题、描述和可见性。上传结果不明确时，先核对创意工坊页面与 `build/shapez2-publish/workshop-*/item.vdf` 中的条目 ID。
