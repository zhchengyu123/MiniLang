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
    private TypeRef BindArrayIntrinsic(
        CallExpression expression,
        CompilerIntrinsic intrinsic,
        TypeRef[] argumentTypes)
    {
        TypeRef resultType;

        switch (intrinsic)
        {
            case CompilerIntrinsic.ArrayLen:
                RequireIntrinsicArity(expression, 1);
                RequireArrayArgument(
                    expression,
                    argumentTypes,
                    0);
                resultType = TypeRef.Int;
                break;

            case CompilerIntrinsic.ArrayPush:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Void;
                break;
            }

            case CompilerIntrinsic.ArrayPop:
            {
                RequireIntrinsicArity(expression, 1);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                resultType = elementType;
                break;
            }

            case CompilerIntrinsic.ArrayInsert:
            {
                RequireIntrinsicArity(expression, 3);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireIntegerArgument(
                    expression,
                    argumentTypes,
                    1);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    2,
                    elementType);
                resultType = TypeRef.Void;
                break;
            }

            case CompilerIntrinsic.ArrayRemove:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireIntegerArgument(
                    expression,
                    argumentTypes,
                    1);
                resultType = elementType;
                break;
            }

            case CompilerIntrinsic.ArrayClear:
            {
                RequireIntrinsicArity(expression, 1);
                (TypeRef arrayType, _) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                resultType = TypeRef.Void;
                break;
            }

            case CompilerIntrinsic.ArrayIsEmpty:
                RequireIntrinsicArity(expression, 1);
                RequireArrayArgument(
                    expression,
                    argumentTypes,
                    0);
                resultType = TypeRef.Bool;
                break;

            case CompilerIntrinsic.ArrayContains:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef _, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Bool;
                break;
            }

            case CompilerIntrinsic.ArrayIndexOf:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef _, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Int;
                break;
            }

            default:
                throw new InvalidOperationException(
                    "未知的数组内建函数。");
        }

        expression.Intrinsic = intrinsic;
        return resultType;
    }

    private TypeRef BindResultIntrinsic(
        CallExpression expression,
        CompilerIntrinsic intrinsic,
        TypeRef? expectedType)
    {
        RequireIntrinsicArity(expression, 1);

        TypeRef? argumentExpectedType = null;

        if (intrinsic == CompilerIntrinsic.ResultErr)
        {
            if (expectedType is null || !expectedType.IsResult)
            {
                throw Error(
                    expression.Location,
                    "函数 'err' 需要目标 Result<T> 类型来推导类型实参。");
            }

            argumentExpectedType = TypeRef.Error;
        }

        TypeRef[] argumentTypes = BindCallArguments(
            expression,
            new[] { argumentExpectedType });
        TypeRef argumentType = argumentTypes[0];
        TypeRef resultType;

        switch (intrinsic)
        {
            case CompilerIntrinsic.ResultOk:
                if (!TypeRefInfo.IsValueType(argumentType))
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'ok' 的参数必须是值类型。");
                }

                resultType = TypeRef.ResultOf(argumentType);
                break;

            case CompilerIntrinsic.ResultErr:
                if (argumentType != TypeRef.Error)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'err' 的参数必须是 error，实际为 " +
                        TypeName(argumentType) + "。");
                }

                resultType = expectedType!;
                break;

            case CompilerIntrinsic.ResultIsOk:
            case CompilerIntrinsic.ResultIsErr:
                RequireResultArgument(
                    expression,
                    argumentType,
                    index: 0);
                resultType = TypeRef.Bool;
                break;

            case CompilerIntrinsic.ResultUnwrap:
                resultType =
                    RequireResultArgument(
                        expression,
                        argumentType,
                        index: 0)
                    .ResultTypeArgument!;
                break;

            case CompilerIntrinsic.ResultUnwrapError:
                RequireResultArgument(
                    expression,
                    argumentType,
                    index: 0);
                resultType = TypeRef.Error;
                break;

            case CompilerIntrinsic.ResultErrorMessage:
                if (argumentType != TypeRef.Error)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'errorMessage' 需要 error 参数，实际为 " +
                        TypeName(argumentType) + "。");
                }

                resultType = TypeRef.String;
                break;

            default:
                throw new InvalidOperationException(
                    "未知的 Result 内建函数。");
        }

        expression.Intrinsic = intrinsic;
        return resultType;
    }

    private TypeRef BindExceptionIntrinsic(
        CallExpression expression,
        CompilerIntrinsic intrinsic)
    {
        switch (intrinsic)
        {
            case CompilerIntrinsic.Panic:
                RequireIntrinsicArity(expression, 1);
                TypeRef[] argumentTypes = BindCallArguments(
                    expression,
                    new TypeRef?[] { TypeRef.String });

                if (argumentTypes[0] != TypeRef.String)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'panic' 的参数必须是 string，实际为 " +
                        TypeName(argumentTypes[0]) + "。");
                }

                expression.Intrinsic = intrinsic;
                return TypeRef.Void;

            case CompilerIntrinsic.Recover:
                RequireIntrinsicArity(expression, 0);
                expression.Intrinsic = intrinsic;
                return TypeRef.PanicValue;

            default:
                throw new InvalidOperationException(
                    "未知的异常内建函数。");
        }
    }

    private static TypeRef RequireResultArgument(
        CallExpression expression,
        TypeRef argumentType,
        int index)
    {
        if (!argumentType.IsResult)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是 Result<T>，实际为 " +
                TypeName(argumentType) + "。");
        }

        return argumentType;
    }

    private static void RequireIntrinsicArity(
        CallExpression expression,
        int expected)
    {
        if (expression.Arguments.Count != expected)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name + "' 需要 " +
                expected + " 个参数，但提供了 " +
                expression.Arguments.Count + " 个。");
        }
    }

    private static (TypeRef ArrayType, TypeRef ElementType)
        RequireArrayArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index)
    {
        TypeRef type = argumentTypes[index];

        if (!type.IsArray)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是数组，实际为 " +
                TypeName(type) + "。");
        }

        TypeRef elementType =
            TypeRefInfo.GetArrayElementType(type);

        if (elementType.IsArray)
        {
            throw Error(
                expression.Arguments[index].Location,
                "暂不支持嵌套数组。");
        }

        return (type, elementType);
    }

    private static void RequireMutableArrayArgument(
        CallExpression expression,
        TypeRef arrayType,
        int index)
    {
        if (!arrayType.IsFixedArray)
        {
            return;
        }

        throw Error(
            expression.Arguments[index].Location,
            "函数 '" + expression.Name +
            "' 不支持固定长度数组 " + TypeName(arrayType) +
            "：固定长度数组的长度不可改变。");
    }

    private static void RequireExactArrayElementArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index,
        TypeRef elementType)
    {
        if (argumentTypes[index] != elementType)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数类型为 " +
                TypeName(argumentTypes[index]) +
                "，但数组元素类型是 " +
                TypeName(elementType) +
                "（数组元素不做隐式转换）。");
        }
    }

    private static void RequireIntegerArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index)
    {
        if (!TypeRefInfo.IsInteger(argumentTypes[index]))
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是整数类型，实际为 " +
                TypeName(argumentTypes[index]) + "。");
        }
    }
}
