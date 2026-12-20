namespace MiniLang.Core;

/// <summary>
/// 语言中的静态类型。
///
/// 数值与 .mlbc 模块格式中的类型编码保持一致：
/// 0 = int，1 = real，2 = bool，3 = string，4 = void。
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
    Void = 4
}
