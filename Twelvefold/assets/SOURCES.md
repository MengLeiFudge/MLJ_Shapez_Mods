# 建筑图片来源

下表全部 PNG 为用户授权沿用的原文件，未修改像素。Shapez Industries 作者 Sense_101（参考版本 1.1.6）；SQ-X 作者 梦想天生（本地源码 metadata，版本 __dev__）。本地参考目录没有找到许可文件，本清单记录来源，不代表新增再分发许可；发布前由用户确认授权。

Shapez Industries 原目录：D:\project\shapez\shapez-industries\res\sprites\。SQ-X 原目录：D:\project\shapez\shapez-mods\SQ-X\sprites\。

| 本目录文件 | 来源模组 / 作者 | 原目录下的路径 | 尺寸 | 对应建筑 |
| --- | --- | --- | --- | --- |
| industries/merge.png | Shapez Industries / Sense_101 | buildings/balancer-smart-merger_all.png | 192×192 | 智能合并 |
| industries/merge-blueprint.png | Shapez Industries / Sense_101 | blueprints/balancer-smart-merger_all.png | 192×192 | 智能合并蓝图 |
| industries/split.png | Shapez Industries / Sense_101 | buildings/balancer-smart-splitter_all.png | 192×192 | 智能分离 |
| industries/split-blueprint.png | Shapez Industries / Sense_101 | blueprints/balancer-smart-splitter_all.png | 192×192 | 智能分离蓝图 |
| industries/crossing.png | Shapez Industries / Sense_101 | buildings/belt_crossing.png | 192×192 | 交叉传送带 |
| industries/crossing-blueprint.png | Shapez Industries / Sense_101 | blueprints/belt_crossing.png | 192×192 | 交叉传送带蓝图 |
| industries/hyper-in.png | Shapez Industries / Sense_101 | buildings/hyperlink-entrance.png | 192×384 | 超链接入口 |
| industries/hyper-in-blueprint.png | Shapez Industries / Sense_101 | blueprints/hyperlink-entrance.png | 192×384 | 超链接入口蓝图 |
| industries/hyper-out.png | Shapez Industries / Sense_101 | buildings/hyperlink-exit.png | 192×384 | 超链接出口 |
| industries/hyper-out-blueprint.png | Shapez Industries / Sense_101 | blueprints/hyperlink-exit.png | 192×384 | 超链接出口蓝图 |
| sq-x/swap.png | SQ-X / 梦想天生 | buildings/shape_swapper.png | 384×192 | 交换器 |
| industries/hyperline.png | Shapez Industries / Sense_101 | buildings/hyperlink-default_top.png | 192×192 | 超链接线 |
| industries/hyperline-blueprint.png | Shapez Industries / Sense_101 | blueprints/hyperlink-default_top.png | 192×192 | 超链接线蓝图 |
| industries/hyperline-icon.png | Shapez Industries / Sense_101 | ../ui/icons/hyperlink.png | 128×128 | 超链接菜单图标 |
| industries/crossing-icon.png | Shapez Industries / Sense_101 | ../ui/icons/belt_crossing.png | 128×128 | 交叉菜单图标 |
| sq-x/swap-icon.png | SQ-X / 梦想天生 | icons/shape_swapper.png | 128×128 | 交换菜单图标 |

按 192px/格核对全部尺寸，并对照参考代码的物料接口位置：智能合并为底/两侧入、顶出，智能分离为底入、顶/两侧出，交叉为底→顶和侧→侧独立通道，超链接入口接口在第 1 行、出口在第 0 行，交换器为两列底入顶出。物料角色由 src/game/catalog.ts 声明；智能合分流按 SI 行为转运，保留本模组既有槽位索引以兼容旧档。

原版建筑的标准菜单图标通过游戏现有 `building_icons/<id>.png` 样式引用，建筑实体直接使用原版资源。普通／二级隧道共用原版图标，二级在右下角叠加 II。小型合并／分离、部分电路变体提供独立功能图标。超链接出入口按用户要求另制原建筑缩略图文件；其他快捷栏只取专用图标，不自动回退到建筑贴图。镜像只翻转原图；没有专用蓝图的交换器以半透明原图显示。

切缝、消缝与左右切削使用原版旋转器机身，替换中央功能符号。0.2.7 实体渗染与虚拟渗染／旋转使用原版建筑和蓝图原像素；旧渗染适配图保留供旧实体使用。未配置专用贴图的电路由 `src/game/artwork.ts` 绘制。`buildingArtwork` 与 `toolbarArtwork` 分别供建筑和快捷栏调用。

## 原版与适配资源（0.2.4）

- `vanilla/rotater.png`、`rotater-ccw.png`、`rotater-rotate180.png` 及对应 `-blueprint.png`：从本机 shapez 1.5.6 `resources/app.asar` 内 `atlas0_hq.png` 按原图集坐标提取，保留原像素，作为旋转器素材。原路径分别为 `sprites/buildings/`、`sprites/blueprints/`；每张 144×144。
- `vanilla/cutter-icon.png`、`painter-icon.png`、`rotater-icon.png`：原版专用菜单图标，取自本机 `D:\project\shapez\qqbot_shapez\src\plugins\puzzle1\res\building_icons\`，每张 128×128。滚筒图直接用于渗染菜单，旋转图用于各旋转变体；剪刀图仅保留来源记录，不再用于切缝。
- `twelvefold/seamCut*`、`seamErase*`、`trimLeft*`、`trimRight*`：192×192 的建筑、蓝图、独立图标。机身基于原版旋转器；切缝为圆加顶部径向线，消缝为圆与朝内闭合箭头；左右切均为 0–30° 扇形，按实际两条切线区分。对应虚拟节点使用相同符号。
- `twelvefold/paint.png`、`paint-blueprint.png`：384×192，按实际物料口重绘，中央使用原版滚筒。
- `twelvefold/rotate*`：七种旋转机身与蓝图基于对应原版资源，在右下角添加角度。菜单复用原版旋转图标，逆时针水平翻转，角度由工具栏按原版 keybinding 样式显示在右下角。
- `twelvefold/hyper-in-icon.png`、`hyper-out-icon.png`：192×192，以表内 SI 出入口建筑图等比缩放、透明留边制作，保持机身轮廓、蓝／绿箭头和白色接口位置。
- `twelvefold/merger-icon.png`、`splitter-icon.png`、`merge-icon.png`、`split-icon.png`：192×192，独立绘制填充箭头，分别显示两路／三路分合流；建筑仍使用原版或 SI 原图。
- 本地素材生成记录：`.codex/reference/shapez/extract-artwork.py`、`make-twelvefold-artwork.py`。二者只读取原图数据，不加载游戏或运行模组。

## SI 智能隧道与电路角标（0.2.6）

下表贴图均逐字节复制自 Shapez Industries / Sense_101，建筑和蓝图各一份，均为 192×192。源目录仍为上文 SI sprites 目录。

| 文件（industries/ 下） | 建筑来源 | 蓝图来源（对应 -blueprint.png） | 接口 |
| --- | --- | --- | --- |
| smart-tunnel-0.png | buildings/underground_belt_entry-smart_0.png | blueprints/underground_belt_entry-smart_0.png | 直入 |
| smart-tunnel-1.png | buildings/underground_belt_exit-smart_1.png | blueprints/underground_belt_exit-smart_1.png | 直出 |
| smart-tunnel-2.png | buildings/underground_belt_entry-smart_2.png | blueprints/underground_belt_entry-smart_2.png | 左入 |
| smart-tunnel-3.png | buildings/underground_belt_exit-smart_3.png | blueprints/underground_belt_exit-smart_3.png | 左出 |
| smart-tunnel-4.png | buildings/underground_belt_entry-smart_4.png | blueprints/underground_belt_entry-smart_4.png | 右入 |
| smart-tunnel-5.png | buildings/underground_belt_exit-smart_5.png | blueprints/underground_belt_exit-smart_5.png | 右出 |

- `industries/smart-tunnel-icon.png`：128×128；以上直入建筑图等比缩放到 108×108，透明留边居中，保留 SI 外观。
- 选口／邻接更新行为参考 SI `js/extensions/underground_belt_extension.js`、`js/systems/smart_underground_belt.js`，由 `src/game/smart-tunnel.ts` 接入原版隧道系统。
- 闪电为 `src/game/circuit-badge.ts` 定义的共用 SVG，仅在底部快捷栏叠加。使用原版菜单主填色 `#8e919b`、外框色 `#63656b` 和 2.4px 描边，不写入建筑图片。

## 原版加工与功能图标（0.2.7）

- `vanilla/painter.png`、`painter-blueprint.png`：从上述原版图集提取的 288×144 原像素图片，对应实体渗染机的左入、右上入色、右出接口。
- `vanilla/virtual_processor-painter.png`、`virtual_processor-rotater.png` 及对应 `-blueprint.png`：原版图集 `sprites/buildings/` 与 `sprites/blueprints/`，144×144，逐字节复制提取文件。分别用于一格虚拟渗染和虚拟旋转，菜单使用已有原版 painter／rotater 专用图标。
- 图形分析与逻辑门分类直接引用原版 `building_icons/analyzer.png`、`logic_gate.png` 样式。分析器、圆内 R 和各门的专用菜单符号由 artwork 生成；菜单使用原版 70% 图片区域与留白。I／II 与角度由工具栏独立叠加。
- 两色导线都使用原版 wire 菜单图标；不再绘制蓝线专用图标。
- 电线扩展仅做源码评估，没有内嵌或移植 Wires-、Wires+ Community、Wires+ 的代码或素材。

## 原版电路机身适配（0.2.8／0.2.11）

以下文件均为 144×144，同时提供同名 `-blueprint.png`。原型来自上述原版图集的 `sprites/buildings/` 与 `sprites/blueprints/`，由 `build-circuit-artwork.py` 静态处理。

| twelvefold/ 下文件 | 原型 | 局部替换 |
| --- | --- | --- |
| analyzePiece、analyzeColor、analyzeSeam | virtual_processor-rotater.png | 中央片型／色滴／接缝标识，矩形 (51,61)–(93,122) 内按机身内侧遮罩替换 |
| simulateSeamCut、simulateSeamErase、simulateTrimLeft、simulateTrimRight | virtual_processor-rotater.png | 同一区域内的径向缝／闭合箭头／30° 角切削标识 |
| simulateSwap | virtual_processor-painter.png | 标识区域 (62,61)–(114,106)；将顶部输出框逆时针转 90°，复制 (0,45)–(61,99) 区域到左侧 |
| target1、target2 | constant_signal.png | 圆内 R 与 I／II，矩形 (38,64)–(108,117) |
| nand、nor、xnor | logic_gate.png、logic_gate-or.png、logic_gate-xor.png | 原标识上方增加反相横线，矩形 (60,62)–(84,67) |

矩形以左上角为原点、右下边界不包含在内。改动区域外保留原像素；一入一出机身使用内侧多边形遮罩，保留边框、底部圆角和阴影。标识采用原版灰蓝填充及粗描边。信号值仍由游戏显示。晶体管直接使用游戏现有建筑、端口、图片和图标。

PNG 经构建工具内嵌为 data URL；安装无额外图片下载。单文件 JS 同时包含所有源图片和生成规则，本清单随构建/打包说明交付。

## 用途介绍图（0.2.20）

`src/game/tutorials.ts` 在原版用途图片入口组合上述实际建筑图、浅灰背景与箭头。输入／输出图形使用共用领域操作和 `drawShape` 绘制为内嵌 PNG，组合图为 SVG data URL；不借用其他模组的关卡目标，不替换建筑机身。片型／颜色／接缝分析及新增反相门也使用各自的实际建筑图。没有新增外部图片或下载依赖。

## 原版镜像补充（0.2.23）

`vanilla/filter-mirrored.png`、`storage-mirrored.png`、`reader-mirrored.png` 及对应 `-blueprint.png`：从上述 shapez 1.5.6 原图集提取的同名建筑／蓝图做水平翻转，尺寸分别为 288×144、288×288、144×144，不重绘标识和机身。晶体管直接调用游戏现有 `transistor-mirrored` 图片，没有新增图片文件。

## 浅深颜色与混色机（0.3.0）

- `vanilla/deep-{red,green,blue,yellow,cyan,purple,white}.png`：原版 `sprites/colors/white.png` 的轮廓与透明度，按目标色乘原图亮度生成，供深色 ColorItem 使用。
- `vanilla/display-deep-{red,green,blue,yellow,cyan,purple,white}.png`：同样处理原版 `sprites/wires/display/white.png`，保留显示器原样式。
- `vanilla/mixer-mirrored.png` 及 `mixer-mirrored-blueprint.png`：原版混色机建筑／蓝图水平翻转，288×144，不重绘。
- 上述静态处理由 `build-color-artwork.py` 记录，源为本机原版图集。
- `twelvefold/target1.png` 及蓝图去掉 I，保留圆内 R，仍仅替换原标识区域。交换、虚拟交换、目标 II 的历史素材保留来源记录，当前构建不再引用。
- `vanilla/light-white.png`、`display-light-white.png`：同一原版白色物品／显示器素材染成浅白，覆盖白色信号的图像，避免浅白、深白在电路中外观相同；物品身份仍沿用原版 white。

## SI 智能合分流邻接外观（0.5.6）

`industries/merge-{center,left,right,both}.png` 与 `split-{center,left,right,both}.png` 及对应 `-blueprint.png`，共16张192×192原图，逐字节复制自上述SI目录的 `buildings/balancer-smart-{merger,splitter}_{center,left,right,both}.png` 和同名 `blueprints/` 文件。三支外观继续使用表中已有的 `merge.png`／`split.png`。

`src/game/smart-balancer.ts` 沿用SI `js/extensions/balancer_extension.js`、`js/systems/smart_balancer.js` 和 `js/components/hide_slots.js` 的原版加工器、三入口分配、邻接外观、地图缩略图及预览隐藏端口规则。旧镜像编号、两口接口和库存持久化由本模组适配。
