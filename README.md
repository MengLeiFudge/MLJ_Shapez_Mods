# MLJ_Shapez_Mods

| 游戏 | 模组 | 开发入口 |
|---|---|---|
| shapez 一代 | 萌泪的不妙工坊（Twelvefold） | [shapez1](shapez1/README.md) · TypeScript、Node.js |
| Shapez 2 | Shapez 2 性能模组 | [shapez2](shapez2/README.md) · C#、BepInEx、Harmony |

两个代际在同一个仓库维护，各自管理依赖、构建、安装和发布。一代的 [AfterBuildEvent](shapez1/AfterBuildEvent/README.md) 负责生成 JavaScript 和 ZIP，并上传到 mod.io 或 QQ 群文件夹。二代发布命令支持为 Thunderstore 构建 BepInEx 插件包，以及将官方模组包上传到 Steam 创意工坊。用法见 [二代发布说明](shapez2/README.md#发布到-thunderstore)。

从根目录可用 `npm --prefix shapez1 run build -- --mod Twelvefold` 构建十二工坊。本机 `DefaultPath.json`、一代的 `ModZips/` 和 Git 历史仍位于仓库根目录。
