using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class FrustumBounds
{
    internal const string DisableArgument = "--mlj-perf-original-frustum-bounds";

    internal static void Install(Harmony harmony)
    {
        Type culler = typeof(MapCuller);
        var replace = new HarmonyMethod(typeof(FrustumBounds), nameof(UseFarthestCorner));
        harmony.Patch(AccessTools.DeclaredMethod(culler, "CullChunks"), transpiler: replace);
        harmony.Patch(AccessTools.DeclaredMethod(culler, "TestBounds"), transpiler: replace);
    }

    private static IEnumerable<CodeInstruction> UseFarthestCorner(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var test = AccessTools.DeclaredMethod(typeof(MapCuller), "TestBoundsFullyVisible");
        var calls = body.Where(op => op.Calls(test)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到唯一的完整视锥检测调用。");
        calls[0].operand = AccessTools.DeclaredMethod(typeof(FrustumBounds), nameof(IsFullyVisible));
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
