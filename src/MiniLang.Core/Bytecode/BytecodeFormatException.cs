namespace MiniLang.Core.Bytecode;

/// <summary>
/// .mlbc 二进制字节流格式错误。
/// Offset 是可选的文件字节偏移。
/// </summary>
public sealed class BytecodeFormatException : BytecodeException
{
    public BytecodeFormatException(string message, long? offset = null)
        : base(offset.HasValue
            ? message + "（字节偏移 " + offset.Value + "）"
            : message)
    {
        Offset = offset;
    }

    /// <summary>出错位置距离文件开头的字节数。</summary>
    public long? Offset { get; }
}
