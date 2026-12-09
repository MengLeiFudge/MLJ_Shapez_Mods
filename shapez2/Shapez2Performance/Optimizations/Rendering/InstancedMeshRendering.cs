using System;
using System.Reflection;
using Game.Core.Rendering.Instancing;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class InstancedMeshRendering
{
    internal const string DisableArgument = "--mlj-perf-original-instanced-mesh-rendering";

    internal static void Install(PatchBatch batch)
    {
        Type renderer = typeof(InstancedMeshRenderer);
        ConstructorInfo ctor = PatchGuard.RequireConstructor(renderer, new[]
        {
            typeof(IMeshReference), typeof(IMaterialReference), typeof(MaterialPropertyBlock), typeof(Camera),
            typeof(int), typeof(ShadowToken), typeof(ShadowToken), typeof(RenderCategory), typeof(IRenderingDebugProvider),
        });
        MethodInfo render = PatchGuard.RequireMethod(renderer, "RenderInstances",
            new[] { typeof(Matrix4x4[]), typeof(int) }, typeof(void));
        PatchGuard.RequireField(renderer, "FallbackPropertyBlock", typeof(MaterialPropertyBlock));
        PatchGuard.RequireField(renderer, "MeshBounds", typeof(Bounds));
        PatchGuard.RequireField(renderer, "RenderParams", typeof(RenderParams));
        PatchGuard.RequireBody(ctor, "FallbackPropertyBlock", "MeshBounds", "RenderParams");
        PatchGuard.RequireBody(render, "FallbackPropertyBlock", "ObjectSpaceMeshBoundsMin", "ObjectSpaceMeshBoundsMax",
            "PerInstanceDataBuffer", "IsPerInstanceDataBufferBound", "RenderMeshInstanced");

        batch.Patch(ctor, postfix: new HarmonyMethod(typeof(InstancedMeshRendering), nameof(InitFallback)));
        batch.Patch(render, prefix: new HarmonyMethod(typeof(InstancedMeshRendering), nameof(RenderFast)));
    }

    private static void InitFallback(MaterialPropertyBlock ___FallbackPropertyBlock, Bounds ___MeshBounds)
    {
        ___FallbackPropertyBlock.SetVector(ShaderInputs.ObjectSpaceMeshBoundsMin, ___MeshBounds.min);
        ___FallbackPropertyBlock.SetVector(ShaderInputs.ObjectSpaceMeshBoundsMax, ___MeshBounds.max);
        ___FallbackPropertyBlock.SetBuffer(ShaderInputs.PerInstanceDataBuffer, ShaderInputs.EmptyGraphicsBuffer);
        ___FallbackPropertyBlock.SetFloat(ShaderInputs.IsPerInstanceDataBufferBound, 0f);
    }

    private static bool RenderFast(InstancedMeshRenderer __instance, Matrix4x4[] __0, int __1,
        ref RenderParams ___RenderParams, MaterialPropertyBlock ___FallbackPropertyBlock)
    {
        if (___RenderParams.matProps != null)
            return true;
        RenderParams rparams = ___RenderParams;
        rparams.matProps = ___FallbackPropertyBlock;
        Graphics.RenderMeshInstanced(in rparams, __instance.Mesh.GetMeshInternal(), 0, __0, __1);
        return false;
    }
}
