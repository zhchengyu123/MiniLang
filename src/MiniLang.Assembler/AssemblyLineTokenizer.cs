using System.Text;

namespace MiniLang.Assembler;

/// <summary>
/// 对一行 .mlasm 文本做词法分析。
/// 支持分号行注释、双引号字符串及转义、十进制数字、
/// .指令、标识符和标点。
/// </summary>
internal static class AssemblyLineTokenizer
{
    public static List<AssemblyToken> Tokenize(
        string line,
        string filePath,
        int lineNumber)
    {
        var tokens = new List<AssemblyToken>();
        int position = 0;
        int bracketDepth = 0;

        while (position < line.Length)
        {
            char current = line[position];

            if (char.IsWhiteSpace(current))
            {
                position++;
                continue;
            }

            int column = position + 1;

            if (current == ';')
            {
                if (bracketDepth == 0)
                {
                    break;
                }

                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Semicolon,
                    ";",
                    column));
                position++;
                continue;
            }

            if (current == '(')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.LeftParen,
                    "(",
                    column));
                position++;
                continue;
            }

            if (current == ')')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.RightParen,
                    ")",
                    column));
                position++;
                continue;
            }

            if (current == '[')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.LeftBracket,
                    "[",
                    column));
                bracketDepth++;
                position++;
                continue;
            }

            if (current == ']')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.RightBracket,
                    "]",
                    column));
                if (bracketDepth > 0)
                {
                    bracketDepth--;
                }
                position++;
                continue;
            }

            if (current == ',')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Comma,
                    ",",
                    column));
                position++;
                continue;
            }

            if (current == ':')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Colon,
                    ":",
                    column));
                position++;
                continue;
            }

            if (current == '=')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Equals,
                    "=",
                    column));
                position++;
                continue;
            }

            if (current == '<')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Less,
                    "<",
                    column));
                position++;
                continue;
            }

            if (current == '>')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Greater,
                    ">",
                    column));
                position++;
                continue;
            }

            if (current == '-' &&
                position + 1 < line.Length &&
                line[position + 1] == '>')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Arrow,
                    "->",
                    column));
                position += 2;
                continue;
            }

            if (current == '+')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Plus,
                    "+",
                    column));
                position++;
                continue;
            }

            if (current == '&')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Ampersand,
                    "&",
                    column));
                position++;
                continue;
            }

            if (current == '-')
            {
                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Minus,
                    "-",
                    column));
                position++;
                continue;
            }

            if (current == '"')
            {
                tokens.Add(ReadString(
                    line,
                    filePath,
                    lineNumber,
                    ref position));
                continue;
            }

            if (current == '.')
            {
                if (position + 1 < line.Length &&
                    char.IsDigit(line[position + 1]))
                {
                    tokens.Add(ReadNumber(
                        line,
                        filePath,
                        lineNumber,
                        ref position));
                    continue;
                }

                if (position + 1 < line.Length &&
                    IsIdentifierStart(line[position + 1]))
                {
                    if (position > 0 &&
                        IsIdentifierPart(line[position - 1]))
                    {
                        tokens.Add(new AssemblyToken(
                            AssemblyTokenKind.Dot,
                            ".",
                            column));
                        position++;
                        continue;
                    }

                    tokens.Add(ReadDirective(
                        line,
                        filePath,
                        lineNumber,
                        ref position));
                    continue;
                }

                tokens.Add(new AssemblyToken(
                    AssemblyTokenKind.Dot,
                    ".",
                    column));
                position++;
                continue;
            }

            if (char.IsDigit(current))
            {
                tokens.Add(ReadNumber(
                    line,
                    filePath,
                    lineNumber,
                    ref position));
                continue;
            }

            if (IsIdentifierStart(current))
            {
                tokens.Add(ReadIdentifier(
                    line,
                    filePath,
                    lineNumber,
                    ref position));
                continue;
            }

            throw Error(
                filePath,
                lineNumber,
                column,
                "无法识别的字符 '" + current + "'。");
        }

        tokens.Add(new AssemblyToken(
            AssemblyTokenKind.EndOfLine,
            string.Empty,
            line.Length + 1));

        return tokens;
    }

    private static AssemblyToken ReadIdentifier(
        string line,
        string filePath,
        int lineNumber,
        ref int position)
    {
        int start = position;
        position++;

        while (position < line.Length &&
               IsIdentifierPart(line[position]))
        {
            position++;
        }

        return new AssemblyToken(
            AssemblyTokenKind.Identifier,
            line.Substring(start, position - start),
            start + 1);
    }

    private static AssemblyToken ReadDirective(
        string line,
        string filePath,
        int lineNumber,
        ref int position)
    {
        int start = position;
        position++; // '.'

        while (position < line.Length &&
               IsIdentifierPart(line[position]))
        {
            position++;
        }

        return new AssemblyToken(
            AssemblyTokenKind.Directive,
            line.Substring(start, position - start),
            start + 1);
    }

    private static AssemblyToken ReadNumber(
        string line,
        string filePath,
        int lineNumber,
        ref int position)
    {
        int start = position;

        if (line[position] == '.')
        {
            position++;

            while (position < line.Length &&
                   char.IsDigit(line[position]))
            {
                position++;
            }
        }
        else
        {
            while (position < line.Length &&
                   char.IsDigit(line[position]))
            {
                position++;
            }

            if (position < line.Length &&
                line[position] == '.')
            {
                position++;

                while (position < line.Length &&
                       char.IsDigit(line[position]))
                {
                    position++;
                }
            }
        }

        if (position < line.Length &&
            (line[position] == 'e' || line[position] == 'E'))
        {
            int exponentColumn = position + 1;
            position++;

            if (position < line.Length &&
                (line[position] == '+' || line[position] == '-'))
            {
                position++;
            }

            int digitsStart = position;

            while (position < line.Length &&
                   char.IsDigit(line[position]))
            {
                position++;
            }

            if (position == digitsStart)
            {
                throw Error(
                    filePath,
                    lineNumber,
                    exponentColumn,
                    "指数部分缺少数字。");
            }
        }

        return new AssemblyToken(
            AssemblyTokenKind.Number,
            line.Substring(start, position - start),
            start + 1);
    }

    private static AssemblyToken ReadString(
        string line,
        string filePath,
        int lineNumber,
        ref int position)
    {
        int start = position;
        position++;
        var builder = new StringBuilder();

        while (true)
        {
            if (position >= line.Length)
            {
                throw Error(
                    filePath,
                    lineNumber,
                    start + 1,
                    "字符串字面量没有结束。");
            }

            char current = line[position];

            if (current == '"')
            {
                position++;
                break;
            }

            if (current == '\\')
            {
                int escapeColumn = position + 1;
                position++;

                if (position >= line.Length)
                {
                    throw Error(
                        filePath,
                        lineNumber,
                        escapeColumn,
                        "转义序列不完整。");
                }

                char escaped = line[position++];

                switch (escaped)
                {
                    case '"':
                        builder.Append('"');
                        break;

                    case '\\':
                        builder.Append('\\');
                        break;

                    case 'n':
                        builder.Append('\n');
                        break;

                    case 'r':
                        builder.Append('\r');
                        break;

                    case 't':
                        builder.Append('\t');
                        break;

                    case 'u':
                        builder.Append(ReadUnicodeEscape(
                            line,
                            filePath,
                            lineNumber,
                            escapeColumn,
                            ref position));
                        break;

                    default:
                        throw Error(
                            filePath,
                            lineNumber,
                            escapeColumn,
                            "未知的转义序列 '\\" + escaped + "'。");
                }

                continue;
            }

            builder.Append(current);
            position++;
        }

        string rawText = line.Substring(start, position - start);

        return new AssemblyToken(
            AssemblyTokenKind.String,
            rawText,
            start + 1,
            builder.ToString());
    }

    private static char ReadUnicodeEscape(
        string line,
        string filePath,
        int lineNumber,
        int escapeColumn,
        ref int position)
    {
        int value = 0;

        for (int index = 0; index < 4; index++)
        {
            if (position >= line.Length ||
                !IsHexDigit(line[position]))
            {
                throw Error(
                    filePath,
                    lineNumber,
                    escapeColumn,
                    "\\u 转义需要 4 个十六进制数字。");
            }

            value = value * 16 + HexValue(line[position]);
            position++;
        }

        return (char)value;
    }

    private static bool IsIdentifierStart(char value)
    {
        return char.IsLetter(value) || value == '_' || value == '$';
    }

    private static bool IsIdentifierPart(char value)
    {
        return char.IsLetterOrDigit(value) ||
               value == '_' ||
               value == '$';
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

    private static AssemblyException Error(
        string filePath,
        int lineNumber,
        int column,
        string message)
    {
        return new AssemblyException(
            filePath,
            lineNumber,
            column,
            message);
    }
}
