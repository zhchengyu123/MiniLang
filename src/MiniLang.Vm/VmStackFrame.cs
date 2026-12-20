using MiniLang.Core;

namespace MiniLang.Vm;

/// <summary>
/// 运行时错误发生时的活动调用帧快照。
/// </summary>
public sealed record VmStackFrame(
    string FunctionName,
    int InstructionIndex,
    SourceLocation? Location);
