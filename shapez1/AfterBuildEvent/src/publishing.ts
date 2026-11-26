import { execFileSync } from "node:child_process";
import { readFile, realpath } from "node:fs/promises";
import path from "node:path";
import { readJson } from "./validation.ts";
import { sha256, writeAtomic, type Artifact } from "./artifacts.ts";

const endpoint = "http://127.0.0.1:8080/admin/api/artifacts";
interface Commit { branch: string; commit_hash: string; commit_subject: string; commit_detail: string }
export interface Publication { commit: Commit; groupId: number; folderName: string }
const git = (root: string, args: string[]): string => execFileSync("git", args, { cwd: root, encoding: "utf8", timeout: 10_000 }).trim();
function object(value: unknown, label: string): Record<string, unknown> {
    if (!value || typeof value !== "object" || Array.isArray(value)) throw new Error(`${label} 必须是对象`);
    return value as Record<string, unknown>;
}
/** 提交后再构建和推送，避免把未提交的代码标成当前提交。 */
export function committedSource(root: string): Commit {
    if (git(root, ["status", "--porcelain", "--untracked-files=all"])) throw new Error("请先提交本次改动，再执行 publish；工作区还有未提交文件");
    const branch = git(root, ["symbolic-ref", "--quiet", "--short", "HEAD"]);
    const commit_hash = git(root, ["rev-parse", "HEAD"]), commit_subject = git(root, ["log", "-1", "--format=%s"]);
    const commit_detail = git(root, ["log", "-1", "--format=%b"]);
    return { branch, commit_hash, commit_subject, commit_detail };
}
export async function readPublishTarget(root: string, mod: string): Promise<Record<string, unknown>> {
    const config = object(await readJson(path.join(root, "AfterBuildEvent", "publish-targets.json")), "发布目标");
    return object(config[mod], `publish-targets.json 中 ${mod} 的发布目标`);
}
export function preparePublication(root: string, target: Record<string, unknown>): Publication {
    const { groupId, folderName } = target;
    if (typeof groupId !== "number" || !Number.isSafeInteger(groupId) || groupId <= 0 || typeof folderName !== "string" || !folderName.trim() || folderName.length > 100 || /[\x00-\x1f\x7f]/.test(folderName))
        throw new Error("publish-targets.json 中所选模组的 groupId 或 folderName 无效");
    return { commit: committedSource(root), groupId, folderName };
}
async function request(route: string, body?: unknown): Promise<Record<string, unknown>> {
    try {
        const response = await fetch(`${endpoint}/${route}`, {
            method: body === undefined ? "GET" : "POST", signal: AbortSignal.timeout(body === undefined ? 35_000 : 60_000),
            headers: body === undefined ? undefined : { "Content-Type": "application/json" },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        const text = await response.text();
        if (!response.ok) throw new Error(`HTTP ${response.status}: ${text.slice(0, 1000)}`);
        return object(JSON.parse(text) as unknown, "QQ 发布接口响应");
    } catch (error) {
        throw Object.assign(new Error(body === undefined ? "无法查询 QQ 群文件夹" : "QQ 发布结果未确认；请先核对群文件和服务端发布状态，不要直接重传"), { cause: error });
    }
}
/** 与 DSP AfterBuildEvent 共用本机接口；按名称唯一定位目录，核对回执后才报告成功。 */
export async function publishArtifact(root: string, artifact: Artifact, publication: Publication): Promise<void> {
    const { groupId, folderName, commit } = publication;
    const folders = await request(`group-folders?group_id=${groupId}`);
    if (folders.group_id !== groupId || !Array.isArray(folders.folders)) throw new Error("QQ 群文件夹响应与目标不符");
    const matches = folders.folders.map(value => object(value, "QQ 群文件夹")).filter(folder => folder.folder_name === folderName);
    const folderId = matches[0]?.folder_id;
    if (matches.length !== 1 || typeof folderId !== "string" || !folderId.trim() || folderId === "/")
        throw new Error(`群 ${groupId} 中无法唯一定位文件夹「${folderName}」；未上传文件`);
    const filename = await realpath(artifact.filename), relative = path.relative(await realpath(root), filename);
    if (relative === ".." || relative.startsWith(`..${path.sep}`) || path.isAbsolute(relative) || path.extname(filename) !== ".zip")
        throw new Error("QQ 发布产物必须是当前仓库内的 ZIP");
    if (sha256(await readFile(filename)) !== artifact.sha256) throw new Error("ZIP 在打包后发生变化；未上传文件");
    const current = committedSource(root);
    if (current.commit_hash !== commit.commit_hash || current.branch !== commit.branch) throw new Error("构建期间 Git 提交或分支发生变化；请重新发布");
    const name = path.basename(filename), payload = {
        timestamp: new Date().toISOString(), project_id: "mlj_shapez_mods", ...commit,
        // QQ 接口要求非空正文；单行提交只放入正文，避免标题被展示两遍。
        commit_subject: commit.commit_detail ? commit.commit_subject : "",
        commit_detail: commit.commit_detail || commit.commit_subject,
        files: [{ path: filename, name, sha256: artifact.sha256, targets: [groupId], folder_id: folderId }],
    };
    const record = path.join(root, "build", `qq-publish-${name}`);
    await writeAtomic(`${record}.request.json`, JSON.stringify(payload, null, 2) + "\n");
    console.log(`发布到 QQ 群 ${groupId} / ${folderName}：${name}；提交 ${commit.commit_hash.slice(0, 8)}`);
    const receipt = await request("publish-local", payload);
    await writeAtomic(`${record}.receipt.json`, JSON.stringify(receipt, null, 2) + "\n");
    if (receipt.ok !== true || !Array.isArray(receipt.uploaded) || !Array.isArray(receipt.skipped) || !Array.isArray(receipt.deleted))
        throw new Error(`QQ 发布回执不完整；请核对 ${record}.receipt.json`);
    const records = [...receipt.uploaded, ...receipt.skipped].map(value => object(value, "QQ 发布回执"));
    if (records.length !== 1 || !records.every(item => item.group_id === groupId && item.folder_id === folderId && item.name === name && item.sha256 === artifact.sha256 && typeof item.content_sha256 === "string" && /^[0-9a-f]{64}$/.test(item.content_sha256)))
        throw new Error(`QQ 发布回执与本次产物不符；请核对 ${record}.receipt.json`);
    console.log(`QQ 发布确认：${receipt.uploaded.length ? "已上传并通知" : "内容相同，已跳过重复上传"}；回执 ${record}.receipt.json`);
}
