using System;
using System.IO;
using Newtonsoft.Json;

namespace Shapez2Performance;

internal sealed class PluginConfig
{
    private const string FileName = "Shapez2Performance.json";

    [JsonProperty("optimizeSavegameList")]
    public bool OptimizeSavegameList { get; private set; } = true;

    internal static PluginConfig Load(PerformanceLog log)
    {
        string path = Path.Combine(GameEnvironment.DataPath, FileName);
        try
        {
            return File.Exists(path)
                ? JsonConvert.DeserializeObject<PluginConfig>(File.ReadAllText(path)) ?? new PluginConfig()
                : new PluginConfig();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogWarning($"无法读取 {path}，请检查文件权限和 JSON 格式。将使用默认配置。{exception.Message}");
            return new PluginConfig();
        }
    }
}
