using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Numerics;

namespace MiniLang.Assembler;

internal sealed partial class AssemblyParser
{
    private void ParseConstant(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        int index = 1;
        AssemblyToken nameToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".const 需要常量名。");

        if (_constantIndexes.ContainsKey(nameToken.Text))
        {
            throw Error(
                lineNumber,
                nameToken.Column,
                "常量名 '" + nameToken.Text + "' 重复。");
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Colon,
            lineNumber,
            ".const 常量名后需要 ':'。");
        AssemblyToken typeToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".const 需要常量类型。");
        TypeRef type = ParseType(
            typeToken,
            lineNumber,
            allowVoid: false,
            "常量");
        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Equals,
            lineNumber,
            ".const 需要 '='。");
        Value value = ParseConstantLiteral(
            line,
            ref index,
            type);
        EnsureEndOfLine(tokens, index, lineNumber);

        int constantIndex = _constants.Count;
        _constants.Add(new AssemblyConstant(
            nameToken.Text,
            value));
        _constantIndexes.Add(nameToken.Text, constantIndex);
    }

    private void ParseGlobal(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        int index = 1;
        AssemblyToken nameToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".global 需要全局变量名。");

        if (_globalIndexes.ContainsKey(nameToken.Text))
        {
            throw Error(
                lineNumber,
                nameToken.Column,
                "全局变量名 '" + nameToken.Text + "' 重复。");
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Colon,
            lineNumber,
            ".global 变量名后需要 ':'。");
        AssemblyToken typeToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".global 需要变量类型。");
        TypeRef type = ParseType(
            typeToken,
            lineNumber,
            allowVoid: false,
            "全局变量");
        EnsureEndOfLine(tokens, index, lineNumber);

        int globalIndex = _globals.Count;
        _globals.Add(new AssemblyGlobal(
            nameToken.Text,
            type));
        _globalIndexes.Add(nameToken.Text, globalIndex);
    }

    private Value ParseConstantLiteral(
        AssemblySourceLine line,
        ref int index,
        TypeRef type)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;

        switch (type)
        {
            case TypeRef.Int:
                return Value.FromInt(ParseIntegerLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeRef.Real:
                return Value.FromReal(ParseRealLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeRef.Bool:
                return Value.FromBool(ParseBoolLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeRef.String:
                return Value.FromString(ParseStringLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            default:
                throw Error(
                    lineNumber,
                    TokenAt(tokens, index).Column,
                    "不支持的常量类型。");
        }
    }

    private BigInteger ParseIntegerLiteral(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        bool negative = false;
        AssemblyToken first = TokenAt(tokens, index);

        if (first.Kind == AssemblyTokenKind.Plus ||
            first.Kind == AssemblyTokenKind.Minus)
        {
            negative = first.Kind == AssemblyTokenKind.Minus;
            index++;
        }

        AssemblyToken numberToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            lineNumber,
            "int 常量需要一个十进制整数字面量。");

        if (!IsAsciiDigitsOnly(numberToken.Text))
        {
            throw Error(
                lineNumber,
                numberToken.Column,
                "int 常量必须是十进制整数，不能包含小数点或指数。");
        }

        BigInteger value;

        try
        {
            value = BigInteger.Parse(
                numberToken.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw Error(
                lineNumber,
                numberToken.Column,
                "int 常量格式无效。");
        }

        return negative ? -value : value;
    }

    private BigReal ParseRealLiteral(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        AssemblyToken first = TokenAt(tokens, index);
        string text;

        if (first.Kind == AssemblyTokenKind.Plus ||
            first.Kind == AssemblyTokenKind.Minus)
        {
            AssemblyToken signed = first;
            index++;
            AssemblyToken next = TokenAt(tokens, index);

            if (next.Kind != AssemblyTokenKind.Number &&
                next.Kind != AssemblyTokenKind.Identifier)
            {
                throw Error(
                    lineNumber,
                    next.Column,
                    "real 常量字面量无效。");
            }

            text = signed.Text + next.Text;
            index++;
        }
        else
        {
            if (first.Kind != AssemblyTokenKind.Number &&
                first.Kind != AssemblyTokenKind.Identifier)
            {
                throw Error(
                    lineNumber,
                    first.Column,
                    "real 常量字面量无效。");
            }

            text = first.Text;
            index++;
        }

        try
        {
            return BigReal.Parse(
                text,
                new RealContext(_precision));
        }
        catch (FormatException exception)
        {
            throw Error(
                lineNumber,
                first.Column,
                "real 常量字面量无效：" + exception.Message);
        }
        catch (BigRealException exception)
        {
            throw Error(
                lineNumber,
                first.Column,
                "real 常量字面量无效：" + exception.Message);
        }
    }

    private bool ParseBoolLiteral(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind != AssemblyTokenKind.Identifier ||
            (token.Text != "true" && token.Text != "false"))
        {
            throw Error(
                lineNumber,
                token.Column,
                "bool 常量必须是 true 或 false。");
        }

        index++;
        return token.Text == "true";
    }

    private string ParseStringLiteral(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind != AssemblyTokenKind.String)
        {
            throw Error(
                lineNumber,
                token.Column,
                "string 常量必须是双引号包围的字符串。");
        }

        index++;
        return token.StringValue ?? string.Empty;
    }

    private static bool IsAsciiDigitsOnly(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (char value in text)
        {
            if (value < '0' || value > '9')
            {
                return false;
            }
        }

        return true;
    }
}
