# MAM 离线演示网页

单文件网页展示同一地图种子及关号下的双路线出题、反向判断与正向制作。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 生成 HTML | `build.mjs`、`page.html` | 构建入口及页面模板，脚本插入 `<!-- APPLICATION -->` |
| 页面与交互 | `app.ts` 的 `render`、`inspect`、`generate` | 路线视图、逐角与逐缝表、Worker 请求 |
| Worker 报告 | `model.ts` 的 `makeReport`、`describePlan` | 整理轨迹、逐轮选区与实际物料链 |
| 公式与设备文案 | `rules.ts` 的 `explanation` | 按路线、档位和挡色方案显示伪代码 |
| 重建命令 | [网页说明](README.md#更新网页) | 在 `shapez1/` 运行 `node Twelvefold/mam/explorer/build.mjs` |
| 离线产物 | `index.html` | 内嵌 Worker、绘图和应用程序 |

## 约定

- `build.mjs` 给生产源码副本增加记录点。源字符串必须恰好匹配一次，优先核对报错处的生产实现再更新记录点。
- 按本次生产源码生成绘图与报告。绘图提取 `drawShape` 和轮廓常量，仅调整独立网页的背景圆配色。
- `model.ts` 通过 `Response` 区分每条路线的 `report`、`error` 和整批 `done`。切换档位或挡色方案读取已生成的报告。
- `app.ts` 通过内嵌脚本 Blob 启动 Worker，离开页面时释放 Worker。驳回单一路线用对应区块显示错误。
- 生成页显示模组版本和依赖源码摘要。网页资源与 Worker 从 `build.mjs` 同次生成。
- 制作链按固定轮位展示。空轮旁路，合法但形状未变的步骤标记“无变化”，真实失败保留实际结果与目标对照。
- 记录的抽取权重用于说明抽签。网页以空的题目历史取首次结果，存档历史另行参与生产出题。

## 禁止事项

- 修改模板或 TypeScript 后重新生成 `index.html`。禁止直接改生成页及 `build/twelvefold-mam-explorer/` 的临时副本。
- 记录点不得改变生产随机数调用顺序、接纳条件或返回值。
- HTML 保持可离线独立打开，生成过程依赖已声明的一代开发工具。
