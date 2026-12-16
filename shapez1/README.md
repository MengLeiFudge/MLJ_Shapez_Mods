# shapez 一代模组

一代模组使用 TypeScript 开发，输出游戏可加载的 JavaScript。

当前模组为 **萌泪的不妙工坊 / Twelvefold**，标识`mlj-twelvefold`，面向shapez第一代1.5.6，版本见`Twelvefold/mod.json`。七个里程碑共19个图形目标，同关可乱序交付。最终试炼通过八道电路挑战解锁器件，交齐订单并完成挑战后开放无消色、有消色两条独立MAM路线，各有四档能力递进，后期无限混合出题。片型优先使用周期和镜像轮廓。主线带速从2/s升至8/s，自由模式可提速至24/s。保留三原色复染与电路模板切割／消缝，八封工坊来信提供基础引导。玩法合同见 [NEW-MOD-DESIGN.md](NEW-MOD-DESIGN.md)，安装与操作见 [Twelvefold/README.md](Twelvefold/README.md)。旧版保存在 [reference/Twelvefold-0.1.0](reference/Twelvefold-0.1.0/README.md)。

## 仓库结构

```text
AfterBuildEvent/src/     共用检查、构建与打包程序
Twelvefold/mod.json     模组版本与游戏元数据
Twelvefold/src/domain/  单层十二角、切削、接缝渗染、固定工序、目标与速率
Twelvefold/src/game/    建筑、系统、物流、电路、地图、HUD 与存档接入
Twelvefold/src/i18n/    24 语言通用资源；新机制中英文字
Twelvefold/assets/      内嵌参考图片与逐文件来源清单
Twelvefold/dist/        构建生成的 JS、说明与产物清单（忽略）
reference/TwelvefoldColors-0.1.0/  已停用的自制颜色扩展（不参与构建）
../ModZips/              独立 JS、版本化 ZIP、SHA-256 与清单（忽略）
../DefaultPath.example.json 本机路径配置示例
NEW-MOD-DESIGN.md       当前玩法与数值合同
reference/Twelvefold-0.1.0/  旧版源码、资源、JS 与关卡设计（不参与构建）
```

各模组自行维护名称、ID、版本、源码和说明。Node.js 依赖和一代构建工具集中在 `shapez1/`。

## 开发与打包

需要 Node.js 22.18.0 或更高版本与 npm。在 `shapez1/` 执行以下命令。

```bash
npm ci
npm run check
npm run build -- --mod Twelvefold
npm run pack -- --mod Twelvefold
```

`check` 执行 TypeScript 静态诊断、元数据和语言数据校验。`build` 检查后生成单文件 `Twelvefold/dist/Twelvefold_<版本>.js`，将图片与译文内嵌。`pack` 检查并重新构建，将独立 JS、版本化 ZIP、SHA-256 与清单输出至仓库根目录的 `ModZips/`，并按本机配置复制 JS 到游戏模组目录。省略 `--mod` 或使用 `--all` 会处理当前目录下的全部一代模组。

版本唯一来自各模组的 `mod.json`。自动安装将本工具生成且模组ID一致的其他版本JS移至 `.codex/trash/`，避免重复加载。ZIP包含本次JS、元数据、安装说明、更新记录和哈希清单。
每次完成改动后都必须提交、打包、本地更新并发布指定QQ群，核对安装文件与发布回执后才算交付完成；除非用户明确暂停或跳过，否则每次直接执行。固定命令与验收见 [提交与 QQ 发布](AfterBuildEvent/README.md#提交与-qq-发布)。

本机配置位于仓库根目录。已有 `DefaultPath.json` 可继续使用，也可从同级的 `DefaultPath.example.json` 创建。路径和参数见 [本机路径](AfterBuildEvent/README.md#本机路径)。

## 实现与验证边界

Twelvefold实现单层十二角、RGB叠色及模板切割／消缝。两条MAM路线各自出题与计数，订单数量随关号递增。生成器核对所属档位、后续各档兼容性和真实原语制作结果，详见 [双路线固定工艺](Twelvefold/mam/FIXED-ROUTE.md)。速度由speed.ts定义，加工比例由content.ts定义。仅支持当前存档格式9、生成器版本10和现行RGB图形；保留当前进度、双路线、通知状态及库存，不再迁移旧格式、旧颜色、旧信号或退役建筑。

通用界面保留shapez1.5.6的24语言资源和静态键校验。新机制及教学文案位于 `i18n/lab.ts`、`i18n/mam.ts`、`i18n/teaching.ts`、`i18n/progression.ts`、`i18n/automation.ts`、`i18n/letters.ts`，提供简体中文和英文，其他语言回退英文。

允许的交付检查为源码核对、TypeScript 静态诊断、构建和实际打包。实际游玩、速度与平衡、MAM 难度、译文质量和界面显示效果尚未验证。

## 参考资料

本仓库以外的 `D:\project\shapez` 内容都是只读参考，主要包括原草案与 shapez 一代模组接口示例 `shapez-mods\SQ-X`、物流与模块组织参考 `shapez-industries`；仓库组织参考为 `D:\project\dsp\MLJ_DSPmods`。Twelvefold 的源码、适配图片、数据与存档合同由本仓库维护；内嵌原版、SI、SQ-X 资源及按实际端口适配的图片，逐文件作者和路径见 [Twelvefold/assets/SOURCES.md](Twelvefold/assets/SOURCES.md)，构建携带 CREDITS.md。参考模组目录未见许可文件，发布前由用户确认授权。
