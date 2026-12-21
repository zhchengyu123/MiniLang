using System.Text;
using MiniLang.Core;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Lexing;

/// <summary>
/// MiniLang 源语言词法分析器。
///
/// 支持：
/// - Unicode 字母/数字和下划线组成的标识符（源码不允许 '$'）；
/// - 十进制整数、带小数或指数的实数及其固定宽度类型后缀；
/// - 双引号字符串、单引号 char 字面量和相关转义；
/// - // 行注释和 /* ... */ 块注释。
/// </summary>
internal sealed class Lexer
{
    private static readonly Dictionary<string, TokenKind> Keywords =
        new(StringComparer.Ordinal)
        {
            ["var"] = TokenKind.Var,
            ["fn"] = TokenKind.Fn,
            ["if"] = TokenKind.If,
            ["else"] = TokenKind.Else,
            ["while"] = TokenKind.While,
            ["for"] = TokenKind.For,
            ["return"] = TokenKind.Return,
            ["defer"] = TokenKind.Defer,
            ["noPanic"] = TokenKind.NoPanic,
            ["break"] = TokenKind.Break,
            ["continue"] = TokenKind.Continue,
            ["true"] = TokenKind.True,
            ["false"] = TokenKind.False,
            ["typeof"] = TokenKind.TypeOf,
            ["import"] = TokenKind.Import,
            ["Result"] = TokenKind.ResultType,
            ["struct"] = TokenKind.Struct,
            ["class"] = TokenKind.Class,
            ["new"] = TokenKind.New,
            ["null"] = TokenKind.Null,
            ["this"] = TokenKind.This,
        };

    private readonly string _source;
    private readonly string _filePath;
    private int _position;
    private int _line = 1;
    private int _column = 1;

    public Lexer(string source, string filePath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filePath);

        _source = source;
        _filePath = filePath;
    }

    /// <summary>把整个源文本转换为词法单元列表（末尾包含 EOF）。</summary>
    public List<Token> Tokenize()
    {
        var tokens = new List<Token>();

        // UTF-8 文件可能带 BOM；若调用者没有剥离，这里作为一个前缀字符跳过。
        if (_source.Length > 0 && _source[0] == '\uFEFF')
        {
            Advance();
        }

        while (true)
        {
            SkipTrivia();

            SourceLocation start = CurrentLocation;
            if (IsAtEnd)
            {
                tokens.Add(new Token(
                    TokenKind.EndOfFile,
                    string.Empty,
                    start));
                break;
            }

            char current = Peek();
            Token token;

            if (IsIdentifierStart(current))
            {
                token = ReadIdentifier(start);
            }
            else if (IsDigit(current))
            {
                token = ReadNumber(start);
            }
            else if (current == '.')
            {
                if (!IsDigit(Peek(1)))
                {
                    token = ReadOperator(start);
                }
                else
                {
                    token = ReadNumber(start);
                }
            }
            else if (current == '"')
            {
                token = ReadString(start);
            }
            else if (current == '\'')
            {
                token = ReadCharLiteral(start);
            }
            else
            {
                token = ReadOperator(start);
            }

            tokens.Add(token);
        }

        return tokens;
    }

    private SourceLocation CurrentLocation =>
        new(_filePath, _line, _column, _position);

    private bool IsAtEnd => _position >= _source.Length;

    private char Peek(int offset = 0)
    {
        int position = _position + offset;
        return position < _source.Length
            ? _source[position]
            : '\0';
    }

    private char Advance()
    {
        char current = _source[_position++];

        if (current == '\r')
        {
            if (_position < _source.Length && _source[_position] == '\n')
            {
                _position++;
            }

            _line++;
            _column = 1;
        }
        else if (current == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }

        return current;
    }

    private void SkipTrivia()
    {
        while (!IsAtEnd)
        {
            char current = Peek();

            if (char.IsWhiteSpace(current))
            {
                Advance();
                continue;
            }

            if (current == '/' && Peek(1) == '/')
            {
                Advance();
                Advance();

                while (!IsAtEnd && Peek() != '\r' && Peek() != '\n')
                {
                    Advance();
                }

                continue;
            }

            if (current == '/' && Peek(1) == '*')
            {
                SourceLocation start = CurrentLocation;
                Advance();
                Advance();

                bool closed = false;
                while (!IsAtEnd)
                {
                    if (Peek() == '*' && Peek(1) == '/')
                    {
                        Advance();
                        Advance();
                        closed = true;
                        break;
                    }

                    Advance();
                }

                if (!closed)
                {
                    throw Error(start, "块注释没有结束。");
                }

                continue;
            }

            break;
        }
    }

    private Token ReadIdentifier(SourceLocation start)
    {
        Advance();

        while (!IsAtEnd && IsIdentifierPart(Peek()))
        {
            Advance();
        }

        string text = _source.Substring(
            start.Offset,
            _position - start.Offset);

        TokenKind kind;

        if (Keywords.TryGetValue(text, out TokenKind keyword))
        {
            kind = keyword;
        }
        else if (TypeRefInfo.TryParseKeyword(text, out _))
        {
            kind = TokenKind.TypeKeyword;
        }
        else
        {
            kind = TokenKind.Identifier;
        }

        return new Token(kind, text, start);
    }

    private Token ReadNumber(SourceLocation start)
    {
        bool isReal = false;

        if (Peek() == '.')
        {
            isReal = true;
            Advance();
            ReadDigits();
        }
        else
        {
            ReadDigits();

            if (Peek() == '.')
            {
                isReal = true;
                Advance();
                ReadDigits();
            }
        }

        if (Peek() == 'e' || Peek() == 'E')
        {
            SourceLocation exponentLocation = CurrentLocation;
            ReadExponent(exponentLocation);
            isReal = true;
        }

        int numericEnd = _position;
        TypeRef? literalType = null;

        if (!IsAtEnd && IsIdentifierStart(Peek()))
        {
            SourceLocation suffixLocation = CurrentLocation;
            int suffixStart = _position;

            while (!IsAtEnd && IsIdentifierPart(Peek()))
            {
                Advance();
            }

            string suffix = _source.Substring(
                suffixStart,
                _position - suffixStart);

            if (!TypeRefInfo.TryParseKeyword(
                    suffix,
                    out TypeRef suffixType) ||
                (!TypeRefInfo.IsFixedInteger(suffixType) &&
                 suffixType != TypeRef.Int &&
                 suffixType != TypeRef.F32 &&
                 suffixType != TypeRef.F64 &&
                 suffixType != TypeRef.Real))
            {
                throw Error(
                    suffixLocation,
                    "无效的数值字面量后缀 '" + suffix + "'。");
            }

            if (TypeRefInfo.IsInteger(suffixType))
            {
                if (isReal)
                {
                    throw Error(
                        suffixLocation,
                        "带小数点或指数的数值不能使用整数后缀 '" +
                        suffix + "'。");
                }
            }
            else
            {
                isReal = true;
            }

            literalType = suffixType;
        }

        string text = _source.Substring(
            start.Offset,
            numericEnd - start.Offset);

        return new Token(
            isReal ? TokenKind.RealLiteral : TokenKind.IntegerLiteral,
            text,
            start,
            LiteralType: literalType);
    }

    private void ReadExponent(SourceLocation exponentLocation)
    {
        Advance();

        if (!IsAtEnd && (Peek() == '+' || Peek() == '-'))
        {
            Advance();
        }

        if (!IsDigit(Peek()))
        {
            throw Error(exponentLocation, "指数部分缺少数字。");
        }

        ReadDigits();
    }

    private void ReadDigits()
    {
        while (!IsAtEnd && IsDigit(Peek()))
        {
            Advance();
        }
    }

    private Token ReadString(SourceLocation start)
    {
        Advance(); // 开头的双引号
        var builder = new StringBuilder();

        while (true)
        {
            if (IsAtEnd)
            {
                throw Error(start, "字符串字面量没有结束。");
            }

            char current = Peek();

            if (current == '"')
            {
                Advance();
                break;
            }

            if (current == '\r' || current == '\n')
            {
                throw Error(
                    CurrentLocation,
                    "字符串字面量不能直接包含换行。");
            }

            if (current == '\\')
            {
                ReadEscape(builder);
                continue;
            }

            builder.Append(current);
            Advance();
        }

        string text = _source.Substring(
            start.Offset,
            _position - start.Offset);

        return new Token(
            TokenKind.StringLiteral,
            text,
            start,
            builder.ToString());
    }

    private Token ReadCharLiteral(SourceLocation start)
    {
        Advance(); // 开头的单引号
        var builder = new StringBuilder();
        bool closed = false;

        while (!IsAtEnd)
        {
            char current = Peek();

            if (current == '\'')
            {
                Advance();
                closed = true;
                break;
            }

            if (current == '\r' || current == '\n')
            {
                throw Error(
                    CurrentLocation,
                    "字符字面量不能直接包含换行。");
            }

            if (current == '\\')
            {
                ReadEscape(builder);
                continue;
            }

            builder.Append(current);
            Advance();
        }

        if (!closed)
        {
            throw Error(start, "字符字面量没有结束。");
        }

        string value = builder.ToString();

        if (value.Length == 0 ||
            !Rune.TryGetRuneAt(value, 0, out Rune rune) ||
            rune.Utf16SequenceLength != value.Length)
        {
            throw Error(
                start,
                "字符字面量必须包含恰好一个 Unicode 字符。");
        }

        string text = _source.Substring(
            start.Offset,
            _position - start.Offset);

        return new Token(
            TokenKind.CharLiteral,
            text,
            start,
            CharValue: rune.Value);
    }

    private void ReadEscape(StringBuilder builder)
    {
        SourceLocation escapeLocation = CurrentLocation;
        Advance(); // 反斜杠

        if (IsAtEnd)
        {
            throw Error(escapeLocation, "转义序列不完整。");
        }

        char escaped = Advance();

        switch (escaped)
        {
            case '"':
                builder.Append('"');
                return;

            case '\'':
                builder.Append('\'');
                return;

            case '\\':
                builder.Append('\\');
                return;

            case 'n':
                builder.Append('\n');
                return;

            case 'r':
                builder.Append('\r');
                return;

            case 't':
                builder.Append('\t');
                return;

            case 'u':
                ReadUnicodeEscape(builder, escapeLocation);
                return;

            default:
                throw Error(
                    escapeLocation,
                    "未知的转义序列 '\\" + escaped + "'。");
        }
    }

    private void ReadUnicodeEscape(
        StringBuilder builder,
        SourceLocation escapeLocation)
    {
        int value = 0;

        for (int index = 0; index < 4; index++)
        {
            char digit = Peek();

            if (!IsHexDigit(digit))
            {
                throw Error(
                    escapeLocation,
                    "\\u 转义需要 4 个十六进制数字。");
            }

            value = value * 16 + HexValue(digit);
            Advance();
        }

        builder.Append((char)value);
    }

    private Token ReadOperator(SourceLocation start)
    {
        char current = Peek();
        Advance();

        switch (current)
        {
            case '+':
                return MakeToken(TokenKind.Plus, start);

            case '-':
                if (Peek() == '>')
                {
                    Advance();
                    return MakeToken(TokenKind.Arrow, start);
                }

                return MakeToken(TokenKind.Minus, start);

            case '*':
                if (Peek() == '*')
                {
                    Advance();
                    return MakeToken(TokenKind.StarStar, start);
                }

                return MakeToken(TokenKind.Star, start);

            case '/':
                return MakeToken(TokenKind.Slash, start);

            case '%':
                return MakeToken(TokenKind.Percent, start);

            case '=':
                if (Peek() == '=')
                {
                    Advance();
                    return MakeToken(TokenKind.EqualEqual, start);
                }

                return MakeToken(TokenKind.Equal, start);

            case '!':
                if (Peek() == '=')
                {
                    Advance();
                    return MakeToken(TokenKind.BangEqual, start);
                }

                return MakeToken(TokenKind.Bang, start);

            case '<':
                if (Peek() == '=')
                {
                    Advance();
                    return MakeToken(TokenKind.LessEqual, start);
                }

                return MakeToken(TokenKind.Less, start);

            case '>':
                if (Peek() == '=')
                {
                    Advance();
                    return MakeToken(TokenKind.GreaterEqual, start);
                }

                return MakeToken(TokenKind.Greater, start);

            case '&':
                if (Peek() == '&')
                {
                    Advance();
                    return MakeToken(TokenKind.AndAnd, start);
                }

                throw Error(start, "单个 '&' 不是合法运算符。");

            case '|':
                if (Peek() == '|')
                {
                    Advance();
                    return MakeToken(TokenKind.OrOr, start);
                }

                throw Error(start, "单个 '|' 不是合法运算符。");

            case '.':
                return MakeToken(TokenKind.Dot, start);

            case '(':
                return MakeToken(TokenKind.LeftParen, start);

            case ')':
                return MakeToken(TokenKind.RightParen, start);

            case '[':
                return MakeToken(TokenKind.LeftBracket, start);

            case ']':
                return MakeToken(TokenKind.RightBracket, start);

            case '{':
                return MakeToken(TokenKind.LeftBrace, start);

            case '}':
                return MakeToken(TokenKind.RightBrace, start);

            case ',':
                return MakeToken(TokenKind.Comma, start);

            case ':':
                return MakeToken(TokenKind.Colon, start);

            case ';':
                return MakeToken(TokenKind.Semicolon, start);

            default:
                throw Error(
                    start,
                    "无法识别的字符 '" + current + "'。");
        }
    }

    private Token MakeToken(TokenKind kind, SourceLocation start)
    {
        string text = _source.Substring(
            start.Offset,
            _position - start.Offset);

        return new Token(kind, text, start);
    }

    private static bool IsIdentifierStart(char value)
    {
        return char.IsLetter(value) || value == '_';
    }

    private static bool IsIdentifierPart(char value)
    {
        return char.IsLetterOrDigit(value) || value == '_';
    }

    private static bool IsDigit(char value)
    {
        return value >= '0' && value <= '9';
    }

    private static bool IsHexDigit(char value)
    {
        return (value >= '0' && value <= '9') ||
               (value >= 'a' && value <= 'f') ||
               (value >= 'A' && value <= 'F');
    }

    private static int HexValue(char value)
    {
        if (value >= '0' && value <= '9')
        {
            return value - '0';
        }

        if (value >= 'a' && value <= 'f')
        {
            return value - 'a' + 10;
        }

        return value - 'A' + 10;
    }

}
