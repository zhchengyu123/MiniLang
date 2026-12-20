using MiniLang.Numerics;

namespace MiniLang.Compiler;

/// <summary>
/// 编译一个 .ml 源文件时使用的选项。
/// </summary>
public sealed class CompileOptions
{
    /// <summary>
    /// 模块级实数精度（有效十进制数字位数）。
    /// </summary>
    public int Precision { get; init; } = RealContext.DefaultPrecision;

    /// <summary>
    /// 源文件路径；用于诊断、调试信息和运行时错误位置。
    /// </summary>
    public string FilePath { get; init; } = "<source>";

    /// <summary>
    /// 是否在字节码模块中写入源码调试信息。
    /// </summary>
    public bool IncludeDebugInfo { get; init; } = true;
}
