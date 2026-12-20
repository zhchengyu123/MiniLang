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
        int typeColumn = TokenAt(tokens, index).Column;
        TypeRef type = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: false,
            "常量",
            ".const 需要常量类型。");

        if (type.IsArray)
        {
            throw Error(
                lineNumber,
                typeColumn,
                "数组不能作为常量类型。");
        }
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
        TypeRef type = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: false,
            "全局变量",
            ".global 需要变量类型。");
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

        if (TypeRefInfo.IsFixedInteger(type))
        {
            int column = TokenAt(tokens, index).Column;
            BigInteger value = ParseIntegerLiteral(
                tokens,
                ref index,
                lineNumber);

            TypeRefInfo.TryGetFixedIntegerRange(
                type,
                out BigInteger min,
                out BigInteger max);

            if (value < min || value > max)
            {
                throw Error(
                    lineNumber,
                    column,
                    TypeRefInfo.ToKeyword(type) +
                    " 常量超出范围。");
            }

            return Value.FromFixedInteger(type, value);
        }

        if (type == TypeRef.Char)
        {
            int column = TokenAt(tokens, index).Column;
            BigInteger value = ParseIntegerLiteral(
                tokens,
                ref index,
                lineNumber);

            if (value < 0 ||
                value > TypeRefInfo.MaxUnicodeCodePoint ||
                !TypeRefInfo.IsValidUnicodeScalar((int)value))
            {
                throw Error(
                    lineNumber,
                    column,
                    "char 常量必须是合法的 Unicode 标量码点。");
            }

            return Value.FromChar((int)value);
        }

        switch (type.Kind)
        {
            case TypeKind.Int:
                return Value.FromInt(ParseIntegerLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.Real:
                return Value.FromReal(ParseRealLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.F32:
                return Value.FromF32(ParseF32Literal(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.F64:
                return Value.FromF64(ParseF64Literal(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.Bool:
                return Value.FromBool(ParseBoolLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.String:
                return Value.FromString(ParseStringLiteral(
                    tokens,
                    ref index,
                    lineNumber));

            case TypeKind.Type:
                return Value.FromType(ParseType(
                    tokens,
                    ref index,
                    lineNumber,
                    allowVoid: true,
                    "类型值",
                    ".const 类型值需要类型名。"));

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
            "整数常量需要一个十进制整数字面量。");

        if (!IsAsciiDigitsOnly(numberToken.Text))
        {
            throw Error(
                lineNumber,
                numberToken.Column,
                "整数常量必须是十进制整数，不能包含小数点或指数。");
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
                "整数常量格式无效。");
        }

        return negative ? -value : value;
    }

    private BigReal ParseRealLiteral(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        string text = ReadRealLiteralText(
            tokens,
            ref index,
            lineNumber,
            out int column);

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
                column,
                "浮点常量字面量无效：" + exception.Message);
        }
        catch (BigRealException exception)
        {
            throw Error(
                lineNumber,
                column,
                "浮点常量字面量无效：" + exception.Message);
        }
    }

    private float ParseF32Literal(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        string text = ReadRealLiteralText(
            tokens,
            ref index,
            lineNumber,
            out int column);

        if (text == "NaN")
        {
            return float.NaN;
        }

        if (text is "Infinity" or "+Infinity")
        {
            return float.PositiveInfinity;
        }

        if (text == "-Infinity")
        {
            return float.NegativeInfinity;
        }

        if (!float.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out float value) ||
            float.IsInfinity(value))
        {
            throw Error(
                lineNumber,
                column,
                "f32 常量字面量无效或超出范围：" + text);
        }

        return value;
    }

    private double ParseF64Literal(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber)
    {
        string text = ReadRealLiteralText(
            tokens,
            ref index,
            lineNumber,
            out int column);

        if (text == "NaN")
        {
            return double.NaN;
        }

        if (text is "Infinity" or "+Infinity")
        {
            return double.PositiveInfinity;
        }

        if (text == "-Infinity")
        {
            return double.NegativeInfinity;
        }

        if (!double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value) ||
            double.IsInfinity(value))
        {
            throw Error(
                lineNumber,
                column,
                "f64 常量字面量无效或超出范围：" + text);
        }

        return value;
    }

    private string ReadRealLiteralText(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        out int column)
    {
        AssemblyToken first = TokenAt(tokens, index);
        column = first.Column;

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
                    "浮点常量字面量无效。");
            }

            index++;
            return signed.Text + next.Text;
        }

        if (first.Kind != AssemblyTokenKind.Number &&
            first.Kind != AssemblyTokenKind.Identifier)
        {
            throw Error(
                lineNumber,
                first.Column,
                "浮点常量字面量无效。");
        }

        index++;
        return first.Text;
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
