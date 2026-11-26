# shapez 一代开发

## 概览

一代模组 Twelvefold 以 TypeScript 实现玩法。Node.js 与 esbuild 将模组构建为 shapez 可直接加载的单文件 JavaScript。

## 结构

```text
shapez1/
├── package.json、tsconfig.json
├── AfterBuildEvent/       共用命令行工具
├── Twelvefold/            生产模组
│   ├── src/
│   ├── assets/
│   ├── mam/               双路线工艺与题库工具
│   └── tools/             原版引擎用途图导出
└── reference/             旧模组源码与历史发布材料
```

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| npm 入口与 Node.js 要求 | `package.json` 的 `scripts`、`engines` | CLI 通过 Node.js 直接运行可剥离类型的 TypeScript |
| 编译选项 | `tsconfig.json` | `strict`、`noUncheckedIndexedAccess`、`verbatimModuleSyntax` |
| 工具实现 | [AfterBuildEvent](AfterBuildEvent/AGENTS.md) | 命令分流与各阶段源文件 |
| 玩法变更 | [实现合同](NEW-MOD-DESIGN.md) | 目标、加工、解锁、界面、存档边界 |
| 修改当前模组 | [Twelvefold](Twelvefold/AGENTS.md) | 建筑、素材、MAM、源码分层 |
| 阅读旧版 | [旧版索引](reference/README.md)、[首版源码指引](reference/Twelvefold-0.1.0/AGENTS.md) | 查不同版本的源码、设计和适用背景 |
| 完整交付 | [提交与 QQ 发布](AfterBuildEvent/README.md#提交与-qq-发布) | 提交格式、安装路径、回执和异常处理 |

## 代码地图

| 符号 | 类型 | 位置 | 引用 | 作用 |
| --- | --- | --- | --- | --- |
| `discoverMods` | 函数 | `AfterBuildEvent/src/validation.ts` | `AfterBuildEvent/src/main.ts` | 发现模组和入口 |
| `buildMod` | 函数 | `AfterBuildEvent/src/artifacts.ts` | `AfterBuildEvent/src/main.ts` | 生成可加载产物 |
| `Twelvefold` | 模组类 | `Twelvefold/src/main.ts` | 同文件 `registerMod` | 注册游戏接入模块 |
| `Shape` | 类 | `Twelvefold/src/domain/shape.ts` | `Twelvefold/src/domain/crafting.ts`、`Twelvefold/src/game/shapes.ts` | 图形短码、旋转和等价性 |
| `Progress` | 类 | `Twelvefold/src/domain/progress.ts` | `Twelvefold/src/game/state.ts` | 主线、路线目标及存档 |
| `BUILDINGS` | 目录常量 | `Twelvefold/src/game/catalog.ts` | `Twelvefold/src/game/buildings.ts`、`Twelvefold/tools/scene-renderer.ts` | 统一建筑 ID、端口与资源入口 |
| `generateOrder` | 函数 | `Twelvefold/src/domain/orders.ts` | `Twelvefold/src/domain/progress.ts` | 按路线和进度生成自由模式目标 |

## 约定

- 模组放在本目录的直接子目录，数据与入口齐备。正式模组需有 `mod.json`、`src/main.ts`、`README.md` 和 `CHANGELOG.md`。
- `mod.json` 是一代模组元数据与版本的来源。入口通过构建时注入的 `__MOD_METADATA__` 取值。
- 本机路径相对仓库根目录解析，Windows 盘符路径在 WSL 转为 `/mnt/<盘符>/`。字段含义见 [本机路径](AfterBuildEvent/README.md#本机路径)。
- 生产模组交付按固定流程完成静态检查、本次提交、打包、本地安装与 QQ 发布，并核对安装哈希和回执。提交后在本目录执行 `npm run publish -- --mod Twelvefold`，按用户当轮对流程的要求执行。
- 提交使用 `类型(具体模块): 改动内容`。范围用实际改动的功能，标题省略版本号。
- 一代允许的验证见 [实现与验证边界](README.md#实现与验证边界)。玩法、语言显示与数值体验由实际游玩验收。

## 禁止事项

- 不把本机参考模组作为生产构建依赖。仓库外的一代参考只读，资源再分发许可由用户确认。见 [参考资料](README.md#参考资料)。
- 固定交付流程不含 Git 远程推送。发布发生超时或回执存疑时，先核对渠道状态，避免直接重传。
- 历史 `reference/` 目录用于版本对照，避免把其中的工程接回当前模组发现和 TypeScript 编译。

## 独特风格

- 入口调用 `$shapez_registerMod`，运行时以 `modInterface` 注册组件、系统或替换游戏方法。
- 发布文件跟随模组版本命名，打包工具将译文与图片内嵌到同一份 JS。

## 命令

在 `shapez1/` 下执行。Bash 或 PowerShell 从仓库根运行时可给 npm 加 `--prefix shapez1`。

| 用途 | 命令或入口 |
| --- | --- |
| 依赖安装 | `npm ci` |
| 类型和语言静态校验 | `npm run check -- --mod Twelvefold` |
| 构建单文件 JS | `npm run build -- --mod Twelvefold` |
| 打包 ZIP、独立 JS 和清单 | `npm run pack -- --mod Twelvefold` |
| 安装至游戏 | [安装与存档](Twelvefold/README.md#安装与存档) |
| 发布 | [命令与回执](AfterBuildEvent/README.md#提交与-qq-发布) |

## 注意

- `--mod` 用目录名。省略选择参数时，命令处理工具发现的全部模组。
- `--output` 只改 `pack` 的包输出路径，安装路径仍取本机配置。
- `check` 校验元数据及语言数据结构。游戏内显示与文案体验由安装后的游玩验收。
