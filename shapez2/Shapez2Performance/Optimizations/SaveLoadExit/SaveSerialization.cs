using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveSerialization
{
    internal const string DisableArgument = "--mlj-perf-original-save-blob-writing";
    private static readonly uint BlobStart = SerializationUtils.StringToCheckpoint("blob:start");
    private static readonly uint BlobEnd = SerializationUtils.StringToCheckpoint("blob:end");

    internal static void Install(PatchBatch batch)
    {
        MethodInfo write = PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.WriteBlob),
            new[] { typeof(Action<ISerializationVisitor>) }, typeof(void));
        MethodInfo writeBlob = PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.WriteBlob),
            new[] { typeof(Action) }, typeof(void));
        // 前缀按名注入 Stream 字段，先确认字段名与类型未变。
        PatchGuard.RequireField(typeof(BinarySerializationVisitor), "Stream", typeof(Stream));
        batch.Patch(PatchGuard.RequireBody(write, "只转调 WriteBlob(Action)",
                instructions => instructions.Count(instruction => instruction.Calls(writeBlob)) == 1),
            prefix: new HarmonyMethod(typeof(SaveSerialization), nameof(WriteBlob)) { priority = Priority.Last });
    }

    private static bool WriteBlob(BinarySerializationVisitor __instance, Action<ISerializationVisitor> __0, Stream ___Stream)
    {
        if (__instance.GetType() != typeof(BinaryStringLUTSerializationVisitor) || !__instance.Writing ||
            ___Stream is not MemoryStream stream || stream.GetType() != typeof(MemoryStream))
            return true;

        __instance.Checkpoint(BlobStart);
        int header = (int)stream.Position;
        __instance.WriteInt_4(0);
        __0(__instance);
        int end = (int)stream.Position;
        int length = end - header - sizeof(int);
        // Writing the payload may grow the stream, so fetch the buffer after the callback.
        if (stream.TryGetBuffer(out ArraySegment<byte> bytes) && header <= bytes.Count - sizeof(int))
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(header, sizeof(int)), length);
        }
        else
        {
            stream.Position = header;
            __instance.WriteInt_4(length);
            stream.Position = end;
        }
        __instance.Checkpoint(BlobEnd);
        return false;
    }
}
