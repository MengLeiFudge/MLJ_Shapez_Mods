using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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

    internal static void Install(Harmony harmony)
    {
        Type parser = typeof(BlueprintDeserializer);
        Type patch = typeof(BlueprintCodec);
        _convertIslands = AccessTools.MethodDelegate<ConvertBlueprint<SerializableIslandBlueprint>>(AccessTools.DeclaredMethod(parser, "ConvertIslandBlueprint"));
        _convertBuildings = AccessTools.MethodDelegate<ConvertBlueprint<SerializableBuildingBlueprint>>(AccessTools.DeclaredMethod(parser, "ConvertBuildingBlueprint"));
        harmony.Patch(AccessTools.DeclaredMethod(parser, nameof(BlueprintDeserializer.TryDeserialize)),
            prefix: new HarmonyMethod(patch, nameof(StreamLargeBlueprint)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(BlueprintExporter), nameof(BlueprintExporter.Export)),
            transpiler: new HarmonyMethod(patch, nameof(UseFasterCompression)));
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

    private static IEnumerable<CodeInstruction> UseFasterCompression(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int at = body.FindIndex(op => op.operand is MethodInfo method && method.Name == "Compress" &&
            method.DeclaringType?.FullName == "ICSharpCode.SharpZipLib.GZip.GZip");
        if (at < 2 || !body[at - 2].LoadsConstant(1024) || !body[at - 1].LoadsConstant(9))
            throw new InvalidOperationException("蓝图导出的 GZip 调用已改变。");
        body[at - 2].opcode = OpCodes.Ldc_I4;
        body[at - 2].operand = 32768;
        body[at - 1].opcode = OpCodes.Ldc_I4_3;
        body[at - 1].operand = null;
        return body;
    }
}
