import { createHash } from "node:crypto";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { sha256, writeAtomic, type Artifact } from "./artifacts.ts";

const modsEndpoint = "https://u-32147295.modapi.io/v1/games/2978/mods";
const maxFileBytes = 100_000_000;

export function prepareModio(): { modId: number; token: string } {
    const value = process.env.SHAPEZ1_MODIO_MOD_ID ?? "";
    const modId = Number(value);
    if (!/^[1-9]\d*$/.test(value) || !Number.isSafeInteger(modId))
        throw new Error("请将 SHAPEZ1_MODIO_MOD_ID 设为现有 shapez 模组的数字 ID");
    const token = process.env.SHAPEZ1_MODIO_TOKEN?.trim();
    if (!token) throw new Error("请在环境变量 SHAPEZ1_MODIO_TOKEN 中设置拥有该模组上传权限的个人访问令牌");
    return { modId, token };
}

async function request(url: string, token: string, body?: FormData): Promise<Response> {
    let response: Response;
    try {
        response = await fetch(url, {
            method: body ? "POST" : "GET", body, redirect: "error", signal: AbortSignal.timeout(30_000),
            headers: { Authorization: `Bearer ${token}`, Accept: "application/json" },
        });
    } catch (error) {
        throw Object.assign(new Error(body ? "mod.io 上传结果未确认。请在网站核对该版本后再重试" : "无法查询 mod.io 文件列表"), { cause: error });
    }
    if (response.status === 403) {
        const denied = await response.json().catch(() => null) as { error?: { error_ref?: number } } | null;
        if (denied?.error?.error_ref === 11139)
            throw new Error("mod.io 拒绝了个人访问令牌（HTTP 403 / 11139）。请检查 SHAPEZ1_MODIO_TOKEN 的模组读写权限");
    }
    return response;
}

export async function publishModio(root: string, artifact: Artifact, version: string, target: ReturnType<typeof prepareModio>): Promise<void> {
    const { modId, token } = target;
    const endpoint = `${modsEndpoint}/${modId}/files`;
    const context = `mod.io 模组 ${modId}，版本 ${version}`;
    if (artifact.bytes > maxFileBytes) throw new Error(`${context} 的 ZIP 超过此命令支持的 100 MB`);
    const zip = await readFile(artifact.filename);
    if (sha256(zip) !== artifact.sha256) throw new Error("ZIP 在打包后发生变化，mod.io 上传未执行");
    const md5 = createHash("md5").update(zip).digest("hex");

    const query = await request(`${endpoint}?${new URLSearchParams({ version, _limit: "2" })}`, token);
    if (!query.ok) throw new Error(`${context} 查询现有版本失败，HTTP ${query.status}`);
    const listing = await query.json() as { data?: unknown } | null;
    if (!Array.isArray(listing?.data)) throw new Error(`${context} 的文件列表格式无效`);
    if (listing.data.some(file => file?.mod_id !== modId || file?.version !== version))
        throw new Error(`${context} 的文件列表与查询目标不符`);
    const prior = listing.data[0];
    if (listing.data.length && (listing.data.length !== 1 || prior?.filehash?.md5 !== md5))
        throw new Error(`${context} 已存在不同内容或多个同名版本，请核对网站或提高本地版本号`);

    let file = prior;
    if (!file) {
        const body = new FormData();
        body.set("filedata", new Blob([zip], { type: "application/zip" }), path.basename(artifact.filename));
        body.set("version", version);
        body.set("filehash", md5);
        body.set("active", "true");
        const response = await request(endpoint, token, body);
        if (response.status !== 201) throw new Error(`${context} 未确认上传，HTTP ${response.status}。请先核对网站`);
        try { file = await response.json() }
        catch (error) { throw Object.assign(new Error(`${context} 的上传回执无法读取，请先核对网站`), { cause: error }) }
    }
    if (file?.mod_id !== modId || file?.version !== version || file?.filehash?.md5 !== md5 || !Number.isSafeInteger(file.id) || file.id <= 0)
        throw new Error(`${context} 的文件回执与产物不符，请先核对网站`);
    const receipt = path.join(root, "build", `modio-${modId}-${path.basename(artifact.filename)}.receipt.json`);
    await writeAtomic(receipt, JSON.stringify({ modId, fileId: file.id, version, sha256: artifact.sha256 }, null, 2) + "\n");
    console.log(`${context}，文件 ID ${file.id}，${prior ? "已存在相同内容" : "上传已确认"}。回执 ${receipt}`);
}
