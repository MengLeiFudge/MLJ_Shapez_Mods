using Unity.Mathematics;
using Game.Core.Coordinates;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class SpaceBeltTurnAnimation
{
    internal const string DisableArgument = "--mlj-perf-original-space-belt-animation";
    private const string BeltShader = "Shader Graphs/SpaceBeltLayerColoredShader";
    private static readonly int NearPeriods = Shader.PropertyToID("_ArrowsPerLayerNear");
    private static readonly int NearMultiplier = Shader.PropertyToID("_BeltArrowMultiplierNear");
    private static readonly Dictionary<MaterialInstanceId, BeltMaterial> Materials = new();

    internal static void Install(PatchBatch batch)
    {
#pragma warning disable CS0618
        var draw = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SpacePathPlatformDrawer), nameof(SpacePathPlatformDrawer.Draw), new[] { typeof(FrameDrawOptions), typeof(GlobalChunkTransform).MakeByRefType(), typeof(IIslandConfiguration), typeof(LODMaterialAsset), typeof(float3) }, typeof(void)), "MeshProvider", "ISpacePathResources.GetMeshMaterials", "ILODMeshMaterial.TryGet");
#pragma warning restore CS0618
        batch.Patch(draw, transpiler: new HarmonyMethod(typeof(SpaceBeltTurnAnimation), nameof(UseSynchronizedMaterial)));
    }

    internal static void Release()
    {
        foreach (var material in Materials.Values)
            UnityEngine.Object.Destroy(material.GetMaterialInternal());
        Materials.Clear();
    }

    private static IEnumerable<CodeInstruction> UseSynchronizedMaterial(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var select = PatchGuard.RequireMethod(typeof(ILODMeshMaterial), nameof(ILODMeshMaterial.TryGet), new[] { typeof(int), typeof(int), typeof(IMeshReference).MakeByRefType(), typeof(IMaterialReference).MakeByRefType() }, typeof(bool));
        int call = body.FindIndex(op => op.Calls(select));
        if (call < 0 || body.Count(op => op.Calls(select)) != 1)
            throw new InvalidOperationException("找不到太空传送带绘制时的材质选择调用。");

#pragma warning disable CS0618
        var provider = PatchGuard.RequireField(typeof(SpacePathPlatformDrawer), "MeshProvider", typeof(ISpacePathResources));
#pragma warning restore CS0618
        var ldarg = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[call]).MoveBlocksFrom(body[call]);
        body[call].opcode = OpCodes.Call;
        body[call].operand = PatchGuard.RequireOwnedHook(typeof(SpaceBeltTurnAnimation), nameof(TryGetMaterial));
        body.InsertRange(call, new[] { ldarg, new CodeInstruction(OpCodes.Ldfld, provider) });
        return body;
    }

    private static bool TryGetMaterial(ILODMeshMaterial entry, int meshLod, int materialLod,
        out IMeshReference mesh, out IMaterialReference material, ISpacePathResources provider)
    {
        if (!entry.TryGet(meshLod, materialLod, out mesh, out material))
            return false;
        if (provider is not SpaceBeltResources belts || material.InstanceId != belts.StandardPlaneMaterial.InstanceId)
            return true;

        var id = material.InstanceId;
        if (!Materials.TryGetValue(id, out var synchronized))
        {
            Material original = material.GetMaterialInternal();
            if (original.shader.name != BeltShader || !original.HasProperty(NearPeriods) || !original.HasProperty(NearMultiplier))
                return true;

            float multiplier = original.GetFloat(NearMultiplier);
            if (!(multiplier > 0f) || float.IsInfinity(multiplier))
                return true;

            // The curved branch multiplies normalized angle by this value and NearMultiplier.
            // A product of one matches the straight branch's normalized distance before scrolling.
            float periods = 1f / multiplier;
            var clone = new Material(original) { name = original.name + " (Synchronized Turns)" };
            clone.SetVector(NearPeriods, new Vector4(periods, periods, periods, original.GetVector(NearPeriods).w));
            Materials.Add(id, synchronized = new BeltMaterial(clone));
        }
        material = synchronized;
        return true;
    }

    private sealed class BeltMaterial : IMaterialReference
    {
        private readonly Material _material;

        internal BeltMaterial(Material material) => _material = material;

        public MaterialInstanceId InstanceId { get; } = InstancingIdManager.AcquireMaterialId();
        public bool Empty => false;
        public Material GetMaterialInternal() => _material;
    }
}
