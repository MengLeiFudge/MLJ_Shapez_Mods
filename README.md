# MLJ_Shapez_Mods

面向 shapez（第一代）的独立模组仓库，使用 TypeScript 开发，输出游戏可加载的 JavaScript。按模组分目录、共用 AfterBuildEvent 和版本化 ModZips 的组织方式参考 MLJ_DSPmods。

当前模组为 **萌泪的不妙工坊 / Twelvefold**，标识`mlj-twelvefold`，面向shapez第一代1.5.6，版本见`Twelvefold/mod.json`。七个里程碑共19个目标，同关可乱序交付、按完成数量解锁；随后开放无消色、有消色两条独立MAM路线，各有四档能力递进，后期无限混合出题。片型优先使用周期和镜像轮廓。带速随里程碑从2/s升至8/s，自由模式固定8/s；研究商店已移除。保留三原色复染与电路模板切割／消缝，八封工坊来信提供基础引导。玩法合同见 [NEW-MOD-DESIGN.md](NEW-MOD-DESIGN.md)，安装与操作见 [Twelvefold/README.md](Twelvefold/README.md)。旧版保存在 [reference/Twelvefold-0.1.0](reference/Twelvefold-0.1.0/README.md)。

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

版本唯一来自各模组的 `mod.json`。自动安装将本工具生成且模组ID一致的其他版本JS移至 `.codex/trash/`，避免重复加载。ZIP包含本次JS、元数据、安装说明、更新记录和哈希清单。
每次完成改动后都必须提交、打包、本地更新并发布指定QQ群，核对安装文件与发布回执后才算交付完成；除非用户明确暂停或跳过，否则每次直接执行。固定命令与验收见 [提交与 QQ 发布](AfterBuildEvent/README.md#提交与-qq-发布)。

可把 `DefaultPath.example.json` 复制为被 Git 忽略的 `DefaultPath.json`：`packageOutput` 指定 ZIP 与独立 JS 的输出目录，`modsDirectory` 指定自动复制 JS 的游戏模组目录。示例为 `C:\Users\MLJ\AppData\Roaming\shapez.io\mods`，Windows 和 WSL 均支持。打包时的 `--output` 只覆盖产物输出目录，保留配置的 JS 复制行为；省略 `modsDirectory` 时只生成产物。没有本机配置时默认输出到 `ModZips`。

## 实现与验证边界

Twelvefold实现单层十二角、RGB叠色及模板切割／消缝。两条MAM路线各自出题与计数，每道新题默认100件，建造或拆除后提高当前题至1000件。生成器核对所属档位、后续各档兼容性和真实原语制作结果，详见 [双路线固定工艺](Twelvefold/mam/FIXED-ROUTE.md)。速度由speed.ts定义，加工比例由content.ts定义。存档v9保留v8主线与旧MAM当前题，新增有消色路线从第1关开始；更早存档沿既有边界迁移。旧两口分合流读档时原位转成当前三口机，保留已有物料，不再进入菜单；隧道继续原位迁移并保留缓存，无替代者的退役建筑及内部物料载入移除并提示。

通用界面保留shapez1.5.6的24语言资源和静态键校验。新机制及教学文案位于 `i18n/mam.ts`、`i18n/teaching.ts`、`i18n/progression.ts`、`i18n/automation.ts`、`i18n/letters.ts`，提供简体中文和英文，其他语言回退英文。

允许的交付检查为源码核对、TypeScript 静态诊断、构建和实际打包。实际游玩、速度与平衡、MAM 难度、译文质量和界面显示效果尚未验证。

## 参考资料

本仓库以外的 `D:\project\shapez` 内容都是只读参考，主要包括原草案与 shapez 一代模组接口示例 `shapez-mods\SQ-X`、物流与模块组织参考 `shapez-industries`；仓库组织参考为 `D:\project\dsp\MLJ_DSPmods`。Twelvefold 的源码、适配图片、数据与存档合同由本仓库维护；内嵌原版、SI、SQ-X 资源及按实际端口适配的图片，逐文件作者和路径见 [Twelvefold/assets/SOURCES.md](Twelvefold/assets/SOURCES.md)，构建携带 CREDITS.md。参考模组目录未见许可文件，发布前由用户确认授权。
