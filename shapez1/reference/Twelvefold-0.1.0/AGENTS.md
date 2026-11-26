# Twelvefold 首版源码快照

本目录记录首版的多层加工、研究经济和单目标自由模式实现。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 查首版玩法意图 | [DESIGN.md](DESIGN.md) | 几何、加工、关卡、端口与研究设计 |
| 查旧安装与操作 | [README.md](README.md)、[REPOSITORY-README.md](REPOSITORY-README.md) | 模组及搬移前仓库说明 |
| 对照首版图形算法 | `src/domain/shape.ts` 的 `settle`、`stack`、`smelt` | 连续块下落、层数上限、熔炼颜色 |
| 对照奖励和商店 | `src/domain/content.ts`、`src/domain/progress.ts` | `MILESTONES`、`RESEARCH`、蓝图点与代表档位 |
| 对照早期出题 | `src/domain/orders.ts` 的 `generateOrder` | 从旧原料和加工产物采样，排除与上一题旋转等价的结果 |
| 对照原版接入 | `src/game/integration.ts`、`src/game/state.ts` | `HubGoals` 入料记账、阶段映射和存档钩子 |
| 查首版存档和蓝图行为 | `src/domain/progress.ts` 的 `ProgressSave`、`src/game/integration.ts` 的 `tryPlace` 补丁 | 旧账本结构、放置失败退费 |
| 对照工坊界面 | `src/game/hud.ts` 的 `WorkshopHUD`，`src/i18n/index.ts` | 本地化、布局键、原位更新及滚动位置 |
| 核对当时素材 | [旧版素材清单](assets/SOURCES.md) | 原像素、来源和首版使用方式 |

## 约定

- 首版短码用 `:` 按自底向上分层。切割、交换和堆叠通过连续块结算支撑，染色只覆盖顶层。
- `Progress` 在接收交付时结算并行主线、顺序支线、代表档位和蓝图币形。科研及蓝图点使用整数账本，蓝图点以十分位保存。
- `WorkshopHUD` 根据布局键决定何时重建，普通交付量与余额更新复用现有 DOM。
- 首版目录的研究、辅助解锁和蓝图收费连在一起。对照单个补丁时也查 `Progress` 的账本入口。
- 遇到历史文档的旧相对路径，以 [上一级归档说明](../README.md) 核对当前定位。

## 禁止事项

- 查当前版本行为时使用 [当前实现合同](../../NEW-MOD-DESIGN.md)。此快照的商店、图形层数、标量物品与旧存档字段仅供历史对照。
- 首版 README 的命令对应搬移前工作区。生产命令由 `shapez1/package.json` 和当代工具文档定义。
