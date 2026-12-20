using System.Globalization;
using System.Numerics;

namespace MiniLang.Numerics;

/// <summary>
/// 任意精度十进制浮点数。
///
/// 有限值的规范表示：
///   (-1)^符号 × Coefficient × 10^Exponent
///
/// 其中：
/// - Coefficient 是有符号 BigInteger；
/// - Exponent 是有符号 64 位十进制指数；
/// - 非零 Coefficient 不包含十进制尾零；
/// - 零只有一种表示：Coefficient = 0、Exponent = 0；
/// - 不区分正零和负零；
/// - NaN、+Infinity、-Infinity 使用单独的 Kind 表示。
///
/// 所有需要舍入的运算都接收一个 RealContext，结果按该上下文的
/// 有效数字位数执行 round-half-even 舍入。
/// </summary>
public sealed class BigReal : IEquatable<BigReal>, IComparable<BigReal>
{
    /// <summary>
    /// 指数差超过该值时，加法/减法视为超出实现资源限制。
    /// 这是防止构造超大 BigInteger 的保护，不是语言中的类型位宽。
    /// </summary>
    private static readonly BigInteger MaxShiftDigits = new(1_000_000);

    /// <summary>real ** int 中整数指数的绝对值的实现上限。</summary>
    private static readonly BigInteger MaxPowerExponent = new(1_000_000);

    private const int PowerGuardDigits = 6;

    private readonly BigInteger _coefficient;
    private readonly long _exponent;
    private readonly BigRealKind _kind;

    private BigReal(BigInteger coefficient, long exponent, BigRealKind kind)
    {
        _kind = kind;

        if (kind != BigRealKind.Finite || coefficient.IsZero)
        {
            _coefficient = BigInteger.Zero;
            _exponent = 0;
            return;
        }

        // 去掉十进制尾零，使有限值只有唯一规范表示。
        while ((coefficient % 10).IsZero)
        {
            coefficient /= 10;
            exponent = CheckedExponentAdd(exponent, 1);
        }

        _coefficient = coefficient;
        _exponent = exponent;
    }

    /// <summary>零。</summary>
    public static BigReal Zero { get; } =
        new(BigInteger.Zero, 0, BigRealKind.Finite);

    /// <summary>一。</summary>
    public static BigReal One { get; } =
        new(BigInteger.One, 0, BigRealKind.Finite);

    /// <summary>NaN。</summary>
    public static BigReal NaN { get; } =
        new(BigInteger.Zero, 0, BigRealKind.NaN);

    /// <summary>正无穷。</summary>
    public static BigReal PositiveInfinity { get; } =
        new(BigInteger.Zero, 0, BigRealKind.PositiveInfinity);

    /// <summary>负无穷。</summary>
    public static BigReal NegativeInfinity { get; } =
        new(BigInteger.Zero, 0, BigRealKind.NegativeInfinity);

    /// <summary>值的种类。</summary>
    public BigRealKind Kind => _kind;

    /// <summary>有限值的带符号系数；特殊值的系数为 0。</summary>
    public BigInteger Coefficient => _coefficient;

    /// <summary>有限值的十进制指数；特殊值的指数为 0。</summary>
    public long Exponent => _exponent;

    /// <summary>是否为 NaN。</summary>
    public bool IsNaN => _kind == BigRealKind.NaN;

    /// <summary>是否为无穷大。</summary>
    public bool IsInfinity =>
        _kind is BigRealKind.PositiveInfinity or BigRealKind.NegativeInfinity;

    /// <summary>是否为有限值。</summary>
    public bool IsFinite => _kind == BigRealKind.Finite;

    /// <summary>是否为零。</summary>
    public bool IsZero =>
        _kind == BigRealKind.Finite && _coefficient.IsZero;

    /// <summary>
    /// 用原始系数和指数创建有限值，不做精度舍入。
    ///
    /// 该工厂主要用于模块反序列化、汇编常量和数值库内部构造；
    /// 语言中的实数字面量与运算结果应使用 Parse 或带 RealContext 的运算方法。
    /// </summary>
    public static BigReal FromFinite(BigInteger coefficient, long exponent)
    {
        return new BigReal(coefficient, exponent, BigRealKind.Finite);
    }

    /// <summary>
    /// 把一个值舍入到上下文精度。
    /// </summary>
    public static BigReal Round(BigReal value, RealContext context)
    {
        ArgumentNullException.ThrowIfNull(value);
        EnsureContext(context);

        if (!value.IsFinite)
        {
            return value;
        }

        return RoundFinite(value._coefficient, value._exponent, context.Precision);
    }

    /// <summary>
    /// 把任意精度整数转换为 real，并按上下文精度舍入。
    /// </summary>
    public static BigReal FromInteger(BigInteger value, RealContext context)
    {
        EnsureContext(context);
        return RoundFinite(value, 0, context.Precision);
    }

    /// <summary>
    /// 解析十进制实数字面量并舍入到上下文精度。
    ///
    /// 支持：
    /// - 整数、小数、科学计数法；
    /// - 可选的 + / - 符号；
    /// - NaN、Infinity、+Infinity、-Infinity；
    /// - 格式：digits[.digits][e[+-]digits]。
    /// </summary>
    public static BigReal Parse(string text, RealContext context)
    {
        ArgumentNullException.ThrowIfNull(text);
        EnsureContext(context);

        if (text.Length == 0)
        {
            throw new FormatException("实数文本为空。");
        }

        if (text == "NaN")
        {
            return NaN;
        }

        int position = 0;
        int sign = 1;

        if (text[position] == '+' || text[position] == '-')
        {
            if (text[position] == '-')
            {
                sign = -1;
            }

            position++;

            if (position == text.Length)
            {
                throw new FormatException("实数文本只有符号。");
            }
        }

        if (string.CompareOrdinal(text, position, "Infinity", 0, "Infinity".Length) == 0 &&
            text.Length - position == "Infinity".Length)
        {
            return sign < 0 ? NegativeInfinity : PositiveInfinity;
        }

        int integerStart = position;
        while (position < text.Length && IsDigit(text[position]))
        {
            position++;
        }

        int integerDigits = position - integerStart;
        int fractionStart = -1;
        int fractionDigits = 0;

        if (position < text.Length && text[position] == '.')
        {
            position++;
            fractionStart = position;

            while (position < text.Length && IsDigit(text[position]))
            {
                position++;
            }

            fractionDigits = position - fractionStart;
        }

        if (integerDigits + fractionDigits == 0)
        {
            throw new FormatException("实数文本没有数字。");
        }

        BigInteger explicitExponent = BigInteger.Zero;

        if (position < text.Length &&
            (text[position] == 'e' || text[position] == 'E'))
        {
            position++;

            int exponentSign = 1;
            if (position < text.Length &&
                (text[position] == '+' || text[position] == '-'))
            {
                if (text[position] == '-')
                {
                    exponentSign = -1;
                }

                position++;
            }

            int exponentStart = position;
            while (position < text.Length && IsDigit(text[position]))
            {
                position++;
            }

            if (position == exponentStart)
            {
                throw new FormatException("指数部分没有数字。");
            }

            string exponentText = text.Substring(
                exponentStart,
                position - exponentStart);

            explicitExponent = BigInteger.Parse(
                exponentText,
                NumberStyles.None,
                CultureInfo.InvariantCulture) * exponentSign;
        }

        if (position != text.Length)
        {
            throw new FormatException("实数文本包含非法字符。");
        }

        string digits = text.Substring(integerStart, integerDigits);
        if (fractionDigits > 0)
        {
            digits += text.Substring(fractionStart, fractionDigits);
        }

        BigInteger coefficient = BigInteger.Parse(
            digits,
            NumberStyles.None,
            CultureInfo.InvariantCulture);

        if (sign < 0)
        {
            coefficient = -coefficient;
        }

        BigInteger totalExponent = explicitExponent - fractionDigits;
        if (totalExponent < long.MinValue || totalExponent > long.MaxValue)
        {
            throw new BigRealException("实数指数超出支持的 64 位范围。");
        }

        var value = new BigReal(
            coefficient,
            (long)totalExponent,
            BigRealKind.Finite);

        return Round(value, context);
    }

    /// <summary>
    /// 尝试解析实数文本；格式错误或指数越界时返回 false。
    /// </summary>
    public static bool TryParse(
        string? text,
        RealContext context,
        out BigReal result)
    {
        result = Zero;

        if (text is null)
        {
            return false;
        }

        try
        {
            result = Parse(text, context);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (BigRealException)
        {
            return false;
        }
    }

    /// <summary>
    /// 两个实数的值相等判断，符合语言 == 语义：
    /// NaN 与任何值（包括自身）都不相等。
    /// </summary>
    public static bool NumericEquals(BigReal left, BigReal right)
    {
        return CompareNumeric(left, right) == 0;
    }

    /// <summary>
    /// 数值比较；只要有一个操作数是 NaN，返回 null。
    /// 否则返回 -1、0 或 1。
    /// </summary>
    public static int? CompareNumeric(BigReal left, BigReal right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (left.IsNaN || right.IsNaN)
        {
            return null;
        }

        return CompareOrdered(left, right);
    }

    /// <summary>
    /// 加法。结果按上下文精度舍入。
    /// </summary>
    public static BigReal Add(
        BigReal left,
        BigReal right,
        RealContext context)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        EnsureContext(context);

        if (left.IsNaN || right.IsNaN)
        {
            return NaN;
        }

        if (left.IsInfinity || right.IsInfinity)
        {
            if (left.IsInfinity && right.IsInfinity)
            {
                return left._kind == right._kind ? left : NaN;
            }

            return left.IsInfinity ? left : right;
        }

        if (left.IsZero)
        {
            return Round(right, context);
        }

        if (right.IsZero)
        {
            return Round(left, context);
        }

        long targetExponent;
        BigInteger sum;

        if (left._exponent == right._exponent)
        {
            targetExponent = left._exponent;
            sum = left._coefficient + right._coefficient;
        }
        else if (left._exponent > right._exponent)
        {
            BigInteger difference =
                (BigInteger)left._exponent - right._exponent;

            if (difference > MaxShiftDigits)
            {
                throw new BigRealException(
                    "实数加法需要对齐的指数差超出实现资源限制。");
            }

            targetExponent = right._exponent;
            sum = left._coefficient * Pow10((int)difference)
                + right._coefficient;
        }
        else
        {
            BigInteger difference =
                (BigInteger)right._exponent - left._exponent;

            if (difference > MaxShiftDigits)
            {
                throw new BigRealException(
                    "实数加法需要对齐的指数差超出实现资源限制。");
            }

            targetExponent = left._exponent;
            sum = left._coefficient
                + right._coefficient * Pow10((int)difference);
        }

        if (sum.IsZero)
        {
            return Zero;
        }

        return RoundFinite(sum, targetExponent, context.Precision);
    }

    /// <summary>减法。结果按上下文精度舍入。</summary>
    public static BigReal Subtract(
        BigReal left,
        BigReal right,
        RealContext context)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return Add(left, right.Negate(), context);
    }

    /// <summary>乘法。结果按上下文精度舍入。</summary>
    public static BigReal Multiply(
        BigReal left,
        BigReal right,
        RealContext context)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        EnsureContext(context);

        if (left.IsNaN || right.IsNaN)
        {
            return NaN;
        }

        if (left.IsInfinity || right.IsInfinity)
        {
            if (left.IsZero || right.IsZero)
            {
                return NaN;
            }

            return SignOf(left) * SignOf(right) > 0
                ? PositiveInfinity
                : NegativeInfinity;
        }

        if (left.IsZero || right.IsZero)
        {
            return Zero;
        }

        long exponent = CheckedExponentAdd(
            left._exponent,
            right._exponent);

        BigInteger coefficient =
            left._coefficient * right._coefficient;

        return RoundFinite(coefficient, exponent, context.Precision);
    }

    /// <summary>除法。结果按上下文精度舍入。</summary>
    public static BigReal Divide(
        BigReal left,
        BigReal right,
        RealContext context)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        EnsureContext(context);

        if (left.IsNaN || right.IsNaN)
        {
            return NaN;
        }

        if (right.IsZero)
        {
            if (left.IsZero)
            {
                return NaN;
            }

            return SignOf(left) < 0
                ? NegativeInfinity
                : PositiveInfinity;
        }

        if (left.IsInfinity)
        {
            if (right.IsInfinity)
            {
                return NaN;
            }

            return SignOf(left) * SignOf(right) > 0
                ? PositiveInfinity
                : NegativeInfinity;
        }

        if (right.IsInfinity)
        {
            return Zero;
        }

        if (left.IsZero)
        {
            return Zero;
        }

        int resultSign =
            left._coefficient.Sign * right._coefficient.Sign;

        BigInteger numerator = BigInteger.Abs(left._coefficient);
        BigInteger denominator = BigInteger.Abs(right._coefficient);
        BigInteger exponentDifference =
            (BigInteger)left._exponent - right._exponent;

        return DivideFinite(
            numerator,
            denominator,
            exponentDifference,
            resultSign,
            context.Precision);
    }

    /// <summary>
    /// 计算 value 的 exponent 次幂。
    ///
    /// exponent 是任意精度整数；负指数表示先求正整数次幂再取倒数。
    /// 对 NaN、无穷大、零和 ±1 做特殊处理；普通有限底数的指数绝对值
    /// 受实现资源上限约束。结果按上下文精度舍入。
    /// </summary>
    public static BigReal Pow(
        BigReal value,
        BigInteger exponent,
        RealContext context)
    {
        ArgumentNullException.ThrowIfNull(value);
        EnsureContext(context);

        if (exponent.IsZero)
        {
            return One;
        }

        if (value.IsNaN)
        {
            return NaN;
        }

        if (value.IsInfinity)
        {
            if (exponent.Sign < 0)
            {
                return Zero;
            }

            bool negative =
                value._kind == BigRealKind.NegativeInfinity &&
                IsOdd(exponent);

            return negative ? NegativeInfinity : PositiveInfinity;
        }

        if (value.IsZero)
        {
            return exponent.Sign > 0 ? Zero : PositiveInfinity;
        }

        BigInteger magnitude =
            BigInteger.Abs(value._coefficient);

        // 绝对值为 1 时，任意整数指数都不需要幂运算循环。
        if (magnitude == BigInteger.One && value._exponent == 0)
        {
            bool negative =
                value._coefficient.Sign < 0 && IsOdd(exponent);

            return negative ? One.Negate() : One;
        }

        BigInteger absoluteExponent = BigInteger.Abs(exponent);
        if (absoluteExponent > MaxPowerExponent)
        {
            throw new BigRealException(
                "实数幂运算的指数超出实现资源限制。");
        }

        int workingPrecision;
        try
        {
            workingPrecision = checked(
                context.Precision + PowerGuardDigits);
        }
        catch (OverflowException)
        {
            throw new BigRealException("精度过大，无法进行实数幂运算。");
        }

        var workingContext = new RealContext(workingPrecision);
        BigReal factor = Round(value.Abs(), workingContext);
        BigReal result = One;
        BigInteger remaining = absoluteExponent;

        while (remaining > 0)
        {
            if (IsOdd(remaining))
            {
                result = Multiply(result, factor, workingContext);
            }

            remaining >>= 1;

            if (remaining > 0)
            {
                factor = Multiply(factor, factor, workingContext);
            }
        }

        if (exponent.Sign < 0)
        {
            result = Divide(One, result, workingContext);
        }

        result = Round(result, context);

        if (value._coefficient.Sign < 0 && IsOdd(exponent))
        {
            result = result.Negate();
        }

        return result;
    }

    /// <summary>
    /// 平方根。
    ///
    /// 负数得到 NaN；+Infinity 得到 +Infinity；NaN 得到 NaN。
    /// 正有限值的结果按上下文精度舍入。
    /// </summary>
    public static BigReal Sqrt(BigReal value, RealContext context)
    {
        ArgumentNullException.ThrowIfNull(value);
        EnsureContext(context);

        if (value.IsNaN)
        {
            return NaN;
        }

        if (value._kind == BigRealKind.NegativeInfinity)
        {
            return NaN;
        }

        if (value._kind == BigRealKind.PositiveInfinity)
        {
            return PositiveInfinity;
        }

        if (value.IsZero)
        {
            return Zero;
        }

        if (value._coefficient.Sign < 0)
        {
            return NaN;
        }

        // 保证输入系数的位数不超过当前上下文精度，后续缩放才保持为整数幂。
        BigReal rounded = Round(value, context);
        BigInteger coefficient = rounded._coefficient;
        int digits = DigitCount(coefficient);
        int precision = context.Precision;

        BigInteger leading = FloorDivideByTwo(
            (BigInteger)rounded._exponent + digits - 1);

        BigInteger scale = (BigInteger)precision - 1 - leading;
        BigInteger scaledExponent =
            (BigInteger)rounded._exponent + 2 * scale;

        if (scaledExponent < 0)
        {
            throw new BigRealException(
                "平方根缩放指数为负，超出当前实现的处理范围。");
        }

        if (scaledExponent > MaxShiftDigits)
        {
            throw new BigRealException(
                "平方根计算所需的缩放超出实现资源限制。");
        }

        BigInteger scaled =
            coefficient * Pow10((int)scaledExponent);
        BigInteger q = IntegerSqrt(scaled);
        BigInteger remainder = scaled - q * q;

        // (q + 0.5)^2 = q^2 + q + 0.25；M 为整数，因此不存在恰好半数的情形。
        if (remainder > q)
        {
            q += BigInteger.One;
        }

        BigInteger resultExponentBig =
            leading - precision + 1;

        if (resultExponentBig < long.MinValue ||
            resultExponentBig > long.MaxValue)
        {
            throw new BigRealException(
                "平方根结果的指数超出支持范围。");
        }

        return FromFinite(q, (long)resultExponentBig);
    }

    /// <summary>
    /// 取不大于当前值的最大整数，结果仍是 real。
    /// NaN、±Infinity 原样返回；零规范化为 0.0。
    /// </summary>
    public BigReal Floor()
    {
        if (_kind != BigRealKind.Finite || _coefficient.IsZero)
        {
            return this;
        }

        int digits = DigitCount(BigInteger.Abs(_coefficient));
        BigInteger leading = (BigInteger)_exponent + digits - 1;

        if (leading < 0)
        {
            return _coefficient.Sign > 0
                ? Zero
                : FromFinite(-BigInteger.One, 0);
        }

        if (_exponent >= 0)
        {
            return this;
        }

        int shift = (int)(-(BigInteger)_exponent);
        BigInteger divisor = Pow10(shift);
        BigInteger quotient = BigInteger.DivRem(
            _coefficient,
            divisor,
            out BigInteger remainder);

        if (_coefficient.Sign < 0 && !remainder.IsZero)
        {
            quotient -= BigInteger.One;
        }

        return FromFinite(quotient, 0);
    }

    /// <summary>
    /// 取不小于当前值的最小整数，结果仍是 real。
    /// NaN、±Infinity 原样返回；零规范化为 0.0。
    /// </summary>
    public BigReal Ceil()
    {
        if (_kind != BigRealKind.Finite || _coefficient.IsZero)
        {
            return this;
        }

        int digits = DigitCount(BigInteger.Abs(_coefficient));
        BigInteger leading = (BigInteger)_exponent + digits - 1;

        if (leading < 0)
        {
            return _coefficient.Sign > 0 ? One : Zero;
        }

        if (_exponent >= 0)
        {
            return this;
        }

        int shift = (int)(-(BigInteger)_exponent);
        BigInteger divisor = Pow10(shift);
        BigInteger quotient = BigInteger.DivRem(
            _coefficient,
            divisor,
            out BigInteger remainder);

        if (_coefficient.Sign > 0 && !remainder.IsZero)
        {
            quotient += BigInteger.One;
        }

        return FromFinite(quotient, 0);
    }

    /// <summary>
    /// 向零截断为非有限精度整数。
    /// NaN、±Infinity 抛出 BigRealException。
    /// </summary>
    public BigInteger ToBigInteger()
    {
        if (_kind != BigRealKind.Finite)
        {
            throw new BigRealException(
                "不能把非有限实数转换为 int。");
        }

        if (_coefficient.IsZero)
        {
            return BigInteger.Zero;
        }

        int digits = DigitCount(BigInteger.Abs(_coefficient));
        BigInteger leading = (BigInteger)_exponent + digits - 1;

        if (leading < 0)
        {
            return BigInteger.Zero;
        }

        if (_exponent >= 0)
        {
            if (_exponent > MaxShiftDigits)
            {
                throw new BigRealException(
                    "实数值过大，无法转换为 int。");
            }

            return _coefficient * Pow10((int)_exponent);
        }

        BigInteger shift = -(BigInteger)_exponent;
        int shiftInt = (int)shift;

        return _coefficient / Pow10(shiftInt);
    }

    /// <summary>
    /// 取相反数。不区分正零和负零，因此零的相反数仍为零。
    /// </summary>
    public BigReal Negate()
    {
        return _kind switch
        {
            BigRealKind.NaN => NaN,
            BigRealKind.PositiveInfinity => NegativeInfinity,
            BigRealKind.NegativeInfinity => PositiveInfinity,
            _ => _coefficient.IsZero
                ? Zero
                : new BigReal(
                    -_coefficient,
                    _exponent,
                    BigRealKind.Finite)
        };
    }

    /// <summary>绝对值。</summary>
    public BigReal Abs()
    {
        if (_kind == BigRealKind.NegativeInfinity)
        {
            return PositiveInfinity;
        }

        if (_kind != BigRealKind.Finite)
        {
            return this;
        }

        if (_coefficient.Sign >= 0)
        {
            return this;
        }

        return new BigReal(
            -_coefficient,
            _exponent,
            BigRealKind.Finite);
    }

    /// <summary>
    /// 结构相等：
    /// - 有限值比较规范化的系数和指数；
    /// - 所有 NaN 结构上相等；
    /// - 无穷大按符号区分。
    ///
    /// 该判断不等同于语言中的 ==；语言相等请使用 NumericEquals。
    /// </summary>
    public bool Equals(BigReal? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        if (_kind != other._kind)
        {
            return false;
        }

        if (_kind != BigRealKind.Finite)
        {
            return true;
        }

        return _coefficient == other._coefficient &&
               _exponent == other._exponent;
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as BigReal);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            (int)_kind,
            _coefficient,
            _exponent);
    }

    /// <summary>
    /// 总共排序：NaN 排在最前，其次 -Infinity、有限值、+Infinity。
    /// 语言中的大小比较应先检查 NaN，或使用 CompareNumeric。
    /// </summary>
    public int CompareTo(BigReal? other)
    {
        if (other is null)
        {
            return 1;
        }

        if (IsNaN || other.IsNaN)
        {
            if (IsNaN && other.IsNaN)
            {
                return 0;
            }

            return IsNaN ? -1 : 1;
        }

        return CompareOrdered(this, other);
    }

    /// <summary>
    /// 返回语言要求的规范实数文本：
    /// - 特殊值：NaN、Infinity、-Infinity；
    /// - 零：0.0；
    /// - 有限值：绝对值在 [10^-4, 10^15) 内用定点，否则用科学计数法；
    /// - 实数输出至少保留小数点和一位小数，例如 1.0；
    /// - 科学计数法使用小写 e 和显式指数符号。
    /// </summary>
    public override string ToString()
    {
        switch (_kind)
        {
            case BigRealKind.NaN:
                return "NaN";

            case BigRealKind.PositiveInfinity:
                return "Infinity";

            case BigRealKind.NegativeInfinity:
                return "-Infinity";
        }

        if (_coefficient.IsZero)
        {
            return "0.0";
        }

        bool negative = _coefficient.Sign < 0;
        string prefix = negative ? "-" : string.Empty;

        BigInteger magnitude = BigInteger.Abs(_coefficient);
        string digits = magnitude.ToString(CultureInfo.InvariantCulture);
        BigInteger leading =
            (BigInteger)_exponent + digits.Length - 1;

        if (leading >= -4 && leading < 15)
        {
            int decimalPosition = (int)(leading + 1);

            if (decimalPosition <= 0)
            {
                return prefix +
                       "0." +
                       new string('0', -decimalPosition) +
                       digits;
            }

            if (decimalPosition >= digits.Length)
            {
                return prefix +
                       digits +
                       new string('0', decimalPosition - digits.Length) +
                       ".0";
            }

            return prefix +
                   digits.Substring(0, decimalPosition) +
                   "." +
                   digits.Substring(decimalPosition);
        }

        string mantissa = digits.Length == 1
            ? digits + ".0"
            : digits.Substring(0, 1) + "." + digits.Substring(1);

        string exponentText = leading.Sign >= 0
            ? "+" + leading.ToString(CultureInfo.InvariantCulture)
            : leading.ToString(CultureInfo.InvariantCulture);

        return prefix + mantissa + "e" + exponentText;
    }

    private static BigReal RoundFinite(
        BigInteger coefficient,
        long exponent,
        int precision)
    {
        if (coefficient.IsZero)
        {
            return Zero;
        }

        BigInteger magnitude = BigInteger.Abs(coefficient);
        int digits = DigitCount(magnitude);

        if (digits <= precision)
        {
            return FromFinite(coefficient, exponent);
        }

        int remove = digits - precision;
        BigInteger divisor = Pow10(remove);
        BigInteger quotient = BigInteger.DivRem(
            magnitude,
            divisor,
            out BigInteger remainder);

        quotient = RoundQuotient(quotient, remainder, divisor);

        long newExponent = CheckedExponentAdd(exponent, remove);
        BigInteger newCoefficient =
            coefficient.Sign < 0 ? -quotient : quotient;

        return FromFinite(newCoefficient, newExponent);
    }

    private static BigInteger RoundQuotient(
        BigInteger quotient,
        BigInteger remainder,
        BigInteger divisor)
    {
        int comparison =
            (remainder * 2).CompareTo(divisor);

        if (comparison > 0 ||
            (comparison == 0 && IsOdd(quotient)))
        {
            return quotient + BigInteger.One;
        }

        return quotient;
    }

    private static BigReal DivideFinite(
        BigInteger numerator,
        BigInteger denominator,
        BigInteger exponentDifference,
        int sign,
        int precision)
    {
        int numeratorDigits = DigitCount(numerator);
        int denominatorDigits = DigitCount(denominator);
        int digitDifference = numeratorDigits - denominatorDigits;

        bool atLeastPower;

        if (digitDifference >= 0)
        {
            atLeastPower = BigInteger.Compare(
                numerator,
                denominator * Pow10(digitDifference)) >= 0;
        }
        else
        {
            atLeastPower = BigInteger.Compare(
                numerator * Pow10(-digitDifference),
                denominator) >= 0;
        }

        int adjustedDifference =
            atLeastPower ? digitDifference : digitDifference - 1;

        BigInteger leadingExponent =
            exponentDifference + adjustedDifference;

        long scaleLong =
            (long)precision - 1 - adjustedDifference;

        if (scaleLong > int.MaxValue || scaleLong < int.MinValue)
        {
            throw new BigRealException(
                "实数除法的缩放超出实现资源限制。");
        }

        int scale = (int)scaleLong;
        BigInteger scaledNumerator = numerator;
        BigInteger scaledDenominator = denominator;

        if (scale > 0)
        {
            scaledNumerator *= Pow10(scale);
        }
        else if (scale < 0)
        {
            scaledDenominator *= Pow10(-scale);
        }

        BigInteger quotient = BigInteger.DivRem(
            scaledNumerator,
            scaledDenominator,
            out BigInteger remainder);

        quotient = RoundQuotient(
            quotient,
            remainder,
            scaledDenominator);

        BigInteger resultExponentBig =
            leadingExponent - precision + 1;

        if (resultExponentBig < long.MinValue ||
            resultExponentBig > long.MaxValue)
        {
            throw new BigRealException(
                "实数除法结果的指数超出支持范围。");
        }

        long resultExponent = (long)resultExponentBig;
        BigInteger resultCoefficient =
            sign < 0 ? -quotient : quotient;

        return FromFinite(resultCoefficient, resultExponent);
    }

    private static int CompareOrdered(BigReal left, BigReal right)
    {
        int leftRank = GetRank(left);
        int rightRank = GetRank(right);

        if (leftRank != rightRank)
        {
            return leftRank.CompareTo(rightRank);
        }

        if (leftRank != 1)
        {
            return 0;
        }

        return CompareFinite(left, right);
    }

    private static int GetRank(BigReal value)
    {
        return value._kind switch
        {
            BigRealKind.NegativeInfinity => 0,
            BigRealKind.Finite => 1,
            BigRealKind.PositiveInfinity => 2,
            _ => -1
        };
    }

    private static int CompareFinite(BigReal left, BigReal right)
    {
        int leftSign = left._coefficient.Sign;
        int rightSign = right._coefficient.Sign;

        if (leftSign != rightSign)
        {
            return leftSign.CompareTo(rightSign);
        }

        if (leftSign == 0)
        {
            return 0;
        }

        int magnitudeComparison = CompareMagnitude(left, right);

        return leftSign > 0
            ? magnitudeComparison
            : -magnitudeComparison;
    }

    private static int CompareMagnitude(BigReal left, BigReal right)
    {
        BigInteger leftMagnitude = BigInteger.Abs(left._coefficient);
        BigInteger rightMagnitude = BigInteger.Abs(right._coefficient);

        int leftDigits = DigitCount(leftMagnitude);
        int rightDigits = DigitCount(rightMagnitude);

        BigInteger leftLeading =
            (BigInteger)left._exponent + leftDigits;
        BigInteger rightLeading =
            (BigInteger)right._exponent + rightDigits;

        int leadingComparison = leftLeading.CompareTo(rightLeading);
        if (leadingComparison != 0)
        {
            return leadingComparison;
        }

        if (leftDigits == rightDigits)
        {
            return leftMagnitude.CompareTo(rightMagnitude);
        }

        if (leftDigits < rightDigits)
        {
            BigInteger scale = Pow10(rightDigits - leftDigits);
            return (leftMagnitude * scale).CompareTo(rightMagnitude);
        }
        else
        {
            BigInteger scale = Pow10(leftDigits - rightDigits);
            return leftMagnitude.CompareTo(rightMagnitude * scale);
        }
    }

    private static BigInteger IntegerSqrt(BigInteger value)
    {
        if (value.Sign < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                "整数平方根的参数不能为负。");
        }

        if (value.IsZero || value.IsOne)
        {
            return value;
        }

        long bitLength = value.GetBitLength();
        BigInteger x = BigInteger.One << (int)((bitLength + 1) / 2);

        while (true)
        {
            BigInteger y = (x + value / x) >> 1;

            if (y >= x)
            {
                return x;
            }

            x = y;
        }
    }

    private static BigInteger FloorDivideByTwo(BigInteger value)
    {
        BigInteger half = value / 2;

        if (value.Sign < 0 && IsOdd(value))
        {
            half -= BigInteger.One;
        }

        return half;
    }

    private static bool IsDigit(char c)
    {
        return c >= '0' && c <= '9';
    }

    private static bool IsOdd(BigInteger value)
    {
        return !(value & BigInteger.One).IsZero;
    }

    private static int SignOf(BigReal value)
    {
        return value._kind switch
        {
            BigRealKind.PositiveInfinity => 1,
            BigRealKind.NegativeInfinity => -1,
            BigRealKind.Finite => value._coefficient.Sign,
            _ => 0
        };
    }

    private static int DigitCount(BigInteger positiveValue)
    {
        if (positiveValue.IsZero)
        {
            return 0;
        }

        return positiveValue
            .ToString(CultureInfo.InvariantCulture)
            .Length;
    }

    private static BigInteger Pow10(int exponent)
    {
        if (exponent < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(exponent),
                "10 的指数不能为负。");
        }

        return exponent == 0
            ? BigInteger.One
            : BigInteger.Pow(10, exponent);
    }

    private static long CheckedExponentAdd(long left, long right)
    {
        try
        {
            return checked(left + right);
        }
        catch (OverflowException)
        {
            throw new BigRealException("实数指数超出支持的 64 位范围。");
        }
    }

    private static void EnsureContext(RealContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
    }
}
