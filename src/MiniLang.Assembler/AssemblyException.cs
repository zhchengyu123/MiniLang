namespace MiniLang.Assembler;

/// <summary>
/// .mlasm 汇编错误。
/// Message 已格式化为 path:line:column: error: message。
/// </summary>
public sealed class AssemblyException : Exception
{
    public AssemblyException(
        string filePath,
        int line,
        int column,
        string message)
        : base(
            filePath + ":" + line + ":" + column +
            ": error: " + message)
    {
        FilePath = filePath;
        Line = line;
        Column = column;
        ErrorMessage = message;
    }

    public string FilePath { get; }

    public int Line { get; }

    public int Column { get; }

    /// <summary>不含位置前缀的错误消息。</summary>
    public string ErrorMessage { get; }
}
