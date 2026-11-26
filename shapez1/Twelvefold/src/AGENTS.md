# Twelvefold 运行源码

`main.ts` 的 `init` 依次装入图形、信号、组件、系统、建筑、UI、翻译与存档接入。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 领域图形、加工、目标和存档 | [领域源码指引](domain/AGENTS.md) | 纯规则和数据 |
| 建筑、地图、系统、HUD 和放置 | [游戏接入指引](game/AGENTS.md) | 宿主对象、注册生命周期和端口 |
| 修改界面译文或安装说明 | [本地化指引](i18n/AGENTS.md) | 数据键、玩法词条及占位符 |
| 排查初始化失败 | `main.ts`、`game/diagnostics.ts`、`game/api.ts` | 先接诊断，再按初始化顺序检查宿主 API |
| 调整新建筑 | `domain/content.ts`、`game/catalog.ts`、`domain/campaign.ts` | 核对操作、建筑 ID、端口及解锁 |
| 核对界面到领域的数据流 | `game/integration.ts`、`game/state.ts`、`domain/progress.ts` | 宿主消费进度，核心状态由领域层持有 |
| 用途图与 MAM 观察 | `../tools/scene-renderer.ts`、`../mam/explorer/build.mjs` | 前者取当前游戏接入，后者取当前出题与绘图 |

## 约定

- `domain/` 从图形、模板、进度等数据计算结果。`game/` 管宿主组件、信号与生命周期，`i18n/` 负责按语言注册和读取文案。
- 与原版图形定义或物品单例互转集中在 `game/shapes.ts` 和 `game/signals.ts`，领域函数接收 `Shape`、染料和基础数据。
- 改加工时同时核对 `MachineSystem`、`CircuitSystem` 与 `domain/operations.ts` 的调用关系，保持实际加工和普通虚拟加工一致。
- 改目录 ID 时核对解锁、端口、语言、素材与用途图使用方。宿主 `metaId`、变体与玩家文本键有各自用途。
- 修改保存字段时同时核对领域 `serialize`／`restore` 和宿主信号的保存键。建筑状态还要核对组件 schema 与蓝图复制契约。
- 修改宿主注册时检查 `main.ts` 的顺序。加工组件在机器注册前安装，翻译和用途图消费已定义的目录。

## 禁止事项

- 不让领域运算依赖 `Engine` 或 `game` 全局对象。
- 不在 UI、场景或电路接入层再实现一套实体加工原语。
- 勿仅为显示改动持久化 ID、图形短码或序列化字段。
