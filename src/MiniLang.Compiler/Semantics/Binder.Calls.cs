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
    private TypeRef BindCallExpression(
        CallExpression expression,
        TypeRef? expectedType)
    {
        if (expression.Qualifier is not null)
        {
            if (TryResolveImportedModule(
                    expression.Qualifier,
                    out _))
            {
                return BindQualifiedCallExpression(
                    expression,
                    expectedType);
            }

            VariableAccess? receiver =
                LookupVariable(expression.Qualifier);

            if (receiver is not null)
            {
                return BindInstanceMethodCallExpression(
                    expression,
                    receiver.Value);
            }

            // 既不是导入模块也不是变量时，沿用模块解析的错误。
            return BindQualifiedCallExpression(
                expression,
                expectedType);
        }

        if (CompilerIntrinsics.TryGet(
                expression.Name,
                out CompilerIntrinsicDescriptor intrinsic))
        {
            switch (intrinsic.Domain)
            {
                case CompilerIntrinsicDomain.Array:
                {
                    TypeRef[] intrinsicArgumentTypes =
                        BindCallArguments(expression, expectedTypes: null);
                    return BindArrayIntrinsic(
                        expression,
                        intrinsic.Intrinsic,
                        intrinsicArgumentTypes);
                }

                case CompilerIntrinsicDomain.Result:
                    return BindResultIntrinsic(
                        expression,
                        intrinsic.Intrinsic,
                        expectedType);

                case CompilerIntrinsicDomain.Exception:
                    return BindExceptionIntrinsic(
                        expression,
                        intrinsic.Intrinsic);

                default:
                    throw new InvalidOperationException(
                        "未知的编译器内建函数组。");
            }
        }

        if (TryGetVisibleFunctions(
                expression.Name,
                out List<FunctionSymbol>? overloads))
        {
            return BindUserFunctionCall(expression, overloads!);
        }

        if (_currentModule is not null &&
            _currentModule.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericOverload))
        {
            return BindGenericFunctionCall(
                expression,
                genericOverload,
                expectedType);
        }

        IReadOnlyList<BuiltinDescriptor> builtinOverloads =
            BuiltinCatalog.FindOverloads(expression.Name);

        if (builtinOverloads.Count > 0)
        {
            TypeRef[] argumentTypes =
                BindCallArguments(expression, expectedTypes: null);
            BuiltinDescriptor builtin =
                ResolveBuiltinOverload(expression, argumentTypes);
            expression.Builtin = builtin;
            return builtin.ReturnType;
        }

        VariableAccess? access = LookupVariable(expression.Name);

        if (access is not null)
        {
            return BindIndirectVariableCall(
                expression,
                access.Value);
        }

        throw Error(
            expression.Location,
            "未定义的函数 '" + expression.Name + "'。");
    }

    private TypeRef BindQualifiedCallExpression(
        CallExpression expression,
        TypeRef? expectedType)
    {
        string qualifier =
            expression.Qualifier ??
            throw new InvalidOperationException(
                "限定调用缺少模块名。");
        ModuleBinding module = ResolveImportedModule(
            qualifier,
            expression.Location);

        if (module.FunctionsByName.TryGetValue(
                expression.Name,
                out List<FunctionSymbol>? overloads))
        {
            return BindUserFunctionCall(expression, overloads);
        }

        if (module.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericOverload))
        {
            return BindGenericFunctionCall(
                expression,
                genericOverload,
                expectedType);
        }

        if (module.GlobalsByName.TryGetValue(
                expression.Name,
                out GlobalVariableSymbol? global))
        {
            return BindIndirectVariableCall(
                expression,
                new VariableAccess(global, 0));
        }

        throw Error(
            expression.Location,
            "模块 '" + qualifier +
            "' 没有可调用的函数或函数类型变量 '" +
            expression.Name + "'。");
    }

    private TypeRef BindIndirectVariableCall(
        CallExpression expression,
        VariableAccess access)
    {
        VariableSymbol variable = access.Symbol;

        if (!variable.Type.IsFunction)
        {
            throw Error(
                expression.Location,
                "变量 '" + expression.Name +
                "' 不是函数类型，不能调用。");
        }

        FunctionTypeInfo functionType =
            variable.Type.FunctionType ??
            throw new InvalidOperationException(
                "函数类型缺少函数签名。");
        TypeRef?[] expectedTypes = functionType.ParameterTypes
            .Select(type => (TypeRef?)type)
            .ToArray();
        TypeRef[] argumentTypes =
            BindCallArguments(expression, expectedTypes);

        for (int index = 0;
             index < argumentTypes.Length;
             index++)
        {
            TypeRef parameterType =
                functionType.ParameterTypes[index];

            if (!CanConvert(argumentTypes[index], parameterType))
            {
                throw Error(
                    expression.Arguments[index].Location,
                    "第 " + (index + 1) + " 个实参类型 " +
                    TypeName(argumentTypes[index]) +
                    " 不能转换为函数值参数类型 " +
                    TypeName(parameterType) + "。");
            }
        }

        expression.IndirectVariable = variable;
        expression.IndirectCaptureDepth = access.CaptureDepth;
        return functionType.ReturnType;
    }

    private TypeRef BindUserFunctionCall(
        CallExpression expression,
        IReadOnlyList<FunctionSymbol> overloads)
    {
        FunctionSymbol[] candidates = overloads
            .Where(function =>
                function.IsSignatureAvailable &&
                function.ParameterTypes.Count ==
                    expression.Arguments.Count)
            .ToArray();

        if (candidates.Length == 0)
        {
            bool hasMatchingArity = overloads.Any(
                function =>
                    function.ParameterTypes.Count ==
                    expression.Arguments.Count);

            if (hasMatchingArity &&
                overloads.Any(function =>
                    !function.IsSignatureAvailable))
            {
                throw Error(
                    expression.Location,
                    SignatureUnavailableMessage(
                        expression.Name,
                        overloads));
            }

            if (hasMatchingArity)
            {
                throw Error(
                    expression.Location,
                    "函数 '" + expression.Name +
                    "' 当前没有匹配的可调用重载。");
            }

            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有支持 " +
                expression.Arguments.Count +
                " 个参数的重载。");
        }

        if (candidates.Length == 1)
        {
            FunctionSymbol function = candidates[0];
            TypeRef?[] expectedTypes = function.ParameterTypes
                .Select(type => (TypeRef?)type)
                .ToArray();
            TypeRef[] argumentTypes =
                BindCallArguments(expression, expectedTypes);

            for (int index = 0;
                 index < argumentTypes.Length;
                 index++)
            {
                TypeRef parameterType =
                    function.ParameterTypes[index];

                if (!CanConvert(argumentTypes[index], parameterType))
                {
                    throw Error(
                        expression.Arguments[index].Location,
                        "第 " + (index + 1) + " 个实参类型 " +
                        TypeName(argumentTypes[index]) +
                        " 不能转换为函数 '" + function.Name +
                        "' 的参数类型 " +
                        TypeName(parameterType) + "。");
                }
            }

            expression.UserFunction = function;
            AddCallEdge(function.FunctionId);
            return function.ReturnType;
        }

        TypeRef?[] commonExpectedTypes =
            new TypeRef?[expression.Arguments.Count];

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            TypeRef? common =
                candidates[0].ParameterTypes[index];

            for (int candidateIndex = 1;
                 candidateIndex < candidates.Length;
                 candidateIndex++)
            {
                if (candidates[candidateIndex]
                        .ParameterTypes[index] != common)
                {
                    common = null;
                    break;
                }
            }

            commonExpectedTypes[index] = common;
        }

        TypeRef[] actualTypes =
            BindCallArguments(expression, commonExpectedTypes);
        var exactMatches = new List<FunctionSymbol>();
        var compatibleMatches = new List<FunctionSymbol>();

        foreach (FunctionSymbol candidate in candidates)
        {
            bool exact = true;
            bool compatible = true;

            for (int index = 0;
                 index < actualTypes.Length;
                 index++)
            {
                if (actualTypes[index] !=
                    candidate.ParameterTypes[index])
                {
                    exact = false;
                }

                if (!CanConvert(
                        actualTypes[index],
                        candidate.ParameterTypes[index]))
                {
                    compatible = false;
                    break;
                }
            }

            if (!compatible)
            {
                continue;
            }

            compatibleMatches.Add(candidate);

            if (exact)
            {
                exactMatches.Add(candidate);
            }
        }

        List<FunctionSymbol> matches = exactMatches.Count > 0
            ? exactMatches
            : compatibleMatches;

        if (matches.Count == 0)
        {
            string actualText = string.Join(
                ", ",
                actualTypes.Select(TypeName));
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有与实参类型 (" + actualText +
                ") 匹配的重载。");
        }

        if (matches.Count > 1)
        {
            string signatureText = string.Join(
                "；",
                matches.Select(function =>
                    TypeName(FunctionTypeOf(function))));
            throw Error(
                expression.Location,
                "调用函数 '" + expression.Name +
                "' 时重载不唯一：" + signatureText + "。");
        }

        FunctionSymbol selected = matches[0];
        expression.UserFunction = selected;
        AddCallEdge(selected.FunctionId);
        return selected.ReturnType;
    }

    private TypeRef[] BindCallArguments(
        CallExpression expression,
        IReadOnlyList<TypeRef?>? expectedTypes)
    {
        var argumentTypes =
            new TypeRef[expression.Arguments.Count];

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            TypeRef? expectedType =
                expectedTypes is not null
                    ? expectedTypes[index]
                    : null;
            TypeRef argumentType = BindExpression(
                expression.Arguments[index],
                expectedType);
            RequireValue(
                argumentType,
                expression.Arguments[index].Location,
                "函数实参");
            argumentTypes[index] = argumentType;
        }

        return argumentTypes;
    }
}
