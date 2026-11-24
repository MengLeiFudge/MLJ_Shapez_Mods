# 原版引擎场景导出

用途图由原版shapez 1.5.6和当前Twelvefold的实体、输送、加工、电路及绘图系统生成。输入是格子、建筑、朝向、物料和截取时刻；输出是PNG。这里不拼贴建筑图，不另写加工或输送算法，也不启动完整游戏入口、读取玩家存档。

## 生成

在 `shapez1/` 安装现有开发依赖后执行。

```bash
node Twelvefold/tools/render-scenes.mjs
```

打开 `http://127.0.0.1:4319/`，点击“生成用途图”。本机服务25分钟后关闭，也可在终端按Ctrl+C结束。生成器读取[usage-scenes.json](usage-scenes.json)，依次放置实体、以60Hz运行到指定时刻，再用原版地图及物品绘图导出。PNG写入 `Twelvefold/assets/tutorials/`，全量成功后更新该目录的 `index.ts`；游戏内只嵌入成品PNG。

本地输入默认取本机Steam的 `D:\Steam\steamapps\common\shapez.io\resources\app.asar`（WSL路径）以及仓库根目录的 `.codex/reference/shapez/bundle.js`。安装或参考文件位置不同时，用环境变量 `SHAPEZ_ARCHIVE`、`SHAPEZ_SOURCE` 指定实际文件；`atlas.json`始终从所选`bundle.js`同目录读取。原版源码必须是当前核对过的1.5.6格式；入口不匹配时停止。原版引擎与完整图集只写入忽略目录 `build/twelvefold-scenes/`，不加入模组发行包。

可用现有Playwright CLI及其Chromium打开上述本地页面并点击生成；无需给项目添加浏览器依赖。`?scene=crossing`只重画一张，不覆盖场景清单和导入表。新增目录建筑时可用 `?defaults=1`从当前 `catalog.ts`生成默认接法并重建全部配置，再调整JSON构图。`node Twelvefold/tools/render-scenes.mjs --prepare`只更新页面及脚本，不启动服务。

## 参数

`usage-scenes.json`是场景数组。格子A1为左上角，列为A–Z，行从1开始；需要画面外或负坐标时使用零起点的`"x,y"`。建筑格子表示实际占地原点，完整占地按原版局部格旋转换算。导出固定600×600像素，取景边长为非传送带主体的最长边加一格，居中保留约半格；设备、接线和显示器均计入主体，延伸带子不参与放大比例。例如1×3格的接收器、导线和显示器按4×4格截取。

| 字段 | 含义 |
| --- | --- |
| id | 对应 `catalog.ts` 的建筑ID，也作为输出PNG名 |
| columns、rows | 场景原始布局宽高；实际取景由主体占地计算 |
| view | 导出时计算并保存的`x、y、size`，表示正方形取景范围 |
| layer | `regular`或`wires`，决定绘图层 |
| placements | 建筑清单，每项为building、cell、rotation；rotation按0/90/180/270度指定朝向 |
| rotationVariant | 可选；缺省时调用实际建筑的邻接选型逻辑；隧道端点可明确0直入、1直出、2/3左入/出、4/5右入/出 |
| signal | 恒定信号源的实际物品信号；支持下述物料名 |
| feeds | 在cell处传送带注入item；item可为物料名或轮流供给的数组，rate为每秒注入次数，也可用times指定时刻 |
| seconds | 运行至该秒数后截取；实体示例默认24秒，纯电路默认1.8秒，不改变游戏机器参数 |

物料名 `seamed` 为顶部有缝的无色大圆，`raw`为无缝大圆，`blue-star`为蓝色N轮廓，`red-circle`为红色大圆，`template`为顶部有缝的N模板。支持 `color:red/green/blue`、`true/false`及完整图形短码；全部通过当前模组和原版物品类型创建，不绘制假物料。

传送带沿真实进出方向延伸至取景框外，多格机器的全部占地都参与避让；在画面外持续来料，按原版背压逐步积满，沿用原版物品尺寸。默认rate为8，堵塞时本次连续供料等待下个时刻；使用times的单次投料若被堵塞则报告错误。各独立线路使用不同图形，分离器轮流输入多种形状，出口只显示实际加工或分配后的物料。合分流接齐三路，世界外观按邻接更新。实体用途图参照原版传送带和旋转器PNG的白底`#ffffff`与浅网格`#fbfbfb`，仅隔离导出主题改色。

电路元件以及需要展示模板接线的实体加工机使用`layer: "wires"`。导出按原版顺序先画实体，再调用`HUDWiresOverlay.generateTilePattern/draw`绘制绿色遮罩，随后画电路。场景内放置实际显示器连接输入分支和输出，再调用原版`DisplaySystem.drawChunk`将显示器读数叠回电路视图，避免遮罩和端子挡住信号。显示器朝向及有效示例信号都写入JSON，结果由真实电路求值，不人工填写。原版自带的电路用途图继续沿用原图。

## 隧道机身

```bash
python3 Twelvefold/tools/build-smart-tunnel-artwork.py
```

依赖现有Pillow。读取 `assets/industries/smart-tunnel-{0..5}.png` 的六种SI机身，将主体底色换为原版一级灰色 `(121,122,128)`、二级白色 `(240,244,253)`。底色邻域内与轮廓混合的抗锯齿像素，按原混合比例同步换色；保留箭头、蓝绿端口、外轮廓、透明度与投影。两级均使用纯机身；实体通过灰白底色区分，蓝图复用原SI六图。写入 `assets/smart-tunnel/tier{1,2}-{0..5}.png`。原图及作者见[素材来源](../assets/SOURCES.md)。
