# Twelvefold 图形与进度规则

图形短码、加工、目标判定与保存格式由此处定义。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 短码、轮廓和颜色 | `shape.ts` 的 `parse`、`blocks`、`COLOR_HEX` | 片型字母大小写表示缝，空角为 `--`，颜色使用小写 |
| 染色与消缝 | `shape.ts` 的 `paint`、`seam`、`COLOR_BITS` | 每个连续块从两端累计耗量，颜色按 RGB 位并集叠加 |
| 掩码与模板 | `templates.ts` 的 `shapeMask`、`cutTemplate`、`eraseTemplate` | 角选区和边选区分开，消掉实际存在的缝才清色 |
| 物料与加工分派 | `operations.ts` 的 `operate` | 按操作核对物料、染料、步数和模板 |
| 里程碑与速率 | `campaign.ts`、`speed.ts`、`content.ts` | 奖励映射、带速和机器加工倍率分开定义 |
| 电路挑战 | `challenges.ts` 的 `CHALLENGES`、`progress.ts` 的 `canAttempt`、`solve` | 前置题、真值表、整图输入、器件解锁与毕业条件 |
| 主线和双路线保存 | `progress.ts` 的 `deliver`、`serialize`、`restore` | 当前计数、解锁记录、历史和来信状态 |
| 生产出题与题库 | [MAM 工艺与题库](../../mam/AGENTS.md) | 工艺验证、候选接纳与数据来源 |

## 约定

- `key` 保留绝对朝向，交付和历史去重用 `canonical`。边 `i` 在角 `i` 与逆时针前角之间，边角转换要处理首尾环绕。
- `operate` 区分无效输入与合法的无变化加工。实体与虚拟普通加工检查 `whole`，分析可从非完整图形读取有料角。
- 白角为选中、无色角为未选中。读取选区时任意有色角都算选中，空选区仍是合法完整图形。
- `unlockRequirement` 按里程碑的已完成数量发放奖励。`productionSpeed` 只读取进度，`MACHINES` 提供相对带速的加工倍率。
- `restore` 同时校验 `SAVE_VERSION`、当前订单的 `GENERATOR_VERSION` 和历史旋转等价码，保留两条路线各自的目标与交付量。
- `markManualOperation` 记录两条当前订单的建拆并取消全厂提速。每条路线换题时重置自己的建拆记录，只有全程未建拆的订单可以触发提速。

## 禁止事项

- 禁止把旋转等价码用于需要绝对朝向的加工、信号或绘图。
- 模板切割只增加切角和缝。`geometryTemplate` 提取纯片型模板，未选中角的大圆 E 表示该角没有切削要求。
- 不为旧存档、旧配色或退役格式添加自动迁移。生产图形只接受当前短码与 RGB 规则。
