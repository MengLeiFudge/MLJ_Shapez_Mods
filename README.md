# MLJ_Shapez_Mods

| 游戏 | 模组 | 开发入口 |
|---|---|---|
| shapez 一代 | 萌泪的不妙工坊（Twelvefold） | [shapez1](shapez1/README.md) · TypeScript、Node.js |
| Shapez 2 | Shapez 2 性能模组 | [shapez2](shapez2/README.md) · C#、BepInEx、Harmony |

两个代际在同一个仓库维护，各自管理依赖、构建、安装和发布。一代的 [AfterBuildEvent](shapez1/AfterBuildEvent/README.md) 沿用 DSP 项目的交付流程设计，负责一代的 JavaScript 和 ZIP。二代通过 `.csproj` 构建游戏插件。各项目有自己的加载器和包格式，QQ 交付可以沿用同一个本机发布接口。

从根目录可用 `npm --prefix shapez1 run build -- --mod Twelvefold` 构建十二工坊。本机 `DefaultPath.json`、一代的 `ModZips/` 和 Git 历史仍位于仓库根目录。
