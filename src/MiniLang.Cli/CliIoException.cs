namespace MiniLang.Cli;

/// <summary>CLI 文件读写或文本解码错误。</summary>
internal sealed class CliIoException : Exception
{
    public CliIoException(string message)
        : base(message)
    {
    }
}
