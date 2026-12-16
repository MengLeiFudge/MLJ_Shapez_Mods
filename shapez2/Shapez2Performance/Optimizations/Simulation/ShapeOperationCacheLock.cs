using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ShapeOperationCacheLock
{
    internal const string DisableArgument = "--mlj-perf-original-shape-op-cache";

    internal static void Install(PatchBatch batch)
    {
        Type openBase = typeof(ShapeOperation<,>);
        Assembly features = openBase.Assembly;
        var closedBases = new HashSet<Type>();
        foreach (Type candidate in features.GetTypes())
        {
            Type? current = candidate.BaseType;
            while (current != null && current != typeof(object))
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == openBase)
                {
                    closedBases.Add(current);
                    break;
                }
                current = current.BaseType;
            }
        }
        if (closedBases.Count == 0)
            throw new InvalidOperationException("找不到任何 ShapeOperation 泛型基类。");

        bool isMono = Type.GetType("Mono.Runtime", throwOnError: false) != null;
        var seenCanonical = new HashSet<(Type, Type)>();
        MethodInfo installClosed = typeof(ShapeOperationCacheLock)
            .GetMethod(nameof(InstallClosed), BindingFlags.NonPublic | BindingFlags.Static)!;

        foreach (Type closed in closedBases.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            Type[] args = closed.GetGenericArguments();
            if (isMono)
            {
                // Mono 对引用类型闭泛型共享同一份机器码，按规范签名去重避免相互覆盖补丁。
                var canonical = (args[0].IsValueType ? args[0] : typeof(object),
                    args[1].IsValueType ? args[1] : typeof(object));
                if (!seenCanonical.Add(canonical))
                    continue;
            }
            installClosed.MakeGenericMethod(args[0], args[1]).Invoke(null, new object[] { batch });
        }
    }

    private static void InstallClosed<TInput, TResult>(PatchBatch batch) where TInput : IShapeOperationInput
    {
        Type target = typeof(ShapeOperation<TInput, TResult>);
        Type hooks = typeof(ClosedHooks<TInput, TResult>);

        MethodInfo execute = PatchGuard.RequireMethod(target, nameof(ShapeOperation<TInput, TResult>.Execute),
            new[] { typeof(TInput) }, typeof(TResult));
        PatchGuard.RequireMethod(target, "ExecuteInternal",
            new[] { typeof(TInput) }, typeof(TResult));
        MethodInfo gc = PatchGuard.RequireMethod(target, nameof(ShapeOperation.GarbageCollect),
            Type.EmptyTypes, typeof(void));
        MethodInfo size = PatchGuard.RequireMethod(target, nameof(ShapeOperation.GetCacheSize),
            Type.EmptyTypes, typeof(int));
        MethodInfo dispose = PatchGuard.RequireMethod(target, nameof(ShapeOperation.Dispose),
            Type.EmptyTypes, typeof(void));

        PatchGuard.RequireBody(execute, "get_UniqueOperationId", "TryGetValue", "ExecuteInternal", "Store");
        PatchGuard.RequireBody(gc, "GarbageCollect");
        PatchGuard.RequireBody(size, "get_Count");
        PatchGuard.RequireBody(dispose, "Dispose");

        batch.Patch(execute, prefix: new HarmonyMethod(hooks, nameof(ClosedHooks<TInput, TResult>.Execute)));
        batch.Patch(gc, prefix: new HarmonyMethod(hooks, nameof(ClosedHooks<TInput, TResult>.GarbageCollect)));
        batch.Patch(size, prefix: new HarmonyMethod(hooks, nameof(ClosedHooks<TInput, TResult>.GetCacheSize)));
        batch.Patch(dispose, prefix: new HarmonyMethod(hooks, nameof(ClosedHooks<TInput, TResult>.Dispose)));
        Action disable = ClosedHooks<TInput, TResult>.Disable;
        batch.OnCommit(() =>
        {
            ClosedHooks<TInput, TResult>.Enable();
            _disable += disable;
        }, () =>
        {
            _disable -= disable;
            disable();
        });
    }

    private static Action? _disable;

    internal static void Release()
    {
        _disable?.Invoke();
        _disable = null;
    }

    private static class ClosedHooks<TInput, TResult> where TInput : IShapeOperationInput
    {
        // 整组发布，卸载时仍在执行的调用只会写到旧实例。
        private static volatile CacheSet? _active;

        private sealed class CacheSet
        {
            internal readonly ConcurrentDictionary<Type, Func<object, TInput, TResult>> Invokers = new();
            internal readonly ConcurrentDictionary<object, FastSlot> Caches = new(ReferenceEqualityComparer.Instance);
            internal volatile FastSlot? Last;
        }

        internal static void Enable() => _active = new CacheSet();
        internal static void Disable() => _active = null;

        internal static bool Execute(object __instance, TInput __0, ref TResult __result)
        {
            var active = _active;
            if (active == null)
                return true;
            FastSlot? slot = active.Last;
            if (slot == null || !ReferenceEquals(slot.Owner, __instance))
            {
                slot = active.Caches.GetOrAdd(__instance, static owner => new FastSlot(owner));
                active.Last = slot;
            }
            LockFreeCache cache = slot.Cache;

            ulong key = __0.UniqueOperationId;
            Generation gen = cache.Gen;

            if (gen.Current.TryGetValue(key, out TResult value))
            {
                __result = value;
                return false;
            }
            if (gen.Previous.TryGetValue(key, out value))
            {
                gen.Current.TryAdd(key, value);
                __result = value;
                return false;
            }

            var invoke = active.Invokers.GetOrAdd(__instance.GetType(), static type => BuildInvoker(type));
            value = invoke(__instance, __0);
            cache.Gen.Current.TryAdd(key, value);
            __result = value;
            return false;
        }

        private static Func<object, TInput, TResult> BuildInvoker(Type runtimeType)
        {
            MethodInfo? method = null;
            for (Type? t = runtimeType; t != null && t != typeof(object); t = t.BaseType)
            {
                method = t.GetMethod("ExecuteInternal", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (method != null)
                    break;
            }
            if (method == null)
                throw new MissingMethodException(runtimeType.FullName, "ExecuteInternal");

            ParameterInfo[] parameters = method.GetParameters();
            var instanceParam = Expression.Parameter(typeof(object), "instance");
            var inputParam = Expression.Parameter(typeof(TInput), "input");
            Expression typedInstance = Expression.Convert(instanceParam, method.DeclaringType!);
            Expression typedInput = parameters[0].ParameterType == typeof(TInput)
                ? inputParam
                : Expression.Convert(inputParam, parameters[0].ParameterType);
            Expression call = Expression.Call(typedInstance, method, typedInput);
            Expression body = method.ReturnType == typeof(TResult)
                ? call
                : Expression.Convert(call, typeof(TResult));
            return Expression.Lambda<Func<object, TInput, TResult>>(body, instanceParam, inputParam).Compile();
        }

        internal static bool GarbageCollect(object __instance)
        {
            var caches = _active?.Caches;
            if (caches == null)
                return true;
            if (caches.TryGetValue(__instance, out var cache))
                cache.Cache.Rotate();
            return false;
        }

        internal static bool GetCacheSize(object __instance, ref int __result)
        {
            var caches = _active?.Caches;
            if (caches == null)
                return true;
            if (caches.TryGetValue(__instance, out var cache))
            {
                Generation gen = cache.Cache.Gen;
                __result = gen.Current.Count + gen.Previous.Count;
            }
            else
            {
                __result = 0;
            }
            return false;
        }

        internal static bool Dispose(object __instance)
        {
            var active = _active;
            if (active != null && active.Caches.TryRemove(__instance, out var slot) && ReferenceEquals(active.Last, slot))
                active.Last = null;
            return true;
        }

        // 旋转器共用此闭泛型入口，单次发布成对的实例和缓存。
        private sealed class FastSlot
        {
            internal readonly object Owner;
            internal readonly LockFreeCache Cache = new();

            internal FastSlot(object owner) => Owner = owner;
        }

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceEqualityComparer Instance = new();
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private sealed class Generation
        {
            internal readonly ConcurrentDictionary<ulong, TResult> Current;
            internal readonly ConcurrentDictionary<ulong, TResult> Previous;

            internal Generation(ConcurrentDictionary<ulong, TResult> current, ConcurrentDictionary<ulong, TResult> previous)
            {
                Current = current;
                Previous = previous;
            }
        }

        private sealed class LockFreeCache
        {
            internal volatile Generation Gen = new(new ConcurrentDictionary<ulong, TResult>(), new ConcurrentDictionary<ulong, TResult>());

            internal void Rotate()
            {
                Generation current = Gen;
                Gen = new Generation(new ConcurrentDictionary<ulong, TResult>(), current.Current);
            }
        }
    }
}
