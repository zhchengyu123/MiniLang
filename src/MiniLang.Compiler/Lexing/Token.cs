using MiniLang.Core;

namespace MiniLang.Compiler.Lexing;

/// <summary>
/// 一个词法单元。Text 保存原始词素；
/// 字符串字面量的解码内容保存在 StringValue 中，
/// 数字字面量的固定宽度类型保存在 LiteralType 中，
/// char 字面量的 Unicode 标量码点保存在 CharValue 中。
/// </summary>
internal readonly record struct Token(
    TokenKind Kind,
    string Text,
    SourceLocation Location,
    string? StringValue = null,
    TypeRef? LiteralType = null,
    int? CharValue = null);
