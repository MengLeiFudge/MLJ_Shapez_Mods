# MLJ_Shapez_Mods

面向 shapez（第一代）的独立模组仓库，使用 TypeScript 开发，输出游戏可加载的 JavaScript。按模组分目录、共用 AfterBuildEvent 和版本化 ModZips 的组织方式参考 MLJ_DSPmods。

当前模组为 **十二工坊 MAM / Twelvefold 0.3.4**，标识 `mlj-twelvefold`，面向 shapez 第一代 1.5.6。新档先通过八项教学里程碑和三项测验，再挑战随机单目标 MAM。图形使用七色相的浅、深两档与无色，共十五态；染料按原版混色，图形只接受同色加深。F 支线科研提供有限的统一提速奖励。玩法合同见 [NEW-MOD-DESIGN.md](NEW-MOD-DESIGN.md)，安装与玩法见 [Twelvefold/README.md](Twelvefold/README.md)。旧版整体保存在 [reference/Twelvefold-0.1.0](reference/Twelvefold-0.1.0/README.md)。

## 仓库结构

```text
AfterBuildEvent/src/     共用检查、构建与打包程序
Twelvefold/mod.json     模组版本与游戏元数据
Twelvefold/src/domain/  单层十二角、切削、接缝渗染、固定工序、单目标与科研
Twelvefold/src/game/    建筑、系统、物流、电路、地图、HUD 与存档接入
Twelvefold/src/i18n/    24 语言通用资源；新机制中英文字
Twelvefold/assets/      内嵌参考图片与逐文件来源清单
Twelvefold/dist/        构建生成的 JS、说明与产物清单（忽略）
reference/TwelvefoldColors-0.1.0/  已停用的自制颜色扩展（不参与构建）
ModZips/                独立 JS、版本化 ZIP、SHA-256 与清单（忽略）
DefaultPath.example.json 本机路径配置示例
NEW-MOD-DESIGN.md       当前玩法与数值合同
reference/Twelvefold-0.1.0/  旧版源码、资源、JS 与关卡设计（不参与构建）
```

各模组自行维护名称、ID、版本、源码和说明，依赖与构建工具集中在仓库根目录。Git 仓库已初始化在 `master` 分支；生成物、依赖、本机配置和工作记录不进入版本控制。

## 开发与打包

需要 Node.js 22.18.0 或更高版本与 npm。在仓库根目录执行：

```bash
npm ci
npm run check
npm run build -- --mod Twelvefold
npm run pack -- --mod Twelvefold
```

`check` 执行 TypeScript 静态诊断、元数据和语言数据校验；`build` 检查后生成单文件 `Twelvefold/dist/Twelvefold_<版本>.js`，将图片与译文内嵌；`pack` 检查并重新构建，生成 `ModZips/Twelvefold_<版本>.js`、`ModZips/Twelvefold-<版本>.zip`、同名 `.sha256` 和 `.manifest.json`，并按本机配置将 JS 复制到游戏模组目录。省略 `--mod` 或使用 `--all` 会处理全部模组。

版本唯一来自各模组的 `mod.json`，例如 `Twelvefold_0.3.4.js`。自动安装将本工具生成且模组 ID 一致的其他版本 JS 移至仓库 `.codex/trash/`，避免重复加载。ZIP 明确收录本次构建的 JS、元数据、安装说明、更新记录和带哈希的清单。脚本说明见 [AfterBuildEvent/README.md](AfterBuildEvent/README.md)。

可把 `DefaultPath.example.json` 复制为被 Git 忽略的 `DefaultPath.json`：`packageOutput` 指定 ZIP 与独立 JS 的输出目录，`modsDirectory` 指定自动复制 JS 的游戏模组目录。示例为 `C:\Users\MLJ\AppData\Roaming\shapez.io\mods`，Windows 和 WSL 均支持。打包时的 `--output` 只覆盖产物输出目录，保留配置的 JS 复制行为；省略 `modsDirectory` 时只生成产物。没有本机配置时默认输出到 `ModZips`。

## 实现与验证边界

Twelvefold 实现单层十二角、顶部单缝、单角左右切削、逐角消耗渗染及同色加深。交换已移除，恢复原版混色机。随机题只有一个色相和一个目标，每道新目标默认 100 件，本关建造或拆除后提高至 1000 件，生成器核对三种固定日程的可制作性；可行性说明见 [固定工序 MAM](Twelvefold/mam/FIXED-ROUTE.md)。教学采用线性短链，科研四组各三档、统一提速至多 2.2 倍。快捷栏保留分类与原版两种模式。存档 v5 兼容 0.2.0 起的 MAM，旧自由模式保留序号刷新目标，旧教学重走新版并保留工具，清除废弃机器及其内部物料。

通用界面保留 shapez 1.5.6 的 24 语言资源及静态键校验。新机制与教学文案在 `i18n/mam.ts`、`i18n/teaching.ts`、`i18n/progression.ts` 提供简体中文和英文，其他语言回退英文；不宣称新内容已完成 24 语言翻译。

允许的交付检查为源码核对、TypeScript 静态诊断、构建和实际打包。实际游玩、速度与平衡、MAM 难度、译文质量和界面显示效果尚未验证。

## 参考资料

本仓库以外的 `D:\project\shapez` 内容都是只读参考，主要包括原草案与 shapez 一代模组接口示例 `shapez-mods\SQ-X`、物流与模块组织参考 `shapez-industries`；仓库组织参考为 `D:\project\dsp\MLJ_DSPmods`。Twelvefold 的源码、适配图片、数据与存档合同由本仓库维护；内嵌原版、SI、SQ-X 资源及按实际端口适配的图片，逐文件作者和路径见 [Twelvefold/assets/SOURCES.md](Twelvefold/assets/SOURCES.md)，构建携带 CREDITS.md。参考模组目录未见许可文件，发布前由用户确认授权。
