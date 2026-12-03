import { execFileSync, spawn, spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { copyFile, mkdir, mkdtemp, readFile, stat, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { committedSource, publishQq, zipContentHash } from "./qq-publish.mjs";
import { prepareThunderstore, publishThunderstore } from "./thunderstore-publish.mjs";

const workspace = fileURLToPath(new URL("../", import.meta.url));
const output = path.join(workspace, "build", "shapez2-publish");
const project = path.join(workspace, "shapez2", "Shapez2Performance");
const usage = `Shapez 2 发布工具（从仓库根目录执行）
  node shapez2/publish.mjs deliver-qq
  node shapez2/publish.mjs pack-qq
  node shapez2/publish.mjs pack-thunderstore --team <团队名> [--icon <PNG>]
  node shapez2/publish.mjs publish-thunderstore --team <团队名> [--icon <PNG>]
  node shapez2/publish.mjs pack-workshop
  node shapez2/publish.mjs publish-workshop [--item <条目ID>] [--content <官方模组目录>] [--preview <预览图>] [--notes <英中双语更新日志>] [--dry-run]
  node shapez2/publish.mjs update-workshop-descriptions [--item <条目ID>] [--dry-run]
  默认用已登录的 Steam 客户端发布到 3846106096，沿用各语言标题。可用 --title-en 和 --title-zh 指定标题。
  --notes（Change Notes）固定格式：首行 vx.x.x，空行后用「- 」写英文改动，再空行后用「- 」写内容一致的简体中文改动。
  SteamCMD 兼容路径加 --steamcmd。首次创建条目时另加 --item 0 和 --preview。`;

function run(tool, args) {
    const result = spawnSync(tool, args, { stdio: "inherit" });
    if (result.error) throw new Error(`无法运行 ${tool}。请确认工具已安装且位于 PATH 中`, { cause: result.error });
    if (result.status !== 0) throw new Error(`${tool} 执行失败（${result.signal ?? result.status}）`);
}

async function releaseDirectory(prefix) {
    await mkdir(output, { recursive: true });
    return mkdtemp(path.join(output, `${prefix}-`));
}

function buildBepInEx(buildProperties = []) {
    if (!process.env.Shapez2ManagedDir?.trim()) throw new Error("请设置 Shapez2ManagedDir，指向 Shapez 2 的 Managed 目录");
    const csproj = path.join(project, "Shapez2Performance.csproj");
    run("dotnet", ["build", csproj, "-c", "Release", ...buildProperties]);
    const metadata = execFileSync("dotnet", ["msbuild", csproj, "-nologo", "-p:Configuration=Release", ...buildProperties,
        "-getProperty:Version,TargetPath"], { encoding: "utf8", timeout: 10_000 });
    const { Version: version, TargetPath: dll } = JSON.parse(metadata).Properties;
    if (!/^\d+\.\d+\.\d+$/.test(version) || path.basename(dll) !== "Shapez2Performance.dll")
        throw new Error("Shapez2Performance 的版本或 DLL 路径无效，请核对 .csproj");
    return { version, dll };
}

async function packQq() {
    const stage = await releaseDirectory("qq");
    const { version, dll } = buildBepInEx([`-p:ArtifactsPath=${path.join(stage, "artifacts")}`,
        `-p:PathMap=${stage}=/_/shapez2-qq`, "-p:IncludeSourceRevisionInInformationalVersion=false", "-p:EnableSourceLink=false"]);
    const content = path.join(stage, "content");
    const plugin = "BepInEx/plugins/Shapez2Performance/Shapez2Performance.dll";
    const entries = [plugin, "README.md"];
    await mkdir(path.dirname(path.join(content, plugin)), { recursive: true });
    await copyFile(dll, path.join(content, plugin));
    await copyFile(path.join(project, "README.md"), path.join(content, "README.md"));
    const zip = path.join(stage, `Shapez2Performance-${version}.zip`);
    const tar = process.platform === "win32" ? path.join(process.env.SystemRoot ?? "C:\\Windows", "System32", "tar.exe") : "bsdtar";
    run(tar, ["-a", "-cf", zip, "-C", content, ...entries]);
    const contentHash = await zipContentHash(content, entries);
    console.log(`QQ群安装包：${zip}`);
    return { zip, contentHash };
}

async function thunderstore(command, args) {
    const { values: { team, icon } } = parseArgs({ args, options: { team: { type: "string" }, icon: { type: "string" } } });
    if (!team || !/^[A-Za-z0-9_]+$/.test(team)) throw new Error("请用 --team 指定 Thunderstore 团队名");
    if (icon !== undefined && path.extname(icon).toLowerCase() !== ".png") throw new Error("--icon 需要 256×256 PNG 图标");

    const stage = await releaseDirectory("thunderstore");
    const iconPath = icon ? path.resolve(icon) : fileURLToPath(new URL("./thunderstore-icon.png", import.meta.url));
    await copyFile(iconPath, path.join(stage, "icon.png"));
    await copyFile(path.join(project, "README.md"), path.join(stage, "README.md"));
    const { version, dll } = buildBepInEx();
    await copyFile(dll, path.join(stage, "Shapez2Performance.dll"));
    const name = "Shapez2Performance";
    const release = command === "publish-thunderstore" ? await prepareThunderstore(team, name, version) : null;
    const bundledCli = path.join(output, "tools", process.platform === "win32" ? "tcli.exe" : "tcli");
    const cli = existsSync(bundledCli) ? bundledCli : "tcli";

    const config = path.join(stage, "thunderstore.toml");
    await writeFile(config, `[package]
namespace = "${team}"
name = "${name}"
versionNumber = "${version}"
description = "For Shapez 2 >= 1.2.0. Faster loading, saves, blueprints, factories and asteroid maps. Fixes blueprint rotation and replacement, belt overflow and animation, map seeds, fluid jumps and Windows shutdown."
websiteUrl = "https://github.com/MengLeiFudge/MLJ_Shapez_Mods"
containsNsfwContent = false

[package.dependencies]
BepInEx-BepInExPack = "5.4.2305"

[build]
icon = "icon.png"
readme = "README.md"
outdir = "out"

[[build.copy]]
source = "Shapez2Performance.dll"
target = "plugins/Shapez2Performance.dll"

[publish]
repository = "https://thunderstore.io"
communities = ["shapez-2"]

[publish.categories]
shapez-2 = ${JSON.stringify(release?.categories ?? ["mods"])}
`);
    run(cli, ["build", "--config-path", config]);
    const zip = path.join(stage, "out", `${team}-${name}-${version}.zip`);
    if (!(await stat(zip)).isFile()) throw new Error(`Thunderstore ZIP 不存在：${zip}`);
    console.log(`Thunderstore 打包完成：${zip}`);
    if (release) await publishThunderstore(cli, config, zip, release);
}

async function packWorkshop() {
    if (!process.env.Shapez2ManagedDir?.trim()) throw new Error("请设置 Shapez2ManagedDir，指向 Shapez 2 的 Managed 目录");
    const harmony = process.env.Shapez2HarmonyXPath?.trim();
    if (!harmony || path.basename(harmony) !== "0Harmony.dll")
        throw new Error("请用 Shapez2HarmonyXPath 指定创意工坊 HarmonyX 条目中的 0Harmony.dll");

    const stage = await releaseDirectory("workshop-build");
    const artifacts = path.join(stage, "artifacts");
    const content = path.join(stage, "content");
    const csproj = path.join(project, "Shapez2Performance.csproj");
    const buildProperties = ["-p:Shapez2Workshop=true", `-p:ArtifactsPath=${artifacts}`];
    run("dotnet", ["build", csproj, "-c", "Release", ...buildProperties]);
    const metadata = execFileSync("dotnet", ["msbuild", csproj, "-nologo", "-p:Configuration=Release", ...buildProperties,
        "-getProperty:Version,TargetPath"], { encoding: "utf8", timeout: 10_000 });
    const { Version: version, TargetPath: dll } = JSON.parse(metadata).Properties;
    const manifest = JSON.parse(await readFile(path.join(project, "workshop-manifest.json"), "utf8"));
    if (!/^\d+\.\d+\.\d+$/.test(version) || path.basename(dll) !== manifest.Assemblies[0])
        throw new Error("Workshop 版本或 DLL 路径无效，请核对项目和 Workshop 清单");

    await mkdir(content);
    await copyFile(dll, path.join(content, path.basename(dll)));
    await writeFile(path.join(content, "manifest.json"), JSON.stringify({ Version: version, ...manifest }, null, 2) + "\n");
    console.log(`Workshop 打包完成：${content}`);
    return content;
}

function vdfString(value) {
    return `"${value.replaceAll("\\", "\\\\").replaceAll('"', '\\"').replace(/\r?\n/g, "\\n")}"`;
}

function runWorkshop(user, vdf) {
    return new Promise((resolve, reject) => {
        const steamcmd = process.env.SHAPEZ2_STEAMCMD?.trim() || "steamcmd";
        const child = spawn(steamcmd, ["+login", user, "+workshop_build_item", vdf, "+quit"], { stdio: ["inherit", "pipe", "pipe"] });
        let output = "";
        for (const [source, destination] of [[child.stdout, process.stdout], [child.stderr, process.stderr]]) {
            source.on("data", chunk => {
                destination.write(chunk);
                output = (output + chunk.toString()).slice(-16_384);
            });
        }
        child.once("error", error => reject(new Error(`无法运行 ${steamcmd}。请核对 SHAPEZ2_STEAMCMD 或 PATH 中的 SteamCMD`, { cause: error })));
        child.once("close", (code, signal) => {
            if (code !== 0 || !/Success\.\s+(?:Uploaded|Published|Updated)\s+item/i.test(output))
                reject(new Error(`SteamCMD 未确认上传（${signal ?? code}）。请核对创意工坊记录和 ${vdf} 后再重试`));
            else resolve();
        });
    });
}

async function readWorkshopManifest(directory) {
    const manifestPath = path.join(directory, "manifest.json");
    const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
    const { Version: version, Title: title, Description: description, Assemblies: assemblies } = manifest ?? {};
    if (typeof version !== "string" || !version.trim() || typeof title !== "string" || !title.trim() ||
        typeof description !== "string" || !Array.isArray(assemblies) || !assemblies.length)
        throw new Error(`${manifestPath} 须包含 Shapez 2 官方的 Version、Title、Description 和 Assemblies`);
    for (const assembly of assemblies) {
        if (typeof assembly !== "string" || !/^[\w.-]+\.dll$/i.test(assembly) || !(await stat(path.join(directory, assembly))).isFile())
            throw new Error(`${manifestPath} 指定的程序集必须是模组目录内的 DLL：${assembly}`);
    }
    return manifest;
}

async function workshopSteamCmd({ directory, item, preview, notes, manifest }) {
    const user = process.env.SHAPEZ2_STEAM_USER;
    if (!user || !/^[A-Za-z0-9_][A-Za-z0-9_-]*$/.test(user)) throw new Error("请在 SHAPEZ2_STEAM_USER 中设置 Steam 登录名");

    const properties = { appid: "2162800", publishedfileid: item, contentfolder: directory.replaceAll("\\", "/") };
    if (item === "0") Object.assign(properties, { visibility: "2", title: manifest.Title, description: manifest.Description });
    if (preview) properties.previewfile = preview.replaceAll("\\", "/");
    if (notes) properties.changenote = notes;
    const vdf = path.join(await releaseDirectory("workshop"), "item.vdf");
    const fields = Object.entries(properties).map(([key, value]) => `    "${key}" ${vdfString(value)}`);
    await writeFile(vdf, ['"workshopitem"', "{", ...fields, "}", ""].join("\n"));
    console.log(`准备上传 Workshop ${manifest.Version}，发布配置 ${vdf}`);
    await runWorkshop(user, vdf);
    const updated = await readFile(vdf, "utf8");
    const id = /"publishedfileid"\s*"([1-9]\d*)"/.exec(updated)?.[1];
    if (!id || (item !== "0" && item !== id)) throw new Error(`SteamCMD 回写的条目 ID 无法核对，请查看 ${vdf}`);
    console.log(`Workshop ${manifest.Version} 已上传：https://steamcommunity.com/sharedfiles/filedetails/?id=${id}\n回执：${vdf}`);
}

async function workshop(command, args) {
    const descriptionsOnly = command === "update-workshop-descriptions";
    const { values } = parseArgs({ args, options: {
        item: { type: "string", default: "3846106096" }, "dry-run": { type: "boolean" },
        "title-en": { type: "string" }, "title-zh": { type: "string" },
        ...(!descriptionsOnly && {
            content: { type: "string" }, preview: { type: "string" }, notes: { type: "string" }, steamcmd: { type: "boolean" },
        }),
    } });
    const { content, item, notes = "", steamcmd, "dry-run": dryRun = false, "title-en": titleEn, "title-zh": titleZh } = values;
    if (!/^(0|[1-9]\d{0,19})$/.test(item) || BigInt(item) > (1n << 64n) - 1n)
        throw new Error("--item 必须是有效的 Workshop 条目 ID");
    if (item === "0" && !(steamcmd && values.preview))
        throw new Error("首次创建 Workshop 条目请使用 --steamcmd --item 0 --preview <预览图>");
    if (steamcmd && (dryRun || titleEn !== undefined || titleZh !== undefined))
        throw new Error("--dry-run、--title-en 和 --title-zh 由本机 Steam 客户端路径支持，请去掉 --steamcmd");
    const preview = values.preview === undefined ? undefined : path.resolve(values.preview);
    if (preview && !(await stat(preview)).isFile()) throw new Error(`Workshop 预览图必须是文件：${preview}`);

    if (!steamcmd) {
        if (process.platform !== "win32" || process.arch !== "x64")
            throw new Error("本机 Steam 客户端发布需要 Windows x64 上的 Node.js。可用 --steamcmd 使用兼容路径");
        if (!process.env.Shapez2ManagedDir?.trim())
            throw new Error("请设置 Shapez2ManagedDir，指向 Shapez 2 的 Managed 目录");
    }

    const directory = descriptionsOnly ? undefined : content === undefined ? await packWorkshop() : path.resolve(content);
    if (steamcmd) {
        await workshopSteamCmd({ directory, item, preview, notes, manifest: await readWorkshopManifest(directory) });
        return;
    }

    const stage = await releaseDirectory("workshop");
    const request = path.join(stage, "request.json");
    await writeFile(request, JSON.stringify({ item, directory, preview, notes, dryRun, titleEn, titleZh, project }, null, 2) + "\n");
    const uploader = fileURLToPath(new URL("./workshop-uploader/WorkshopUploader.csproj", import.meta.url));
    const artifacts = path.join(stage, "artifacts");
    const bin = path.join(stage, "uploader");
    console.log(`Workshop 回执目录：${stage}`);
    run("dotnet", ["build", uploader, "-c", "Release", `-p:ArtifactsPath=${artifacts}`, "-o", bin]);
    run("dotnet", [path.join(bin, "WorkshopUploader.dll"), request]);
}

try {
    const [command, ...args] = process.argv.slice(2);
    if (!command || command === "--help" || args.includes("--help")) console.log(usage);
    else if (command === "pack-thunderstore" || command === "publish-thunderstore") await thunderstore(command, args);
    else if (command === "deliver-qq" || command === "pack-qq") {
        parseArgs({ args });
        const commit = command === "deliver-qq" ? committedSource(workspace) : null;
        if (commit?.branch === "") throw new Error("请切换到 Git 分支后再发群");
        const { zip, contentHash } = await packQq();
        if (commit) await publishQq(workspace, output, zip, contentHash, commit);
    } else if (command === "pack-workshop") {
        parseArgs({ args });
        await packWorkshop();
    } else if (command === "publish-workshop" || command === "update-workshop-descriptions") await workshop(command, args);
    else throw new Error(usage);
} catch (error) {
    console.error(error.message);
    if (error.cause) console.error(error.cause.message ?? error.cause);
    process.exitCode = 1;
}
