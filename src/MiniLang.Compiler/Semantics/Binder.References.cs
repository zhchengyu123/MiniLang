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
    private TypeRef BindIdentifier(
        IdentifierExpression expression,
        TypeRef? expectedType)
    {
        if (expression.Qualifier is not null)
        {
            if (!TryResolveImportedModule(
                    expression.Qualifier,
                    out _))
            {
                VariableAccess? receiver =
                    LookupVariable(expression.Qualifier);

                if (receiver is not null)
                {
                    TypeRef receiverType = receiver.Value.Symbol.Type;

                    if (!receiverType.IsUserType)
                    {
                        throw Error(
                            expression.Location,
                            "变量 '" + expression.Qualifier +
                            "' 不是 struct 或 class，不能访问字段 '" +
                            expression.Name + "'。");
                    }

                    TypeSymbol owner = GetTypeSymbol(
                        receiverType,
                        expression.Location);

                    if (!owner.FieldsByName.TryGetValue(
                            expression.Name,
                            out FieldSymbol? field))
                    {
                        if (owner.MethodsByName.ContainsKey(
                                expression.Name))
                        {
                            throw Error(
                                expression.Location,
                                "方法 '" + expression.Name +
                                "' 不能作为字段值读取；请使用调用表达式。");
                        }

                        throw Error(
                            expression.Location,
                            "类型 '" + owner.Name + "' 没有字段 '" +
                            expression.Name + "'。");
                    }

                    expression.Field = field;
                    expression.FieldReceiver =
                        receiver.Value.Symbol;
                    expression.FieldReceiverCaptureDepth =
                        receiver.Value.CaptureDepth;
                    return field.Type;
                }
            }

            ModuleBinding module = ResolveImportedModule(
                expression.Qualifier,
                expression.Location);

            if (module.GlobalsByName.TryGetValue(
                    expression.Name,
                    out GlobalVariableSymbol? global))
            {
                expression.Symbol = global;
                expression.CaptureDepth = 0;
                return global.Type;
            }

            if (module.FunctionsByName.TryGetValue(
                    expression.Name,
                    out List<FunctionSymbol>? qualifiedOverloads))
            {
                FunctionSymbol function =
                    ResolveUserFunctionReference(
                        expression,
                        qualifiedOverloads,
                        expectedType);
                expression.UserFunction = function;
                return FunctionTypeOf(function);
            }

            if (module.GenericFunctionsByName.TryGetValue(
                    expression.Name,
                    out GenericFunctionTemplate? generic))
            {
                return ResolveGenericFunctionReference(
                    expression,
                    generic,
                    expectedType);
            }

            throw Error(
                expression.Location,
                "模块 '" + expression.Qualifier +
                "' 没有变量或函数 '" + expression.Name + "'。");
        }

        VariableAccess? access = LookupVariable(expression.Name);

        if (access is not null)
        {
            expression.Symbol = access.Value.Symbol;
            expression.CaptureDepth = access.Value.CaptureDepth;
            return access.Value.Symbol.Type;
        }

        if (TryGetVisibleFunctions(
                expression.Name,
                out List<FunctionSymbol>? userOverloads))
        {
            FunctionSymbol function =
                ResolveUserFunctionReference(
                    expression,
                    userOverloads!,
                    expectedType);
            expression.UserFunction = function;
            return FunctionTypeOf(function);
        }

        if (_currentModule is not null &&
            _currentModule.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericFunction))
        {
            return ResolveGenericFunctionReference(
                expression,
                genericFunction,
                expectedType);
        }

        IReadOnlyList<BuiltinDescriptor> builtinOverloads =
            BuiltinCatalog.FindOverloads(expression.Name);

        if (builtinOverloads.Count > 0)
        {
            BuiltinDescriptor builtin =
                ResolveBuiltinReference(
                    expression,
                    builtinOverloads,
                    expectedType);
            expression.Builtin = builtin;
            return FunctionTypeOf(builtin);
        }

        if (CompilerIntrinsics.TryGet(
                expression.Name,
                out CompilerIntrinsicDescriptor intrinsic))
        {
            string domain = intrinsic.Domain switch
            {
                CompilerIntrinsicDomain.Array => "数组",
                CompilerIntrinsicDomain.Result => "Result ",
                CompilerIntrinsicDomain.Exception => "异常",
                _ => string.Empty
            };

            throw Error(
                expression.Location,
                domain + "内建函数 '" + expression.Name +
                "' 不能作为值使用。");
        }

        throw Error(
            expression.Location,
            "未定义的变量 '" + expression.Name + "'。");
    }

    private FunctionSymbol ResolveUserFunctionReference(
        IdentifierExpression expression,
        IReadOnlyList<FunctionSymbol> overloads,
        TypeRef? expectedType)
    {
        if (expectedType is not null &&
            !expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        var available = overloads
            .Where(function => function.IsSignatureAvailable)
            .ToArray();

        if (available.Length == 0)
        {
            throw Error(
                expression.Location,
                SignatureUnavailableMessage(expression.Name, overloads));
        }

        if (expectedType is not null)
        {
            FunctionSymbol[] matches = available
                .Where(function =>
                    FunctionTypeOf(function) == expectedType)
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }

            if (matches.Length > 1)
            {
                throw Error(
                    expression.Location,
                    "函数 '" + expression.Name +
                    "' 的重载与函数类型 " +
                    TypeName(expectedType) + " 匹配不唯一。");
            }

            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有与函数类型 " +
                TypeName(expectedType) + " 匹配的重载。");
        }

        if (available.Length > 1)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 有多个重载，需要在目标函数类型上下文中使用。");
        }

        return available[0];
    }

    private BuiltinDescriptor ResolveBuiltinReference(
        IdentifierExpression expression,
        IReadOnlyList<BuiltinDescriptor> overloads,
        TypeRef? expectedType)
    {
        if (expectedType is not null &&
            !expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        if (expectedType is not null)
        {
            BuiltinDescriptor[] matches = overloads
                .Where(builtin =>
                    FunctionTypeOf(builtin) == expectedType)
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }

            if (matches.Length > 1)
            {
                throw Error(
                    expression.Location,
                    "内置函数 '" + expression.Name +
                    "' 的重载与函数类型 " +
                    TypeName(expectedType) + " 匹配不唯一。");
            }

            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 没有与函数类型 " +
                TypeName(expectedType) + " 匹配的重载。");
        }

        if (overloads.Count > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 有多个重载，需要在目标函数类型上下文中使用。");
        }

        return overloads[0];
    }

    private static TypeRef FunctionTypeOf(FunctionSymbol function)
    {
        return TypeRef.FunctionTypeOf(
            function.ParameterTypes,
            function.ReturnType);
    }

    private static TypeRef FunctionTypeOf(BuiltinDescriptor builtin)
    {
        return TypeRef.FunctionTypeOf(
            builtin.ParameterTypes,
            builtin.ReturnType);
    }

    private static string SignatureUnavailableMessage(
        string name,
        IReadOnlyList<FunctionSymbol> overloads)
    {
        foreach (FunctionSymbol function in overloads)
        {
            if (function.IsSignatureAvailable)
            {
                continue;
            }

            if (function.IsSignatureDeferred &&
                !function.IsReturnTypeInferred)
            {
                return "函数 '" + name +
                    "' 的签名使用了 typeof 类型表达式，只能在函数声明位置之后调用。";
            }

            return "函数 '" + name +
                "' 省略了返回类型，必须先定义后调用；" +
                "递归或相互递归函数必须显式声明返回类型。";
        }

        return "函数 '" + name + "' 当前没有可用的签名。";
    }

    private static BuiltinDescriptor ResolveBuiltinOverload(
        CallExpression expression,
        TypeRef[] argumentTypes)
    {
        IReadOnlyList<BuiltinDescriptor> candidates =
            BuiltinCatalog.FindOverloads(expression.Name);

        BuiltinDescriptor? exactMatch = null;
        BuiltinDescriptor? compatibleMatch = null;
        int exactCount = 0;
        int compatibleCount = 0;

        foreach (BuiltinDescriptor candidate in candidates)
        {
            if (candidate.Arity != argumentTypes.Length)
            {
                continue;
            }

            bool allCompatible = true;
            bool allExact = true;

            for (int index = 0;
                 index < argumentTypes.Length;
                 index++)
            {
                TypeRef parameterType =
                    candidate.ParameterTypes[index];

                if (!CanConvert(argumentTypes[index], parameterType))
                {
                    allCompatible = false;
                    break;
                }

                if (argumentTypes[index] != parameterType)
                {
                    allExact = false;
                }
            }

            if (!allCompatible)
            {
                continue;
            }

            compatibleCount++;
            compatibleMatch = candidate;

            if (allExact)
            {
                exactCount++;
                exactMatch = candidate;
            }
        }

        if (exactCount == 1)
        {
            return exactMatch!;
        }

        if (exactCount > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 的重载不唯一。");
        }

        if (compatibleCount == 1)
        {
            return compatibleMatch!;
        }

        if (compatibleCount > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 的重载不唯一。");
        }

        throw Error(
            expression.Location,
            "没有与实参数量/类型匹配的内置函数 '" +
            expression.Name + "'。");
    }
}
