using System.Globalization;
using System.Numerics;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// 运行时值以及字节码常量值。
///
/// 只包含四种真实值类型：int、real、bool、string。
/// void 不是运行时值，因此不能出现在 Value 中。
/// </summary>
public readonly struct Value : IEquatable<Value>
{
    private readonly TypeRef _type;
    private readonly BigInteger _intValue;
    private readonly BigReal? _realValue;
    private readonly bool _boolValue;
    private readonly string? _stringValue;

    private Value(
        TypeRef type,
        BigInteger intValue,
        BigReal? realValue,
        bool boolValue,
        string? stringValue)
    {
        _type = type;
        _intValue = intValue;
        _realValue = realValue;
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

    /// <summary>创建 int 值。</summary>
    public static Value FromInt(BigInteger value)
    {
        return new Value(TypeRef.Int, value, null, false, null);
    }

    /// <summary>创建 int 值。</summary>
    public static Value FromInt(long value)
    {
        return FromInt(new BigInteger(value));
    }

    /// <summary>创建 real 值。</summary>
    public static Value FromReal(BigReal value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(TypeRef.Real, BigInteger.Zero, value, false, null);
    }

    /// <summary>创建 bool 值。</summary>
    public static Value FromBool(bool value)
    {
        return new Value(TypeRef.Bool, BigInteger.Zero, null, value, null);
    }

    /// <summary>创建 string 值。</summary>
    public static Value FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(TypeRef.String, BigInteger.Zero, null, false, value);
    }

    /// <summary>按 int 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public BigInteger AsInt()
    {
        EnsureType(TypeRef.Int);
        return _intValue;
    }

    /// <summary>按 real 读取值；类型不匹配时抛出 InvalidOperationException。</summary>
    public BigReal AsReal()
    {
        EnsureType(TypeRef.Real);
        return _realValue!;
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
    /// - int、bool、string 按值比较；
    /// - real 按 BigReal 的结构表示比较。
    ///
    /// real 的 NaN 在结构上相等，但语言层的 == 仍由 VM 按 NaN 语义处理。
    /// </summary>
    public bool Equals(Value other)
    {
        if (_type != other._type)
        {
            return false;
        }

        return _type switch
        {
            TypeRef.Int => _intValue == other._intValue,
            TypeRef.Real => Equals(_realValue, other._realValue),
            TypeRef.Bool => _boolValue == other._boolValue,
            TypeRef.String => string.Equals(
                _stringValue,
                other._stringValue,
                StringComparison.Ordinal),
            _ => false
        };
    }

    public override bool Equals(object? obj)
    {
        return obj is Value other && Equals(other);
    }

    public override int GetHashCode()
    {
        return _type switch
        {
            TypeRef.Int => HashCode.Combine((int)_type, _intValue),
            TypeRef.Real => HashCode.Combine((int)_type, _realValue),
            TypeRef.Bool => HashCode.Combine((int)_type, _boolValue),
            TypeRef.String => HashCode.Combine(
                (int)_type,
                _stringValue is null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(_stringValue)),
            _ => HashCode.Combine((int)_type)
        };
    }

    public override string ToString()
    {
        return _type switch
        {
            TypeRef.Int => _intValue.ToString(CultureInfo.InvariantCulture),
            TypeRef.Real => _realValue?.ToString() ?? "0.0",
            TypeRef.Bool => _boolValue ? "true" : "false",
            TypeRef.String => _stringValue ?? string.Empty,
            _ => string.Empty
        };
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
