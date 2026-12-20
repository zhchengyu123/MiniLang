using MiniLang.Core;
using MiniLang.Compiler.Lexing;

namespace MiniLang.Compiler.Diagnostics;

/// <summary>
/// 编译器统一的错误构造与类型名格式化入口。
/// 词法、语法、模块加载和语义分析都通过这里创建 CompileException。
/// </summary>
internal static class CompilerDiagnostics
{
    public static CompileException Error(
        SourceLocation location,
        string message)
    {
        return new CompileException(location, message);
    }

    public static CompileException Error(
        Token token,
        string message)
    {
        return new CompileException(token.Location, message);
    }

    public static string TypeName(TypeRef type)
    {
        return TypeRefInfo.IsValid(type)
            ? TypeRefInfo.ToKeyword(type)
            : "<未知类型>";
    }
}
