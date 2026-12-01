using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PatchGuard
{
    internal const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    internal static Type RequireType(string assemblyQualifiedName)
    {
        Type type = Type.GetType(assemblyQualifiedName, throwOnError: true)!;
        if (type.AssemblyQualifiedName != assemblyQualifiedName &&
            $"{type.FullName}, {type.Assembly.GetName().Name}" != assemblyQualifiedName)
            throw new TypeLoadException($"类型不匹配。预期 {assemblyQualifiedName}，实际 {type.AssemblyQualifiedName}。");
        return type;
    }

    internal static MethodInfo RequireMethod(Type type, string name, Type[] parameters, Type returnType,
        BindingFlags flags = Declared)
    {
        MethodInfo? method = type.GetMethod(name, flags, binder: null, parameters, modifiers: null);
        if (method == null || method.ReturnType != returnType || method.ContainsGenericParameters ||
            !method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters))
            throw new MissingMethodException($"找不到签名 {returnType} {type.FullName}.{name}({string.Join(", ", parameters.Select(parameter => parameter.ToString()))})。");
        return method;
    }

    internal static MethodInfo RequireOwnedHook(Type type, string name)
    {
        if (type.Assembly != typeof(PatchGuard).Assembly)
            throw new ArgumentException($"{type.FullName}.{name} 需要明确的游戏方法签名。", nameof(type));
        return type.GetMethod(name, Declared & ~BindingFlags.Instance)
            ?? throw new MissingMethodException(type.FullName, name);
    }

    internal static ConstructorInfo RequireConstructor(Type type, Type[] parameters)
    {
        ConstructorInfo? constructor = type.GetConstructor(Declared & ~BindingFlags.Static, binder: null, parameters, modifiers: null);
        if (constructor == null || !constructor.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters))
            throw new MissingMethodException($"找不到 {type.FullName} 的指定构造函数。");
        return constructor;
    }

    internal static FieldInfo RequireField(Type type, string name, Type fieldType, BindingFlags flags = Declared)
    {
        FieldInfo? field = type.GetField(name, flags);
        if (field?.FieldType != fieldType)
            throw new MissingFieldException($"找不到字段 {fieldType} {type.FullName}.{name}。");
        return field;
    }

    internal static PropertyInfo RequireProperty(Type type, string name, Type propertyType, BindingFlags flags = Declared)
    {
        PropertyInfo? property = type.GetProperty(name, flags);
        if (property?.PropertyType != propertyType || property.GetIndexParameters().Length != 0)
            throw new MissingMemberException($"找不到属性 {propertyType} {type.FullName}.{name}。");
        return property;
    }

    internal static T RequireBody<T>(T target, string expectation, Func<IReadOnlyList<CodeInstruction>, bool> matches)
        where T : MethodBase
    {
        if (!matches(PatchProcessor.GetOriginalInstructions(target)))
            throw new InvalidOperationException($"{target.DeclaringType?.FullName}.{target} 的 IL 不匹配。预期 {expectation}。");
        PatchBatch.MarkValidated(target);
        return target;
    }

    internal static T RequireBody<T>(T target, params string[] members) where T : MethodBase =>
        RequireBody(target, string.Join(", ", members), instructions => members.Length != 0 && members.All(name =>
            instructions.Any(op => op.operand is MemberInfo member && (member.Name == name || (member is ConstructorInfo && member.DeclaringType?.Name == name) ||
                $"{member.DeclaringType?.Name}.{member.Name}" == name || $"{member.DeclaringType?.FullName}.{member.Name}" == name))));
}

internal sealed class PatchBatch
{
    [ThreadStatic] private static PatchBatch? _preparing;
    private readonly HashSet<MethodBase> _validated = new();
    private readonly Harmony _harmony;
    private readonly List<(MethodBase Original, HarmonyMethod? Prefix, HarmonyMethod? Postfix,
        HarmonyMethod? Transpiler, HarmonyMethod? Finalizer)> _patches = new();
    private readonly List<(Action Apply, Action Undo)> _effects = new();

    private PatchBatch(Harmony harmony) => _harmony = harmony;

    internal static void Install(Harmony harmony, Action<PatchBatch> configure)
    {
        var batch = new PatchBatch(harmony);
        PatchBatch? previous = _preparing;
        _preparing = batch;
        try
        {
            configure(batch);
            batch.Validate();
        }
        finally
        {
            _preparing = previous;
        }
        batch.Commit();
    }

    internal static void MarkValidated(MethodBase target) => _preparing?._validated.Add(target);

    internal void Patch(MethodBase original, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null,
        HarmonyMethod? transpiler = null, HarmonyMethod? finalizer = null)
    {
        if (original == null)
            throw new ArgumentNullException(nameof(original));
        _patches.Add((original, prefix, postfix, transpiler, finalizer));
    }

    internal void OnCommit(Action apply, Action undo) => _effects.Add((apply, undo));

    private void Validate()
    {
        var hooks = new HashSet<(MethodBase, MethodInfo)>();
        foreach (var entry in _patches)
        {
            if (!_validated.Contains(entry.Original))
                throw new InvalidOperationException($"尚未校验 {entry.Original.DeclaringType?.FullName}.{entry.Original} 的 IL。");
            foreach (HarmonyMethod? hook in new[] { entry.Prefix, entry.Postfix, entry.Transpiler, entry.Finalizer })
            {
                if (hook == null)
                    continue;
                MethodInfo method = hook.method ?? throw new MissingMethodException($"没有为 {entry.Original} 解析出 Harmony 补丁方法。");
                if (!hooks.Add((entry.Original, method)) || HasPatch(entry.Original, method))
                    throw new InvalidOperationException($"{method} 已登记到 {entry.Original}。");
                ValidateInjectedFields(entry.Original, method);
            }
        }
    }

    private static void ValidateInjectedFields(MethodBase original, MethodInfo hook)
    {
        foreach (ParameterInfo parameter in hook.GetParameters())
        {
            if (parameter.Name is not { } name || !name.StartsWith("___", StringComparison.Ordinal))
                continue;
            string fieldName = name.Substring(3);
            Type? declaring = original.DeclaringType;
            while (declaring != null && declaring.GetField(fieldName, PatchGuard.Declared) == null)
                declaring = declaring.BaseType;
            if (declaring == null)
                throw new MissingFieldException(original.DeclaringType?.FullName, fieldName);
            Type type = parameter.ParameterType;
            PatchGuard.RequireField(declaring, fieldName, type.IsByRef ? type.GetElementType()! : type);
        }
    }

    private void Commit()
    {
        var attempted = new List<(MethodBase Original, MethodInfo Patch)>();
        var appliedEffects = new List<Action>();
        try
        {
            foreach (var entry in _patches)
            {
                // Harmony 可以在生成替换方法失败前注册补丁，因此也要清理由失败调用登记的补丁。
                foreach (HarmonyMethod? patch in new[] { entry.Prefix, entry.Postfix, entry.Transpiler, entry.Finalizer })
                {
                    if (patch?.method is { } method)
                        attempted.Add((entry.Original, method));
                }
                _harmony.Patch(entry.Original, entry.Prefix, entry.Postfix, entry.Transpiler, entry.Finalizer, ilmanipulator: null);
            }
            foreach (var effect in _effects)
            {
                appliedEffects.Add(effect.Undo);
                effect.Apply();
            }
        }
        catch (Exception error)
        {
            var failures = new List<Exception> { error };
            for (int i = appliedEffects.Count - 1; i >= 0; i--)
                TryUndo(appliedEffects[i], failures);
            for (int i = attempted.Count - 1; i >= 0; i--)
            {
                var entry = attempted[i];
                if (HasPatch(entry.Original, entry.Patch))
                    TryUndo(() => _harmony.Unpatch(entry.Original, entry.Patch), failures);
            }
            if (failures.Count > 1)
                throw new AggregateException("补丁安装和回滚失败。", failures);
            throw;
        }
    }

    private bool HasPatch(MethodBase original, MethodInfo method)
    {
        var info = Harmony.GetPatchInfo(original);
        return info != null && info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
            .Any(patch => patch.owner == _harmony.Id && patch.PatchMethod == method);
    }

    private static void TryUndo(Action undo, List<Exception> failures)
    {
        try
        {
            undo();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }
    }
}
