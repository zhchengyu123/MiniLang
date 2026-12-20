using MiniLang.Core;

namespace MiniLang.Vm;

/// <summary>一次语言级 panic 的快照，用于恢复或生成最终运行时错误。</summary>
internal sealed record PanicState(
    PanicValue Value,
    SourceLocation? Location,
    string? FunctionName,
    int? InstructionIndex,
    IReadOnlyList<VmStackFrame> CallStack);
