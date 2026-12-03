using System.Reflection;
using System.Text;
using Steamworks;
using Steamworks.Data;

namespace WorkshopUploader;

internal sealed class SteamWorkshop(ulong itemId)
{
    internal const uint AppId = 2162800;
    internal const int DescriptionByteLimit = 8000;
    internal const int TitleByteLimit = 128;
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SubmitTimeout = TimeSpan.FromMinutes(5);
    private readonly object _ugc = typeof(SteamUGC).GetProperty("Internal", Members)?.GetValue(null)
        ?? throw new InvalidOperationException("无法获取 Steamworks 工坊接口。请核对游戏的 Steamworks 程序集。");

    internal async Task<WorkshopItem> Query(string language)
    {
        var handle = Invoke("CreateQueryUGCDetailsRequest", new PublishedFileId[] { itemId }, 1u);
        Require((ulong)Field(handle, "Value") != ulong.MaxValue, $"创建 {language} 详情查询");
        try
        {
            Set("SetLanguage", handle, language);
            Set("SetReturnLongDescription", handle, true);
            Set("SetReturnChildren", handle, true);
            Set("SetAllowCachedResponse", handle, 0u);
            var result = await WaitForCall(Invoke("SendQueryUGCRequest", handle), QueryTimeout, $"查询 {language}");
            var status = (Result)Field(result, "Result");
            Require(status == Result.OK && (uint)Field(result, "NumResultsReturned") == 1, $"查询 {language}（{status}）");
            Require(!(bool)Field(result, "CachedData"), $"获取 {language} 无缓存结果");

            var detailsType = typeof(SteamUGC).Assembly.GetType("Steamworks.Data.SteamUGCDetails_t", throwOnError: true)!;
            object?[] args = [handle, 0u, Activator.CreateInstance(detailsType)];
            Require((bool)Invoke("GetQueryUGCResult", args), $"读取 {language} 工坊详情");
            var details = args[2]!;
            Require((Result)Field(details, "Result") == Result.OK && (ulong)(PublishedFileId)Field(details, "PublishedFileId") == itemId &&
                (uint)(AppId)Field(details, "ConsumerAppID") == AppId, $"确认 Shapez 2 条目 {itemId}");
            Require((ulong)Field(details, "SteamIDOwner") == (ulong)SteamClient.SteamId, $"确认当前 Steam 账号拥有条目 {itemId}");

            var children = new PublishedFileId[(uint)Field(details, "NumChildren")];
            if (children.Length > 0)
                Require((bool)Invoke("GetQueryUGCChildren", handle, 0u, children, (uint)children.Length), "获取必需物品");
            return new WorkshopItem(
                Decode((byte[])Field(details, "Title"), language), Decode((byte[])Field(details, "Description"), language),
                Field(details, "Visibility").ToString()!, children.Select(child => (ulong)child).Order().ToArray(),
                (ulong)Field(details, "File"), (int)Field(details, "FileSize"),
                DateTimeOffset.FromUnixTimeSeconds((uint)Field(details, "TimeUpdated")));
        }
        finally
        {
            Invoke("ReleaseQueryUGCRequest", handle);
        }
    }

    internal Task<WorkshopSubmission> Upload(string directory, string? preview, string notes)
    {
        var handle = StartUpdate();
        Set("SetItemContent", handle, directory);
        if (preview is not null)
            Set("SetItemPreview", handle, preview);
        return Submit(handle, notes);
    }

    internal Task<WorkshopSubmission> UpdateDescription(string language, string title, string description)
    {
        var handle = StartUpdate();
        // 本地化更新须把标题与描述一并提交，单写描述会清空该语言标题。
        Set("SetItemUpdateLanguage", handle, language);
        Set("SetItemTitle", handle, title);
        Set("SetItemDescription", handle, description);
        return Submit(handle, "");
    }

    private object StartUpdate()
    {
        var handle = Invoke("StartItemUpdate", (AppId)AppId, (PublishedFileId)itemId);
        Require((ulong)Field(handle, "Value") != ulong.MaxValue, $"开始更新工坊条目 {itemId}");
        return handle;
    }

    private async Task<WorkshopSubmission> Submit(object handle, string notes)
    {
        var result = await WaitForCall(Invoke("SubmitItemUpdate", handle, notes), SubmitTimeout, "等待工坊提交回执");
        return new WorkshopSubmission((Result)Field(result, "Result"), (ulong)(PublishedFileId)Field(result, "PublishedFileId"),
            (bool)Field(result, "UserNeedsToAcceptWorkshopLegalAgreement"));
    }

    // 游戏自带的封装未向查询应用 Query.InLanguage，也未公开低层 setter 的返回值。
    private object Invoke(string method, params object?[] args)
    {
        var member = _ugc.GetType().GetMethod(method, Members)
            ?? throw new MissingMethodException(_ugc.GetType().FullName, method);
        return member.Invoke(_ugc, args)!;
    }

    private void Set(string method, object handle, object value) => Require((bool)Invoke(method, handle, value), method);

    private static object Field(object value, string name)
    {
        var field = value.GetType().GetField(name, Members)
            ?? throw new MissingFieldException(value.GetType().FullName, name);
        return field.GetValue(value)!;
    }

    private static async Task<object> WaitForCall(object call, TimeSpan timeout, string action)
    {
        var callType = call.GetType();
        var completed = callType.GetProperty("IsCompleted", Members)!;
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (!(bool)completed.GetValue(call)!)
        {
            if (deadline.Elapsed >= timeout)
                throw new TimeoutException($"{action}超时。请核对工坊和回执后再重试。");
            await Task.Delay(50);
        }
        return callType.GetMethod("GetResult", Members)!.Invoke(call, null)
            ?? throw new InvalidOperationException($"Steam 未返回结果（{action}）。");
    }

    private static string Decode(byte[] bytes, string language)
    {
        int end = Array.IndexOf(bytes, (byte)0);
        var text = bytes.AsSpan(0, end < 0 ? bytes.Length : end);
        try { return Utf8.GetString(text); }
        catch (DecoderFallbackException) when (language == "schinese")
        {
            // 旧简体中文标题和介绍可能以 GBK 返回。用严格解码防止把乱码重新提交。
            return Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(text);
        }
    }

    private static void Require(bool condition, string action)
    {
        if (!condition)
            throw new InvalidOperationException($"Steamworks 操作失败（{action}）。");
    }
}

internal sealed record WorkshopItem(string Title, string Description, string Visibility, ulong[] RequiredItems,
    ulong ContentHandle, int ContentBytes, DateTimeOffset Updated);
internal sealed record WorkshopSubmission(Result Result, ulong ItemId, bool AgreementRequired);
