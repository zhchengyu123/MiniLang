using System.Numerics;

namespace MiniLang.Core;

/// <summary>
/// TypeRef 的类型判断与文本名称映射。
/// </summary>
public static class TypeRefInfo
{
    /// <summary>Unicode 标量值的最大码点。</summary>
    public const int MaxUnicodeCodePoint = 0x10FFFF;

    /// <summary>判断枚举值是否为已定义的类型。</summary>
    public static bool IsValid(TypeRef type)
    {
        return type is TypeRef.Int
            or TypeRef.Real
            or TypeRef.Bool
            or TypeRef.String
            or TypeRef.Void
            or TypeRef.I8
            or TypeRef.I16
            or TypeRef.I32
            or TypeRef.I64
            or TypeRef.I128
            or TypeRef.U8
            or TypeRef.U16
            or TypeRef.U32
            or TypeRef.U64
            or TypeRef.U128
            or TypeRef.F32
            or TypeRef.F64
            or TypeRef.Char;
    }

    /// <summary>判断类型是否可以作为值类型。</summary>
    public static bool IsValueType(TypeRef type)
    {
        return type != TypeRef.Void && IsValid(type);
    }

    /// <summary>判断是否为固定宽度整数类型。</summary>
    public static bool IsFixedInteger(TypeRef type)
    {
        return type is TypeRef.I8
            or TypeRef.I16
            or TypeRef.I32
            or TypeRef.I64
            or TypeRef.I128
            or TypeRef.U8
            or TypeRef.U16
            or TypeRef.U32
            or TypeRef.U64
            or TypeRef.U128;
    }

    /// <summary>判断是否为整数类型（int 或固定宽度整数）。</summary>
    public static bool IsInteger(TypeRef type)
    {
        return type == TypeRef.Int || IsFixedInteger(type);
    }

    /// <summary>判断是否为无符号整数类型。</summary>
    public static bool IsUnsignedInteger(TypeRef type)
    {
        return type is TypeRef.U8
            or TypeRef.U16
            or TypeRef.U32
            or TypeRef.U64
            or TypeRef.U128;
    }

    /// <summary>判断是否为有符号整数类型。</summary>
    public static bool IsSignedInteger(TypeRef type)
    {
        return type == TypeRef.Int ||
               (IsFixedInteger(type) && !IsUnsignedInteger(type));
    }

    /// <summary>判断是否为浮点类型。</summary>
    public static bool IsFloat(TypeRef type)
    {
        return type is TypeRef.Real
            or TypeRef.F32
            or TypeRef.F64;
    }

    /// <summary>判断是否为数值类型。</summary>
    public static bool IsNumeric(TypeRef type)
    {
        return IsInteger(type) || IsFloat(type);
    }

    /// <summary>判断是否为允许显式转换的目标类型。</summary>
    public static bool IsCastTarget(TypeRef type)
    {
        return IsNumeric(type) || type == TypeRef.Char;
    }

    /// <summary>
    /// 判断是否允许显式转换。数值类型之间可以互相转换；
    /// char 只与整数类型互相转换。
    /// </summary>
    public static bool CanExplicitConvert(TypeRef from, TypeRef to)
    {
        if (from == to)
        {
            return IsCastTarget(from);
        }

        if (IsNumeric(from) && IsNumeric(to))
        {
            return true;
        }

        return (from == TypeRef.Char && IsInteger(to)) ||
               (to == TypeRef.Char && IsInteger(from));
    }

    /// <summary>
    /// 取得固定宽度整数的范围。
    /// int 是任意精度整数，不在此范围内，返回 false。
    /// </summary>
    public static bool TryGetFixedIntegerRange(
        TypeRef type,
        out BigInteger min,
        out BigInteger max)
    {
        if (!IsFixedInteger(type))
        {
            min = BigInteger.Zero;
            max = BigInteger.Zero;
            return false;
        }

        int bits = GetFixedIntegerBits(type);
        BigInteger limit = BigInteger.One << bits;

        if (IsUnsignedInteger(type))
        {
            min = BigInteger.Zero;
            max = limit - BigInteger.One;
        }
        else
        {
            BigInteger signedLimit = BigInteger.One << (bits - 1);
            min = -signedLimit;
            max = signedLimit - BigInteger.One;
        }

        return true;
    }

    /// <summary>取得固定宽度整数的位宽；非固定宽度整数抛出异常。</summary>
    public static int GetFixedIntegerBits(TypeRef type)
    {
        return type switch
        {
            TypeRef.I8 or TypeRef.U8 => 8,
            TypeRef.I16 or TypeRef.U16 => 16,
            TypeRef.I32 or TypeRef.U32 => 32,
            TypeRef.I64 or TypeRef.U64 => 64,
            TypeRef.I128 or TypeRef.U128 => 128,
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "不是固定宽度整数类型。")
        };
    }

    /// <summary>判断一个值是否为合法的 Unicode 标量值。</summary>
    public static bool IsValidUnicodeScalar(int codePoint)
    {
        return codePoint >= 0 &&
               codePoint <= MaxUnicodeCodePoint &&
               !(codePoint >= 0xD800 && codePoint <= 0xDFFF);
    }

    /// <summary>返回源码和汇编中使用的类型关键字。</summary>
    public static string ToKeyword(TypeRef type)
    {
        return type switch
        {
            TypeRef.Int => "int",
            TypeRef.Real => "real",
            TypeRef.Bool => "bool",
            TypeRef.String => "string",
            TypeRef.Void => "void",
            TypeRef.I8 => "i8",
            TypeRef.I16 => "i16",
            TypeRef.I32 => "i32",
            TypeRef.I64 => "i64",
            TypeRef.I128 => "i128",
            TypeRef.U8 => "u8",
            TypeRef.U16 => "u16",
            TypeRef.U32 => "u32",
            TypeRef.U64 => "u64",
            TypeRef.U128 => "u128",
            TypeRef.F32 => "f32",
            TypeRef.F64 => "f64",
            TypeRef.Char => "char",
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "未知的类型。")
        };
    }

    /// <summary>尝试解析类型关键字；区分大小写。</summary>
    public static bool TryParseKeyword(string? text, out TypeRef type)
    {
        switch (text)
        {
            case "int":
                type = TypeRef.Int;
                return true;

            case "real":
                type = TypeRef.Real;
                return true;

            case "bool":
                type = TypeRef.Bool;
                return true;

            case "string":
                type = TypeRef.String;
                return true;

            case "void":
                type = TypeRef.Void;
                return true;

            case "i8":
                type = TypeRef.I8;
                return true;

            case "i16":
                type = TypeRef.I16;
                return true;

            case "i32":
                type = TypeRef.I32;
                return true;

            case "i64":
                type = TypeRef.I64;
                return true;

            case "i128":
                type = TypeRef.I128;
                return true;

            case "u8":
                type = TypeRef.U8;
                return true;

            case "u16":
                type = TypeRef.U16;
                return true;

            case "u32":
                type = TypeRef.U32;
                return true;

            case "u64":
                type = TypeRef.U64;
                return true;

            case "u128":
                type = TypeRef.U128;
                return true;

            case "f32":
                type = TypeRef.F32;
                return true;

            case "f64":
                type = TypeRef.F64;
                return true;

            case "char":
                type = TypeRef.Char;
                return true;

            default:
                type = default;
                return false;
        }
    }
}
