using System.IO;

namespace MiniLang.Vm;

/// <summary>
/// 虚拟机执行选项。
/// </summary>
public sealed class VmOptions
{
    /// <summary>程序 print 输出写入的文本写入器。</summary>
    public TextWriter Output { get; init; } = Console.Out;

    /// <summary>是否输出逐指令执行跟踪。</summary>
    public bool Trace { get; init; }

    /// <summary>
    /// 跟踪输出写入器。Trace 为 true 且该值为 null 时使用 Console.Error。
    /// </summary>
    public TextWriter? TraceWriter { get; init; }

    /// <summary>
    /// 允许执行的最大指令数；null 表示不限制。
    /// </summary>
    public long? MaxSteps { get; init; }
}
