import { execFileSync } from "node:child_process";
import { createHash, randomUUID } from "node:crypto";
import { mkdir, readFile, realpath, rename, writeFile } from "node:fs/promises";
import path from "node:path";

const endpoint = "http://127.0.0.1:8080/admin/api/artifacts";
const groupId = 1163635014;
const folderName = "s2-萌泪开发的模组";
const sha256 = data => createHash("sha256").update(data).digest("hex");

export function committedSource(root) {
    const git = (...args) => execFileSync("git", args, { cwd: root, encoding: "utf8", timeout: 10_000 }).trim();
    if (git("status", "--porcelain", "--untracked-files=all")) throw new Error("工作区还有未提交的文件，请提交后再发群");
    return {
        branch: git("branch", "--show-current"),
        commit_hash: git("rev-parse", "HEAD"),
        commit_subject: git("log", "-1", "--format=%s"),
        commit_detail: git("log", "-1", "--format=%b"),
    };
}

// Feed exactly the staged ZIP entries in the same order and framing used by qqbot.
export async function zipContentHash(directory, entries) {
    const hash = createHash("sha256");
    const sorted = entries.slice().sort((left, right) => {
        const a = left.toLowerCase(), b = right.toLowerCase();
        return a < b ? -1 : a > b ? 1 : left < right ? -1 : left > right ? 1 : 0;
    });
    for (const entry of sorted) {
        const bytes = await readFile(path.join(directory, entry));
        hash.update(`${entry}\0${bytes.length}\0`).update(bytes).update("\0");
    }
    return hash.digest("hex");
}

async function request(route, payload) {
    const upload = payload !== undefined;
    try {
        const response = await fetch(`${endpoint}/${route}`, {
            method: upload ? "POST" : "GET", redirect: "error",
            signal: AbortSignal.timeout(upload ? 60_000 : 35_000),
            headers: upload ? { "Content-Type": "application/json" } : undefined,
            body: upload ? JSON.stringify(payload) : undefined,
        });
        const text = await response.text();
        if (!response.ok) throw new Error(`HTTP ${response.status}: ${text.slice(0, 1000)}`);
        return JSON.parse(text);
    } catch (error) {
        throw new Error(upload ? "QQ 群交付未确认，请先查群文件和 QQBot 回执，再决定是否重试" : "无法查询 QQ 群文件夹", {
            cause: error.cause ?? error,
        });
    }
}

async function readReceipt(filename) {
    try {
        return JSON.parse(await readFile(filename, "utf8"));
    } catch (error) {
        if (error.code === "ENOENT" || error instanceof SyntaxError) return null;
        throw error;
    }
}

export async function publishQq(root, output, zip, contentHash, commit) {
    const filename = await realpath(zip);
    const relative = path.relative(await realpath(root), filename);
    if (relative.startsWith(`..${path.sep}`) || relative === ".." || path.isAbsolute(relative) || path.extname(filename) !== ".zip")
        throw new Error("发群产物须为当前仓库内的 ZIP");

    const folders = await request(`group-folders?group_id=${groupId}`);
    if (folders?.group_id !== groupId || !Array.isArray(folders.folders)) throw new Error("QQ 群文件夹回执与目标群不符");
    const matches = folders.folders.filter(folder => folder?.folder_name === folderName);
    const folderId = matches[0]?.folder_id;
    if (matches.length !== 1 || typeof folderId !== "string" || !folderId.trim() || folderId === "/")
        throw new Error(`请核对群 ${groupId} 的文件夹「${folderName}」；QQBot 未返回唯一的已有目录`);

    const current = committedSource(root);
    if (current.commit_hash !== commit.commit_hash || current.branch !== commit.branch)
        throw new Error("构建期间 Git 分支或提交已改变，请重新执行交付命令");

    const name = path.basename(filename);
    const stateDir = path.join(output, "qq-receipts");
    const statePath = path.join(stateDir, `${sha256(JSON.stringify([groupId, folderId, name]))}.json`);
    const isSameContent = record => record?.group_id === groupId && record.folder_id === folderId &&
        record.name === name && record.content_sha256 === contentHash;
    if (isSameContent(await readReceipt(statePath))) {
        console.log(`QQ 群 ${groupId} / ${folderName}：已确认交付过相同内容，跳过重复上传。回执：${statePath}`);
        return;
    }

    const digest = sha256(await readFile(filename));
    const payload = {
        timestamp: new Date().toISOString(), project_id: "mlj_shapez_mods", ...commit,
        commit_subject: commit.commit_detail ? commit.commit_subject : "",
        commit_detail: commit.commit_detail || commit.commit_subject,
        files: [{ path: filename, name, sha256: digest, content_sha256: contentHash, targets: [groupId], folder_id: folderId }],
    };
    const requestPath = `${filename}.request.json`;
    const receiptPath = `${filename}.receipt.json`;
    await writeFile(requestPath, JSON.stringify(payload, null, 2) + "\n");
    console.log(`提交 ${commit.commit_hash.slice(0, 8)}：发往 QQ 群 ${groupId} / ${folderName}。请求：${requestPath}`);
    const receipt = await request("publish-local", payload);
    await writeFile(receiptPath, JSON.stringify(receipt, null, 2) + "\n");
    if (receipt?.ok !== true || !Array.isArray(receipt.uploaded) || !Array.isArray(receipt.skipped) || !Array.isArray(receipt.deleted))
        throw new Error(`QQ 回执不完整：${receiptPath}`);
    const confirmations = [...receipt.uploaded, ...receipt.skipped];
    const [record] = confirmations;
    // The API returns ok after the notice is sent. The upload row carries the referenced file message ID.
    if (confirmations.length !== 1 || !isSameContent(record) || record.sha256 !== digest ||
        (receipt.uploaded.length === 1 && !record.reply_message_id))
        throw new Error(`QQ 回执未确认群、目录、ZIP 哈希或文件消息：${receiptPath}`);

    await mkdir(stateDir, { recursive: true });
    const pending = `${statePath}.${randomUUID()}.tmp`;
    await writeFile(pending, JSON.stringify(record, null, 2) + "\n");
    await rename(pending, statePath);
    console.log(`QQ 群交付确认：${receipt.uploaded.length ? "已上传并发送更新说明" : "相同内容，QQBot 已跳过重复上传"}。回执：${receiptPath}`);
}
