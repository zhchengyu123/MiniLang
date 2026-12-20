using MiniLang.Core;

namespace MiniLang.Vm;

/// <summary>注册到调用帧上的延迟调用：目标函数值和注册时求值的实参。</summary>
internal sealed class DeferredCall
{
    public DeferredCall(
        FunctionValue target,
        Value[] arguments)
    {
        Target = target;
        Arguments = arguments;
    }

    public FunctionValue Target { get; }

    public Value[] Arguments { get; }
}
