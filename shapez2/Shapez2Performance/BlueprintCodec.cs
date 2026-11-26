using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Game.Core;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Deserialization;
using Game.Core.Blueprint.Serialization;
using Game.Core.Serialization;
using HarmonyLib;
using Newtonsoft.Json;

namespace Shapez2Performance;

internal static class BlueprintCodec
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-codec";
    private delegate void ConvertBlueprint<T>(T blueprint, BlueprintCandidate destination);
    private static ConvertBlueprint<SerializableIslandBlueprint> _convertIslands = null!;
    private static ConvertBlueprint<SerializableBuildingBlueprint> _convertBuildings = null!;
    private static Func<IslandBlueprint, SerializableIslandBlueprint> _exportIslands = null!;
    private static Func<BuildingBlueprint, SerializableBuildingBlueprint> _exportBuildings = null!;
    private static readonly Encoding Utf8WithoutPreamble = new UTF8Encoding(false);

    internal static void Install(Harmony harmony)
    {
        Type parser = typeof(BlueprintDeserializer);
        Type patch = typeof(BlueprintCodec);
        _convertIslands = AccessTools.MethodDelegate<ConvertBlueprint<SerializableIslandBlueprint>>(AccessTools.DeclaredMethod(parser, "ConvertIslandBlueprint"));
        _convertBuildings = AccessTools.MethodDelegate<ConvertBlueprint<SerializableBuildingBlueprint>>(AccessTools.DeclaredMethod(parser, "ConvertBuildingBlueprint"));
        Type exporter = typeof(BlueprintExporter);
        _exportIslands = AccessTools.MethodDelegate<Func<IslandBlueprint, SerializableIslandBlueprint>>(
            AccessTools.DeclaredMethod(exporter, "Convert", new[] { typeof(IslandBlueprint) }));
        _exportBuildings = AccessTools.MethodDelegate<Func<BuildingBlueprint, SerializableBuildingBlueprint>>(
            AccessTools.DeclaredMethod(exporter, "Convert", new[] { typeof(BuildingBlueprint) }));
        harmony.Patch(AccessTools.DeclaredMethod(parser, nameof(BlueprintDeserializer.TryDeserialize)),
            prefix: new HarmonyMethod(patch, nameof(StreamLargeBlueprint)));
        harmony.Patch(AccessTools.DeclaredMethod(exporter, nameof(BlueprintExporter.Export)),
            prefix: new HarmonyMethod(patch, nameof(StreamExport)));
    }

    private static bool StreamLargeBlueprint(string __0, BlueprintCandidate __1, out BlueprintException? __2,
        IBlueprintDecompressor ___Decompressor, ref bool __result)
    {
        __2 = null;
        if (__0.Length < LibraryBlueprintFile.BackgroundLoadBytes || ___Decompressor.GetType() != typeof(GZipBlueprintDecompressor))
            return true;

        SerializableBlueprint? data;
        try
        {
            using var compressed = new MemoryStream(Convert.FromBase64String(__0), writable: false);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            using var text = new StreamReader(gzip, SerializationSettings.Encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 16384);
            using var json = new JsonTextReader(text);
            var serializer = JsonSerializer.CreateDefault(BlueprintFormat.JsonConfiguration);
            serializer.CheckAdditionalContent = true;
            data = serializer.Deserialize<SerializableBlueprint>(json);
        }
        catch (Exception error) when (error is IOException or JsonException or FormatException or InvalidDataException)
        {
            return true;
        }
        if (data == null || (GameVersion)data.Version < GameVersion.Release_1_0_0_feature_freeze ||
            (GameVersion)data.Version > GameVersionEnvironment.CurrentVersion)
            return true;

        try
        {
            __1.UpgradeVersion((GameVersion)data.Version);
            if (data.Blueprint is SerializableIslandBlueprint islands)
                _convertIslands(islands, __1);
            else if (data.Blueprint is SerializableBuildingBlueprint buildings)
                _convertBuildings(buildings, __1);
            __result = true;
        }
        catch (Exception error)
        {
            __2 = error as BlueprintException ?? new UnexpectedBlueprintException(error);
            __result = false;
        }
        return false;
    }

    private static bool StreamExport(IAnnotatedBlueprint __0, IBlueprintAdditionalDataSerializer<ICustomDataReader> ___CustomDataReader,
        ref string __result)
    {
        if (!ReferenceEquals(SerializationSettings.Encoding, Encoding.UTF8))
            return true;

        ISerializableBlueprint? content = __0 switch
        {
            AnnotatedIslandBlueprint islands => _exportIslands(islands.IslandBlueprint),
            AnnotatedBuildingBlueprint buildings => _exportBuildings(buildings.BuildingBlueprint),
            _ => null,
        };
        if (content == null)
            return true;

        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        using (var text = new StreamWriter(gzip, Utf8WithoutPreamble, 16384, leaveOpen: true))
        using (var json = new JsonTextWriter(text))
        {
            JsonSerializer.CreateDefault(BlueprintFormat.JsonConfiguration).Serialize(json, new SerializableBlueprint
            {
                Version = (int)GameVersionEnvironment.CurrentVersion,
                Blueprint = content,
            });
        }

        string payload = Convert.ToBase64String(compressed.GetBuffer(), 0, (int)compressed.Length);
        string metadata = ___CustomDataReader.Serialize(__0.BlueprintMetadata.CustomData);
        __result = $"{BlueprintFormat.Prefix}{BlueprintFormat.Version}{BlueprintFormat.ContentDivider}{payload}{metadata}_{metadata.Length}{BlueprintFormat.Suffix}";
        return false;
    }
}
