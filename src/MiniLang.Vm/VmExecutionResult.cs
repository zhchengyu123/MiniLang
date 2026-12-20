namespace MiniLang.Vm;

/// <summary>
/// 一次正常结束的 VM 执行的结果。
/// </summary>
public sealed class VmExecutionResult
{
    public VmExecutionResult(long stepCount)
    {
        StepCount = stepCount;
    }

    /// <summary>执行的字节码指令总数。</summary>
    public long StepCount { get; }
}
