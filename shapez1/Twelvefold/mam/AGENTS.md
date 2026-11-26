# Twelvefold MAM 工艺与题库

此处保存生产双路线固定工艺、候选导入和早期双目标反推档案。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 查四档规则和证明 | [FIXED-ROUTE.md](FIXED-ROUTE.md) | 原色排序、工作缝、档位兼容、有消色筛选 |
| 追踪题库后备候选 | `import-route-seeds.py`、`../src/domain/route-seeds.ts` | 输入为 `routes-plain.json`、`routes-erase.json`，输出按路线／档位／原色数分组 |
| 查生产工艺代码 | `../src/domain/crafting.ts` 的 `planForTarget`、`craftPlan` | 从最终目标计算固定工序并重构 |
| 更新演示网页 | [网页指引](explorer/AGENTS.md) | 跟踪实际出题与制作链 |
| 查早期交换式求解 | [研究档案](README.md)、`mam.py` 的 `Solver`、`replay` | 双目标交换模板和正向重放 |
| 找题库导入命令 | [实现合同的题库来源](../../NEW-MOD-DESIGN.md#题库来源与边界) | 参数是两份研究 JSON 所在目录 |
| 追踪实际候选和变换 | `../src/domain/orders.ts` 的 `generateOrder` | 对称轮廓、候选后备、接纳后微调 |

## 约定

- 从最终片型、缝位与 RGB 成分推导工序。原色按需求角数升序，同数原色的有效排列均需核对。
- 候选导入只保留短码，按路线、档位和原色数分组去重。生产端由 `acceptsTarget` 重新判断，调整候选后沿用同一接纳入口。
- 生产接纳要重构实际成品，核对所属档、后续档及适用的挡色方法。`requiresErasure` 以无消色必要条件的反证筛选有消色候选。
- `mam.py` 中颜色约束用 `must`、`may` 表示。预算耗尽返回 `incomplete`，模板穷尽返回 `no_plan_in_template`。
- 片型替换后重新检查同档制作能力和兼容性，单独核对镜像中 A/D 的互换。
- 变更工艺时同步固定工艺文档和网页展示的公式、阶段及机器对应关系。

## 禁止事项

- 生成的 `route-seeds.ts` 由导入脚本更新。生产出题不依赖历史求解器、离线状态搜索或 Z3。
- 研究档案的步数或早期交换覆盖范围仅用于对应题域。当前双路线的依据以固定工艺与生产代码为准。
- 禁止把某个固定策略失败判成无消色不可达。无消色排除须满足 `requiresErasure` 的条件。
