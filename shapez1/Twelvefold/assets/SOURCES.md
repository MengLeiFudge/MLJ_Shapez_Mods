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
| industries/hyperline-left.png | Shapez Industries / Sense_101 | buildings/hyperlink-default_left.png | 192×192 | 超链接线（左向） |
| industries/hyperline-left-blueprint.png | Shapez Industries / Sense_101 | blueprints/hyperlink-default_left.png | 192×192 | 超链接线左向蓝图 |
| industries/hyperline-right.png | Shapez Industries / Sense_101 | buildings/hyperlink-default_right.png | 192×192 | 超链接线（右向） |
| industries/hyperline-right-blueprint.png | Shapez Industries / Sense_101 | blueprints/hyperlink-default_right.png | 192×192 | 超链接线右向蓝图 |
| industries/hyperline-icon.png | Shapez Industries / Sense_101 | ../ui/icons/hyperlink.png | 128×128 | 超链接菜单图标 |
| industries/crossing-icon.png | Shapez Industries / Sense_101 | ../ui/icons/belt_crossing.png | 128×128 | 交叉菜单图标 |
| sq-x/swap-icon.png | SQ-X / 梦想天生 | icons/shape_swapper.png | 128×128 | 交换菜单图标 |

按 192px/格核对全部尺寸，并对照参考代码的物料接口位置：智能合并为底/两侧入、顶出，智能分离为底入、顶/两侧出，交叉为底→顶和侧→侧独立通道，超链接入口接口在第 1 行、出口在第 0 行，交换器为两列底入顶出。物料角色由 src/game/catalog.ts 声明；智能合分流按 SI 行为转运，保留本模组既有槽位索引以兼容旧档。

原版建筑的标准菜单图标通过游戏现有 `building_icons/<id>.png` 样式引用，建筑实体直接使用原版资源。普通／二级隧道共用原版图标，二级在右下角叠加 II。小型合并／分离、部分电路变体提供独立功能图标。超链接出入口按用户要求另制原建筑缩略图文件；其他快捷栏只取专用图标，不自动回退到建筑贴图。镜像只翻转原图；没有专用蓝图的交换器以半透明原图显示。

切缝、消缝与左右切削使用原版旋转器机身，替换中央功能符号。0.2.7 实体渗染与虚拟渗染／旋转使用原版建筑和蓝图原像素；旧渗染适配图保留供旧实体使用。0.5.0以来现用建筑必须明确登记实体、蓝图和独立菜单图标，优先复用原版，仅按功能和端口作局部适配，并记录原图和生成步骤。`src/game/artwork.ts` 只查找专用素材及翻转镜像，不提供通用机身、文字或图标兜底；缺少登记直接报出建筑ID。`buildingArtwork` 与 `toolbarArtwork` 分别供建筑和快捷栏调用。

## 原版与适配资源（0.2.4）

- `vanilla/rotater.png`、`rotater-ccw.png`、`rotater-rotate180.png` 及对应 `-blueprint.png`：从本机 shapez 1.5.6 `resources/app.asar` 内 `atlas0_hq.png` 按原图集坐标提取，保留原像素，作为旋转器素材。原路径分别为 `sprites/buildings/`、`sprites/blueprints/`；每张 144×144。
- `vanilla/cutter-icon.png`、`painter-icon.png`、`rotater-icon.png`：原版专用菜单图标，取自本机 `D:\project\shapez\qqbot_shapez\src\plugins\puzzle1\res\building_icons\`，每张 128×128。滚筒图直接用于渗染菜单，旋转图用于各旋转变体；剪刀图仅保留来源记录，不再用于切缝。
- `twelvefold/seamCut*`、`seamErase*`、`trimLeft*`、`trimRight*`：192×192 的建筑、蓝图、独立图标。机身基于原版旋转器；切缝为圆加顶部径向线，消缝为圆与朝内闭合箭头；左右切均为 0–30° 扇形，按实际两条切线区分。对应虚拟节点使用相同符号。
- `twelvefold/paint.png`、`paint-blueprint.png`：384×192，按实际物料口重绘，中央使用原版滚筒。
- `twelvefold/rotate*`：旋转机身与蓝图基于对应原版资源，在右下角添加角度。菜单复用原版旋转图标，逆时针水平翻转，角度由工具栏按原版 keybinding 样式显示在右下角。新增 ±120°、±150° 的生成方式见下文。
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
- 0.2.6曾在底部快捷栏叠加原版灰蓝配色的闪电SVG；0.6.14起移除角标及专用代码，机身、蓝图和独立功能图标保留。

## 原版加工与功能图标（0.2.7）

- `vanilla/painter.png`、`painter-blueprint.png`：从上述原版图集提取的 288×144 原像素图片，对应实体渗染机的左入、右上入色、右出接口。
- `vanilla/virtual_processor-painter.png`、`virtual_processor-rotater.png` 及对应 `-blueprint.png` 逐字节取自原版图集 `sprites/buildings/` 与 `sprites/blueprints/`，各 144×144。分别用作虚拟渗染机与定角虚拟旋转机身原型。
- 圆内 R 与各门的专用菜单符号由 `src/game/catalog-icons.ts` 逐项登记，沿用既有SVG路径与原版灰蓝配色。
- 两色导线都使用原版 wire 菜单图标；不再绘制蓝线专用图标。
- 0.6.3引入Wires+的直线／拐角导线隧道及用途图片，具体来源和提取步骤见下文；未引入其余电线扩展。

## 原版电路机身适配（0.2.8／0.2.11）

以下文件均为 144×144，同时提供同名 `-blueprint.png`。原型来自上述原版图集的 `sprites/buildings/` 与 `sprites/blueprints/`，由 `build-circuit-artwork.py` 静态处理。

| twelvefold/ 下文件 | 原型 | 局部替换 |
| --- | --- | --- |
| target1、target2 | constant_signal.png | 圆内 R 与 I／II，矩形 (38,64)–(108,117) |
| nand、nor、xnor | logic_gate.png、logic_gate-or.png、logic_gate-xor.png | 原标识上方增加反相横线，矩形 (60,62)–(84,67) |

矩形以左上角为原点、右下边界不包含在内。改动区域外保留原像素；一入一出机身使用内侧多边形遮罩，保留边框、底部圆角和阴影。标识采用原版灰蓝填充及粗描边。信号值仍由游戏显示。晶体管直接使用游戏现有建筑、端口、图片和图标。

PNG 经构建工具内嵌为 data URL；安装无额外图片下载。单文件 JS 同时包含所有源图片和生成规则，本清单随构建/打包说明交付。

## 用途介绍图（0.2.20）

`src/game/tutorials.ts` 通过原版用途图片入口，按真实端口将实际建筑图、原版传送带与导线组合为接法图。超链接展示入口、连接段、出口的完整连接；智能隧道展示一对同级出入口，第二级保留II角标。用途图为内嵌SVG，不替换机身，不再使用独立的输入／输出图形链或启动时的Canvas加工示例。

## 原版镜像补充（0.2.23）

`vanilla/filter-mirrored.png`、`storage-mirrored.png`、`reader-mirrored.png` 及对应 `-blueprint.png`：从上述 shapez 1.5.6 原图集提取的同名建筑／蓝图做水平翻转，尺寸分别为 288×144、288×288、144×144，不重绘标识和机身。晶体管直接调用游戏现有 `transistor-mirrored` 图片，没有新增图片文件。

## 浅深颜色与混色机（0.3.0）

- `vanilla/deep-{red,green,blue,yellow,cyan,purple,white}.png`：原版 `sprites/colors/white.png` 的轮廓与透明度，按目标色乘原图亮度生成，供深色 ColorItem 使用。
- `vanilla/display-deep-{red,green,blue,yellow,cyan,purple,white}.png`：同样处理原版 `sprites/wires/display/white.png`，保留显示器原样式。
- `vanilla/mixer-mirrored.png` 及 `mixer-mirrored-blueprint.png`：原版混色机建筑／蓝图水平翻转，288×144，不重绘。
- 上述静态处理由 `build-color-artwork.py` 记录，源为本机原版图集。
- `twelvefold/target1.png` 及蓝图去掉 I，保留圆内 R，仍仅替换原标识区域。交换、虚拟交换的历史素材保留来源记录，当前构建不再引用；目标II的旧素材从0.6.0起重新用于有消色路线。
- `vanilla/light-white.png`、`display-light-white.png`：同一原版白色物品／显示器素材染成浅白，覆盖白色信号的图像，避免浅白、深白在电路中外观相同；物品身份仍沿用原版 white。

## SI 智能合分流邻接外观（0.5.6）

`industries/merge-{center,left,right,both}.png` 与 `split-{center,left,right,both}.png` 及对应 `-blueprint.png`，共16张192×192原图，逐字节复制自上述SI目录的 `buildings/balancer-smart-{merger,splitter}_{center,left,right,both}.png` 和同名 `blueprints/` 文件。三支外观继续使用表中已有的 `merge.png`／`split.png`。

`src/game/smart-balancer.ts` 沿用SI `js/extensions/balancer_extension.js`、`js/systems/smart_balancer.js` 和 `js/components/hide_slots.js` 的原版加工器、三入口分配、邻接外观、地图缩略图及预览隐藏端口规则。旧镜像编号、两口接口和库存持久化由本模组适配。

## 旋转器角度补齐（0.5.10）

`twelvefold/rotate4.png`、`rotate5.png` 使用 `vanilla/rotater.png`；`rotateMinus4.png`、`rotateMinus5.png` 使用 `vanilla/rotater-ccw.png`。四种蓝图分别使用对应原版 `-blueprint.png`，共生成8张192×192图片。原图均为上文记录的 shapez 1.5.6 图集提取素材。

生成脚本为本目录的 `build-rotation-artwork.py`。在 `shapez1/` 执行 `python3 Twelvefold/assets/build-rotation-artwork.py`；需要 Pillow 和 `/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf`。脚本仅读取已入库的原版PNG，不需要游戏或外部素材目录。

处理沿用既有30°、60°、90°旋转器的步骤：原图以Lanczos放大到768×768；在192像素逻辑画布的(177,178)处，以右对齐基线、26像素DejaVu Sans Bold叠加120°或150°；最后以Lanczos缩小到192×192。实体角标色为RGBA(100,102,110,255)，蓝图为(46,145,192,255)。除角标外不增删图案，保留原机身轮廓、阴影、旋转箭头和上下物料接口。

菜单直接复用已入库的 `rotate-icon.png`／`rotateCCW-icon.png`，角度仍由工具栏单独显示，不另画一套图标。`src/game/borrowed-assets.ts` 为这四种变体登记实体、蓝图和菜单素材。

## 电路加工机与专用素材登记（0.5.10）

`twelvefold/templateCut.png`、`templateErase.png` 及对应蓝图，分别复用本目录已有的 `seamCut`、`seamErase` 原版适配素材。切割机只在圆内增加(96,69)至(128,101)的切角线，线宽4像素、颜色取原图(96,80)处的接缝色；消缝机保留原符号。两台均保留原机身、阴影和上下物料口。

0.6.10起移除此前裁取并叠加的侧面晶体管凸口；信号接口与物料进料同向，缺信号提示直接复用原版ItemProcessorOverlaysSystem。原晶体管素材保留作其他已登记资源来源，不再用于这两台机身。

生成命令为 `python3 Twelvefold/assets/build-template-artwork.py`，依赖Pillow，所有输入均已入库。输出4张192×192建筑／蓝图和1张切割菜单图标。切割菜单基于已有 `seamCut-icon.png`，增加(96,24)至(168,96)的9像素切角线；消缝菜单复用 `seamErase-icon.png`。

`src/game/catalog-icons.ts` 仅登记当前仍在用的逻辑门、三个分析器及目标获取的专用SVG菜单符号，保留其既有路径、颜色和留白，不接受任意建筑标签。所有现用加工、物流、电路建筑均由 `borrowed-assets.ts` 登记机身和蓝图；原版建筑继续使用引擎自带资源。历史退役建筑不补素材。

## 虚拟批量加工（0.5.11）

`twelvefold/simulateTemplateCut.png`、`simulateTemplateErase.png` 及对应蓝图，共4张144×144图片，基于已入库的 `vanilla/virtual_processor-painter.png` 和 `virtual_processor-painter-blueprint.png`。原图来源见0.2.7记录。保留原版外壳、顶部输出显示框、底部输入及右侧输入，只替换中央(48,62)–(97,108)的滚筒标识，矩形外保留原像素。

仍由 `build-template-artwork.py` 生成：以原图(35,85)的背景色填充局部矩形，在4倍画布上绘制切角加开缝／向内消缝符号，再以Lanczos缩小后粘回。实体与蓝图沿用既有虚拟机符号的灰蓝配色；菜单分别复用 `templateCut-icon.png`、`seamErase-icon.png`，不增加另一套图标。

## 整图选区与比较（0.5.12）

生成命令：`python3 Twelvefold/assets/build-selection-artwork.py <原版sprites目录> [建筑ID...]`。需要Pillow和DejaVuSans字体；第一个参数指向已从shapez 1.5.6图集提取的`sprites/`目录，其下须有`buildings/`和`blueprints/`。不指定建筑ID时生成全部现行选区素材，指定时只更新这些建筑；未知ID立即报错。生成物位于 `twelvefold/`，由 `borrowed-assets.ts` 逐项登记，没有通用绘图回退。

| 新建筑 | 原版机身 | 修改范围 |
| --- | --- | --- |
| maskColor | virtual_processor-painter | (48,62)–(97,108)，滚筒替换为色滴 |
| maskPiece、makeSeams | virtual_processor-stacker | (48,76)–(96,113)，层叠符号替换为片型／径向缝 |
| maskSeams | virtual_processor-rotater | (51,61)–(93,122)，沿用内侧多边形遮罩，替换旋转符号 |
| maskAnd | logic_gate | (51,64)–(94,108)，&替换为∩ |
| maskOr | logic_gate-or | (51,64)–(94,98)，+替换为∪，保留底部弧线 |
| maskNot | logic_gate-not | (50,83)–(94,119)，三角内部添加¬ |
| compareGreater、compareLess | comparator | (49,83)–(97,120)，=替换为>／< |

九台新机器保持144×144；上述区域外保留原版像素。局部符号采用4倍绘制、Lanczos缩小；实体灰蓝填色与深灰描边，蓝图沿用原版蓝色系。九张128×128专用菜单图标使用对应功能符号，不缩放整张建筑图。

0.5.12曾单独生成旧档的两格布局；0.6.8起删除全部21张`legacy_*.png`、兼容注册和生成分支。当前脚本只生成现行一格建筑、蓝图及专用图标；镜像功能区域的处理见0.6.14记录。上文旧版处理方式作为历史来源记录，不再适用于当前版。

## 合并／分离菜单图标（0.5.17）

`vanilla/balancer-icon.png` 从本机 `D:\project\shapez\qqbot_shapez\src\plugins\puzzle1\res\building_icons\balancer.png` 原样复制，128×128；作为原版曲线、箭头比例与配色的参考。原像素中主要不透明色为填充 `(142,145,155)` 和外框 `(99,101,107)`。

生成命令为 `python3 Twelvefold/assets/build-logistics-icons.py`，依赖Pillow。以128像素逻辑画布、4倍采样绘制三路汇入与三路分出的连续曲线，通路宽14像素、外描边3像素，箭头宽32像素、高20像素。先合并各支路遮罩，再统一描边，避免交汇处出现重叠内边框；以Lanczos输出192×192的 `twelvefold/merge-icon.png` 和 `split-icon.png`。只替换两张菜单图标，实体与蓝图仍使用SI原图。

## 安全染色入口（0.5.20）

`twelvefold/safeSeams.png` 与蓝图为144×144，复用原版 `virtual_processor-painter` 的机身、显示窗和底部／右侧输入；只在(48,62)–(97,108)替换滚筒为带勾色滴。独立菜单图标 `safeSeams-icon.png` 为128×128，使用同一功能符号。

由 `build-selection-artwork.py` 沿用4倍绘制与Lanczos缩小生成；原图路径、提取来源及配色与0.5.12一致。当前脚本包含安全入口在内合计生成10张建筑、10张蓝图和10张菜单图标，不再生成0.5.0的两格兼容布局。

## 双路线目标获取器（0.6.0）

目标II直接复用既有`twelvefold/target2.png`及蓝图，来源仍为原版`constant_signal.png`，不重绘机身或接口。第一读取器沿用圆内R，第二读取器沿用原R／II局部标识。菜单图标在`catalog-icons.ts`明确登记，第二台沿用第一台圆框、原版灰蓝填充和描边，只增加小号II；不引入通用绘图分支。

## 建筑接法图（0.6.2，历史；0.6.6起由引擎场景PNG替代）

`vanilla/belt.png`、`balancer-merger.png`、`balancer-splitter.png`均为144×144原版PNG，逐字节复制自上述shapez 1.5.6图集提取目录`.codex/reference/shapez/sprites/buildings/`中的`belt_top.png`、`balancer-merger.png`、`balancer-splitter.png`。前者用于用途图的传送带，后二者只用于两口兼容变体的实际机身。

生成入口为`src/game/tutorials.ts`的`installTutorials`：使用48像素一格的浅色网格，按`catalog.ts`的输入、输出和信号端口坐标放置已登记PNG；传送带按进出方向旋转，导线接到实际信号口。智能隧道使用既有SI素材和与实体相同的II角标；超链接组合已有三件机身。构建时内嵌PNG，注册时仅拼装SVG，无外部下载，不启动游戏或运行加工样例。当时目录的50个自定义建筑、两种智能隧道及两口兼容变体均注册用途图。0.6.6起当前目录不再提供两口形态，旧机器读档时转换为新机；用途图改为下文的引擎场景PNG。

新增建筑的完整要求见[建筑规范](../BUILDING-STANDARDS.md)。

## Wires+导线隧道（0.6.3）

来源为Wires+1.5.3，作者SkimnerPhi，源码仓库为https://github.com/SkimnerPhi/wires-plus ，模组主页为https://skimnerphi.net/mods/wires-plus 。本次按用户指定引入其中forward（直线）与turn（拐角）两种隧道，不引入其他变体或新的依赖。素材来自本机`%APPDATA%/shapez.io/mods/SI/wires-plus.mod.js`。

复现命令：`python3 Twelvefold/assets/import-wire-tunnels.py <wires-plus.mod.js>`，依赖Pillow。脚本只解析webpack模块内的PNG数据和图集JSON，不执行模组。模块6795为HQ图集，5817为图集坐标；裁出以下矩形，按spriteSourceSize偏移还原为144×144透明画布，不缩放、不重绘原像素。

| wires-plus/下文件 | 图集原路径 | 裁切x/y/w/h | 画布内x/y |
| --- | --- | --- | --- |
| straight.png | sprites/buildings/wire_tunnel-forward.png | 777/449/32/134 | 56/5 |
| straight-blueprint.png | sprites/blueprints/wire_tunnel-forward.png | 1190/429/33/136 | 56/4 |
| corner.png | sprites/buildings/wire_tunnel-turn.png | 966/568/86/83 | 56/56 |
| corner-blueprint.png | sprites/blueprints/wire_tunnel-turn.png | 1960/935/87/86 | 55/54 |

`straight-tutorial.png`、`corner-tutorial.png`分别原样取自模块4233、5785，600×600，展示真实通路和封闭面。通过原版addVariantToExistingBuilding注册建筑、蓝图和用途图；主栏沿用原版wire_tunnel系列图标，右侧变体显示实际建筑图。连接方式参考Wires+的forward上下通、turn下右通，由`src/game/wire-tunnels.ts`按原版网络结构接入，旋转只变换方向；无需Wires+的自定义组件。

## 引擎场景用途图与两级隧道（0.6.6）

`tutorials/*.png`合计52张，覆盖当前50个自定义建筑及两级智能隧道。由`tools/render-scenes.mjs`读取本机原版1.5.6引擎与HQ图集、捆绑当前模组的实际注册和系统，通过`tools/scene-renderer.ts`构建原版GameRoot、实体管理、地图和系统管理器。`tools/usage-scenes.json`记录格子、朝向、信号、来料时刻及截取时间；场景实际运行输送、加工和电路，最后调用原版地图、传送带物品、实体及导线绘图导出。每格96像素，使用正方形画布，场景居中且四周至少留半格；横竖格距一致，物品保持原版尺寸，多路使用不同图形并疏放。隧道采用紧凑横向构图，游戏内只注册成品PNG，不执行此工具。

复现命令及参数见[场景导出说明](../tools/README.md)。本地原版资源来自上文Steam安装，完整引擎与图集只放在忽略的build目录，不随模组打包。原版入口模块不执行；应用设置、离线时钟和无选择状态由工具提供，输送与加工仍运行真实系统。Wires+已有用途图保持原文件。

`smart-tunnel/tier{1,2}-{0..5}.png`共12张192×192机身，基于上文SI六种原图，将主体底色由`#d3d7df`换为原版隧道一级`#797a80`、二级`#f0f4fd`。由`tools/build-smart-tunnel-artwork.py`和Pillow生成；底色邻域内与轮廓混合的抗锯齿像素按相同比例换色，端口、箭头、轮廓、透明度和投影保留。实体与蓝图均使用纯机身；实体通过灰白底色区分，蓝图复用原SI六图。两级名称分别为“智能隧道”“二级智能隧道”，级别顺序沿用原版；未改变接口、射程或缓存规则。

## 镜像与超链接清晰度（0.6.10）

`vanilla/painter-mirrored.png`和`painter-mirrored-blueprint.png`逐字节取自原版1.5.6图集中`sprites/buildings/painter-mirrored.png`与`sprites/blueprints/painter-mirrored.png`，各288×144；保留原版物料左右通路，只将染料口由上侧移到下侧。实际接口按原版MetaPainterBuilding.updateVariants配置，素材层优先使用该专用镜像，不对整张普通染色机做水平反射。

`twelvefold/hyperline.png`、`hyperline-left.png`、`hyperline-right.png`由`python3 Twelvefold/assets/build-hyperline-artwork.py`及Pillow生成，三张均为192×192实色机身：分别读取已入库的SI原图`industries/hyperline.png`（顶向）、`industries/hyperline-left.png`、`industries/hyperline-right.png`（左右向），保留RGB、尺寸和轮廓，将alpha按255/130同比例提升并限制至255；透明画布仍透明，抗锯齿边缘同比例处理。原SI文件和蓝图不改。超链接三张用途图以及电路切割、消缝两张接法图通过现有原版引擎场景导出器重画；电路信号线接到新的底部端口。

## 选区切角、片型模板与选区包含

`twelvefold/makeTrimLeft*`、`makeTrimRight*`、`geometryTemplate*` 由 `python3 Twelvefold/assets/build-corner-artwork.py` 和 Pillow 生成。机身与蓝图从 `vanilla/virtual_processor-painter.png` 及对应蓝图取 144×144 原图，保留顶部显示框、底部图形口和侧面选区口，只改中央 (48,62)–(97,108)。以 30° 圆扇及切线表示片型，选区切角模板旁的双色方块表示筛选。菜单图标在独立的 128×128 画布绘制功能符号。

`python3 Twelvefold/assets/build-selection-artwork.py <原版sprites目录> maskContains` 从原版比较器机身和蓝图生成选区包含，仅把中央 (48,83)–(96,120) 换成 ⊇。实体与蓝图镜像时整图水平翻转，端口左右互换，符号随之变成 ⊆。菜单图标使用独立的 128×128 画布。

## 电路层与信号读数（0.6.12）

重画29张自定义电路用途图及实体电路切割、消缝两张接法图，共31张，沿用上述原版引擎和HQ图集。场景参数保存在`tools/usage-scenes.json`，`tools/scene-renderer.ts`按原版顺序绘制实体、`HUDWiresOverlay`绿色遮罩和电路；需要时同场保留传送带和实体加工。输入分支及输出接入原版显示器，最后调用`DisplaySystem.drawChunk`将实际读数叠回电路视图，避免绿色遮罩和端子遮住信号。图形、布尔或颜色都取真实网络求值，基础示例采用有输出的接法，不填造结果；原版自带的电路用途图保持原图。

## 用途图比例、配色与功能符号（0.6.14）

55张`assets/tutorials/*.png`由同一原版引擎场景工具重新导出，固定600×600。`tools/usage-scenes.json`保存主体取景范围：设备、导线及显示器的最长边加一格，延伸传送带不计入主体；1×1加工机按2×2格，1×3接收器示例按4×4格取景。带子按真实接口延伸至画外，连续来料与画外末端背压使画面内满载，多个线路使用不同形状。实体示例运行24秒，纯电路示例1.8秒；保持游戏机器速度、实际加工结果和物品比例。

白底与网格颜色取自本机原版1.5.6安装包`async-resources.css`内传送带、旋转器用途PNG的`#ffffff`和`#fbfbfb`；仅工具的隔离主题使用这两色。电路仍按0.6.12的绿色层和实际显示器读数导出。图形配色取自原版`enumColorsToHexCode`：红`#ff666a`、绿`#78ff66`、蓝`#66a7ff`、黄`#fcf52a`、紫`#dd66ff`、青`#00fcff`、白`#ffffff`、无色`#aaaaaa`，由`domain/shape.ts`统一供实际图形绘制使用，不改染色规则。

`python3 Twelvefold/assets/build-selection-artwork.py <原版sprites目录> maskAnd maskOr maskNot`只重画这三台的建筑、蓝图和菜单共9张图；机身替换区域保持上表不变。∩／∪／¬按实际字形边界裁切后等比缩放，机身最大边32像素，参照原版与、或、非符号；菜单使用128像素画布的既有80%区域，保留4倍采样和Lanczos缩小。

`borrowed-assets.ts` 对需要保留符号方向的虚拟加工机登记功能矩形，painter 原型为 (47,62)–(97,108)，stacker 原型为 (48,76)–(96,113)。两处矩形都以 144×144 原图为基准，沿水平中心对称。`artwork.ts` 在原图尺寸的 SVG 画布上用整数坐标裁切功能区域，贴到反射后的机身上。实体图直接叠加，蓝图先用遮罩挖掉反射图中的同一区域，再贴回原图以保留原始透明度。渗染机继续优先使用原版专用镜像。

## 定角虚拟旋转与用途图

`python3 Twelvefold/assets/build-rotation-artwork.py` 读取已入库的 144×144 原版虚拟旋转机身及蓝图，顺时针机型保留原像素，逆时针机型只水平反射箭头所在的 (54,84)–(90,119)。菜单沿用与两个 30° 实体旋转机相同的正反向箭头专用图标。

`tools/usage-scenes.json` 中四个场景分别演示 `geometryTemplate`、`maskContains`、`simulateRotateCW` 和 `simulateRotateCCW`。从原版引擎连接显示器导出输入及结果，输出至 `assets/tutorials/`。复现步骤见[场景导出说明](../tools/README.md)。

## 选区交、并机身符号

`python3 Twelvefold/assets/build-selection-artwork.py <原版sprites目录> maskAnd maskOr` 复用原版与门、或门机身和蓝图。中央符号共用最大边 32 像素的 ∩ 字形，以纵向翻转得到 ∪。两台符号均以原图的 y=81 为中心。对应用途图通过 `?scene=maskAnd` 和 `?scene=maskOr` 重新导出。
