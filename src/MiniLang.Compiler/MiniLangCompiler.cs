using MiniLang.Core.Bytecode;
using MiniLang.Compiler.CodeGeneration;
using MiniLang.Compiler.Lexing;
using MiniLang.Compiler.Semantics;
using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler;

/// <summary>
/// MiniLang 源语言编译器的公开入口。
/// </summary>
public static class MiniLangCompiler
{
    /// <summary>
    /// 将 .ml 源码编译为字节码模块。
    /// </summary>
    /// <param name="source">完整的源文本。</param>
    /// <param name="options">可选的编译选项。</param>
    public static BytecodeModule Compile(
        string source,
        CompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        CompileOptions normalized = NormalizeOptions(options);

        var lexer = new Lexer(source, normalized.FilePath);
        List<Token> tokens = lexer.Tokenize();

        var parser = new Parser(tokens);
        CompilationUnit unit = parser.ParseCompilationUnit();

        var binder = new Binder(unit, normalized);
        binder.Bind();

        var codeGenerator = new CodeGenerator(binder, normalized);
        return codeGenerator.Generate();
    }

    private static CompileOptions NormalizeOptions(
        CompileOptions? options)
    {
        CompileOptions sourceOptions = options ?? new CompileOptions();

        if (sourceOptions.Precision <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                sourceOptions.Precision,
                "编译精度必须是正整数。");
        }

        string filePath = string.IsNullOrEmpty(sourceOptions.FilePath)
            ? "<source>"
            : sourceOptions.FilePath;

        return new CompileOptions
        {
            Precision = sourceOptions.Precision,
            FilePath = filePath,
            IncludeDebugInfo = sourceOptions.IncludeDebugInfo
        };
    }
}
