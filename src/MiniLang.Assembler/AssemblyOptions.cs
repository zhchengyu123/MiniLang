namespace MiniLang.Assembler;

/// <summary>汇编 .mlasm 源文本时使用的选项。</summary>
public sealed class AssemblyOptions
{
    /// <summary>用于诊断消息的 .mlasm 文件路径。</summary>
    public string FilePath { get; init; } = "<assembly>";
}
