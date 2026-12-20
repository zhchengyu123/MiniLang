using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Compiler;
using MiniLang.Compiler.Syntax;
using MiniLang.Numerics;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Semantics;

internal sealed partial class Binder
{
    private TypeRef BindGenericFunctionCall(
        CallExpression expression,
        GenericFunctionTemplate template,
        TypeRef? expectedType)
    {
        string displayName = QualifiedDisplayName(
            expression.Qualifier,
            expression.Name);

        if (expression.Arguments.Count != template.ParameterTypes.Count)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName + "' 需要 " +
                template.ParameterTypes.Count +
                " 个参数，但提供了 " +
                expression.Arguments.Count + " 个。");
        }

        TypeRef[] actualTypes =
            BindCallArguments(expression, expectedTypes: null);
        var bindings =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        for (int index = 0;
             index < template.ParameterTypes.Count;
             index++)
        {
            TypeRef parameterType = template.ParameterTypes[index];

            if (!TypeRefInfo.ContainsTypeParameter(parameterType))
            {
                continue;
            }

            if (!TryUnifyTypePattern(
                    parameterType,
                    actualTypes[index],
                    bindings,
                    allowConversion: parameterType.IsTypeParameter,
                    out string? failure))
            {
                throw Error(
                    expression.Location,
                    "无法推导泛型函数 '" + displayName +
                    "' 的类型参数：" + failure);
            }
        }

        if (HasUnboundTypeParameter(template, bindings) &&
            expectedType is not null &&
            TypeRefInfo.ContainsTypeParameter(template.ReturnType))
        {
            TryUnifyTypePattern(
                template.ReturnType,
                expectedType,
                bindings,
                allowConversion: false,
                out _);
        }

        EnsureTypeArgumentsBound(
            template,
            bindings,
            expression.Location,
            displayName);
        TypeRef[] typeArguments = template.TypeParameters
            .Select(name => bindings[name])
            .ToArray();
        FunctionSymbol specialization =
            InstantiateGenericFunction(template, typeArguments);

        for (int index = 0;
             index < actualTypes.Length;
             index++)
        {
            TypeRef parameterType =
                specialization.ParameterTypes[index];

            if (!CanConvert(actualTypes[index], parameterType))
            {
                throw Error(
                    expression.Arguments[index].Location,
                    "第 " + (index + 1) + " 个实参类型 " +
                    TypeName(actualTypes[index]) +
                    " 不能转换为泛型函数 '" + displayName +
                    "' 实例化后的参数类型 " +
                    TypeName(parameterType) + "。");
            }
        }

        expression.UserFunction = specialization;
        AddCallEdge(specialization.FunctionId);
        return specialization.ReturnType;
    }

    private TypeRef ResolveGenericFunctionReference(
        IdentifierExpression expression,
        GenericFunctionTemplate template,
        TypeRef? expectedType)
    {
        string displayName = QualifiedDisplayName(
            expression.Qualifier,
            expression.Name);

        if (expectedType is null)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName +
                "' 作为值使用时需要目标函数类型，无法自动推导类型参数。");
        }

        if (!expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        var bindings =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        if (!TryUnifyTypePattern(
                template.FunctionType,
                expectedType,
                bindings,
                allowConversion: false,
                out string? failure))
        {
            throw Error(
                expression.Location,
                "无法从目标函数类型推导泛型函数 '" +
                displayName + "' 的类型参数：" + failure);
        }

        EnsureTypeArgumentsBound(
            template,
            bindings,
            expression.Location,
            displayName);
        TypeRef[] typeArguments = template.TypeParameters
            .Select(name => bindings[name])
            .ToArray();
        FunctionSymbol specialization =
            InstantiateGenericFunction(template, typeArguments);
        TypeRef instantiatedType = FunctionTypeOf(specialization);

        if (instantiatedType != expectedType)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName + "' 实例化后的类型 " +
                TypeName(instantiatedType) +
                " 与目标函数类型 " +
                TypeName(expectedType) + " 不一致。");
        }

        expression.UserFunction = specialization;
        return instantiatedType;
    }

    private FunctionSymbol InstantiateGenericFunction(
        GenericFunctionTemplate template,
        IReadOnlyList<TypeRef> typeArguments)
    {
        if (typeArguments.Count != template.TypeParameters.Count)
        {
            throw new InvalidOperationException(
                "泛型类型实参数量与类型参数数量不一致。");
        }

        string specializationKey = string.Join(
            "|",
            typeArguments.Select(TypeRefInfo.ToKeyword));

        if (template.Specializations.TryGetValue(
                specializationKey,
                out FunctionSymbol? existing))
        {
            return existing;
        }

        var typeArgumentMap =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        for (int index = 0;
             index < template.TypeParameters.Count;
             index++)
        {
            TypeRef typeArgument = typeArguments[index];

            if (!TypeRefInfo.IsValueType(typeArgument) ||
                TypeRefInfo.ContainsTypeParameter(typeArgument))
            {
                throw new InvalidOperationException(
                    "泛型类型实参必须是具体值类型。");
            }

            typeArgumentMap.Add(
                template.TypeParameters[index],
                typeArgument);
        }

        FunctionDeclaration declaration =
            GenericSpecializer.Specialize(
                template.Declaration,
                typeArgumentMap);
        string internalName =
            template.InternalBaseName + "$g" +
            (++_genericSpecializationCount);
        FunctionSymbol symbol = CreateFunctionSymbol(
            declaration,
            template.Name,
            internalName,
            _functions.Count);

        _functions.Add(symbol);
        template.Specializations.Add(
            specializationKey,
            symbol);
        _pendingGenericSpecializations.Enqueue(
            new PendingGenericSpecialization(
                template,
                declaration,
                symbol));
        return symbol;
    }

    private static bool HasUnboundTypeParameter(
        GenericFunctionTemplate template,
        IReadOnlyDictionary<string, TypeRef> bindings)
    {
        return template.TypeParameters.Any(
            name => !bindings.ContainsKey(name));
    }

    private static void EnsureTypeArgumentsBound(
        GenericFunctionTemplate template,
        IReadOnlyDictionary<string, TypeRef> bindings,
        SourceLocation location,
        string displayName)
    {
        string[] unbound = template.TypeParameters
            .Where(name => !bindings.ContainsKey(name))
            .ToArray();

        if (unbound.Length == 0)
        {
            return;
        }

        throw Error(
            location,
            "无法推导泛型函数 '" + displayName +
            "' 的类型参数：" + string.Join(", ", unbound) +
            "。");
    }

    private static bool TryUnifyTypePattern(
        TypeRef pattern,
        TypeRef actual,
        Dictionary<string, TypeRef> bindings,
        bool allowConversion,
        out string? failure)
    {
        failure = null;

        if (pattern.IsTypeParameter)
        {
            string name =
                pattern.TypeParameterName ??
                throw new InvalidOperationException(
                    "类型参数缺少名称。");

            if (!bindings.TryGetValue(
                    name,
                    out TypeRef? bound))
            {
                if (!TypeRefInfo.IsValueType(actual))
                {
                    failure = "类型参数 '" + name +
                        "' 不能绑定到 void 或无效类型。";
                    return false;
                }

                bindings.Add(name, actual);
                return true;
            }

            if (actual == bound)
            {
                return true;
            }

            if (allowConversion)
            {
                if (CanConvert(actual, bound))
                {
                    return true;
                }

                if (bound == TypeRef.Int &&
                    actual == TypeRef.Real)
                {
                    bindings[name] = actual;
                    return true;
                }
            }

            failure = "类型参数 '" + name + "' 被推导为 " +
                TypeName(bound) + "，但实际类型为 " +
                TypeName(actual) + "。";
            return false;
        }

        if (pattern.IsArray)
        {
            if (!actual.IsArray)
            {
                failure = "需要数组类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            if (pattern.FixedLength != actual.FixedLength)
            {
                failure = "数组长度不一致：需要 " +
                    TypeName(pattern) + "，实际为 " +
                    TypeName(actual) + "。";
                return false;
            }

            return TryUnifyTypePattern(
                TypeRefInfo.GetArrayElementType(pattern),
                TypeRefInfo.GetArrayElementType(actual),
                bindings,
                allowConversion: false,
                out failure);
        }

        if (pattern.IsFunction)
        {
            if (!actual.IsFunction)
            {
                failure = "需要函数类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            FunctionTypeInfo patternFunction =
                pattern.FunctionType ??
                throw new InvalidOperationException(
                    "函数类型缺少函数签名。");
            FunctionTypeInfo actualFunction =
                actual.FunctionType ??
                throw new InvalidOperationException(
                    "函数类型缺少函数签名。");

            if (patternFunction.ParameterTypes.Count !=
                actualFunction.ParameterTypes.Count)
            {
                failure = "函数参数数量不一致：需要 " +
                    TypeName(pattern) + "，实际为 " +
                    TypeName(actual) + "。";
                return false;
            }

            for (int index = 0;
                 index < patternFunction.ParameterTypes.Count;
                 index++)
            {
                if (!TryUnifyTypePattern(
                        patternFunction.ParameterTypes[index],
                        actualFunction.ParameterTypes[index],
                        bindings,
                        allowConversion: false,
                        out failure))
                {
                    return false;
                }
            }

            return TryUnifyTypePattern(
                patternFunction.ReturnType,
                actualFunction.ReturnType,
                bindings,
                allowConversion: false,
                out failure);
        }

        if (pattern.IsResult)
        {
            if (!actual.IsResult ||
                pattern.ResultTypeArgument is null ||
                actual.ResultTypeArgument is null)
            {
                failure = "需要 Result 类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            return TryUnifyTypePattern(
                pattern.ResultTypeArgument,
                actual.ResultTypeArgument,
                bindings,
                allowConversion: false,
                out failure);
        }

        return true;
    }

    private static string QualifiedDisplayName(
        string? qualifier,
        string name)
    {
        return qualifier is null
            ? name
            : qualifier + "." + name;
    }
}
