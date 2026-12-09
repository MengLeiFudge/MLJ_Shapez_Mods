using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Rendering.Instancing;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class InstancedMeshTransforms
{
    internal const string DisableArgument = "--mlj-perf-original-instanced-mesh-transforms";
    private const float OrthogonalTolerance = 0.000002f;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(InstancedMeshTransforms);
        Type open = typeof(InstancedMeshRendererWithPerInstanceData<>);
        Type[] dataTypes = { typeof(BaseColorPerInstanceData), typeof(TextureIndexPerInstanceData),
            typeof(AlphaPerInstanceData), typeof(BitMaskPerInstanceData) };
        var signatures = new HashSet<Type>();
        bool mono = Type.GetType("Mono.Runtime", throwOnError: false) != null;
        foreach (Type data in dataTypes)
        {
            // Mono shares reference-type instantiations. The game's unmanaged instance data all specialize by value type.
            if (!signatures.Add(mono && !data.IsValueType ? typeof(object) : data))
                continue;
            Type renderer = open.MakeGenericType(data);
            Type transform = open.GetNestedType("TransformData", BindingFlags.NonPublic)!.MakeGenericType(data);
            ConstructorInfo constructTransform = PatchGuard.RequireBody(PatchGuard.RequireConstructor(transform,
                new[] { typeof(Matrix4x4) }), "get_inverse");
            ConstructorInfo constructRenderer = PatchGuard.RequireBody(PatchGuard.RequireConstructor(renderer,
                new[] { typeof(IMeshReference), typeof(IMaterialReference), typeof(MaterialPropertyBlock), typeof(Camera),
                    typeof(int), typeof(ShadowToken), typeof(ShadowToken), typeof(RenderCategory), typeof(IRenderingDebugProvider) }),
                "FallbackPropertyBlock", "MeshBounds", "RenderParams");
            MethodInfo render = PatchGuard.RequireMethod(renderer, "RenderInstances",
                new[] { typeof(GraphicsBuffer), typeof(GraphicsBuffer), typeof(int) }, typeof(void));
            PatchGuard.RequireBody(render, "FallbackPropertyBlock", "ObjectSpaceMeshBoundsMin", "ObjectSpaceMeshBoundsMax",
                "TransformDataBuffer", "PerInstanceDataBuffer", "IsPerInstanceDataBufferBound", "RenderMeshPrimitives");
            batch.Patch(constructTransform, transpiler: new HarmonyMethod(patch, nameof(ReplaceInverse)));
            batch.Patch(constructRenderer, postfix: new HarmonyMethod(patch, nameof(InitializeFallback)));
            batch.Patch(render, transpiler: new HarmonyMethod(patch, nameof(ReuseFallbackInputs)));
        }
    }

    private static Matrix4x4 FastInverse(ref Matrix4x4 trs)
    {
        if (trs.m30 != 0f || trs.m31 != 0f || trs.m32 != 0f || trs.m33 != 1f)
            return trs.inverse;

        Vector3 x = new(trs.m00, trs.m10, trs.m20);
        Vector3 y = new(trs.m01, trs.m11, trs.m21);
        Vector3 z = new(trs.m02, trs.m12, trs.m22);
        float xx = x.sqrMagnitude, yy = y.sqrMagnitude, zz = z.sqrMagnitude;
        if (!(xx > 0.000001f && xx < 1000000f && yy > 0.000001f && yy < 1000000f && zz > 0.000001f && zz < 1000000f) ||
            !Orthogonal(x, y, xx, yy) || !Orthogonal(x, z, xx, zz) || !Orthogonal(y, z, yy, zz))
            return trs.inverse;

        // Each inverse row is the corresponding original column divided by its squared length.
        x *= 1f / xx;
        y *= 1f / yy;
        z *= 1f / zz;
        Vector3 t = new(trs.m03, trs.m13, trs.m23);
        return new Matrix4x4(new Vector4(x.x, y.x, z.x, 0f), new Vector4(x.y, y.y, z.y, 0f),
            new Vector4(x.z, y.z, z.z, 0f), new Vector4(-Vector3.Dot(x, t), -Vector3.Dot(y, t), -Vector3.Dot(z, t), 1f));
    }

    private static bool Orthogonal(Vector3 a, Vector3 b, float aa, float bb)
    {
        float dot = Vector3.Dot(a, b);
        return dot * dot <= OrthogonalTolerance * OrthogonalTolerance * aa * bb;
    }

    private static void InitializeFallback(MaterialPropertyBlock ___FallbackPropertyBlock, Bounds ___MeshBounds)
    {
        ___FallbackPropertyBlock.SetVector(ShaderInputs.ObjectSpaceMeshBoundsMin, ___MeshBounds.min);
        ___FallbackPropertyBlock.SetVector(ShaderInputs.ObjectSpaceMeshBoundsMax, ___MeshBounds.max);
        ___FallbackPropertyBlock.SetFloat(ShaderInputs.IsPerInstanceDataBufferBound, 1f);
    }

    private static void SetVector(MaterialPropertyBlock block, int nameId, Vector4 value, MaterialPropertyBlock fallback)
    {
        if (!ReferenceEquals(block, fallback))
            block.SetVector(nameId, value);
    }

    private static void SetFloat(MaterialPropertyBlock block, int nameId, float value, MaterialPropertyBlock fallback)
    {
        if (!ReferenceEquals(block, fallback))
            block.SetFloat(nameId, value);
    }

    private static IEnumerable<CodeInstruction> ReplaceInverse(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo inverse = PatchGuard.RequireMethod(typeof(Matrix4x4), "get_inverse", Type.EmptyTypes, typeof(Matrix4x4));
        int at = body.FindIndex(op => op.Calls(inverse));
        if (at < 1 || body.FindLastIndex(op => op.Calls(inverse)) != at || body[at].opcode != OpCodes.Call ||
            (body[at - 1].opcode != OpCodes.Ldarga && body[at - 1].opcode != OpCodes.Ldarga_S))
            throw new InvalidOperationException("实例矩阵求逆的调用已改变。");
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(InstancedMeshTransforms), nameof(FastInverse));
        return body;
    }

    private static IEnumerable<CodeInstruction> ReuseFallbackInputs(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        MethodInfo vector = PatchGuard.RequireMethod(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector),
            new[] { typeof(int), typeof(Vector4) }, typeof(void));
        MethodInfo single = PatchGuard.RequireMethod(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat),
            new[] { typeof(int), typeof(float) }, typeof(void));
        FieldInfo fallback = PatchGuard.RequireField(original.DeclaringType!, "FallbackPropertyBlock", typeof(MaterialPropertyBlock));
        int vectorCount = 0, floatCount = 0;
        foreach (var op in instructions)
        {
            string hook;
            if (op.Calls(vector))
            {
                hook = nameof(SetVector);
                vectorCount++;
            }
            else if (op.Calls(single))
            {
                hook = nameof(SetFloat);
                floatCount++;
            }
            else
            {
                yield return op;
                continue;
            }
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op).MoveBlocksFrom(op);
            yield return new CodeInstruction(OpCodes.Ldfld, fallback);
            yield return new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(InstancedMeshTransforms), hook));
        }
        if (vectorCount != 2 || floatCount != 1)
            throw new InvalidOperationException("实例属性块的静态 shader 输入写入已改变。");
    }
}
