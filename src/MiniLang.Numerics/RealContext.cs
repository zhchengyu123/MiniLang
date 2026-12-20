namespace MiniLang.Numerics;

/// <summary>
/// 实数运算上下文。
///
/// 当前版本只包含有效十进制数字位数；舍入模式固定为 round-half-even。
/// 模块的精度设置会转换为一个 RealContext，供所有 real 运算使用。
/// </summary>
public sealed class RealContext
{
    /// <summary>默认有效十进制数字位数。</summary>
    public const int DefaultPrecision = 50;

    /// <summary>有效十进制数字位数。</summary>
    public int Precision { get; }

    /// <summary>
    /// 创建实数运算上下文。
    /// </summary>
    /// <param name="precision">有效十进制数字位数，必须大于 0。</param>
    public RealContext(int precision)
    {
        if (precision <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(precision),
                precision,
                "精度必须是正整数。");
        }

        Precision = precision;
    }

    /// <summary>默认上下文：50 位有效十进制数字。</summary>
    public static RealContext Default { get; } = new(DefaultPrecision);

    public override string ToString()
    {
        return "RealContext(Precision=" + Precision + ")";
    }
}
