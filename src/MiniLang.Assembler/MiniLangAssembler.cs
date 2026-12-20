namespace MiniLang.Assembler;

/// <summary>.mlasm 文本汇编器。</summary>
public static class MiniLangAssembler
{
    /// <summary>
    /// 把 .mlasm 文本汇编为字节码模块。
    /// </summary>
    public static Core.Bytecode.BytecodeModule Assemble(
        string source,
        AssemblyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        AssemblyOptions actualOptions =
            options ?? new AssemblyOptions();
        string filePath = string.IsNullOrEmpty(
            actualOptions.FilePath)
            ? "<assembly>"
            : actualOptions.FilePath;

        return new AssemblyParser(source, filePath).Parse();
    }
}
