namespace MiniLang.Assembler;

internal enum AssemblyTokenKind
{
    Identifier,
    Directive,
    Number,
    String,
    Plus,
    Minus,
    Colon,
    Comma,
    LeftParen,
    RightParen,
    LeftBracket,
    RightBracket,
    Semicolon,
    Equals,
    Arrow,
    Less,
    Greater,
    EndOfLine
}

internal readonly record struct AssemblyToken(
    AssemblyTokenKind Kind,
    string Text,
    int Column,
    string? StringValue = null);

internal sealed record AssemblySourceLine(
    int LineNumber,
    IReadOnlyList<AssemblyToken> Tokens);
