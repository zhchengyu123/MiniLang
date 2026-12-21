using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Vm;

public sealed partial class VirtualMachine
{
    private void ExecuteNumericBinary(
        CallFrame frame,
        OpCode code)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !TypeRefInfo.IsNumeric(left.Type))
        {
            throw RuntimeError(
                "算术运算需要两个相同类型的数值操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        if (TypeRefInfo.IsInteger(left.Type))
        {
            BigInteger leftValue = left.AsInteger();
            BigInteger rightValue = right.AsInteger();
            BigInteger result;

            switch (code)
            {
                case OpCode.Add:
                    result = leftValue + rightValue;
                    break;

                case OpCode.Sub:
                    result = leftValue - rightValue;
                    break;

                case OpCode.Mul:
                    result = leftValue * rightValue;
                    break;

                case OpCode.Div:
                    if (rightValue.IsZero)
                    {
                        throw RuntimeError(
                            "整数除法的除数为零。");
                    }

                    result = leftValue / rightValue;
                    break;

                default:
                    throw new InvalidOperationException(
                        "非法的算术操作码。");
            }

            Push(CreateIntegerValue(left.Type, result));
            return;
        }

        if (left.Type == TypeRef.Real)
        {
            BigReal leftReal = left.AsReal();
            BigReal rightReal = right.AsReal();

            try
            {
                BigReal result = code switch
                {
                    OpCode.Add => BigReal.Add(
                        leftReal, rightReal, _context),
                    OpCode.Sub => BigReal.Subtract(
                        leftReal, rightReal, _context),
                    OpCode.Mul => BigReal.Multiply(
                        leftReal, rightReal, _context),
                    OpCode.Div => BigReal.Divide(
                        leftReal, rightReal, _context),
                    _ => throw new InvalidOperationException(
                        "非法的算术操作码。")
                };

                Push(Value.FromReal(result));
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }

            return;
        }

        if (left.Type == TypeRef.F32)
        {
            float leftValue = (float)left.AsFloating();
            float rightValue = (float)right.AsFloating();
            float result = code switch
            {
                OpCode.Add => leftValue + rightValue,
                OpCode.Sub => leftValue - rightValue,
                OpCode.Mul => leftValue * rightValue,
                OpCode.Div => leftValue / rightValue,
                _ => throw new InvalidOperationException(
                    "非法的算术操作码。")
            };

            Push(Value.FromF32(result));
            return;
        }

        if (left.Type == TypeRef.F64)
        {
            double leftValue = left.AsFloating();
            double rightValue = right.AsFloating();
            double result = code switch
            {
                OpCode.Add => leftValue + rightValue,
                OpCode.Sub => leftValue - rightValue,
                OpCode.Mul => leftValue * rightValue,
                OpCode.Div => leftValue / rightValue,
                _ => throw new InvalidOperationException(
                    "非法的算术操作码。")
            };

            Push(Value.FromF64(result));
            return;
        }

        throw RuntimeError(
            "算术运算不支持类型 " + TypeName(left.Type) + "。");
    }

    private void ExecuteModulo(CallFrame frame)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !TypeRefInfo.IsInteger(left.Type))
        {
            throw RuntimeError(
                "% 运算需要两个相同类型的整数操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        BigInteger divisor = right.AsInteger();

        if (divisor.IsZero)
        {
            throw RuntimeError("整数取模的除数为零。");
        }

        Push(CreateIntegerValue(
            left.Type,
            left.AsInteger() % divisor));
    }

    private void ExecuteNegate(CallFrame frame)
    {
        Value value = Pop(frame);

        if (TypeRefInfo.IsSignedInteger(value.Type))
        {
            Push(CreateIntegerValue(
                value.Type,
                -value.AsInteger()));
            return;
        }

        if (value.Type == TypeRef.Real)
        {
            Push(Value.FromReal(value.AsReal().Negate()));
            return;
        }

        if (value.Type == TypeRef.F32)
        {
            Push(Value.FromF32(
                -(float)value.AsFloating()));
            return;
        }

        if (value.Type == TypeRef.F64)
        {
            Push(Value.FromF64(-value.AsFloating()));
            return;
        }

        throw RuntimeError(
            "一元负号需要带符号的数值操作数，实际为 " +
            TypeName(value.Type) + "。");
    }

    private void ExecutePower(CallFrame frame)
    {
        (Value baseValue, Value exponentValue) =
            PopBinaryOperands(frame);

        if (!TypeRefInfo.IsInteger(exponentValue.Type))
        {
            throw RuntimeError(
                "** 的指数必须是整数类型，实际为 " +
                TypeName(exponentValue.Type) + "。");
        }

        BigInteger exponent = exponentValue.AsInteger();

        if (TypeRefInfo.IsInteger(baseValue.Type))
        {
            Push(CreateIntegerValue(
                baseValue.Type,
                IntegerPower(
                    baseValue.AsInteger(),
                    exponent)));
            return;
        }

        if (baseValue.Type == TypeRef.Real)
        {
            try
            {
                BigReal result = BigReal.Pow(
                    baseValue.AsReal(),
                    exponent,
                    _context);

                Push(Value.FromReal(result));
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }

            return;
        }

        if (baseValue.Type == TypeRef.F32 ||
            baseValue.Type == TypeRef.F64)
        {
            if (BigInteger.Abs(exponent) > MaxFloatPowerExponent)
            {
                throw RuntimeError(
                    "浮点数幂的指数超出实现资源限制。");
            }

            double exponentDouble = (double)exponent;

            if (baseValue.Type == TypeRef.F32)
            {
                Push(Value.FromF32(
                    MathF.Pow(
                        (float)baseValue.AsFloating(),
                        (float)exponentDouble)));
            }
            else
            {
                Push(Value.FromF64(
                    Math.Pow(
                        baseValue.AsFloating(),
                        exponentDouble)));
            }

            return;
        }

        throw RuntimeError(
            "** 的底数必须是数值类型，实际为 " +
            TypeName(baseValue.Type) + "。");
    }

    private BigInteger IntegerPower(
        BigInteger baseValue,
        BigInteger exponent)
    {
        if (exponent.Sign < 0)
        {
            throw RuntimeError("整数幂的指数不能为负。");
        }

        if (exponent.IsZero)
        {
            return BigInteger.One;
        }

        if (baseValue.IsZero)
        {
            return BigInteger.Zero;
        }

        if (baseValue.IsOne)
        {
            return BigInteger.One;
        }

        if (baseValue == BigInteger.MinusOne)
        {
            return IsEven(exponent)
                ? BigInteger.One
                : BigInteger.MinusOne;
        }

        if (exponent > MaxIntegerPowerExponent)
        {
            throw RuntimeError(
                "整数幂的指数超出实现资源限制。");
        }

        return BigInteger.Pow(baseValue, (int)exponent);
    }

    private void ExecuteEquality(
        CallFrame frame,
        bool negate)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type)
        {
            throw RuntimeError(
                "相等比较需要两个相同类型的值，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        bool equal = ValuesEqual(left, right);

        Push(Value.FromBool(negate ? !equal : equal));
    }

    private bool ValuesEqual(Value left, Value right)
    {
        if (TypeRefInfo.IsInteger(left.Type))
        {
            return left.AsInteger() == right.AsInteger();
        }

        return left.Type.Kind switch
        {
            TypeKind.Real => BigReal.NumericEquals(
                left.AsReal(), right.AsReal()),
            TypeKind.F32 or TypeKind.F64 =>
                left.AsFloating() == right.AsFloating(),
            TypeKind.Char => left.AsChar() == right.AsChar(),
            TypeKind.Bool => left.AsBool() == right.AsBool(),
            TypeKind.String => string.Equals(
                left.AsString(),
                right.AsString(),
                StringComparison.Ordinal),
            TypeKind.Type => left.AsType() == right.AsType(),
            TypeKind.Function => left.AsFunction().Equals(
                right.AsFunction()),
            TypeKind.Error => string.Equals(
                left.AsError(),
                right.AsError(),
                StringComparison.Ordinal),
            TypeKind.Result => left.AsResult().Equals(
                right.AsResult()),
            TypeKind.PanicValue => left.AsPanicValue().Equals(
                right.AsPanicValue()),
            TypeKind.Struct or TypeKind.Class => left.Equals(right),
            _ => throw RuntimeError(
                "相等比较不支持类型 " + TypeName(left.Type) + "。")
        };
    }

    private void ExecuteRelational(
        CallFrame frame,
        OpCode code)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !(TypeRefInfo.IsNumeric(left.Type) ||
              left.Type == TypeRef.Char))
        {
            throw RuntimeError(
                "大小比较需要两个相同类型的数值或 char 操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        bool result;

        if (TypeRefInfo.IsInteger(left.Type))
        {
            int comparison = BigInteger.Compare(
                left.AsInteger(),
                right.AsInteger());

            result = FromComparison(comparison, code);
        }
        else if (left.Type == TypeRef.Char)
        {
            int comparison = left.AsChar().CompareTo(right.AsChar());
            result = FromComparison(comparison, code);
        }
        else if (left.Type == TypeRef.Real)
        {
            int? comparison = BigReal.CompareNumeric(
                left.AsReal(),
                right.AsReal());

            result = comparison.HasValue &&
                FromComparison(comparison.Value, code);
        }
        else
        {
            result = CompareFloating(
                left.AsFloating(),
                right.AsFloating(),
                code);
        }

        Push(Value.FromBool(result));
    }

    private static bool CompareFloating(
        double left,
        double right,
        OpCode code)
    {
        return code switch
        {
            OpCode.Lt => left < right,
            OpCode.Le => left <= right,
            OpCode.Gt => left > right,
            OpCode.Ge => left >= right,
            _ => throw new InvalidOperationException(
                "非法的比较操作码。")
        };
    }

    private static bool FromComparison(
        int comparison,
        OpCode code)
    {
        return code switch
        {
            OpCode.Lt => comparison < 0,
            OpCode.Le => comparison <= 0,
            OpCode.Gt => comparison > 0,
            OpCode.Ge => comparison >= 0,
            _ => throw new InvalidOperationException(
                "非法的比较操作码。")
        };
    }

    private void ExecuteNot(CallFrame frame)
    {
        Value value = Pop(frame);

        if (value.Type != TypeRef.Bool)
        {
            throw RuntimeError(
                "! 运算符需要 bool 操作数，实际为 " +
                TypeName(value.Type) + "。");
        }

        Push(Value.FromBool(!value.AsBool()));
    }

    private void ExecuteIntToReal(CallFrame frame)
    {
        Value value = Pop(frame);

        if (value.Type != TypeRef.Int)
        {
            throw RuntimeError(
                "i2r 需要 int 操作数，实际为 " +
                TypeName(value.Type) + "。");
        }

        try
        {
            Push(Value.FromReal(BigReal.FromInteger(
                value.AsInt(),
                _context)));
        }
        catch (BigRealException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private void ExecuteConvert(
        CallFrame frame,
        int targetCode)
    {
        Value value = Pop(frame);
        TypeRef source = value.Type;

        if (!TypeRefInfo.TryGetScalarType(
                targetCode,
                out TypeRef target))
        {
            throw RuntimeError(
                "无效的转换目标类型编码 " + targetCode + "。");
        }

        if (!TypeRefInfo.IsCastTarget(target))
        {
            throw RuntimeError(
                "无效的转换目标类型编码 " + targetCode + "。");
        }

        if (!TypeRefInfo.CanExplicitConvert(source, target))
        {
            throw RuntimeError(
                "不能把 " + TypeName(source) + " 值转换为 " +
                TypeName(target) + "。");
        }

        if (source == target)
        {
            Push(value);
            return;
        }

        if (TypeRefInfo.IsInteger(target))
        {
            BigInteger integer = ToBigIntegerForCast(value);
            Push(CreateIntegerValue(target, integer));
            return;
        }

        if (target == TypeRef.Char)
        {
            BigInteger integer = ToBigIntegerForCast(value);

            if (integer < 0 ||
                integer > TypeRefInfo.MaxUnicodeCodePoint ||
                !TypeRefInfo.IsValidUnicodeScalar((int)integer))
            {
                throw RuntimeError(
                    "转换结果不是合法的 Unicode 标量值。");
            }

            Push(Value.FromChar((int)integer));
            return;
        }

        switch (target.Kind)
        {
            case TypeKind.Real:
                Push(Value.FromReal(ToBigRealForCast(value)));
                return;

            case TypeKind.F32:
                Push(Value.FromF32(
                    (float)ToDoubleForCast(value)));
                return;

            case TypeKind.F64:
                Push(Value.FromF64(ToDoubleForCast(value)));
                return;

            case TypeKind.Error:
                if (!value.IsString)
                {
                    throw RuntimeError(
                        "只能把 string 转换为 error。");
                }

                Push(Value.FromError(value.AsString()));
                return;

            default:
                throw RuntimeError(
                    "不支持的转换目标类型 " +
                    TypeName(target) + "。");
        }
    }

    private BigInteger ToBigIntegerForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            return value.AsInteger();
        }

        if (value.Type == TypeRef.Char)
        {
            return new BigInteger(value.AsChar());
        }

        if (value.Type == TypeRef.Real)
        {
            BigReal real = value.AsReal();

            if (!real.IsFinite)
            {
                throw RuntimeError(
                    "不能把非有限实数转换为整数。");
            }

            try
            {
                return real.ToBigInteger();
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            double floating = value.AsFloating();

            if (!double.IsFinite(floating))
            {
                throw RuntimeError(
                    "不能把非有限浮点数转换为整数。");
            }

            return new BigInteger(Math.Truncate(floating));
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为整数。");
    }

    private BigReal ToBigRealForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            try
            {
                return BigReal.FromInteger(
                    value.AsInteger(),
                    _context);
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            return DoubleToBigReal(value.AsFloating());
        }

        if (value.Type == TypeRef.Real)
        {
            return value.AsReal();
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为 real。");
    }

    private double ToDoubleForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            BigInteger integer = value.AsInteger();

            try
            {
                return (double)integer;
            }
            catch (OverflowException)
            {
                return integer.Sign < 0
                    ? double.NegativeInfinity
                    : double.PositiveInfinity;
            }
        }

        if (value.Type == TypeRef.Real)
        {
            return BigRealToDouble(value.AsReal());
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            return value.AsFloating();
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为浮点数。");
    }

    private double BigRealToDouble(BigReal value)
    {
        if (value.IsNaN)
        {
            return double.NaN;
        }

        if (value.Kind == BigRealKind.PositiveInfinity)
        {
            return double.PositiveInfinity;
        }

        if (value.Kind == BigRealKind.NegativeInfinity)
        {
            return double.NegativeInfinity;
        }

        if (double.TryParse(
                value.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double result))
        {
            return result;
        }

        throw RuntimeError("实数无法转换为浮点数。");
    }

    private BigReal DoubleToBigReal(double value)
    {
        if (double.IsNaN(value))
        {
            return BigReal.NaN;
        }

        if (double.IsPositiveInfinity(value))
        {
            return BigReal.PositiveInfinity;
        }

        if (double.IsNegativeInfinity(value))
        {
            return BigReal.NegativeInfinity;
        }

        try
        {
            return BigReal.Parse(
                value.ToString("R", CultureInfo.InvariantCulture),
                _context);
        }
        catch (FormatException exception)
        {
            throw RuntimeError(
                "浮点数转换为 real 失败：" + exception.Message);
        }
        catch (BigRealException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private static bool IsEven(BigInteger value)
    {
        return (value & BigInteger.One).IsZero;
    }
}
