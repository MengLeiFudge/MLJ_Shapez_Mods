using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using UnityEngine;
using Unity.Mathematics;

namespace Shapez2Performance;

internal static class FrustumBounds
{
    internal const string DisableArgument = "--mlj-perf-original-frustum-bounds";

    internal static void Install(PatchBatch batch)
    {
        Type culler = typeof(MapCuller);
        MethodInfo chunks = PatchGuard.RequireMethod(culler, "CullChunks",
            new[] { typeof(Plane[]), typeof(Vector3), typeof(List<IslandCullResult>) }, typeof(void));
        PatchGuard.RequireBody(chunks, "TestBoundsFullyVisible", "GetMatchingLODConfig");
        MethodInfo bounds = PatchGuard.RequireMethod(culler, "TestBounds", new[]
        {
            typeof(Bounds), typeof(Plane[]), typeof(float3), typeof(float), typeof(bool).MakeByRefType(),
            typeof(bool).MakeByRefType(),
        }, typeof(void));
        PatchGuard.RequireBody(bounds, "TestPlanesAABB", "TestBoundsFullyVisible");
        var replace = new HarmonyMethod(typeof(FrustumBounds), nameof(UseFarthestCorner));
        batch.Patch(chunks, transpiler: replace);
        batch.Patch(bounds, transpiler: replace);
    }

    private static IEnumerable<CodeInstruction> UseFarthestCorner(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo test = PatchGuard.RequireMethod(typeof(MapCuller), "TestBoundsFullyVisible", new[]
        {
            typeof(Bounds).MakeByRefType(), typeof(Plane[]), typeof(Vector3), typeof(float),
        }, typeof(bool));
        var calls = body.Where(op => op.Calls(test)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到唯一的完整视锥检测调用。");
        calls[0].operand = PatchGuard.RequireOwnedHook(typeof(FrustumBounds), nameof(IsFullyVisible));
        return body;
    }

    private static bool IsFullyVisible(in Bounds bounds, Plane[] planes, Vector3 camera, float fastDistanceSquared)
    {
        Vector3 center = bounds.center;
        if ((center - camera).sqrMagnitude > fastDistanceSquared)
            return true;

        Vector3 low = center - bounds.extents;
        Vector3 high = center + bounds.extents;
        // 每个平面只检查其法向反方向上的极点：这点在里面时，其余七点也在里面。
        for (int i = 0; i < planes.Length; i++)
        {
            Plane plane = planes[i];
            Vector3 normal = plane.normal;
            var corner = new Vector3(normal.x < 0f ? high.x : low.x,
                normal.y < 0f ? high.y : low.y, normal.z < 0f ? high.z : low.z);
            if (Vector3.Dot(normal, corner) + plane.distance < 0f)
                return false;
        }
        return true;
    }
}
