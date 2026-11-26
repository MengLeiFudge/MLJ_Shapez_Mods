# AfterBuildEvent 开发

一代模组的检查、单文件构建、打包、安装和发布共用此 CLI。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 命令、参数与阶段顺序 | `src/main.ts` 的 `options`、`main` | 以 `import.meta.url` 定位一代目录，再取父目录作为仓库根 |
| 模组发现与静态诊断 | `src/validation.ts` 的 `checkTypes` | 选定模组入口和共用工具，TypeScript Program 读取诊断 |
| 语言数据 | `src/validation.ts` 的 `checkLocalization` | 合并可选体验文案，校验分组、键、译文、安装说明及占位符 |
| 构建产物与安装 | `src/artifacts.ts` 的 `packageMod`、`archivePreviousInstalls` | 同份 JS 用于独立产物、ZIP 和本机安装 |
| QQ 目标与回执 | `publish-targets.json`、`src/publishing.ts` | 唯一匹配目录、校验 ZIP 与提交、核对回执 |
| mod.io 目标与回执 | `src/modio.ts` 的 `prepareModio`、`publishModio` | 环境变量指定账号目标，同版本按内容校验 |
| CLI 用法 | [命令说明](README.md#命令) | 包含只列举模组的 `list` 命令 |

## 约定

- 此 CLI 直接运行 TypeScript。类型导入用 `import type` 或内联 `type`，保留相对导入的 `.ts` 扩展名。
- `checkTypes` 将 Program 根文件限定在选定模组与共用工具，再跟踪导入。`build`、`pack` 和 `publish` 共享同一个校验前置阶段。
- esbuild 使用 IIFE 格式与 PNG data URL loader。ZIP 输入取本次构建的内存文件集，清单分别记录包和各文件的大小与 SHA-256。
- 写产物走 `writeAtomic`。归档旧安装须同时匹配文件名、生成标记与模组 ID，备份成功后才能移出加载目录。
- QQ 发布按文件夹名称查询唯一 ID，再复核提交、路径、ZIP 哈希及回执。`--target all` 先 QQ，再用同一 ZIP 发 mod.io。
- mod.io 已存在相同版本时核对 MD5。仅相同内容可复用，回执仍需对应模组、版本和文件 ID。

## 禁止事项

- 勿把 `dist/` 的旧文件、依赖或本机数据混入包。构建结果含外部导入时直接报错。
- `publish` 要求干净工作区和分支上的提交。期间变更分支或提交应失败。
- QQ 找不到唯一既有目录时停止，禁止创建文件夹或回退到群根目录。
