import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { readFile, writeFile } from "node:fs/promises";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";

const api = "https://thunderstore.io/api/experimental/";
const community = "shapez-2";

async function get(route, allowMissing = false) {
    const url = new URL(route, api);
    url.searchParams.set("check", Date.now().toString());
    const response = await fetch(url, { cache: "no-store", signal: AbortSignal.timeout(20_000) });
    if (allowMissing && response.status === 404) return null;
    if (!response.ok) throw new Error(`Thunderstore 查询失败（HTTP ${response.status}）：${route}`);
    return response.json();
}

function listing(packageInfo) {
    return packageInfo?.community_listings?.find(item => item.community === community);
}

function normalizeCategories(categories, catalog) {
    return [...new Set(categories.map(name => {
        const slug = catalog.get(name.toLowerCase());
        if (!slug) throw new Error(`Shapez 2 社区不存在分类：${name}`);
        return slug;
    }))].sort();
}

export async function prepareThunderstore(team, name, version) {
    const packageRoute = `package/${team}/${name}/`;
    const versionRoute = `${packageRoute}${version}/`;
    const existing = await get(versionRoute, true);
    if (existing) throw new Error(`${team}-${name}-${version} 已存在，请核对远端版本。`);

    const [packageInfo, response] = await Promise.all([
        get(packageRoute, true),
        get(`community/${community}/category/`),
    ]);
    if (!Array.isArray(response.results) || response.pagination?.next_link)
        throw new Error("无法核对 Shapez 2 社区分类清单。");
    const catalog = new Map();
    for (const { name, slug } of response.results) {
        catalog.set(name.toLowerCase(), slug);
        catalog.set(slug.toLowerCase(), slug);
    }
    const currentCategories = listing(packageInfo)?.categories;
    const categories = normalizeCategories(currentCategories?.length ? currentCategories : ["mods"], catalog);
    return { team, name, version, packageRoute, versionRoute, catalog, categories };
}

function readToken() {
    if (process.platform !== "win32") throw new Error("Thunderstore 上传需要 Windows 发布环境。");
    // 与 DSP 共用 Windows 发布凭据，令牌只由子进程环境传给 TCLI。
    const command = "$token = [Environment]::GetEnvironmentVariable('THUNDERSTORE_API_TOKEN', 'User'); "
        + "if ([string]::IsNullOrWhiteSpace($token)) { $token = [Environment]::GetEnvironmentVariable('THUNDERSTORE_API_TOKEN', 'Machine') }; "
        + "[Console]::Out.Write($token)";
    const token = execFileSync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", command], {
        encoding: "utf8", stdio: ["ignore", "pipe", "pipe"], timeout: 10_000, windowsHide: true,
    }).trim();
    if (!token) throw new Error("Windows 用户和系统环境均缺少 THUNDERSTORE_API_TOKEN。");
    return token;
}

export async function publishThunderstore(cli, config, zip, release) {
    const { team, name, version, categories, catalog, packageRoute, versionRoute } = release;
    if (await get(versionRoute, true)) throw new Error(`${team}-${name}-${version} 已存在，请核对远端版本。`);
    const sha256 = createHash("sha256").update(await readFile(zip)).digest("hex");
    const token = readToken();
    const startedAt = new Date().toISOString();
    const run = spawnSync(cli, ["publish", "--config-path", config, "--file", zip], {
        env: { ...process.env, TCLI_AUTH_TOKEN: token },
        stdio: ["ignore", "pipe", "pipe"], encoding: "utf8", timeout: 300_000, windowsHide: true,
    });
    const redact = text => text?.replaceAll(token, "[REDACTED]");
    const receipt = {
        started_at_utc: startedAt, team, name, version, community, categories, sha256, remote_confirmed: false,
        cli: { exit_code: run.status, signal: run.signal, error: redact(run.error?.message), stdout: redact(run.stdout), stderr: redact(run.stderr) },
    };
    // 上传返回与公开 API 更新可能相隔数秒。这里只重查状态。
    for (let attempt = 0; attempt < 5 && !receipt.remote_confirmed; attempt++) {
        if (attempt > 0) await delay(2_000);
        try {
            const remote = await get(versionRoute, true);
            const currentListing = remote ? listing(await get(packageRoute)) : null;
            receipt.remote_version = remote;
            receipt.remote_listing = currentListing;
            receipt.remote_confirmed = remote?.namespace === team && remote?.name === name && remote?.version_number === version
                && remote?.is_active === true && Array.isArray(currentListing?.categories)
                && JSON.stringify(normalizeCategories(currentListing.categories, catalog)) === JSON.stringify(categories);
            delete receipt.remote_query_error;
        } catch (error) {
            receipt.remote_query_error = error.message;
        }
    }
    const receiptPath = path.join(path.dirname(config), "receipt.json");
    await writeFile(receiptPath, JSON.stringify(receipt, null, 2) + "\n");
    if (!receipt.remote_confirmed) throw new Error(`Thunderstore 尚未确认 ${version}，请先核对远端版本和回执：${receiptPath}`);
    console.log(`Thunderstore 已确认 ${team}-${name}-${version}。社区审核：${receipt.remote_listing.review_status}。回执：${receiptPath}`);
    console.log(receipt.remote_version.download_url);
}
