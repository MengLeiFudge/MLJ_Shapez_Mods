# MLJ_Shapez_Mods

这里维护两款 shapez 模组。十二工坊是 shapez 一代的玩法模组，Shapez 2 Performance 用于减少二代读档和大型蓝图操作时的卡顿。

| 游戏 | 模组 | 使用说明 | 源码与构建 |
| --- | --- | --- | --- |
| shapez 一代 | 萌泪的不妙工坊（Twelvefold） | [安装与玩法](shapez1/Twelvefold/README.md) | TypeScript · [一代开发说明](shapez1/README.md) |
| Shapez 2 | Shapez 2 Performance | [Thunderstore](https://thunderstore.io/c/shapez-2/p/MengLei/Shapez2Performance/) · [插件说明](shapez2/Shapez2Performance/README.md) | C# · [二代发布说明](shapez2/README.md) |

两代模组各自构建和发布。一代用 AfterBuildEvent 生成 JavaScript 和 ZIP，支持发布到 mod.io 和 QQ 群文件夹。二代发布脚本支持打包 Thunderstore 插件，也可上传符合官方格式的 Steam 创意工坊模组。

一代的本机路径配置和默认打包目录 `ModZips/` 位于仓库根目录。[路径配置示例](DefaultPath.example.json)
