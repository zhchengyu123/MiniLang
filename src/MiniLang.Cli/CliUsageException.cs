namespace MiniLang.Cli;

/// <summary>命令行参数或命令格式错误。</summary>
internal sealed class CliUsageException : Exception
{
    public CliUsageException(string message)
        : base(message)
    {
    }
}
