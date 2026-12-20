namespace MiniLang.Numerics;

/// <summary>
/// 数值运算的运行时错误。
///
/// 用于：
/// - 非有限实数转换为 int；
/// - 超出实现资源限制的指数对齐、缩放或幂运算。
/// </summary>
public sealed class BigRealException : Exception
{
    public BigRealException(string message)
        : base(message)
    {
    }
}
