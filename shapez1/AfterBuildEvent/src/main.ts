import { fileURLToPath } from "node:url";
import path from "node:path";
import { stat } from "node:fs/promises";
import { discoverMods, checkTypes, checkLocalization, readJson } from "./validation.ts";
import { buildMod, packageMod } from "./artifacts.ts";
import { committedSource, readPublishTarget, preparePublication, publishArtifact } from "./publishing.ts";
import { prepareModio, publishModio } from "./modio.ts";

const root = fileURLToPath(new URL("../../", import.meta.url));
const workspace = path.resolve(root, "..");
const usage = `共用 shapez 一代模组工具\n  npm run check -- [--mod Twelvefold | --all]\n  npm run build -- [--mod Twelvefold | --all]\n  npm run pack -- [--mod Twelvefold | --all] [--output ModZips]\n  npm run publish -- --mod Twelvefold [--target qq|modio|all]\n默认选择全部模组。publish 要求先提交改动，再重新打包和发布，默认只发布到 QQ。`;
interface Options { command: "check" | "build" | "pack" | "list" | "publish"; mod?: string; output?: string; target?: "qq" | "modio" | "all" }
function options(args: string[]): Options | null {
    if (args.includes("--help") || args.includes("-h")) { console.log(usage); return null }
    const command = args.shift();
    if (command !== "check" && command !== "build" && command !== "pack" && command !== "list" && command !== "publish") throw new Error(usage);
    const result: Options = { command };
    let all = false;
    for (let i = 0; i < args.length; i++) {
        const arg = args[i]!;
        if (arg === "--all" && !all) { all = true; continue }
        if (arg === "--target" && command === "publish" && !result.target) {
            const value = args[++i];
            if (value !== "qq" && value !== "modio" && value !== "all") throw new Error("--target 可选 qq、modio 或 all");
            result.target = value;
            continue;
        }
        if ((arg === "--mod" && !result.mod) || (arg === "--output" && !result.output)) {
            const value = args[++i]; if (!value || value.startsWith("--")) throw new Error(`${arg} 需要一个值`);
            if (arg === "--mod") result.mod = value; else result.output = value;
        } else throw new Error(`未知或重复参数：${arg}`);
    }
    if (all && result.mod) throw new Error("--all 与 --mod 不能同时使用");
    if (command === "publish" && !result.mod) throw new Error("publish 必须用 --mod 指定一个模组");
    if (result.output && command !== "pack") throw new Error("--output 只用于 pack");
    return result;
}
/** 解析产物和游戏模组目录；支持在 WSL 使用用户指定的 Windows 盘符路径。 */
function outputPath(value: string): string {
    if (process.platform !== "win32" && /^[A-Za-z]:[\\/]/.test(value)) return `/mnt/${value[0]!.toLowerCase()}/${value.slice(3).replace(/\\/g, "/")}`;
    return path.resolve(workspace, value);
}
/** 读取打包与可选的游戏安装目录；--output 只覆盖打包目录。 */
async function packagePaths(override: string | undefined): Promise<{ output: string; modsDirectory?: string }> {
    const filename = path.join(workspace, "DefaultPath.json");
    let config: { packageOutput?: unknown; modsDirectory?: unknown } = { packageOutput: "ModZips" };
    try { await stat(filename); config = await readJson(filename) as typeof config }
    catch (error) { if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error }
    if (!config || typeof config !== "object" || Array.isArray(config)) throw new Error("DefaultPath.json 必须是对象");
    const output = override ?? config.packageOutput;
    if (typeof output !== "string" || !output.trim()) throw new Error("DefaultPath.json 必须包含非空 packageOutput");
    if (config.modsDirectory !== undefined && (typeof config.modsDirectory !== "string" || !config.modsDirectory.trim())) throw new Error("DefaultPath.json 的 modsDirectory 必须是非空路径");
    return { output: outputPath(output), modsDirectory: typeof config.modsDirectory === "string" ? outputPath(config.modsDirectory) : undefined };
}
async function main(): Promise<void> {
    const selected = options(process.argv.slice(2)); if (!selected) return;
    const projects = await discoverMods(root), mods = selected.mod ? projects.filter(project => project.name === selected.mod) : projects;
    if (!mods.length) throw new Error(`模组不存在：${selected.mod}；可选：${projects.map(project => project.name).join(", ")}`);
    if (selected.command === "list") { mods.forEach(mod => console.log(`${mod.name} ${mod.metadata.version} (${mod.metadata.id})`)); return }
    const publishing = selected.command === "publish";
    const target = publishing ? await readPublishTarget(root, selected.mod!) : null;
    const website = target && (selected.target === "modio" || selected.target === "all") ? prepareModio(target) : null;
    const publication = target && selected.target !== "modio" ? preparePublication(workspace, target) : null;
    const source = publication?.commit ?? (publishing ? committedSource(workspace) : null);
    checkTypes(root, mods);
    const locales = new Map<string, Awaited<ReturnType<typeof checkLocalization>>>();
    for (const mod of mods) {
        const locale = await checkLocalization(mod); locales.set(mod.name, locale);
        console.log(`静态检查通过：${mod.name}${locale ? `；${locale.languages.length} 种语言，每种 ${locale.keys} 个基础文案及安装说明` : ""}`);
    }
    if (selected.command === "check") return;
    const paths = (selected.command === "pack" || publishing) ? await packagePaths(selected.output) : null;
    for (const mod of mods) {
        const built = await buildMod(root, mod, locales.get(mod.name) ?? null);
        if (paths) {
            const artifact = await packageMod(built, paths.output, path.join(workspace, ".codex", "trash"), paths.modsDirectory);
            if (publication) await publishArtifact(workspace, artifact, publication);
            if (website && source) {
                const current = committedSource(workspace);
                if (current.commit_hash !== source.commit_hash || current.branch !== source.branch)
                    throw new Error("构建期间 Git 提交或分支发生变化，请重新发布");
                await publishModio(workspace, artifact, mod.metadata.version, website);
            }
        }
    }
}
try { await main() }
catch (error) {
    console.error(error instanceof Error ? error.message : String(error));
    const cause = error && typeof error === "object" && "cause" in error ? error.cause : null;
    if (cause) console.error(cause instanceof Error ? cause.message : String(cause));
    process.exitCode = 1;
}
