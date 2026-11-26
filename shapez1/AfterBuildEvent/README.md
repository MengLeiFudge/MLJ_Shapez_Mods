# AfterBuildEvent

shapez 一代的 TypeScript 构建与打包程序，运行在 Node.js 22.18.0 及以上版本。它查找 `shapez1/<ModName>/mod.json` 与 `src/main.ts`，生成游戏可加载的单文件 JavaScript 和版本化安装包。

## 命令

在 `shapez1/` 执行以下命令。

```bash
npm ci
npm run check
npm run build -- --mod Twelvefold
npm run pack -- --mod Twelvefold
npm run pack -- --all
npm run pack -- --mod Twelvefold --output ModZips
node --experimental-strip-types AfterBuildEvent/src/main.ts list
```

默认选择全部模组；`--mod` 按模组目录名选择一个，不能与 `--all` 同时使用。`--help` 显示命令说明。

| 命令 | 行为 |
| --- | --- |
| check | 模组元数据、TypeScript 静态诊断、全语言文案与安装说明检查 |
| build | 完成 check 后，用 esbuild 生成自包含 IIFE JavaScript |
| pack | 完成 check 并重新 build，输出独立 JS、版本化 ZIP、哈希与清单，并按本机配置复制 JS 到游戏模组目录 |
| publish | 从已提交源码重新检查、构建、打包并复制本机安装，按 `--target` 上传到 QQ、mod.io 或两个渠道 |
| list | 只列出已发现模组的名称、版本和 ID |

失败返回非零退出状态。元数据 JSON、入口或说明缺失，文案缺项、空译文、占位符不同以及外部构建依赖都会阻止产物生成。

## 模组约定

每个模组目录包含：

```text
<ModName>/mod.json
<ModName>/src/main.ts
<ModName>/README.md
<ModName>/CHANGELOG.md
```

`mod.json` 是版本与游戏元数据的唯一来源。源码通过 `__MOD_METADATA__` 读取构建时嵌入的对象，并调用 shapez 一代的 `$shapez_registerMod` 注册。图片等资源随 JavaScript 内嵌。

有多语言数据的模组同时提供 `src/i18n/schema.json`、`catalogs.json` 与 `install.json`。schema 保存核对过的目标游戏版本、完整语言清单与有序文案键；catalogs 按语言和分组保存等长译文行；install 保存每种语言的安装说明，构建时将 `{scriptName}` 替换为实际带版本号的 JS 文件名。工具检查覆盖、分组、键唯一、数量、非空字符串和 `{name}` 占位符一致性。

TypeScript Program 只读取所选模组及其导入依赖、共用工具的源码，获取诊断，不执行模组模块。打包明确使用本次构建的文件集合，排除 dist 旧文件、源代码、依赖、本机配置和存档。

## 输出

以下 `dist` 和 `build` 构建报告位于 `shapez1/`，`ModZips` 与 QQ 发布回执位于仓库根目录。

```text
<ModName>/dist/<ModName>_<version>.js
<ModName>/dist/mod.json
<ModName>/dist/README.md
<ModName>/dist/CHANGELOG.md
<ModName>/dist/INSTALL.txt       有多语言安装数据时
<ModName>/dist/manifest.json
build/<ModName>.metafile.json   esbuild 依赖清单
ModZips/<ModName>_<version>.js
ModZips/<ModName>-<version>.zip
ModZips/<ModName>-<version>.zip.sha256
ModZips/<ModName>-<version>.zip.manifest.json
```

ZIP 内使用上述 dist 文件名，时间戳固定。输出目录中的独立 JS 与 ZIP 内 JS 使用同一份构建数据，可直接安装。manifest 记录版本、语言、静态验证边界，以及各文件字节数与 SHA-256；ZIP 旁的清单额外记录整个包的大小与哈希。产物与复制到游戏目录的 JS 均通过临时文件替换写入，保留文件的完整性。

## 本机路径

将仓库根目录的 `DefaultPath.example.json` 复制为同级的 `DefaultPath.json`。

```json
{
  "packageOutput": "ModZips",
  "modsDirectory": "C:\\Users\\MLJ\\AppData\\Roaming\\shapez.io\\mods"
}
```

`packageOutput` 决定 ZIP 与独立 JS 的输出目录，`modsDirectory` 是可选的游戏模组目录；配置后，`pack` 会复制本次构建的 `<ModName>_<version>.js`，覆盖同版本文件；同目录下本工具生成且模组 ID 一致的其他版本 JS（含旧无版本号文件）归档到仓库 `.codex/trash/`，防止重复加载。复制失败会返回非零退出状态。相对路径以仓库根目录为基准；Windows 下支持盘符路径，WSL 下 `C:\\...` 形式映射到 `/mnt/c/...`。`--output` 只覆盖产物输出目录，仍使用本机配置中的 `modsDirectory`。没有本机配置时输出到根目录 ModZips，不自动复制。本机文件被 Git 忽略。

## 提交与 QQ 发布

提交采用 `类型(具体模块): 改动内容`，例如 `修复(显示): 按色相配对排列浅深颜色`。范围使用显示、运输、染色、推送等实际模块，不使用模组名称；标题不带版本号，版本由 `mod.json` 与安装包文件名记录。正文只补充必要细节，不重复标题。

每次完成改动后，必须依次自审和静态检查、提交本次改动、生成版本化 JS 与 ZIP、本地安装更新、上传指定 QQ 群文件夹并发送更新说明。最后核对安装文件哈希与群发布回执，所有步骤完成才算交付完成。这是用户持续授权的固定流程，每次直接执行；仅用户明确要求暂停或跳过时调整。
提交后在 `shapez1/` 执行以下命令，一次完成检查、构建、打包、本地安装与群发布。

```bash
npm run publish -- --mod Twelvefold
```

发布命令要求 Git 工作区干净并处于一个分支，使用当前提交的标题和正文作为更新说明；单行提交只在通知正文中展示一次，有正文时分别展示标题和正文。它不代为提交，也不执行 Git 远程推送。先前改动尚未提交、构建失败、目录不匹配或回执不完整时返回非零状态。

目标保存在 `AfterBuildEvent/publish-targets.json`。十二工坊发布到群 `1163635014` 的 `s1-十二工坊（难度极高，萌新勿入！）`；每次先按名称唯一查询已有目录 ID，不创建文件夹、不回退群根目录。发布的 ZIP 包含带版本号的 JS 和安装说明。

与 DSP AfterBuildEvent 共用 `http://127.0.0.1:8080/admin/api/artifacts/publish-local` 本机接口。请求包含当前 Git 分支／提交、ZIP 路径和 SHA-256，服务端复核哈希并按展开内容去重。同内容不会重复上传；同名旧文件仅由服务端按当前机器人上传者范围清理。不同版本的 ZIP 文件名不同，保留旧版。

客户端查询上限 35 秒，发布上限 60 秒。请求和成功响应保存在 `build/qq-publish-<ZIP文件名>.request.json`／`.receipt.json`，核对群号、目录 ID、文件名与哈希后才报告成功。超时或失败不自动重试：先查群目录和服务端发布状态；已上传但通知失败时，服务端支持相同内容重试补发说明。任一步失败都必须说明失败步骤和原因，保留已完成结果，不得按完整交付报告成功。

## 发布到 mod.io

首次发布时，在 mod.io 的 shapez 页面创建模组条目。在 `AfterBuildEvent/publish-targets.json` 中以模组目录名为键，将条目的数字模组 ID 填入 `modioId`。每个模组各填一项，十二工坊已配置。发布时用 `--mod` 选择模组。

将有该模组上传权限的个人访问令牌设为 `SHAPEZ1_MODIO_TOKEN`。发布请求发往 `https://u-32147295.modapi.io/v1`。在 `shapez1/` 执行以下命令。

```bash
npm run publish -- --mod Twelvefold --target modio
npm run publish -- --mod Twelvefold --target all
```

`modio` 只上传网站，`all` 先完成 QQ 发布，再上传同一个 ZIP。默认目标是 `qq`。上传使用 [mod.io Add Modfile API](https://docs.mod.io/restapi/docs/add-modfile)，以 `mod.json` 的版本发布，提交时请求将新文件设为当前版本。工具支持单个不超过 100 MB 的 ZIP。

已有同版本且内容一致时直接记录回执。同一版本对应不同内容时，提高 `mod.json` 版本或核对网站上的文件。遇到超时或回执无法核对，先检查模组的文件列表。成功时 `build/modio-<模组ID>-<ZIP文件名>.receipt.json` 记录文件 ID、版本和 ZIP 的 SHA-256。

若返回 `HTTP 403 / 11139`，检查个人访问令牌的模组权限。

## 验证边界

该工具完成静态诊断、语言结构检查、构建和真实打包。游戏行为、界面显示、译文质量、数值平衡与性能需要相应的游玩验证。
