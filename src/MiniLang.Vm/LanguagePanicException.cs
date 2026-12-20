namespace MiniLang.Vm;

/// <summary>虚拟机内部用于启动语言级 panic 展开的控制流异常。</summary>
internal sealed class LanguagePanicException : Exception
{
    public LanguagePanicException(PanicState state)
        : base(state.Value.Message)
    {
        State = state;
    }

    public PanicState State { get; }
}
