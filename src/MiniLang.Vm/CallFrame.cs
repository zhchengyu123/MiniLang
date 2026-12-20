using MiniLang.Core;
using MiniLang.Core.Bytecode;

namespace MiniLang.Vm;

/// <summary>
/// 虚拟机调用帧：保存函数、环境、指令位置以及与返回/展开相关的状态。
/// </summary>
internal sealed class CallFrame
{
    public CallFrame(
        int functionId,
        FunctionInfo function,
        FunctionEnvironment environment,
        int stackBase)
    {
        FunctionId = functionId;
        Function = function;
        Environment = environment;
        StackBase = stackBase;
    }

    public int FunctionId { get; }

    public FunctionInfo Function { get; }

    public FunctionEnvironment Environment { get; }

    public int StackBase { get; }

    public int InstructionIndex { get; set; }

    public List<DeferredCall> DeferredCalls { get; } = new();

    public bool PendingReturn { get; set; }

    public bool PendingReturnVoid { get; set; }

    public Value PendingReturnValue { get; set; }

    public bool IsUnwinding { get; set; }

    public bool IsDeferredInvocation { get; set; }

    public bool DeferPhaseStarted { get; set; }

    public int NextDeferredIndex { get; set; } = -1;
}
