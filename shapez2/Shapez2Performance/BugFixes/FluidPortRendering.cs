using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Shapez2Performance;

internal static class FluidPortRendering
{
    internal const string DisableArgument = "--mlj-perf-original-fluid-port-rendering";

    internal static void Install(PatchBatch batch)
    {
        var patch = typeof(FluidPortRendering);
        MethodInfo? declared = typeof(FluidPortTransferSimulationRenderer).GetMethod("OnDrawDynamic",
            PatchGuard.Declared);
        MethodInfo onDraw = PatchGuard.RequireMethod(typeof(FluidPortTransferSimulationRenderer), "OnDrawDynamic",
            declared?.GetParameters().Select(parameter => parameter.ParameterType).ToArray() ?? Type.EmptyTypes,
            typeof(void));
        MethodInfo renderers = PatchGuard.RequireMethod(typeof(GameSessionOrchestrator), "CreateSimulationRenderers",
            Type.EmptyTypes, typeof(IEnumerable<ISimulationRenderer>));
        PatchGuard.RequireField(typeof(FluidPortTransferSimulationRenderer), "CachedDrawOptions",
            typeof(FrameDrawOptions));
        PatchGuard.RequireField(typeof(FluidPortTransferSimulationRenderer), "ContainersRenderer",
            typeof(FluidPortContainersRenderer));
        PatchGuard.RequireConstructor(typeof(FluidPortTransferSimulationRenderer),
            new[] { typeof(FluidPortVisualResources) });
        PatchGuard.RequireBody(onDraw, "CachedDrawOptions", "ContainersRenderer", "CloneIntoLOD");
        PatchGuard.RequireBody(renderers, "FluidPortDiscardRenderer", "FluidPortTransferSimulationRenderer");

        batch.Patch(onDraw, transpiler: new HarmonyMethod(patch, nameof(UseChunkDrawOptions)));
        batch.Patch(renderers, transpiler: new HarmonyMethod(patch, nameof(UseFluidPortRenderer)));
    }

    private static IEnumerable<CodeInstruction> UseChunkDrawOptions(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var cached = PatchGuard.RequireField(typeof(FluidPortTransferSimulationRenderer), "CachedDrawOptions",
            typeof(FrameDrawOptions));
        var clone = PatchGuard.RequireMethod(typeof(FrameDrawOptionsNoLOD), nameof(FrameDrawOptionsNoLOD.CloneIntoLOD),
            new[] { typeof(FrameDrawOptions).MakeByRefType() }, typeof(void));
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
        var original = PatchGuard.RequireConstructor(typeof(FluidPortTransferSimulationRenderer), parameters);
        var constructor = codes.FindAll(code => code.opcode == OpCodes.Newobj && Equals(code.operand, original));
        if (constructor.Count != 1)
            throw new InvalidOperationException("未匹配流体跳板渲染器的创建指令。");
        constructor[0].operand = PatchGuard.RequireConstructor(typeof(FluidPortRenderer), parameters);
        return codes;
    }

    private sealed class FluidPortRenderer : FluidPortTransferSimulationRenderer
    {
        public FluidPortRenderer(FluidPortVisualResources resources) : base(resources) { }

        protected override bool ShouldDraw(LODRenderConfig lod) =>
            base.ShouldDraw(lod) || (lod.ShouldRenderBuildings && !lod.ShouldRenderBuildingsAsPlanesOnly);
    }
}
