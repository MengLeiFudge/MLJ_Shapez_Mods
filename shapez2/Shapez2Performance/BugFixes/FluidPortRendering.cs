using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortRendering
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-rendering";

    internal static void Install(Harmony harmony)
    {
        var patch = typeof(FluidPortRendering);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(FluidPortTransferSimulationRenderer), "OnDrawDynamic"),
            transpiler: new HarmonyMethod(patch, nameof(UseChunkDrawOptions)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSessionOrchestrator), "CreateSimulationRenderers"),
            transpiler: new HarmonyMethod(patch, nameof(UseFluidPortRenderer)));
    }

    private static IEnumerable<CodeInstruction> UseChunkDrawOptions(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var cached = AccessTools.DeclaredField(typeof(FluidPortTransferSimulationRenderer), "CachedDrawOptions");
        var clone = AccessTools.DeclaredMethod(typeof(FrameDrawOptionsNoLOD), nameof(FrameDrawOptionsNoLOD.CloneIntoLOD));
        if (codes.Count < 4 || codes[0].opcode != OpCodes.Ldarg_2 || codes[1].opcode != OpCodes.Ldarg_0 ||
            codes[2].opcode != OpCodes.Ldflda || !Equals(codes[2].operand, cached) || !codes[3].Calls(clone))
            throw new InvalidOperationException("未匹配流体跳板绘制参数的复制指令。");
        var loads = codes.FindAll(code => code.opcode == OpCodes.Ldfld && Equals(code.operand, cached));
        if (loads.Count != 3 || loads.Exists(load => codes[codes.IndexOf(load) - 1].opcode != OpCodes.Ldarg_0))
            throw new InvalidOperationException("未匹配流体跳板绘制参数的读取指令。");

        for (int i = 0; i < 4; i++)
            codes[i].opcode = OpCodes.Nop;
        codes[2].operand = codes[3].operand = null;
        foreach (var load in loads)
        {
            codes[codes.IndexOf(load) - 1].opcode = OpCodes.Ldarg_2;
            load.opcode = OpCodes.Nop;
            load.operand = null;
        }
        return codes;
    }

    private static IEnumerable<CodeInstruction> UseFluidPortRenderer(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var parameters = new[] { typeof(FluidPortVisualResources) };
        var original = AccessTools.DeclaredConstructor(typeof(FluidPortTransferSimulationRenderer), parameters);
        var constructor = codes.FindAll(code => code.opcode == OpCodes.Newobj && Equals(code.operand, original));
        if (constructor.Count != 1)
            throw new InvalidOperationException("未匹配流体跳板渲染器的创建指令。");
        constructor[0].operand = AccessTools.DeclaredConstructor(typeof(FluidPortRenderer), parameters);
        return codes;
    }

    private sealed class FluidPortRenderer : FluidPortTransferSimulationRenderer
    {
        public FluidPortRenderer(FluidPortVisualResources resources) : base(resources) { }

        protected override bool ShouldDraw(LODRenderConfig lod) =>
            base.ShouldDraw(lod) || (lod.ShouldRenderBuildings && !lod.ShouldRenderBuildingsAsPlanesOnly);
    }
}
