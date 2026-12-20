namespace MiniLang.Core.Bytecode;

/// <summary>
/// 字节码格式、校验和执行相关的异常基类。
/// </summary>
public class BytecodeException : Exception
{
    public BytecodeException(string message)
        : base(message)
    {
    }

    public BytecodeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
