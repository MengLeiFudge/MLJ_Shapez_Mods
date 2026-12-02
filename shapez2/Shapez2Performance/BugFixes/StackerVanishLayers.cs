using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Coordinates;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class StackerVanishLayers
{
    internal const string DisableArgument = "--mlj-perf-original-stacker-vanish-layers";
    private static readonly Type[] DrawParameters =
    {
        typeof(IMeshReference), typeof(IMaterialReference), typeof(Matrix4x4), typeof(RenderCategory),
        typeof(MaterialPropertyBlock), typeof(ShadowToken), typeof(ShadowToken),
    };

    internal static void Install(PatchBatch batch)
    {
        Type renderer = typeof(StackerSimulationRenderer);
        Type entity = renderer.BaseType!.GetNestedType("Entity", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(renderer.FullName, "Entity");
        if (entity.ContainsGenericParameters)
            entity = entity.MakeGenericType(renderer.BaseType.GetGenericArguments());
        MethodInfo draw = PatchGuard.RequireMethod(renderer, "RenderShapes",
            new[] { entity.MakeByRefType(), typeof(FrameDrawOptions), typeof(float) }, typeof(void));
        PatchGuard.RequireBody(draw, "Transform", "WasteAlphaCurve", "RegularNonInstanced", "DrawMesh");
        batch.Patch(draw, transpiler: new HarmonyMethod(typeof(StackerVanishLayers), nameof(ClipVanish)));
    }

    private static IEnumerable<CodeInstruction> ClipVanish(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var body = instructions.ToList();
        MethodInfo draw = PatchGuard.RequireMethod(typeof(RegularMeshRenderer), nameof(RegularMeshRenderer.DrawMesh),
            DrawParameters, typeof(void));
        int call = body.FindIndex(op => op.Calls(draw));
        if (call < 0 || body.FindLastIndex(op => op.Calls(draw)) != call)
            throw new InvalidOperationException("找不到唯一的堆叠机淡出绘制调用。");
        Type entity = __originalMethod.GetParameters()[0].ParameterType.GetElementType()!;
        FieldInfo transform = PatchGuard.RequireField(entity, "Transform", typeof(GlobalTileTransform));
        FieldInfo position = PatchGuard.RequireField(typeof(GlobalTileTransform), nameof(GlobalTileTransform.Position), typeof(GlobalTileCoordinate));
        CodeInstruction original = body[call];
        body.InsertRange(call, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(original).MoveBlocksFrom(original),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldind_Ref),
            new CodeInstruction(OpCodes.Ldflda, transform),
            new CodeInstruction(OpCodes.Ldfld, position),
        });
        original.opcode = OpCodes.Call;
        original.operand = PatchGuard.RequireOwnedHook(typeof(StackerVanishLayers), nameof(DrawVisibleVanish));
        return body;
    }

    private static void DrawVisibleVanish(RegularMeshRenderer renderer, IMeshReference mesh, IMaterialReference material,
        Matrix4x4 transform, RenderCategory category, MaterialPropertyBlock properties, ShadowToken cast, ShadowToken receive,
        FrameDrawOptions options, GlobalTileCoordinate buildingPosition)
    {
        if (options.Viewport.IsTileVisible(buildingPosition))
            renderer.DrawMesh(mesh, material, transform, category, properties, cast, receive);
    }
}
