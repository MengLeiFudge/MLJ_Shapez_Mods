# 项目知识库

## 概览

同仓维护 shapez 一代玩法模组和 Shapez 2 性能插件。开发从对应代际目录进，各自管理依赖、构建、安装与发布。

## 结构

```text
.
├── README.md
├── DefaultPath.example.json      一代本机路径配置示例
├── shapez1/                      一代项目入口
└── shapez2/                      二代项目入口
```

## 去哪里找

| 任务 | 位置 |
| --- | --- |
| 一代 TypeScript 模组、构建工具、玩法合同 | [shapez1 开发指引](shapez1/AGENTS.md) |
| 二代 C# 插件、程序集核对、发布渠道 | [shapez2 开发指引](shapez2/AGENTS.md) |
| 辨认仓库与项目布局 | [仓库 README](README.md) |
| 本机安装与产物配置示例 | [DefaultPath.example.json](DefaultPath.example.json) |
| 忽略的工作区文件与目录 | [.gitignore](.gitignore) |
| 文本与二进制资源的 Git 属性 | [.gitattributes](.gitattributes) |

## 约定

- 从 `shapez1/AGENTS.md`、`shapez2/AGENTS.md` 进入各自的项目，再读取目标目录链上的指引。
- 文本使用 LF。资源按 `.gitattributes` 保留二进制原始字节。
- 模组改动验收并提交后，运行对应代际的 QQ 群交付命令，核对回执或同内容跳过；用户明确暂停或跳过时按当轮要求。平时只做本地提交和群交付，Git 推送与商店发布由用户另行指定。

## 禁止事项

- 本机 `DefaultPath.json`、构建输出和依赖目录由 `.gitignore` 排除，交付时只保留对应源码与配置示例。

## 独特风格

两代构建各自读取自己的项目入口和版本配置。入口、宿主适配点和符号引用在各代代码地图中列出。

## 命令

| 项目 | 已有命令与前置条件 |
| --- | --- |
| 一代依赖、静态检查、构建与打包 | [一代命令](shapez1/AGENTS.md#命令) |
| 二代编译、安装与发布 | [二代命令](shapez2/AGENTS.md#命令) |
| QQ 群交付 | [一代](shapez1/AfterBuildEvent/README.md#提交与-qq-发布)、[二代](shapez2/README.md#qq群交付) |

## 注意

一代的 `pack` 可更新本机安装。二代的发布脚本按渠道读取各自的凭据和目标，执行前查对应项目的命令说明。
