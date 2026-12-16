# Twelvefold 游戏接入

在宿主游戏中接入建筑、系统、地图、HUD、放置与存档。

## 去哪里找

| 任务 | 位置 | 说明 |
| --- | --- | --- |
| 宿主 API 与信号读取 | `api.ts` 的 `patch`、`inputPin`，`signals.ts` | 方法存在性、网络信号和原生物品适配 |
| 图形桥接和绘图 | `shapes.ts` 的 `fromDefinition`、`toDefinition`、`drawShape` | 游戏定义、领域图形和显示复用 |
| 建筑注册和端口 | `buildings.ts` 的 `registerBuilding`、`components.ts` 的 `setRolePorts` | 目录端口顺序就是输入输出索引 |
| 实体加工与电路 | `machine-system.ts` 的 `MachineSystem`、`circuits.ts` 的 `CircuitSystem` | 接料、模板读入、待发成品和信号求值 |
| 运输和选口 | `logistics.ts`、`smart-balancer.ts`、`smart-tunnel.ts`、`wire-tunnels.ts` | 物流缓存、实际流向与邻接变体 |
| 放置、镜像、快捷栏 | `placement.ts`、`toolbar.ts`、`native-mirrors.ts` | 机身锚点、吸管、变体和原版键位 |
| 电路试验场 | `lab.ts` 的 `LabSystem`、`lab-hud.ts` 的 `LabHUD` | 远端工作区、原版端口保护、手动验收与镜头跳转 |
| 进度与 HUD | `state.ts`、`integration.ts`、`hud.ts`、`rewards.ts` | root 状态、解锁判断、中心和左栏 |
| 资源查找 | `artwork.ts`、`borrowed-assets.ts`、`catalog-icons.ts`、`tutorials.ts` | 机身、蓝图、菜单与用途图分别取值 |

## 约定

- 实体模板在开始加工时读取。已经进入待发缓冲的成品按出口背压保留，后续信号不改写它。
- 存档保存机器配置和库存，`copyAdditionalStateTo` 给蓝图保留配置并清空库存及加工进度。BPStrings 可传入普通对象。
- `isBuildingUnlocked` 统一供菜单、放置与运行调用。沙盒放行读取宿主游戏模式，不改主线记录。
- `states` 按游戏 root 保存进度。`gameStarted` 后才挂建造与拆除监听，避免载入地图时取消自由模式提速。
- 多格建筑的格框、接口和实际放置共用整数 `origin`，只在绘制机身时向鼠标位置平移。
- 隧道选口按路径相邻格与实际传送带流向判断。反向拖过不改端口，地下配对和库存继续保留。

## 禁止事项

- 镜像时禁止重排逻辑角色或索引。可用旋转得到的等价形态不另列镜像。
- 禁止将内部掩码、比较角数或旋转配置注册为整数信号物品。
- 不重复注册原版镜像编号，不为退役建筑保留菜单、素材或兼容注册。
