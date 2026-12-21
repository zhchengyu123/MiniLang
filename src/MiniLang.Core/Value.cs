using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// 运行时值以及字节码常量值。
///
/// 支持所有标量值类型和数组引用。void 不是运行时值，
/// 因此不能出现在 Value 中。
/// </summary>
public readonly struct Value : IEquatable<Value>
{
    private readonly TypeRef? _type;
    private readonly BigInteger _intValue;
    private readonly BigReal? _realValue;
    private readonly double _floatingValue;
    private readonly bool _boolValue;
    private readonly string? _stringValue;
    private readonly ArrayValue? _arrayValue;
    private readonly TypeRef? _typeValue;
    private readonly FunctionValue? _functionValue;
    private readonly ResultValue? _resultValue;
    private readonly PanicValue? _panicValue;
    private readonly StructValue? _structValue;
    private readonly ClassValue? _classValue;
    private readonly ReferenceValue? _referenceValue;

    private Value(
        TypeRef type,
        BigInteger intValue,
        BigReal? realValue,
        double floatingValue,
        bool boolValue,
        string? stringValue,
        ArrayValue? arrayValue = null,
        TypeRef? typeValue = null,
        FunctionValue? functionValue = null,
        ResultValue? resultValue = null,
        PanicValue? panicValue = null,
        StructValue? structValue = null,
        ClassValue? classValue = null,
        ReferenceValue? referenceValue = null)
    {
        _type = type;
        _intValue = intValue;
        _realValue = realValue;
        _floatingValue = floatingValue;
        _boolValue = boolValue;
        _stringValue = stringValue;
        _arrayValue = arrayValue;
        _typeValue = typeValue;
        _functionValue = functionValue;
        _resultValue = resultValue;
        _panicValue = panicValue;
        _structValue = structValue;
        _classValue = classValue;
        _referenceValue = referenceValue;
    }

    /// <summary>值的类型；未初始化的 Value 默认视为 int 零。</summary>
    public TypeRef Type => _type ?? TypeRef.Int;

    /// <summary>是否为 int。</summary>
    public bool IsInt => Type.Kind == TypeKind.Int;

    /// <summary>是否为 real。</summary>
    public bool IsReal => Type.Kind == TypeKind.Real;

    /// <summary>是否为 bool。</summary>
    public bool IsBool => Type.Kind == TypeKind.Bool;

    /// <summary>是否为 string。</summary>
    public bool IsString => Type.Kind == TypeKind.String;

    /// <summary>是否为 char。</summary>
    public bool IsChar => Type.Kind == TypeKind.Char;

    /// <summary>是否为数组。</summary>
    public bool IsArray => Type.IsArray;

    /// <summary>是否为一等类型值。</summary>
    public bool IsType => Type.Kind == TypeKind.Type;

    /// <summary>是否为一等函数值。</summary>
    public bool IsFunction => Type.IsFunction;

    /// <summary>是否为 error 值。</summary>
    public bool IsError => Type.IsError;

    /// <summary>是否为 Result 值。</summary>
    public bool IsResult => Type.IsResult;

    /// <summary>是否为 panicValue 值。</summary>
    public bool IsPanicValue => Type.IsPanicValue;

    /// <summary>是否为 struct 值。</summary>
    public bool IsStruct => Type.IsUserStruct;

    /// <summary>是否为 class 引用（包括 null）。</summary>
    public bool IsClass => Type.IsUserClass;

    /// <summary>是否为内部引用值。</summary>
    public bool IsReference => Type.IsReference;

    /// <summary>是否为 null class 引用。</summary>
    public bool IsNull => Type.IsUserClass && _classValue is null;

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

    /// <summary>创建数组值；数组对象使用引用语义。</summary>
    public static Value FromArray(ArrayValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            value);
    }

    /// <summary>创建一等类型值；负载是它表示的类型。</summary>
    public static Value FromType(TypeRef value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!TypeRefInfo.IsValid(value))
        {
            throw new ArgumentException(
                "类型值表示的类型无效。",
                nameof(value));
        }

        return new Value(
            TypeRef.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            typeValue: value);
    }

    /// <summary>创建一等函数值。</summary>
    public static Value FromFunction(FunctionValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            functionValue: value);
    }

    /// <summary>创建 error 值。</summary>
    public static Value FromError(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new Value(
            TypeRef.Error,
            BigInteger.Zero,
            null,
            0.0,
            false,
            message);
    }

    /// <summary>创建 Result 值。</summary>
    public static Value FromResult(ResultValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            resultValue: value);
    }

    /// <summary>创建 panicValue 值。</summary>
    public static Value FromPanic(PanicValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            TypeRef.PanicValue,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            panicValue: value);
    }

    /// <summary>创建“无 panic”值。</summary>
    public static Value FromNoPanic()
    {
        return FromPanic(PanicValue.NoPanic);
    }

    /// <summary>创建 struct 值；struct 使用值语义。</summary>
    public static Value FromStruct(StructValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            structValue: value);
    }

    /// <summary>创建非 null 的 class 实例引用。</summary>
    public static Value FromClass(ClassValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            classValue: value);
    }

    /// <summary>创建 null class 引用；类型必须是用户定义的 class。</summary>
    public static Value FromNull(TypeRef classType)
    {
        ArgumentNullException.ThrowIfNull(classType);

        if (!TypeRefInfo.IsUserClass(classType) ||
            !TypeRefInfo.IsValid(classType))
        {
            throw new ArgumentException(
                "null 只能表示用户定义的 class 引用。",
                nameof(classType));
        }

        return new Value(
            classType,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null);
    }

    /// <summary>创建内部引用值。</summary>
    public static Value FromReference(ReferenceValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Value(
            value.Type,
            BigInteger.Zero,
            null,
            0.0,
            false,
            null,
            referenceValue: value);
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
        if (!TypeRefInfo.IsInteger(Type))
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是整数类型。");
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
        if (Type.Kind != TypeKind.F32 &&
            Type.Kind != TypeKind.F64)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是 f32 或 f64。");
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

    /// <summary>读取数组对象；类型不匹配时抛出 InvalidOperationException。</summary>
    public ArrayValue AsArray()
    {
        if (!IsArray ||
            _arrayValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是数组。");
        }

        return _arrayValue;
    }

    /// <summary>读取一等类型值表示的类型。</summary>
    public TypeRef AsType()
    {
        if (!IsType || _typeValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是类型值。");
        }

        return _typeValue;
    }

    /// <summary>读取一等函数值的函数引用。</summary>
    public FunctionValue AsFunction()
    {
        if (!IsFunction || _functionValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是函数值。");
        }

        return _functionValue;
    }

    /// <summary>读取 error 的消息。</summary>
    public string AsError()
    {
        EnsureType(TypeRef.Error);
        return _stringValue!;
    }

    /// <summary>读取 Result 联合值。</summary>
    public ResultValue AsResult()
    {
        if (!IsResult || _resultValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是 Result。");
        }

        return _resultValue;
    }

    /// <summary>读取 panicValue 值。</summary>
    public PanicValue AsPanicValue()
    {
        if (!IsPanicValue || _panicValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是 panicValue。");
        }

        return _panicValue;
    }

    /// <summary>读取 struct 值对象。</summary>
    public StructValue AsStruct()
    {
        if (!IsStruct || _structValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是 struct 值。");
        }

        return _structValue;
    }

    /// <summary>
    /// 读取 class 实例对象；对 null 引用返回 null。
    /// 调用方必须先确认 Type.IsUserClass。
    /// </summary>
    public ClassValue? AsClass()
    {
        if (!IsClass)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是 class 引用。");
        }

        return _classValue;
    }

    /// <summary>读取内部引用对象。</summary>
    public ReferenceValue AsReference()
    {
        if (!IsReference || _referenceValue is null)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不是内部引用。");
        }

        return _referenceValue;
    }

    /// <summary>
    /// 结构相等：
    /// - 类型必须结构相同；
    /// - int、固定宽度整数、char、bool、string 按值比较；
    /// - real 按 BigReal 的结构表示比较；
    /// - f32/f64 按位比较，从而区分正零和负零；
    /// - 数组按引用比较（语言层数组相等暂不开放）。
    /// </summary>
    public bool Equals(Value other)
    {
        if (Type != other.Type)
        {
            return false;
        }

        if (Type.IsArray)
        {
            return ReferenceEquals(_arrayValue, other._arrayValue);
        }

        if (Type.IsUserStruct)
        {
            return Equals(_structValue, other._structValue);
        }

        if (Type.IsUserClass)
        {
            return ReferenceEquals(_classValue, other._classValue);
        }

        if (Type.IsReference)
        {
            return ReferenceEquals(_referenceValue, other._referenceValue);
        }

        if (TypeRefInfo.IsInteger(Type) ||
            Type.Kind == TypeKind.Char)
        {
            return _intValue == other._intValue;
        }

        return Type.Kind switch
        {
            TypeKind.Real => Equals(_realValue, other._realValue),
            TypeKind.Bool => _boolValue == other._boolValue,
            TypeKind.String => string.Equals(
                _stringValue,
                other._stringValue,
                StringComparison.Ordinal),
            TypeKind.F32 => BitConverter.SingleToInt32Bits(
                    (float)_floatingValue) ==
                BitConverter.SingleToInt32Bits(
                    (float)other._floatingValue),
            TypeKind.F64 => BitConverter.DoubleToInt64Bits(
                    _floatingValue) ==
                BitConverter.DoubleToInt64Bits(
                    other._floatingValue),
            TypeKind.Type => Equals(_typeValue, other._typeValue),
            TypeKind.Function => Equals(
                _functionValue,
                other._functionValue),
            TypeKind.Error => string.Equals(
                _stringValue,
                other._stringValue,
                StringComparison.Ordinal),
            TypeKind.Result => Equals(
                _resultValue,
                other._resultValue),
            TypeKind.PanicValue => Equals(
                _panicValue,
                other._panicValue),
            _ => false
        };
    }

    public override bool Equals(object? obj)
    {
        return obj is Value other && Equals(other);
    }

    public override int GetHashCode()
    {
        if (Type.IsArray)
        {
            return HashCode.Combine(
                Type,
                _arrayValue is null
                    ? 0
                    : _arrayValue.GetHashCode());
        }

        if (Type.IsUserStruct)
        {
            return HashCode.Combine(
                Type,
                _structValue is null
                    ? 0
                    : _structValue.GetHashCode());
        }

        if (Type.IsUserClass)
        {
            return HashCode.Combine(
                Type,
                _classValue is null
                    ? 0
                    : RuntimeHelpers.GetHashCode(_classValue));
        }

        if (Type.IsReference)
        {
            return HashCode.Combine(
                Type,
                _referenceValue is null
                    ? 0
                    : RuntimeHelpers.GetHashCode(_referenceValue));
        }

        if (TypeRefInfo.IsInteger(Type) ||
            Type.Kind == TypeKind.Char)
        {
            return HashCode.Combine(Type, _intValue);
        }

        return Type.Kind switch
        {
            TypeKind.Real => HashCode.Combine(Type, _realValue),
            TypeKind.Bool => HashCode.Combine(Type, _boolValue),
            TypeKind.String => HashCode.Combine(
                Type,
                _stringValue is null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(_stringValue)),
            TypeKind.F32 => HashCode.Combine(
                Type,
                BitConverter.SingleToInt32Bits((float)_floatingValue)),
            TypeKind.F64 => HashCode.Combine(
                Type,
                BitConverter.DoubleToInt64Bits(_floatingValue)),
            TypeKind.Type => HashCode.Combine(Type, _typeValue),
            TypeKind.Function => HashCode.Combine(
                Type,
                _functionValue is null
                    ? 0
                    : _functionValue.GetHashCode()),
            TypeKind.Error => HashCode.Combine(
                Type,
                _stringValue is null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(_stringValue)),
            TypeKind.Result => HashCode.Combine(
                Type,
                _resultValue),
            TypeKind.PanicValue => HashCode.Combine(
                Type,
                _panicValue),
            _ => HashCode.Combine(Type)
        };
    }

    public override string ToString()
    {
        if (Type.IsArray)
        {
            return "<array " +
                TypeRefInfo.ToKeyword(Type) +
                " count=" +
                (_arrayValue?.Count ?? 0) +
                ">";
        }

        if (Type.IsUserStruct)
        {
            return _structValue?.ToString() ?? "<struct>";
        }

        if (Type.IsUserClass)
        {
            return _classValue is null
                ? "null"
                : _classValue.ToString();
        }

        if (Type.IsReference)
        {
            return "<reference " +
                TypeRefInfo.ToKeyword(
                    TypeRefInfo.GetReferenceTarget(Type)) +
                ">";
        }

        if (TypeRefInfo.IsInteger(Type))
        {
            return _intValue.ToString(CultureInfo.InvariantCulture);
        }

        return Type.Kind switch
        {
            TypeKind.Real => _realValue?.ToString() ?? "0.0",
            TypeKind.Bool => _boolValue ? "true" : "false",
            TypeKind.String => _stringValue ?? string.Empty,
            TypeKind.Char => char.ConvertFromUtf32(AsChar()),
            TypeKind.F32 => FormatSingle((float)_floatingValue),
            TypeKind.F64 => FormatDouble(_floatingValue),
            TypeKind.Type => TypeRefInfo.ToKeyword(_typeValue!),
            TypeKind.Function =>
                _functionValue?.ToString() ?? "<function>",
            TypeKind.Error => "<error: " +
                (_stringValue ?? string.Empty) + ">",
            TypeKind.Result =>
                _resultValue?.ToString() ?? "<result>",
            TypeKind.PanicValue =>
                _panicValue?.ToString() ?? "noPanic",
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
        if (Type != expected)
        {
            throw new InvalidOperationException(
                "Value 的类型是 " + Type + "，不能按 " +
                TypeRefInfo.ToKeyword(expected) + " 读取。");
        }
    }
}
