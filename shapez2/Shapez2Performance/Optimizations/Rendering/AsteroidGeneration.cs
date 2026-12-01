using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Randomizing;
using Game.Content.Features.Fluids;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class AsteroidGeneration
{
    internal const string DisableArgument = "--mlj-perf-original-asteroid-generation";
    [ThreadStatic] private static FluidDecorationRandom? _decoration;

    internal static void Install(PatchBatch batch)
    {
        ConstructorInfo source = PatchGuard.RequireConstructor(typeof(FluidMapResourceSource), new[]
        {
            typeof(GlobalChunkCoordinate), typeof(IEnumerable<ChunkVector>), typeof(IFluid),
        });
        PatchGuard.RequireBody(source, "<Fluid>k__BackingField", nameof(ConsistentRandom.SetSeed), "<CachedEntries>k__BackingField");
        batch.Patch(source, transpiler: new HarmonyMethod(typeof(AsteroidGeneration), nameof(ReplaceFluidDecoration)));
    }

    private static IEnumerable<CodeInstruction> ReplaceFluidDecoration(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        FieldInfo fluid = PatchGuard.RequireField(typeof(FluidMapResourceSource), "<Fluid>k__BackingField", typeof(IFluid));
        FieldInfo entries = PatchGuard.RequireField(typeof(FluidMapResourceSource), "<CachedEntries>k__BackingField",
            typeof(IReadOnlyCollection<FluidMapResourceChunkEntry>));
        MethodInfo seed = PatchGuard.RequireMethod(typeof(ConsistentRandom), nameof(ConsistentRandom.SetSeed),
            new[] { typeof(int) }, typeof(void));
        int start = codes.FindIndex(code => code.opcode == OpCodes.Stfld && Equals(code.operand, fluid)) + 1;
        if (start <= 1 || !codes.Skip(start).Any(code => code.Calls(seed)) ||
            codes.Count < start + 2 || codes[codes.Count - 1].opcode != OpCodes.Ret ||
            !Equals(codes[codes.Count - 2].operand, entries))
            throw new InvalidOperationException("未匹配流体矿簇装饰数据的初始化指令。");
        codes.RemoveRange(start, codes.Count - start);
        codes.Add(new CodeInstruction(OpCodes.Ldarg_0));
        codes.Add(new CodeInstruction(OpCodes.Ldarg_0));
        codes.Add(new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(AsteroidGeneration), nameof(FluidEntries))));
        codes.Add(new CodeInstruction(OpCodes.Stfld, entries));
        codes.Add(new CodeInstruction(OpCodes.Ret));
        return codes;
    }

    private static IReadOnlyCollection<FluidMapResourceChunkEntry> FluidEntries(FluidMapResourceSource source)
    {
        var random = _decoration ??= new FluidDecorationRandom();
        var occupied = source.ChunksLookup_G;
        var entries = new FluidMapResourceChunkEntry[source.Chunks_G.Count];
        int i = 0;
        foreach (var tile in source.Chunks_G)
        {
            var (height, mesh) = random.Get(unchecked(tile.x + tile.y * 37));
            bool outer = !occupied.Contains(tile + ChunkVector.West) || !occupied.Contains(tile + ChunkVector.North) ||
                !occupied.Contains(tile + ChunkVector.South) || !occupied.Contains(tile + ChunkVector.East);
            entries[i++] = new FluidMapResourceChunkEntry(tile, height, mesh, outer);
        }
        return entries;
    }

    private sealed class FluidDecorationRandom
    {
        // 原版每格以 x + y * 37 重置随机数。密集地图上会反复命中同一个种子。
        private const int MaximumSeeds = 131072;
        private readonly Dictionary<int, (float Height, int Mesh)> _values = new();
        private readonly ConsistentRandom _random = new(0);

        internal (float Height, int Mesh) Get(int seed)
        {
            if (_values.TryGetValue(seed, out var pair))
                return pair;
            if (_values.Count == MaximumSeeds)
                _values.Clear();
            _random.SetSeed(seed);
#pragma warning disable CS0618 // 保留原版的随机调用和浮点转换。
            pair = (_random.NextFloat(), _random.Next(0, 1000));
#pragma warning restore CS0618
            _values.Add(seed, pair);
            return pair;
        }
    }
}
