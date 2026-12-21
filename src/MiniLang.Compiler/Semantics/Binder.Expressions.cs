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
    private TypeRef BindExpression(
        Expression expression,
        TypeRef? expectedType = null)
    {
        TypeRef type = expression switch
        {
            IntLiteralExpression integer => BindIntLiteral(integer),
            RealLiteralExpression real => BindRealLiteral(real),
            CharLiteralExpression character => BindCharLiteral(character),
            BoolLiteralExpression => TypeRef.Bool,
            StringLiteralExpression => TypeRef.String,
            IdentifierExpression identifier =>
                BindIdentifier(identifier, expectedType),
            UnaryExpression unary => BindUnaryExpression(unary),
            BinaryExpression binary => BindBinaryExpression(binary),
            ConversionExpression conversion =>
                BindConversionExpression(conversion),
            TypeOfExpression typeOf =>
                BindTypeOfExpression(typeOf),
            FunctionLiteralExpression functionLiteral =>
                BindFunctionLiteral(functionLiteral),
            CallExpression call => BindCallExpression(
                call,
                expectedType),
            NoPanicExpression => TypeRef.PanicValue,
            ArrayLiteralExpression array =>
                BindArrayLiteral(array, expectedType),
            ArrayRepeatExpression repeat =>
                BindArrayRepeatExpression(repeat, expectedType),
            IndexExpression index =>
                BindIndexExpression(index),
            MemberAccessExpression access =>
                BindMemberAccessExpression(access),
            MemberCallExpression call =>
                BindMemberCallExpression(call),
            NewExpression creation =>
                BindNewExpression(creation),
            NullLiteralExpression nullLiteral =>
                BindNullLiteralExpression(nullLiteral, expectedType),
            ThisExpression thisExpression =>
                BindThisExpression(thisExpression),
            _ => throw new InvalidOperationException(
                "未知的表达式节点。")
        };

        expression.Type = type;
        return type;
    }

    private TypeRef BindTypeOfExpression(TypeOfExpression expression)
    {
        _typeQueryDepth++;

        try
        {
            BindExpression(expression.Operand);
        }
        finally
        {
            _typeQueryDepth--;
        }

        return TypeRef.Type;
    }

    private TypeRef ResolveType(TypeSyntax syntax)
    {
        ArgumentNullException.ThrowIfNull(syntax);

        if (syntax.Type is TypeRef resolved)
        {
            TypeRef normalized = ResolveUserTypeReferences(
                resolved,
                syntax.Location);

            if (normalized != resolved)
            {
                syntax.ReplaceResolvedType(normalized);
            }

            return normalized;
        }

        if (syntax.TypeExpression is null)
        {
            throw new InvalidOperationException(
                "类型语法既没有已解析类型，也没有类型表达式。");
        }

        _typeQueryDepth++;

        try
        {
            TypeRef type = BindExpression(syntax.TypeExpression);
            type = ResolveUserTypeReferences(type, syntax.Location);
            syntax.Resolve(type);
            return type;
        }
        finally
        {
            _typeQueryDepth--;
        }
    }

    private TypeRef BindArrayLiteral(
        ArrayLiteralExpression literal,
        TypeRef? expectedType)
    {
        if (literal.Elements.Count == 0)
        {
            if (expectedType is null)
            {
                throw Error(
                    literal.Location,
                    "无法推断空数组字面量的类型，请添加类型标注。");
            }

            if (!expectedType.IsArray)
            {
                throw Error(
                    literal.Location,
                    "空数组字面量需要数组目标类型，实际为 " +
                    TypeName(expectedType) + "。");
            }

            if (expectedType.FixedLength is int emptyFixedLength &&
                emptyFixedLength != 0)
            {
                throw Error(
                    literal.Location,
                    "空数组字面量的长度为 0，但目标类型 " +
                    TypeName(expectedType) + " 需要 " +
                    emptyFixedLength + " 个元素。");
            }

            if (TypeRefInfo
                .GetArrayElementType(expectedType)
                .IsArray)
            {
                throw Error(
                    literal.Location,
                    "暂不支持嵌套数组。");
            }

            return expectedType;
        }

        TypeRef? elementType = null;
        TypeRef? expectedElementType =
            expectedType is not null && expectedType.IsArray
                ? TypeRefInfo.GetArrayElementType(expectedType)
                : null;

        foreach (Expression element in literal.Elements)
        {
            TypeRef currentType = BindExpression(
                element,
                expectedElementType);
            RequireValue(
                currentType,
                element.Location,
                "数组字面量元素");

            if (currentType.IsArray)
            {
                throw Error(
                    element.Location,
                    "暂不支持嵌套数组。");
            }

            if (elementType is null)
            {
                elementType = currentType;
                continue;
            }

            if (currentType != elementType)
            {
                throw Error(
                    element.Location,
                    "数组字面量元素类型必须一致：期望 " +
                    TypeName(elementType) + "，实际为 " +
                    TypeName(currentType) +
                    "（数组元素不做隐式转换）。");
            }
        }

        if (expectedType is not null &&
            expectedType.FixedLength is int fixedLength)
        {
            if (literal.Elements.Count != fixedLength)
            {
                throw Error(
                    literal.Location,
                    "数组字面量长度为 " + literal.Elements.Count +
                    "，但目标固定长度数组 " + TypeName(expectedType) +
                    " 需要 " + fixedLength + " 个元素。");
            }

            if (elementType != expectedElementType)
            {
                throw Error(
                    literal.Location,
                    "数组字面量元素类型为 " +
                    TypeName(elementType!) +
                    "，但目标类型 " + TypeName(expectedType) +
                    " 的元素类型是 " +
                    TypeName(expectedElementType!) + "。");
            }

            return expectedType;
        }

        return TypeRef.DynamicArrayOf(elementType!);
    }

    private TypeRef BindArrayRepeatExpression(
        ArrayRepeatExpression expression,
        TypeRef? expectedType)
    {
        TypeRef? expectedElementType =
            expectedType is not null && expectedType.IsArray
                ? TypeRefInfo.GetArrayElementType(expectedType)
                : null;
        TypeRef valueType = BindExpression(
            expression.Value,
            expectedElementType);
        RequireValue(
            valueType,
            expression.Value.Location,
            "数组重复元素");

        if (valueType.IsArray)
        {
            throw Error(
                expression.Value.Location,
                "暂不支持嵌套数组。");
        }

        TypeRef countType = BindExpression(expression.Count);
        RequireValue(
            countType,
            expression.Count.Location,
            "数组重复数量");

        if (!TypeRefInfo.IsInteger(countType))
        {
            throw Error(
                expression.Count.Location,
                "数组重复数量必须是整数类型，实际为 " +
                TypeName(countType) + "。");
        }

        if (expectedType is not null &&
            expectedType.FixedLength is int fixedLength)
        {
            if (valueType != expectedElementType)
            {
                throw Error(
                    expression.Value.Location,
                    "数组重复元素类型为 " + TypeName(valueType) +
                    "，但目标类型 " + TypeName(expectedType) +
                    " 的元素类型是 " +
                    TypeName(expectedElementType!) + "。");
            }

            if (expression.Count is not IntLiteralExpression countLiteral)
            {
                throw Error(
                    expression.Count.Location,
                    "固定长度数组的重复数量必须是编译期整数常量。");
            }

            if (countLiteral.Value != fixedLength)
            {
                throw Error(
                    expression.Count.Location,
                    "重复数量 " + countLiteral.Value +
                    " 与固定长度 " + fixedLength + " 不一致。");
            }

            return expectedType;
        }

        return TypeRef.DynamicArrayOf(valueType);
    }

    private TypeRef BindIndexExpression(IndexExpression expression)
    {
        TypeRef arrayType = BindExpression(expression.Array);
        RequireValue(
            arrayType,
            expression.Array.Location,
            "数组下标访问目标");

        if (!arrayType.IsArray)
        {
            throw Error(
                expression.Array.Location,
                "下标访问的目标必须是数组，实际为 " +
                TypeName(arrayType) + "。");
        }

        TypeRef indexType = BindExpression(expression.Index);
        RequireValue(
            indexType,
            expression.Index.Location,
            "数组下标");

        if (!TypeRefInfo.IsInteger(indexType))
        {
            throw Error(
                expression.Index.Location,
                "数组下标必须是整数类型，实际为 " +
                TypeName(indexType) + "。");
        }

        return TypeRefInfo.GetArrayElementType(arrayType);
    }

    private static TypeRef BindIntLiteral(IntLiteralExpression literal)
    {
        try
        {
            literal.Value = BigInteger.Parse(
                literal.Text,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw Error(
                literal.Location,
                "无效的整数常量 '" + literal.Text + "'。");
        }

        TypeRef type = literal.FixedType ?? TypeRef.I32;

        if (type != TypeRef.Int)
        {
            if (!TypeRefInfo.TryGetFixedIntegerRange(
                    type,
                    out BigInteger min,
                    out BigInteger max))
            {
                throw Error(
                    literal.Location,
                    "整数常量不能使用类型 '" + TypeName(type) + "'。");
            }

            if (literal.Value < min || literal.Value > max)
            {
                throw Error(
                    literal.Location,
                    "整数常量 '" + literal.Text +
                    "' 超出 " + TypeName(type) + " 的范围。");
            }
        }

        return type;
    }

    private TypeRef BindRealLiteral(RealLiteralExpression literal)
    {
        TypeRef type = literal.FixedType ?? TypeRef.F64;

        if (type == TypeRef.F32 || type == TypeRef.F64)
        {
            ParseFixedFloatLiteral(literal, type);
            return type;
        }

        if (type != TypeRef.Real)
        {
            throw Error(
                literal.Location,
                "实数常量不能使用类型 '" + TypeName(type) + "'。");
        }

        try
        {
            literal.Value = BigReal.Parse(literal.Text, _realContext);
        }
        catch (FormatException)
        {
            throw Error(
                literal.Location,
                "无效的实数常量 '" + literal.Text + "'。");
        }
        catch (BigRealException exception)
        {
            throw Error(
                literal.Location,
                "实数常量超出支持范围：" + exception.Message);
        }

        return TypeRef.Real;
    }

    private static void ParseFixedFloatLiteral(
        RealLiteralExpression literal,
        TypeRef type)
    {
        if (type == TypeRef.F32)
        {
            if (!float.TryParse(
                    literal.Text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) ||
                float.IsInfinity(value))
            {
                throw Error(
                    literal.Location,
                    "f32 常量 '" + literal.Text + "' 无效或超出范围。");
            }

            literal.FloatingValue = value;
            return;
        }

        if (!double.TryParse(
                literal.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double doubleValue) ||
            double.IsInfinity(doubleValue))
        {
            throw Error(
                literal.Location,
                "f64 常量 '" + literal.Text + "' 无效或超出范围。");
        }

        literal.FloatingValue = doubleValue;
    }

    private static TypeRef BindCharLiteral(CharLiteralExpression literal)
    {
        if (!TypeRefInfo.IsValidUnicodeScalar(literal.Value))
        {
            throw Error(
                literal.Location,
                "字符字面量不是合法的 Unicode 标量值。");
        }

        return TypeRef.Char;
    }

    private TypeRef BindConversionExpression(
        ConversionExpression expression)
    {
        TypeRef operandType = BindExpression(expression.Operand);
        RequireValue(
            operandType,
            expression.Operand.Location,
            "类型转换操作数");

        if (!TypeRefInfo.CanExplicitConvert(
                operandType,
                expression.TargetType))
        {
            throw Error(
                expression.Location,
                "不能把 " + TypeName(operandType) +
                " 转换为 " + TypeName(expression.TargetType) + "。");
        }

        return expression.TargetType;
    }

    private TypeRef BindUnaryExpression(UnaryExpression expression)
    {
        TypeRef operandType = BindExpression(expression.Operand);
        RequireValue(
            operandType,
            expression.Operand.Location,
            "一元运算操作数");

        switch (expression.Operator)
        {
            case UnaryOperator.Negate:
                if (!TypeRefInfo.IsNumeric(operandType) ||
                    TypeRefInfo.IsUnsignedInteger(operandType))
                {
                    throw Error(
                        expression.Location,
                        "一元负号需要带符号的数值操作数，实际为 " +
                        TypeName(operandType) + "。");
                }

                return operandType;

            case UnaryOperator.LogicalNot:
                if (operandType != TypeRef.Bool)
                {
                    throw Error(
                        expression.Location,
                        "! 运算符需要 bool 操作数，实际为 " +
                        TypeName(operandType) + "。");
                }

                return TypeRef.Bool;

            default:
                throw new InvalidOperationException(
                    "未知的一元运算符。");
        }
    }

    private TypeRef BindBinaryExpression(BinaryExpression expression)
    {
        if ((expression.Operator == BinaryOperator.Equal ||
             expression.Operator == BinaryOperator.NotEqual) &&
            (expression.Left is NullLiteralExpression ||
             expression.Right is NullLiteralExpression))
        {
            bool leftIsNull = expression.Left is NullLiteralExpression;
            bool rightIsNull = expression.Right is NullLiteralExpression;

            if (leftIsNull && rightIsNull)
            {
                throw Error(
                    expression.OperatorLocation,
                    "null 比较两侧不能都是 null；请为 null 提供 class 类型。");
            }

            Expression valueExpression =
                leftIsNull ? expression.Right : expression.Left;
            TypeRef valueType = BindExpression(valueExpression);
            RequireValue(
                valueType,
                valueExpression.Location,
                "null 比较的非 null 操作数");

            if (!valueType.IsUserClass)
            {
                throw Error(
                    expression.OperatorLocation,
                    "null 只能与 class 引用比较，实际为 " +
                    TypeName(valueType) + "。");
            }

            BindExpression(
                leftIsNull ? expression.Left : expression.Right,
                valueType);
            return TypeRef.Bool;
        }

        TypeRef leftType = BindExpression(expression.Left);
        RequireValue(
            leftType,
            expression.Left.Location,
            "二元运算左操作数");

        TypeRef rightType = BindExpression(expression.Right);
        RequireValue(
            rightType,
            expression.Right.Location,
            "二元运算右操作数");

        switch (expression.Operator)
        {
            case BinaryOperator.Add:
            case BinaryOperator.Subtract:
            case BinaryOperator.Multiply:
            case BinaryOperator.Divide:
                if (!TypeRefInfo.IsNumeric(leftType) ||
                    !TypeRefInfo.IsNumeric(rightType) ||
                    !(leftType == rightType ||
                      IsIntRealPair(leftType, rightType)))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "算术运算符需要两个相同类型的数值操作数，或 int 与 real，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return leftType == TypeRef.Real ||
                       rightType == TypeRef.Real
                    ? TypeRef.Real
                    : leftType;

            case BinaryOperator.Modulo:
                if (!TypeRefInfo.IsInteger(leftType) ||
                    leftType != rightType)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "% 运算符需要两个相同类型的整数操作数，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return leftType;

            case BinaryOperator.Power:
                if (!TypeRefInfo.IsNumeric(leftType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "** 的底数必须是数值类型，实际为 " +
                        TypeName(leftType) + "。");
                }

                if (!TypeRefInfo.IsInteger(rightType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "** 的指数必须是整数类型，实际为 " +
                        TypeName(rightType) + "。");
                }

                return leftType;

            case BinaryOperator.Equal:
            case BinaryOperator.NotEqual:
                if (leftType.IsArray || rightType.IsArray)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "暂不支持数组的相等比较，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                if (leftType == rightType ||
                    IsIntRealPair(leftType, rightType))
                {
                    return TypeRef.Bool;
                }

                throw Error(
                    expression.OperatorLocation,
                    "相等比较两侧必须类型相同，或一侧为 int 另一侧为 real，实际为 " +
                    TypeName(leftType) + " 和 " +
                    TypeName(rightType) + "。");

            case BinaryOperator.Less:
            case BinaryOperator.LessOrEqual:
            case BinaryOperator.Greater:
            case BinaryOperator.GreaterOrEqual:
                if (!(leftType == rightType &&
                      (TypeRefInfo.IsNumeric(leftType) ||
                       leftType == TypeRef.Char)) &&
                    !IsIntRealPair(leftType, rightType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "大小比较需要两个相同类型的数值/char 操作数，或 int 与 real，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return TypeRef.Bool;

            case BinaryOperator.LogicalAnd:
            case BinaryOperator.LogicalOr:
                if (leftType != TypeRef.Bool ||
                    rightType != TypeRef.Bool)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "逻辑运算符需要 bool 操作数，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return TypeRef.Bool;

            default:
                throw new InvalidOperationException(
                    "未知的二元运算符。");
        }
    }
}
