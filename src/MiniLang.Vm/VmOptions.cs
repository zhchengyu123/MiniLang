using System.IO;

namespace MiniLang.Vm;

/// <summary>
/// 虚拟机执行选项。
/// </summary>
public sealed class VmOptions
{
    /// <summary>默认最大调用帧数（包含入口函数）。</summary>
    public const int DefaultMaxCallDepth = 4096;

    /// <summary>默认操作数栈最大元素数。</summary>
    public const int DefaultMaxOperandStack = 100_000;

    /// <summary>默认最大执行指令数。</summary>
    public const long DefaultMaxSteps = 10_000_000;

    /// <summary>默认单个数组的最大元素数量。</summary>
    public const int DefaultMaxArrayLength = 1_000_000;

    /// <summary>程序 print 输出写入的文本写入器。</summary>
    public TextWriter Output { get; init; } = Console.Out;

    /// <summary>是否输出逐指令执行跟踪。</summary>
    public bool Trace { get; init; }

    /// <summary>
    /// 跟踪输出写入器。Trace 为 true 且该值为 null 时使用 Console.Error。
    /// </summary>
    public TextWriter? TraceWriter { get; init; }

    /// <summary>
    /// 最大同时活动的函数调用帧数（包含入口函数）。
    /// null 表示不限制；默认 4096。
    /// </summary>
    public int? MaxCallDepth { get; init; } = DefaultMaxCallDepth;

    /// <summary>
    /// 共享操作数栈最多容纳的值数量。
    /// null 表示不限制；默认 100000。
    /// </summary>
    public int? MaxOperandStack { get; init; } = DefaultMaxOperandStack;

    /// <summary>
    /// 允许执行的最大指令数；null 表示不限制。
    /// 默认 10000000。
    /// </summary>
    public long? MaxSteps { get; init; } = DefaultMaxSteps;

    /// <summary>
    /// 单个数组最多容纳的元素数量；null 表示不限制。
    /// 默认 1000000。
    /// </summary>
    public int? MaxArrayLength { get; init; } = DefaultMaxArrayLength;
}
