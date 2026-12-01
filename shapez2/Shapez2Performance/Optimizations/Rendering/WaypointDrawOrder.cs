using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class WaypointDrawOrder
{
    internal const string DisableArgument = "--mlj-perf-original-waypoint-sort";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo process = PatchGuard.RequireMethod(typeof(HUDWaypointsVisualization), "ProcessPanelsForCollapsing",
            new[] { typeof(FrameDrawOptionsNoLOD) }, typeof(void));
        PatchGuard.RequireBody(process, "CurrentFrameEntries", "Viewport.MainCamera");
        batch.Patch(process, transpiler: new HarmonyMethod(typeof(WaypointDrawOrder), nameof(ReplaceSort)));
    }

    private static IEnumerable<CodeInstruction> ReplaceSort(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
    {
        var code = instructions.ToList();
        int sort = code.FindIndex(op => IsCall(op, typeof(Enumerable), nameof(Enumerable.OrderBy)));
        int enumerate = sort < 0 ? -1 : code.FindIndex(sort + 1, op => op.operand is MethodInfo method &&
            method.Name == nameof(IEnumerable.GetEnumerator));
        var closure = original.GetMethodBody()?.LocalVariables[0].LocalType;
        int cameraWrite = code.FindIndex(op => op.opcode == OpCodes.Stfld && op.operand is FieldInfo field &&
            field.DeclaringType == closure && field.Name == "viewportPos" && field.FieldType == typeof(Vector3));
        if (sort < 6 || enumerate < 0 || cameraWrite < 6 || code[0].opcode != OpCodes.Newobj ||
            (code[0].operand as ConstructorInfo)?.DeclaringType != closure || code[1].opcode != OpCodes.Stloc_0 ||
            code[cameraWrite - 6].opcode != OpCodes.Ldloc_0 || code.Count(op => op.opcode == OpCodes.Ldloc_0) != 2 ||
            code[sort - 5].opcode != OpCodes.Ldarg_0 ||
            code[sort - 4].operand is not FieldInfo entries || entries.Name != "CurrentFrameEntries" ||
            !entries.FieldType.IsGenericType || entries.FieldType.GetGenericTypeDefinition() != typeof(HashSet<>) ||
            code[sort - 3].opcode != OpCodes.Ldloc_0 || code[sort - 2].opcode != OpCodes.Ldftn ||
            code[sort - 1].opcode != OpCodes.Newobj || !IsCall(code[sort + 1], typeof(Enumerable), nameof(Enumerable.Reverse)))
            throw new InvalidOperationException("路标距离排序的指令已变化。");

        var entryType = entries.FieldType.GetGenericArguments()[0];
        var prepare = PatchGuard.RequireOwnedHook(typeof(FrameOrder<>).MakeGenericType(entryType), nameof(FrameOrder<object>.Prepare));
        var camera = generator.DeclareLocal(typeof(Vector3));
        code[0] = new CodeInstruction(OpCodes.Nop).MoveLabelsFrom(code[0]).MoveBlocksFrom(code[0]);
        code[1].opcode = OpCodes.Nop;
        code[cameraWrite - 6].opcode = OpCodes.Nop;
        code[cameraWrite].opcode = OpCodes.Stloc;
        code[cameraWrite].operand = camera;
        code[sort - 3].opcode = OpCodes.Ldloc;
        code[sort - 3].operand = camera;
        for (int i = sort - 2; i <= sort + 1; i++)
        {
            code[i].opcode = OpCodes.Nop;
            code[i].operand = null;
        }
        code[sort].opcode = OpCodes.Call;
        code[sort].operand = prepare;
        code[enumerate].opcode = OpCodes.Nop;
        code[enumerate].operand = null;
        return code;
    }

    private static bool IsCall(CodeInstruction op, Type type, string name) =>
        op.operand is MethodInfo method && method.DeclaringType == type && method.Name == name;

    private sealed class FrameOrder<T> : IEnumerator<T> where T : class
    {
        private static readonly AccessTools.FieldRef<T, Vector3> TipPoint = AccessTools.FieldRefAccess<T, Vector3>(
            PatchGuard.RequireField(typeof(T), "TipPoint", typeof(Vector3)));
        private static readonly IComparer<(T Waypoint, float Distance, int Index)> ByDistance =
            Comparer<(T Waypoint, float Distance, int Index)>.Create(static (a, b) =>
            {
                int distance = b.Distance.CompareTo(a.Distance);
                return distance != 0 ? distance : b.Index.CompareTo(a.Index);
            });

        [ThreadStatic] private static FrameOrder<T>? _reusable;
        private readonly List<(T Waypoint, float Distance, int Index)> _entries = new();
        private int _index = -1;
        private bool _inUse;

        internal static IEnumerator<T> Prepare(HashSet<T> source, Vector3 camera)
        {
            var order = _reusable ??= new FrameOrder<T>();
            if (order._inUse)
                order = new FrameOrder<T>();
            order._inUse = true;
            try
            {
                foreach (var waypoint in source)
                    order._entries.Add((waypoint, (TipPoint(waypoint) - camera).sqrMagnitude, order._entries.Count));
                order._entries.Sort(ByDistance);
                return order;
            }
            catch
            {
                order.Dispose();
                throw;
            }
        }

        public T Current => _entries[_index].Waypoint;
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_index < _entries.Count;
        public void Reset() => _index = -1;

        public void Dispose()
        {
            _entries.Clear();
            _index = -1;
            _inUse = false;
        }
    }
}
