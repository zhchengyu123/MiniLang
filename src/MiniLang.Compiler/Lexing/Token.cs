using MiniLang.Core;

namespace MiniLang.Compiler.Lexing;

/// <summary>
/// 一个词法单元。Text 保存原始词素；
/// 字符串字面量的解码内容保存在 StringValue 中。
/// </summary>
internal readonly record struct Token(
    TokenKind Kind,
    string Text,
    SourceLocation Location,
    string? StringValue = null);
