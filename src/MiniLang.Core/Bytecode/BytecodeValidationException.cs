namespace MiniLang.Core.Bytecode;

/// <summary>
/// 内存中的字节码模块违反结构或引用规则。
/// </summary>
public sealed class BytecodeValidationException : BytecodeException
{
    public BytecodeValidationException(string message)
        : base(message)
    {
    }
}
