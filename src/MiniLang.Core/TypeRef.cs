namespace MiniLang.Core;

/// <summary>
/// 语言中的静态类型。
///
/// 数值与 .mlbc 模块格式中的类型编码保持一致：
/// 0 = int，1 = real，2 = bool，3 = string，4 = void，
/// 5-17 = 固定宽度类型和 char。
/// </summary>
public enum TypeRef
{
    /// <summary>任意精度有符号整数。</summary>
    Int = 0,

    /// <summary>任意精度十进制浮点数。</summary>
    Real = 1,

    /// <summary>布尔值。</summary>
    Bool = 2,

    /// <summary>不可变字符串。</summary>
    String = 3,

    /// <summary>无值；只能用于函数返回类型。</summary>
    Void = 4,

    /// <summary>8 位有符号整数。</summary>
    I8 = 5,

    /// <summary>16 位有符号整数。</summary>
    I16 = 6,

    /// <summary>32 位有符号整数。</summary>
    I32 = 7,

    /// <summary>64 位有符号整数。</summary>
    I64 = 8,

    /// <summary>128 位有符号整数。</summary>
    I128 = 9,

    /// <summary>8 位无符号整数。</summary>
    U8 = 10,

    /// <summary>16 位无符号整数。</summary>
    U16 = 11,

    /// <summary>32 位无符号整数。</summary>
    U32 = 12,

    /// <summary>64 位无符号整数。</summary>
    U64 = 13,

    /// <summary>128 位无符号整数。</summary>
    U128 = 14,

    /// <summary>IEEE 754 单精度浮点数。</summary>
    F32 = 15,

    /// <summary>IEEE 754 双精度浮点数。</summary>
    F64 = 16,

    /// <summary>Unicode 标量值（字符）。</summary>
    Char = 17
}
