# Shapez 2 模组

Shapez 2 的 C# 模组在此目录独立构建。每个模组管理自己的程序集引用与加载器配置。

[Shapez 2 性能计时](Shapez2Performance/README.md) 使用 BepInEx 加载，由 Harmony 记录旧档读取和大蓝图的移动预览、落地与拆除耗时。

## 发布到 Thunderstore

在仓库根目录使用 Node.js 22.18.0 或更高版本和 .NET SDK。用 `dotnet tool install -g tcli` 安装 Thunderstore CLI，并确认 `tcli` 位于 `PATH`。用 `Shapez2ManagedDir` 指向游戏的 `Managed` 目录。发布时还需将所选团队的服务账号令牌设为 `TCLI_AUTH_TOKEN`。[Thunderstore CLI](https://github.com/thunderstore-io/thunderstore-cli)

```powershell
node shapez2/publish.mjs pack-thunderstore --team MyTeam
node shapez2/publish.mjs publish-thunderstore --team MyTeam
```

命令以 Release 构建性能模组，读取 `.csproj` 的版本，生成包含 BepInEx 插件、说明、图标及 Thunderstore 清单的 ZIP。`--icon` 可以指定自有的 256×256 PNG。产物位于 `build/shapez2-publish/thunderstore-*/out/`。上传成功后，TCLI 输出下载地址。

## 发布到 Steam 创意工坊

准备 [官方示例](https://github.com/tobspr-games/shapez2-mod-samples) 格式的已构建模组目录，内含官方 `manifest.json` 和它列出的程序集。安装 [SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD) 并加入 `PATH`，用 `SHAPEZ2_STEAM_USER` 设置 Steam 登录名。首次登录按 SteamCMD 提示完成验证。

```powershell
node shapez2/publish.mjs publish-workshop --content ./dist/MyMod --item 0 --preview ./MyMod.png
node shapez2/publish.mjs publish-workshop --content ./dist/MyMod --item 1234567890 --notes '本次更新说明'
```

`--item 0` 创建私密条目，成功后输出工坊地址和条目 ID。以后用该 ID 更新，保留网页上的现有标题、描述和公开状态。`build/shapez2-publish/workshop-*/item.vdf` 记录提交内容和 SteamCMD 回写的 ID。上传状态不确定时，先核对 VDF 和创意工坊页面。

性能模组的当前构建使用 BepInEx。要把它发布为可由游戏直接启用的创意工坊模组，需要先接入游戏自带的模组加载器。
