using MiniLang.Core;

namespace MiniLang.Compiler;

/// <summary>
/// 词法、语法或语义错误。
/// Location 指出源文件中的位置；Message 是已经格式化好的诊断文本。
/// </summary>
public sealed class CompileException : Exception
{
    public CompileException(SourceLocation location, string message)
        : base(location.ToString() + ": error: " + message)
    {
        Location = location;
        ErrorMessage = message;
    }

    /// <summary>错误发生的源码位置。</summary>
    public SourceLocation Location { get; }

    /// <summary>不含位置前缀的错误消息。</summary>
    public string ErrorMessage { get; }
}
