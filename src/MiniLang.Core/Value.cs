using System.Globalization;
using System.Numerics;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// 运行时值以及字节码常量值。
///
/// 支持 int、real、bool、string 以及固定宽度数值类型和 char。
/// void 不是运行时值，因此不能出现在 Value 中。
/// </summary>
public readonly struct Value : IEquatable<Value>
{
    private readonly TypeRef _type;
    private readonly BigInteger _intValue;
    private readonly BigReal? _realValue;
    private readonly double _floatingValue;
    private readonly bool _boolValue;
    private readonly string? _stringValue;

    private Value(
        TypeRef type,
        BigInteger intValue,
        BigReal? realValue,
        double floatingValue,
        bool boolValue,
        string? stringValue)
    {
        _type = type;
        _intValue = intValue;
        _realValue = realValue;
        _floatingValue = floatingValue;
        _boolValue = boolValue;
        _stringValue = stringValue;
    }

    /// <summary>值的类型。</summary>
    public TypeRef Type => _type;

    /// <summary>是否为 int。</summary>
    public bool IsInt => _type == TypeRef.Int;

    /// <summary>是否为 real。</summary>
    public bool IsReal => _type == TypeRef.Real;

    /// <summary>是否为 bool。</summary>
    public bool IsBool => _type == TypeRef.Bool;

    /// <summary>是否为 string。</summary>
    public bool IsString => _type == TypeRef.String;

    /// <summary>是否为 char。</summary>
    public bool IsChar => _type == TypeRef.Char;

    /// <summary>创建 int 值。</summary>
    public static Value FromInt(BigInteger value)
    {
        return new Value(
            TypeRef.Int,
            value,
            null,
            0.0,
            false,
            null);
    }

    /// <summary>创建 int 值。</summary>
    public static Value FromInt(long value)
    {
        return FromInt(new BigInteger(value));
    }

    /// <summary>创建固定宽度整数值；超出类型范围时抛出异常。</summary>
    public static Value FromFixedInteger(
        TypeRef type,
        BigInteger value)
    {
        if (!TypeRefInfo.TryGetFixedIntegerRange(
                type,
                out BigInteger min,
                out BigInteger max))
        {
            throw new ArgumentException(
                "类型不是固定宽度整数。",
                nameof(type));
        }

        if (value < min || value > max)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "值超出 " + TypeRefInfo.ToKeyword(type) + " 的范围。");
        }

        return new Value(
            type,
            value,
            null,
            0.0,
            false,
            null);
    }

    /// <summary>创建 real 值。</summary>
    public static Value FromReal(BigReal value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            TypeRef.Real,
            BigInteger.Zero,
            value,
            0.0,
            false,
            null);
    }

    /// <summary>创建 f32 值。</summary>
    public static Value FromF32(float value)
    {
        float normalized = float.IsNaN(value) ? float.NaN : value;
        return new Value(
            TypeRef.F32,
            BigInteger.Zero,
            null,
            normalized,
            false,
            null);
    }

    /// <summary>创建 f64 值。</summary>
    public static Value FromF64(double value)
    {
        double normalized = double.IsNaN(value) ? double.NaN : value;
        return new Value(
            TypeRef.F64,
            BigInteger.Zero,
            null,
            normalized,
            false,
            null);
    }

    /// <summary>创建 char 值；参数必须是合法的 Unicode 标量码点。</summary>
    public static Value FromChar(int codePoint)
    {
        if (!TypeRefInfo.IsValidUnicodeScalar(codePoint))
        {
            throw new ArgumentOutOfRangeException(
                nameof(codePoint),
                codePoint,
                "不是合法的 Unicode 标量值。");
        }

        return new Value(
            TypeRef.Char,
            new BigInteger(codePoint),
            null,
            0.0,
            false,
            null);
    }

    /// <summary>创建 bool 值。</summary>
    public static Value FromBool(bool value)
    {
        return new Value(
            TypeRef.Bool,
            BigInteger.Zero,
            null,
            0.0,
            value,
            null);
    }

    /// <summary>创建 string 值。</summary>
    public static Value FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            TypeRef.String,
            BigInteger.Zero,
            null,
            0.0,
            false,
            value);
    }

    /// <summary>按 int 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public BigInteger AsInt()
    {
        EnsureType(TypeRef.Int);
        return _intValue;
    }

    /// <summary>按整数类型读取值（int 或固定宽度整数）。</summary>
    public BigInteger AsInteger()
    {
        if (!TypeRefInfo.IsInteger(_type))
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + _type + "，不是整数类型。");
        }

        return _intValue;
    }

    /// <summary>按 real 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public BigReal AsReal()
    {
        EnsureType(TypeRef.Real);
        return _realValue!;
    }

    /// <summary>读取 f32 或 f64 值。</summary>
    public double AsFloating()
    {
        if (_type != TypeRef.F32 && _type != TypeRef.F64)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + _type + "，不是 f32 或 f64。");
        }

        return _floatingValue;
    }

    /// <summary>读取 char 的 Unicode 标量码点。</summary>
    public int AsChar()
    {
        EnsureType(TypeRef.Char);
        return checked((int)_intValue);
    }

    /// <summary>按 bool 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public bool AsBool()
    {
        EnsureType(TypeRef.Bool);
        return _boolValue;
    }

    /// <summary>按 string 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public string AsString()
    {
        EnsureType(TypeRef.String);
        return _stringValue!;
    }

    /// <summary>
    /// 结构相等：
    /// - 类型必须相同；
    /// - int、固定宽度整数、char、bool、string 按值比较；
    /// - real 按 BigReal 的结构表示比较；
    /// - f32/f64 按位比较，从而区分正零和负零。
    ///
    /// real 的 NaN 在结构上相等，但语言层的 == 仍由 VM 按 NaN 语义处理。
    /// </summary>
    public bool Equals(Value other)
    {
        if (_type != other._type)
        {
            return false;
        }

        if (TypeRefInfo.IsInteger(_type) || _type == TypeRef.Char)
        {
            return _intValue == other._intValue;
        }

        return _type switch
        {
            TypeRef.Real => Equals(_realValue, other._realValue),
            TypeRef.Bool => _boolValue == other._boolValue,
            TypeRef.String => string.Equals(
                _stringValue,
                other._stringValue,
                StringComparison.Ordinal),
            TypeRef.F32 => BitConverter.SingleToInt32Bits(
                    (float)_floatingValue) ==
                BitConverter.SingleToInt32Bits(
                    (float)other._floatingValue),
            TypeRef.F64 => BitConverter.DoubleToInt64Bits(
                    _floatingValue) ==
                BitConverter.DoubleToInt64Bits(
                    other._floatingValue),
            _ => false
        };
    }

    public override bool Equals(object? obj)
    {
        return obj is Value other && Equals(other);
    }

    public override int GetHashCode()
    {
        if (TypeRefInfo.IsInteger(_type) || _type == TypeRef.Char)
        {
            return HashCode.Combine((int)_type, _intValue);
        }

        return _type switch
        {
            TypeRef.Real => HashCode.Combine((int)_type, _realValue),
            TypeRef.Bool => HashCode.Combine((int)_type, _boolValue),
            TypeRef.String => HashCode.Combine(
                (int)_type,
                _stringValue is null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(_stringValue)),
            TypeRef.F32 => HashCode.Combine(
                (int)_type,
                BitConverter.SingleToInt32Bits((float)_floatingValue)),
            TypeRef.F64 => HashCode.Combine(
                (int)_type,
                BitConverter.DoubleToInt64Bits(_floatingValue)),
            _ => HashCode.Combine((int)_type)
        };
    }

    public override string ToString()
    {
        if (TypeRefInfo.IsInteger(_type))
        {
            return _intValue.ToString(CultureInfo.InvariantCulture);
        }

        return _type switch
        {
            TypeRef.Real => _realValue?.ToString() ?? "0.0",
            TypeRef.Bool => _boolValue ? "true" : "false",
            TypeRef.String => _stringValue ?? string.Empty,
            TypeRef.Char => char.ConvertFromUtf32(AsChar()),
            TypeRef.F32 => FormatSingle((float)_floatingValue),
            TypeRef.F64 => FormatDouble(_floatingValue),
            _ => string.Empty
        };
    }

    private static string FormatSingle(float value)
    {
        if (float.IsNaN(value))
        {
            return "NaN";
        }

        if (float.IsPositiveInfinity(value))
        {
            return "Infinity";
        }

        if (float.IsNegativeInfinity(value))
        {
            return "-Infinity";
        }

        return EnsureDecimalPoint(
            value.ToString("R", CultureInfo.InvariantCulture));
    }

    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "Infinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "-Infinity";
        }

        return EnsureDecimalPoint(
            value.ToString("R", CultureInfo.InvariantCulture));
    }

    private static string EnsureDecimalPoint(string text)
    {
        return text.Contains('.') || text.Contains('e') || text.Contains('E')
            ? text
            : text + ".0";
    }

    private void EnsureType(TypeRef expected)
    {
        if (_type != expected)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + _type + "，不能按 " + expected + " 读取。");
        }
    }
}
