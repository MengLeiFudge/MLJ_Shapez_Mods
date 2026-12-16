# Twelvefold 本地化

这里维护基础与体验语言数据、简中和英文玩法文案，以及游戏翻译注册。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 基础词条与键序 | `schema.json`、`catalogs.json` | schema 定义支持语言及分组键顺序，各语言行按下标对应 |
| 体验词条 | `experience.json` | 单独的 `groups` 与 `catalogs`，运行时合入基础字典 |
| 安装说明 | `install.json` | `{scriptName}` 由构建工具替换为实际 JS 文件名 |
| 工艺、电路与基础提示 | `mam.ts`、`automation.ts`、`teaching.ts` | 玩法提示、自动化与教学的简中／英文覆盖 |
| 奖励、速度与颜色 | `progression.ts` | `campaign.reward.<里程碑ID>.<完成数>` 及界面标签 |
| 电路挑战 | `lab.ts`、`../domain/challenges.ts` | 题目 ID 配对标题、基础门题面和可选整图题面 |
| 工坊来信 | `letters.ts`、`../game/rewards.ts` 的 `showWorkshopLetter` | 来信原文和当前按键占位符 |
| 名称、说明与缺键 | `index.ts` 的 `buildingName`、`buildingDescription`、`text` | 变体文案、纯文本与游戏 HTML 用途 |

## 约定

- 基础分组调整时同步全部语言的行数与键顺序。体验分组名不得与基础分组重复。
- 简中与英文玩法键配对，`zh-CN` 使用简中篇章，其他语言使用英文篇章。游戏内 `mod.name` 另按 `zh` 前缀选择中文名。
- 新增建筑检查目录的 `key`、`tip` 与 `installTranslations` 注册。旋转器名称通过 `describeName` 插入方向与角度。
- 修改奖励档位核对 `progression.ts` 的两种语言摘要和 `rewardRows` 的详细名单。中心摘要与通知使用不同显示粒度。
- 来信保留 `<cycleKey>`、`<flipHKey>`、`<flipVKey>` 等实际用到的占位符。按键文字由显示时的 keyMapper 查询并转义。
- `registerTranslations` 同时写入建筑译文、快捷键映射和原版颜色名。改注册数据时核对这些使用方。
- `text` 对缺失键直接报错。基础资源的语言覆盖、分组与占位符由 AfterBuildEvent 的 `checkLocalization` 核对。

## 禁止事项

- 禁止调换译文下标后保留原键序，禁止空译文或不同语言使用不一致的占位符。
- 玩家界面只显示当前语言的模组名。纯文字标题不能露出说明文案的 HTML 标签。
