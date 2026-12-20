namespace MiniLang.Numerics;

/// <summary>
/// 任意精度实数的种类。
/// 数值与 .mlbc 模块格式中的真实值类型编码保持一致。
/// </summary>
public enum BigRealKind
{
    /// <summary>有限值。</summary>
    Finite = 0,

    /// <summary>非数字。</summary>
    NaN = 1,

    /// <summary>正无穷。</summary>
    PositiveInfinity = 2,

    /// <summary>负无穷。</summary>
    NegativeInfinity = 3
}
