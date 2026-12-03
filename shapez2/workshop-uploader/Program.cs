using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Steamworks;
using WorkshopUploader;

const ulong performanceItem = 3846106096;
const ulong harmonyX = 3720742050;
const string performanceAssembly = "Shapez2Performance.Workshop.dll";
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding = SteamWorkshop.Utf8;

if (args.Length != 1)
{
    Console.Error.WriteLine("请通过 node shapez2/publish.mjs publish-workshop 运行此工具。");
    return 1;
}

string receipt = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!, "receipt.json");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var report = new Dictionary<string, object?>
{
    ["transport"] = "steam-client",
    ["appId"] = SteamWorkshop.AppId,
    ["startedAt"] = DateTimeOffset.UtcNow,
    ["status"] = "checking",
};
var submissions = new Dictionary<string, object>();
report["submissions"] = submissions;

try
{
    var request = JsonSerializer.Deserialize<PublishRequest>(File.ReadAllText(args[0]), json)
        ?? throw new InvalidDataException("工坊发布请求为空。");
    if (!ulong.TryParse(request.Item, out ulong itemId) || itemId == 0)
        throw new InvalidDataException("本机 Steam 客户端发布需要已有的工坊条目 ID。");
    report["itemId"] = itemId.ToString();
    report["dryRun"] = request.DryRun;

    var content = request.Directory is null ? null : ReadContent(request.Directory, itemId == performanceItem);
    report["content"] = content;
    ulong[] required = content?.RequiredItems ?? [];
    if (itemId == performanceItem && !required.Contains(harmonyX))
        required = [.. required, harmonyX];
    var descriptions = new[]
    {
        ReadDescription("english", "workshop-description.en.txt", request.TitleEn),
        ReadDescription("schinese", "workshop-description.zh-CN.txt", request.TitleZh),
    };
    report["localDescriptions"] = descriptions.ToDictionary(description => description.Language,
        description => new { description.File, description.Bytes, sha256 = HashText(description.Text) });
    SaveReceipt();

    SteamClient.Init(SteamWorkshop.AppId);
    try
    {
        if (!SteamClient.IsLoggedOn)
            throw new InvalidOperationException("请在本机 Steam 客户端登录拥有该条目的账号。");
        var steam = new SteamWorkshop(itemId);
        var baseline = new Dictionary<string, WorkshopItem>();
        var updates = new Dictionary<string, string>();
        foreach (var description in descriptions)
        {
            string language = description.Language;
            var item = await steam.Query(language);
            if (required.Any(dependency => !item.RequiredItems.Contains(dependency)))
                throw new InvalidOperationException($"条目 {itemId} 缺少清单要求的必需物品（{string.Join(", ", required)}）。请在创意工坊页面登记。");
            baseline.Add(language, item);
            string title = description.TitleOverride ?? item.Title;
            if (string.IsNullOrWhiteSpace(title) || SteamWorkshop.Utf8.GetByteCount(title) > SteamWorkshop.TitleByteLimit ||
                title.IndexOfAny(['\0', '\r', '\n']) >= 0)
                throw new InvalidDataException($"{language} 标题为空或无效。请用 {description.TitleOption} 指定有效标题（最多 128 UTF-8 字节）。");
            updates.Add(language, title);
            Console.WriteLine($"{language} 线上标题「{item.Title}」，可见性 {item.Visibility}，本地介绍 {description.Bytes} UTF-8 字节。");
        }
        report["before"] = baseline.ToDictionary(pair => pair.Key, pair => Describe(pair.Value));
        report["targetTitles"] = updates;

        if (request.DryRun)
        {
            report["status"] = "checked";
            Console.WriteLine($"Workshop {itemId} 只读检查通过。");
        }
        else
        {
            if (content is not null)
                await Submit("content", () => steam.Upload(content.Directory, request.Preview, request.Notes), itemId);
            var readback = new Dictionary<string, object>();
            report["readback"] = readback;
            foreach (var description in descriptions)
            {
                string language = description.Language;
                string title = updates[language];
                var current = await steam.Query(language);
                ValidateMetadata(current, baseline[language], language);
                if (!Matches(current, title, description.Text))
                {
                    if (current.Title != baseline[language].Title && current.Title != title)
                        throw new InvalidOperationException($"{language} 线上标题在发布期间发生变化。请核对工坊页面和回执后再继续。");
                    await Submit(language, () => steam.UpdateDescription(language, title, description.Text), itemId);
                }
                else
                    submissions[language] = new { status = "unchanged" };
                readback[language] = Describe(await Verify(description, title, baseline[language]));
                SaveReceipt();
            }

            // 第二种语言提交后再读两种语言，确认写入没有覆盖另一页。
            foreach (var description in descriptions)
                readback[description.Language] = Describe(await Verify(description, updates[description.Language], baseline[description.Language]));
            report["status"] = "verified";
            Console.WriteLine($"Workshop 已更新并核对：https://steamcommunity.com/sharedfiles/filedetails/?id={itemId}");
        }

        async Task<WorkshopItem> Verify(LocalDescription description, string title, WorkshopItem before)
        {
            string language = description.Language;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var item = await steam.Query(language);
                ValidateMetadata(item, before, language);
                if (Matches(item, title, description.Text))
                    return item;
                if (attempt < 5)
                    await Task.Delay(1500);
            }
            throw new InvalidOperationException($"{language} 无缓存回读的标题或全文与目标不同。请核对工坊与回执后再重试。");
        }
    }
    finally
    {
        SteamClient.Shutdown();
    }
    return 0;

    LocalDescription ReadDescription(string language, string name, string? titleOverride)
    {
        string file = Path.Combine(request.Project, name);
        byte[] raw = File.ReadAllBytes(file);
        if (raw.Length > SteamWorkshop.DescriptionByteLimit)
            throw new InvalidDataException($"{file} 共 {raw.Length} UTF-8 字节，超过 8,000 字节上限。");
        string text = SteamWorkshop.Utf8.GetString(raw);
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith('\uFEFF') || text.IndexOfAny(['\r', '\0']) >= 0)
            throw new InvalidDataException($"{file} 必须是非空、无 BOM 或 NUL 且使用 LF 换行的 UTF-8 文本。");
        string titleOption = language == "english" ? "--title-en" : "--title-zh";
        return new LocalDescription(language, file, text, raw.Length, titleOverride, titleOption);
    }
}
catch (Exception error)
{
    report["status"] = "failed";
    string message = error is TargetInvocationException { InnerException: { } cause } ? cause.Message : error.Message;
    report["error"] = message;
    Console.Error.WriteLine(message);
    return 1;
}
finally
{
    report["finishedAt"] = DateTimeOffset.UtcNow;
    SaveReceipt();
    Console.WriteLine($"回执：{receipt}");
}

async Task Submit(string key, Func<Task<WorkshopSubmission>> publish, ulong itemId)
{
    var sentAt = DateTimeOffset.UtcNow;
    submissions[key] = new { status = "pending", sentAt };
    SaveReceipt();
    var result = await publish();
    bool ok = result.Result == Result.OK && result.ItemId == itemId && !result.AgreementRequired;
    submissions[key] = new { status = ok ? "accepted" : "rejected", sentAt, result = result.Result.ToString(),
        itemId = result.ItemId.ToString(), result.AgreementRequired };
    SaveReceipt();
    if (!ok)
        throw new InvalidOperationException($"工坊未确认 {key} 提交（{result.Result}，条目 {result.ItemId}，需要同意协议 {result.AgreementRequired}）。");
}

void SaveReceipt() => File.WriteAllText(receipt, JsonSerializer.Serialize(report, json) + "\n");

static bool Matches(WorkshopItem item, string title, string text) =>
    item.Title == title && item.Description.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') == text.TrimEnd('\n');

static void ValidateMetadata(WorkshopItem current, WorkshopItem before, string language)
{
    if (current.Visibility != before.Visibility || !current.RequiredItems.SequenceEqual(before.RequiredItems))
        throw new InvalidOperationException($"{language} 工坊条目的可见性或必需物品发生变化，请核对工坊与回执。");
}

static object Describe(WorkshopItem item) => new
{
    item.Title, item.Visibility, requiredItems = item.RequiredItems.Select(id => id.ToString()),
    contentHandle = item.ContentHandle.ToString(), item.ContentBytes, item.Updated, cached = false,
    descriptionBytes = SteamWorkshop.Utf8.GetByteCount(item.Description), descriptionSha256 = HashText(item.Description),
};

static string HashText(string text) => Convert.ToHexStringLower(SHA256.HashData(SteamWorkshop.Utf8.GetBytes(text)));

static Package ReadContent(string directory, bool isPerformance)
{
    string path = Path.Combine(directory, "manifest.json");
    using var manifest = JsonDocument.Parse(File.ReadAllBytes(path));
    var root = manifest.RootElement;
    string? version = root.GetProperty("Version").GetString();
    if (!Version.TryParse(version, out _) || string.IsNullOrWhiteSpace(root.GetProperty("Title").GetString()) ||
        root.GetProperty("Description").ValueKind != JsonValueKind.String)
        throw new InvalidDataException($"{path} 缺少有效的 Version、Title 或 Description。");
    var assemblies = root.GetProperty("Assemblies").EnumerateArray().Select(entry => entry.GetString()).ToArray();
    if (assemblies.Length == 0 || (isPerformance && !assemblies.Contains(performanceAssembly, StringComparer.Ordinal)))
        throw new InvalidDataException($"{path} 缺少工坊程序集。");

    var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (string? assembly in assemblies)
    {
        if (string.IsNullOrEmpty(assembly) || Path.GetFileName(assembly) != assembly || !assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{path} 指定的程序集必须是模组目录内的 DLL（{assembly}）。");
        using var stream = File.OpenRead(Path.Combine(directory, assembly));
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata || !pe.GetMetadataReader().IsAssembly)
            throw new InvalidDataException($"{assembly} 不是有效的 .NET 程序集。");
        var metadata = pe.GetMetadataReader();
        if (assembly == performanceAssembly && metadata.GetString(metadata.GetAssemblyDefinition().Name) != Path.GetFileNameWithoutExtension(performanceAssembly))
            throw new InvalidDataException($"{assembly} 的程序集名称与工坊构建不符。");
        stream.Position = 0;
        hashes.Add(assembly, Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    var required = new List<ulong>();
    if (root.TryGetProperty("Dependencies", out var dependencies))
        foreach (var dependency in dependencies.EnumerateArray())
            if (dependency.GetProperty("ModId").GetString() is { } id && id.StartsWith("steam:", StringComparison.Ordinal))
                required.Add(ulong.Parse(id.AsSpan(6)));
    if (isPerformance && !required.Contains(harmonyX))
        throw new InvalidDataException($"{path} 未声明 HarmonyX（steam:{harmonyX}）。");
    return new Package(directory, version!, hashes, required.Distinct().Order().ToArray());
}

internal sealed record PublishRequest(string Item, string? Directory, string? Preview, string Notes, bool DryRun,
    string? TitleEn, string? TitleZh, string Project);
internal sealed record LocalDescription(string Language, string File, string Text, int Bytes, string? TitleOverride, string TitleOption);
internal sealed record Package(string Directory, string Version, Dictionary<string, string> Assemblies, ulong[] RequiredItems);
