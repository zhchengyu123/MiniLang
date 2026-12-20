using System.Globalization;
using MiniLang.Core;
using MiniLang.Compiler.Lexing;

namespace MiniLang.Compiler.Syntax;

/// <summary>
/// 递归下降语法分析器。
///
/// 顶层允许函数声明、全局 var 声明和语句；
/// 函数体内的语句只允许普通语句，函数声明只能出现在顶层。
/// </summary>
internal sealed class Parser
{
    private readonly IReadOnlyList<Token> _tokens;
    private int _position;
    private HashSet<string>? _activeTypeParameters;

    public Parser(IReadOnlyList<Token> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        if (tokens.Count == 0)
        {
            throw new ArgumentException(
                "词法单元列表不能为空。",
                nameof(tokens));
        }

        _tokens = tokens;
    }

    public CompilationUnit ParseCompilationUnit()
    {
        var items = new List<TopLevelItem>();
        bool seenNonImport = false;

        while (!Check(TokenKind.EndOfFile))
        {
            if (Check(TokenKind.Import))
            {
                if (seenNonImport)
                {
                    throw Error(
                        Current,
                        "import 语句必须位于文件开头、其他声明或语句之前。");
                }

                items.Add(ParseImportDeclaration());
                continue;
            }

            seenNonImport = true;

            if (Check(TokenKind.Fn))
            {
                items.Add(ParseFunctionDeclaration());
                continue;
            }

            if (Check(TokenKind.Var))
            {
                items.Add(ParseGlobalVariableDeclaration());
                continue;
            }

            items.Add(new TopLevelStatementItem(ParseStatement()));
        }

        return new CompilationUnit(items, Current.Location);
    }

    private ImportDeclaration ParseImportDeclaration()
    {
        Token importToken = Advance();
        Token pathToken = Expect(
            TokenKind.StringLiteral,
            "import 语句需要一个字符串路径。");

        Expect(
            TokenKind.Semicolon,
            "import 语句后需要 ';'。");

        if (string.IsNullOrWhiteSpace(pathToken.StringValue))
        {
            throw Error(
                pathToken,
                "import 路径不能为空。");
        }

        return new ImportDeclaration(
            importToken.Location,
            pathToken.StringValue!,
            pathToken.Location);
    }

    private FunctionDeclaration ParseFunctionDeclaration()
    {
        Token fnToken = Advance();
        Token name = Expect(
            TokenKind.Identifier,
            "函数名必须是标识符。");

        var typeParameters = new List<string>();

        if (Match(TokenKind.Less))
        {
            if (Check(TokenKind.Greater))
            {
                throw Error(
                    Current,
                    "泛型函数至少需要一个类型参数。");
            }

            var typeParameterNames =
                new HashSet<string>(StringComparer.Ordinal);

            do
            {
                Token typeParameter = Expect(
                    TokenKind.Identifier,
                    "类型参数必须是标识符。");

                if (!typeParameterNames.Add(typeParameter.Text))
                {
                    throw Error(
                        typeParameter,
                        "类型参数重复：'" +
                        typeParameter.Text + "'。");
                }

                typeParameters.Add(typeParameter.Text);
            }
            while (Match(TokenKind.Comma));

            Expect(
                TokenKind.Greater,
                "类型参数列表后需要 '>'。");
        }

        HashSet<string>? previousTypeParameters =
            _activeTypeParameters;
        _activeTypeParameters = typeParameters.Count > 0
            ? new HashSet<string>(
                typeParameters,
                StringComparer.Ordinal)
            : previousTypeParameters;

        try
        {
            Expect(
                TokenKind.LeftParen,
                "函数名后需要 '('。");

            var parameters = new List<ParameterSyntax>();

            if (!Check(TokenKind.RightParen))
            {
                do
                {
                    Token parameterName = Expect(
                        TokenKind.Identifier,
                        "参数名必须是标识符。");

                    Expect(
                        TokenKind.Colon,
                        "参数名后需要 ':' 和类型。");

                    TypeSyntax parameterType = ParseType();

                    parameters.Add(new ParameterSyntax(
                        parameterName.Location,
                        parameterName.Text,
                        parameterType));
                }
                while (Match(TokenKind.Comma));
            }

            Expect(
                TokenKind.RightParen,
                "参数列表后需要 ')'。");

            TypeSyntax? returnType = null;
            if (Match(TokenKind.Arrow))
            {
                returnType = ParseType();
            }

            BlockStatement body = ParseBlockStatement();

            return new FunctionDeclaration(
                fnToken.Location,
                name.Text,
                name.Location,
                parameters,
                returnType,
                body,
                typeParameters);
        }
        finally
        {
            _activeTypeParameters = previousTypeParameters;
        }
    }

    private GlobalVariableDeclaration ParseGlobalVariableDeclaration()
    {
        VariableDeclarationSyntax declaration =
            ParseVariableDeclarationSyntax(consumeSemicolon: true);

        return new GlobalVariableDeclaration(declaration);
    }

    private VariableDeclarationSyntax ParseVariableDeclarationSyntax(
        bool consumeSemicolon)
    {
        Token varToken = Expect(
            TokenKind.Var,
            "此处需要 var。");

        Token name = Expect(
            TokenKind.Identifier,
            "变量名必须是标识符。");

        TypeSyntax? type = null;
        if (Match(TokenKind.Colon))
        {
            type = ParseType();
        }

        Expect(
            TokenKind.Equal,
            "变量声明必须使用 '=' 初始化。");

        Expression initializer = ParseExpression();

        if (consumeSemicolon)
        {
            Expect(
                TokenKind.Semicolon,
                "变量声明后需要 ';'。");
        }

        return new VariableDeclarationSyntax(
            varToken.Location,
            name.Text,
            name.Location,
            type,
            initializer);
    }

    private Statement ParseStatement()
    {
        if (Check(TokenKind.Fn))
        {
            throw Error(Current, "函数声明只能出现在顶层。");
        }

        switch (Current.Kind)
        {
            case TokenKind.LeftBrace:
                return ParseBlockStatement();

            case TokenKind.Var:
                return new VariableDeclarationStatement(
                    ParseVariableDeclarationSyntax(consumeSemicolon: true));

            case TokenKind.Semicolon:
            {
                Token token = Advance();
                return new EmptyStatement(token.Location);
            }

            case TokenKind.If:
                return ParseIfStatement();

            case TokenKind.While:
                return ParseWhileStatement();

            case TokenKind.For:
                return ParseForStatement();

            case TokenKind.Return:
                return ParseReturnStatement();

            case TokenKind.Defer:
                return ParseDeferStatement();

            case TokenKind.Break:
            {
                Token token = Advance();
                Expect(
                    TokenKind.Semicolon,
                    "break 后需要 ';'。");
                return new BreakStatement(token.Location);
            }

            case TokenKind.Continue:
            {
                Token token = Advance();
                Expect(
                    TokenKind.Semicolon,
                    "continue 后需要 ';'。");
                return new ContinueStatement(token.Location);
            }

            case TokenKind.Else:
                throw Error(Current, "else 没有匹配的 if。");

            default:
                return ParseExpressionOrAssignmentStatement(
                    consumeSemicolon: true);
        }
    }

    private BlockStatement ParseBlockStatement()
    {
        Token openBrace = Expect(
            TokenKind.LeftBrace,
            "此处需要 '{'。");

        var statements = new List<Statement>();

        while (!Check(TokenKind.RightBrace) &&
               !Check(TokenKind.EndOfFile))
        {
            statements.Add(ParseStatement());
        }

        Expect(
            TokenKind.RightBrace,
            "代码块缺少 '}'。");

        return new BlockStatement(openBrace.Location, statements);
    }

    private DeferStatement ParseDeferStatement()
    {
        Token deferToken = Advance();
        Expression expression = ParseExpression();

        if (expression is not CallExpression call)
        {
            throw new CompileException(
                expression.Location,
                "defer 后必须是函数调用。");
        }

        Expect(
            TokenKind.Semicolon,
            "defer 语句后需要 ';'。");

        return new DeferStatement(deferToken.Location, call);
    }

    private IfStatement ParseIfStatement()
    {
        Token ifToken = Advance();
        Expect(TokenKind.LeftParen, "if 后需要 '('。");
        Expression condition = ParseExpression();
        Expect(TokenKind.RightParen, "if 条件后需要 ')'。");

        Statement thenStatement = ParseControlFlowBody();
        Statement? elseStatement = null;

        if (Match(TokenKind.Else))
        {
            elseStatement = ParseControlFlowBody();
        }

        return new IfStatement(
            ifToken.Location,
            condition,
            thenStatement,
            elseStatement);
    }

    private WhileStatement ParseWhileStatement()
    {
        Token whileToken = Advance();
        Expect(TokenKind.LeftParen, "while 后需要 '('。");
        Expression condition = ParseExpression();
        Expect(TokenKind.RightParen, "while 条件后需要 ')'。");
        Statement body = ParseControlFlowBody();

        return new WhileStatement(
            whileToken.Location,
            condition,
            body);
    }

    private ForStatement ParseForStatement()
    {
        Token forToken = Advance();
        Expect(TokenKind.LeftParen, "for 后需要 '('。");

        Statement? initializer = null;
        if (!Check(TokenKind.Semicolon))
        {
            if (Check(TokenKind.Var))
            {
                initializer = new VariableDeclarationStatement(
                    ParseVariableDeclarationSyntax(consumeSemicolon: false));
            }
            else
            {
                initializer = ParseExpressionOrAssignmentStatement(
                    consumeSemicolon: false);
            }
        }

        Expect(TokenKind.Semicolon, "for 初始化部分后需要 ';'。");

        Expression? condition = null;
        if (!Check(TokenKind.Semicolon))
        {
            condition = ParseExpression();
        }

        Expect(TokenKind.Semicolon, "for 条件部分后需要 ';'。");

        Statement? update = null;
        if (!Check(TokenKind.RightParen))
        {
            if (Check(TokenKind.Var))
            {
                throw Error(
                    Current,
                    "for 的 update 部分不能声明变量。");
            }

            else
            {
                update = ParseExpressionOrAssignmentStatement(
                    consumeSemicolon: false);
            }
        }

        Expect(TokenKind.RightParen, "for 头部后需要 ')'。");

        Statement body = ParseControlFlowBody();

        return new ForStatement(
            forToken.Location,
            initializer,
            condition,
            update,
            body);
    }

    private ReturnStatement ParseReturnStatement()
    {
        Token returnToken = Advance();
        Expression? value = null;

        if (!Check(TokenKind.Semicolon))
        {
            value = ParseExpression();
        }

        Expect(
            TokenKind.Semicolon,
            "return 语句后需要 ';'。");

        return new ReturnStatement(
            returnToken.Location,
            value);
    }

    private Statement ParseControlFlowBody()
    {
        if (Check(TokenKind.Var))
        {
            throw Error(
                Current,
                "控制流语句的直接子语句不能是 var 声明，请使用 { } 包起来。");
        }

        return ParseStatement();
    }

    private Statement ParseExpressionOrAssignmentStatement(
        bool consumeSemicolon)
    {
        Expression expression = ParseExpression();

        if (Match(TokenKind.Equal))
        {
            if (expression is not IdentifierExpression &&
                expression is not IndexExpression)
            {
                throw new CompileException(
                    expression.Location,
                    "赋值左侧必须是变量名或数组下标。");
            }

            Expression value = ParseExpression();

            if (consumeSemicolon)
            {
                Expect(
                    TokenKind.Semicolon,
                    "赋值语句后需要 ';'。");
            }

            return expression is IdentifierExpression identifier
                ? new AssignmentStatement(
                    identifier.Location,
                    identifier.Name,
                    value,
                    identifier.Qualifier)
                : new IndexAssignmentStatement(
                    expression.Location,
                    (IndexExpression)expression,
                    value);
        }

        if (consumeSemicolon)
        {
            Expect(
                TokenKind.Semicolon,
                "表达式语句后需要 ';'。");
        }

        return new ExpressionStatement(expression);
    }

    private Expression ParseExpression()
    {
        return ParseLogicalOr();
    }

    private Expression ParseLogicalOr()
    {
        Expression expression = ParseLogicalAnd();

        while (Check(TokenKind.OrOr))
        {
            Token operatorToken = Advance();
            Expression right = ParseLogicalAnd();
            expression = new BinaryExpression(
                expression.Location,
                BinaryOperator.LogicalOr,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseLogicalAnd()
    {
        Expression expression = ParseEquality();

        while (Check(TokenKind.AndAnd))
        {
            Token operatorToken = Advance();
            Expression right = ParseEquality();
            expression = new BinaryExpression(
                expression.Location,
                BinaryOperator.LogicalAnd,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseEquality()
    {
        Expression expression = ParseRelational();

        while (Check(TokenKind.EqualEqual) ||
               Check(TokenKind.BangEqual))
        {
            Token operatorToken = Advance();
            Expression right = ParseRelational();
            expression = new BinaryExpression(
                expression.Location,
                operatorToken.Kind == TokenKind.EqualEqual
                    ? BinaryOperator.Equal
                    : BinaryOperator.NotEqual,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseRelational()
    {
        Expression expression = ParseAdditive();

        while (Check(TokenKind.Less) ||
               Check(TokenKind.LessEqual) ||
               Check(TokenKind.Greater) ||
               Check(TokenKind.GreaterEqual))
        {
            Token operatorToken = Advance();
            Expression right = ParseAdditive();
            BinaryOperator operatorKind = operatorToken.Kind switch
            {
                TokenKind.Less => BinaryOperator.Less,
                TokenKind.LessEqual => BinaryOperator.LessOrEqual,
                TokenKind.Greater => BinaryOperator.Greater,
                _ => BinaryOperator.GreaterOrEqual
            };

            expression = new BinaryExpression(
                expression.Location,
                operatorKind,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseAdditive()
    {
        Expression expression = ParseMultiplicative();

        while (Check(TokenKind.Plus) || Check(TokenKind.Minus))
        {
            Token operatorToken = Advance();
            Expression right = ParseMultiplicative();
            expression = new BinaryExpression(
                expression.Location,
                operatorToken.Kind == TokenKind.Plus
                    ? BinaryOperator.Add
                    : BinaryOperator.Subtract,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseMultiplicative()
    {
        Expression expression = ParseUnary();

        while (Check(TokenKind.Star) ||
               Check(TokenKind.Slash) ||
               Check(TokenKind.Percent))
        {
            Token operatorToken = Advance();
            Expression right = ParseUnary();
            BinaryOperator operatorKind = operatorToken.Kind switch
            {
                TokenKind.Star => BinaryOperator.Multiply,
                TokenKind.Slash => BinaryOperator.Divide,
                _ => BinaryOperator.Modulo
            };

            expression = new BinaryExpression(
                expression.Location,
                operatorKind,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParseUnary()
    {
        if (Check(TokenKind.Minus))
        {
            Token operatorToken = Advance();

            TypeRef? literalType = Current.LiteralType;

            if (Check(TokenKind.IntegerLiteral) &&
                (literalType is null ||
                 literalType == TypeRef.Int ||
                 TypeRefInfo.IsFixedInteger(literalType)) &&
                Peek(1).Kind != TokenKind.StarStar)
            {
                Token literalToken = Advance();
                return new IntLiteralExpression(
                    operatorToken.Location,
                    "-" + literalToken.Text,
                    literalToken.LiteralType);
            }

            Expression operand = ParseUnary();
            return new UnaryExpression(
                operatorToken.Location,
                UnaryOperator.Negate,
                operand);
        }

        if (Check(TokenKind.Bang))
        {
            Token operatorToken = Advance();
            Expression operand = ParseUnary();
            return new UnaryExpression(
                operatorToken.Location,
                UnaryOperator.LogicalNot,
                operand);
        }

        return ParsePower();
    }

    private Expression ParsePower()
    {
        Expression expression = ParsePostfix();

        if (Check(TokenKind.StarStar))
        {
            Token operatorToken = Advance();

            // ** 的右侧允许一元表达式，实现右结合：
            // 2 ** 3 ** 2 = 2 ** (3 ** 2)，2 ** -3 = 2 ** (-3)。
            Expression right = ParseUnary();

            expression = new BinaryExpression(
                expression.Location,
                BinaryOperator.Power,
                operatorToken.Location,
                expression,
                right);
        }

        return expression;
    }

    private Expression ParsePostfix()
    {
        Expression expression = ParsePrimary();

        while (Check(TokenKind.LeftBracket))
        {
            Token openBracket = Advance();
            Expression index = ParseExpression();
            Expect(
                TokenKind.RightBracket,
                "数组下标后需要 ']'。");

            expression = new IndexExpression(
                openBracket.Location,
                expression,
                index);
        }

        return expression;
    }

    private Expression ParsePrimary()
    {
        switch (Current.Kind)
        {
            case TokenKind.IntegerLiteral:
            {
                Token token = Advance();
                return new IntLiteralExpression(
                    token.Location,
                    token.Text,
                    token.LiteralType);
            }

            case TokenKind.RealLiteral:
            {
                Token token = Advance();
                return new RealLiteralExpression(
                    token.Location,
                    token.Text,
                    token.LiteralType);
            }

            case TokenKind.True:
            case TokenKind.False:
            {
                Token token = Advance();
                return new BoolLiteralExpression(
                    token.Location,
                    token.Kind == TokenKind.True);
            }

            case TokenKind.NoPanic:
            {
                Token token = Advance();
                return new NoPanicExpression(token.Location);
            }

            case TokenKind.StringLiteral:
            {
                Token token = Advance();
                return new StringLiteralExpression(
                    token.Location,
                    token.StringValue ?? string.Empty);
            }

            case TokenKind.CharLiteral:
            {
                Token token = Advance();

                if (token.CharValue is not int value)
                {
                    throw Error(token, "字符字面量缺少字符值。");
                }

                return new CharLiteralExpression(
                    token.Location,
                    value);
            }

            case TokenKind.TypeKeyword:
                return ParseConversion();

            case TokenKind.TypeOf:
                return ParseTypeOfExpression();

            case TokenKind.Fn:
                return ParseFunctionLiteral();

            case TokenKind.LeftBracket:
                return ParseArrayLiteral();

            case TokenKind.Identifier:
                return ParseIdentifierOrCall();

            case TokenKind.LeftParen:
            {
                Advance();
                Expression expression = ParseExpression();
                Expect(
                    TokenKind.RightParen,
                    "括号表达式需要 ')'。");
                return expression;
            }

            default:
                throw Error(Current, "此处需要表达式。");
        }
    }

    private Expression ParseFunctionLiteral()
    {
        Token fnToken = Advance();
        Expect(
            TokenKind.LeftParen,
            "匿名函数需要 '('。");

        var parameters = new List<ParameterSyntax>();

        if (!Check(TokenKind.RightParen))
        {
            do
            {
                Token parameterName = Expect(
                    TokenKind.Identifier,
                    "参数名必须是标识符。");

                Expect(
                    TokenKind.Colon,
                    "参数名后需要 ':' 和类型。");

                TypeSyntax parameterType = ParseType();
                parameters.Add(new ParameterSyntax(
                    parameterName.Location,
                    parameterName.Text,
                    parameterType));
            }
            while (Match(TokenKind.Comma));
        }

        Expect(
            TokenKind.RightParen,
            "参数列表后需要 ')'。");

        TypeSyntax? returnType = null;

        if (Match(TokenKind.Arrow))
        {
            returnType = ParseType();
        }

        BlockStatement body = ParseBlockStatement();

        return new FunctionLiteralExpression(
            fnToken.Location,
            parameters,
            returnType,
            body);
    }

    private Expression ParseArrayLiteral()
    {
        Token openBracket = Expect(
            TokenKind.LeftBracket,
            "数组字面量需要 '['。");

        if (Match(TokenKind.RightBracket))
        {
            return new ArrayLiteralExpression(
                openBracket.Location,
                Array.Empty<Expression>());
        }

        Expression first = ParseExpression();

        if (Match(TokenKind.Semicolon))
        {
            Expression count = ParseExpression();
            Expect(
                TokenKind.RightBracket,
                "重复数组字面量需要 ']'。");
            return new ArrayRepeatExpression(
                openBracket.Location,
                first,
                count);
        }

        var elements = new List<Expression> { first };

        while (Match(TokenKind.Comma))
        {
            elements.Add(ParseExpression());
        }

        Expect(
            TokenKind.RightBracket,
            "数组字面量需要 ']'。");

        return new ArrayLiteralExpression(
            openBracket.Location,
            elements);
    }

    private Expression ParseIdentifierOrCall()
    {
        Token first = Advance();
        Token name = first;
        string? qualifier = null;

        if (Match(TokenKind.Dot))
        {
            qualifier = first.Text;
            name = Expect(
                TokenKind.Identifier,
                "'.' 后需要模块成员名。");
        }

        if (!Match(TokenKind.LeftParen))
        {
            return new IdentifierExpression(first.Location, name.Text)
            {
                Qualifier = qualifier
            };
        }

        var arguments = new List<Expression>();

        if (!Check(TokenKind.RightParen))
        {
            do
            {
                arguments.Add(ParseExpression());
            }
            while (Match(TokenKind.Comma));
        }

        Expect(
            TokenKind.RightParen,
            "函数调用需要 ')'。");

        return new CallExpression(
            first.Location,
            name.Text,
            arguments,
            qualifier);
    }

    private Expression ParseConversion()
    {
        Token typeToken = Advance();

        if (!TypeRefInfo.TryParseKeyword(
                typeToken.Text,
                out TypeRef targetType))
        {
            throw Error(
                typeToken,
                "未知的类型 '" + typeToken.Text + "'。");
        }

        Expect(
            TokenKind.LeftParen,
            "类型转换需要 '('。");
        Expression operand = ParseExpression();
        Expect(
            TokenKind.RightParen,
            "类型转换需要 ')'。");

        return new ConversionExpression(
            typeToken.Location,
            targetType,
            operand);
    }

    private Expression ParseTypeOfExpression()
    {
        Token keyword = Advance();
        Expect(
            TokenKind.LeftParen,
            "typeof 后需要 '('。");
        Expression operand = ParseExpression();
        Expect(
            TokenKind.RightParen,
            "typeof 表达式需要 ')'。");
        return new TypeOfExpression(keyword.Location, operand);
    }

    private TypeSyntax ParseType()
    {
        Token token = Current;

        if (token.Kind == TokenKind.Fn)
        {
            return ParseFunctionType();
        }

        if (token.Kind == TokenKind.TypeOf)
        {
            return ParseTypeOfType();
        }

        if (token.Kind == TokenKind.ResultType)
        {
            TypeRef resultType = ParseResultType();

            if (Match(TokenKind.LeftBracket))
            {
                Expect(
                    TokenKind.RightBracket,
                    "可变长度数组类型需要 '[]'。");
                resultType = TypeRef.DynamicArrayOf(resultType);

                if (Check(TokenKind.LeftBracket))
                {
                    throw Error(
                        Current,
                        "暂不支持嵌套数组类型。");
                }
            }

            return new TypeSyntax(
                token.Location,
                resultType);
        }

        if (token.Kind == TokenKind.Identifier &&
            _activeTypeParameters?.Contains(token.Text) == true)
        {
            Advance();
            TypeRef typeParameter =
                TypeRef.TypeParameterOf(token.Text);

            if (Match(TokenKind.LeftBracket))
            {
                Expect(
                    TokenKind.RightBracket,
                    "可变长度数组类型需要 '[]'。");
                typeParameter =
                    TypeRef.DynamicArrayOf(typeParameter);

                if (Check(TokenKind.LeftBracket))
                {
                    throw Error(
                        Current,
                        "暂不支持嵌套数组类型。");
                }
            }

            return new TypeSyntax(
                token.Location,
                typeParameter);
        }

        if (token.Kind == TokenKind.LeftParen)
        {
            TypeRef functionElementType =
                ParseArrayElementType();
            Expect(
                TokenKind.LeftBracket,
                "函数类型数组需要 '[]'。");
            Expect(
                TokenKind.RightBracket,
                "函数类型数组需要 '[]'。");

            if (Check(TokenKind.LeftBracket))
            {
                throw Error(
                    Current,
                    "暂不支持嵌套数组类型。");
            }

            return new TypeSyntax(
                token.Location,
                TypeRef.DynamicArrayOf(functionElementType));
        }

        if (token.Kind == TokenKind.LeftBracket)
        {
            return ParseFixedArrayType();
        }

        if (token.Kind != TokenKind.TypeKeyword ||
            !TypeRefInfo.TryParseKeyword(token.Text, out TypeRef type))
        {
            throw Error(
                token,
                "此处需要类型名。");
        }

        Advance();
        if (Match(TokenKind.LeftBracket))
        {
            Expect(
                TokenKind.RightBracket,
                "可变长度数组类型需要 '[]'。");

            if (type.Kind == TypeKind.Void)
            {
                throw Error(token, "数组元素类型不能是 void。");
            }

            type = TypeRef.DynamicArrayOf(type);

            if (Check(TokenKind.LeftBracket))
            {
                throw Error(
                    Current,
                    "暂不支持嵌套数组类型。");
            }
        }

        return new TypeSyntax(token.Location, type);
    }

    private TypeRef ParseArrayElementType()
    {
        Token token = Current;

        if (token.Kind == TokenKind.LeftParen)
        {
            Advance();

            if (Current.Kind != TokenKind.Fn)
            {
                throw Error(
                    Current,
                    "括号内的数组元素类型必须是函数类型。");
            }

            TypeSyntax functionSyntax = ParseFunctionType();

            if (functionSyntax.Type is not TypeRef functionType)
            {
                throw new CompileException(
                    functionSyntax.Location,
                    "函数类型数组的元素类型无效。");
            }

            Expect(
                TokenKind.RightParen,
                "函数类型数组需要 ')'。");
            return functionType;
        }

        if (token.Kind == TokenKind.Identifier &&
            _activeTypeParameters?.Contains(token.Text) == true)
        {
            Advance();
            return TypeRef.TypeParameterOf(token.Text);
        }

        if (token.Kind == TokenKind.ResultType)
        {
            return ParseResultType();
        }

        if (token.Kind != TokenKind.TypeKeyword ||
            !TypeRefInfo.TryParseKeyword(
                token.Text,
                out TypeRef elementType))
        {
            throw Error(
                token,
                "数组元素类型必须是标量类型或括号包裹的函数类型。");
        }

        Advance();

        if (elementType.Kind == TypeKind.Void)
        {
            throw Error(
                token,
                "数组元素类型不能是 void。");
        }

        return elementType;
    }

    private TypeSyntax ParseFunctionType()
    {
        Token start = Advance();
        Expect(
            TokenKind.LeftParen,
            "函数类型需要 '('。");

        var parameterTypes = new List<TypeRef>();

        if (!Check(TokenKind.RightParen))
        {
            while (true)
            {
                TypeSyntax parameterSyntax = ParseType();

                if (parameterSyntax.Type is not TypeRef parameterType)
                {
                    throw new CompileException(
                        parameterSyntax.Location,
                        "函数类型的参数不能使用 typeof 类型表达式。");
                }

                if (!TypeRefInfo.IsValueType(parameterType))
                {
                    throw new CompileException(
                        parameterSyntax.Location,
                        "函数类型的参数不能是 void。");
                }

                parameterTypes.Add(parameterType);

                if (Match(TokenKind.Comma))
                {
                    continue;
                }

                break;
            }
        }

        Expect(
            TokenKind.RightParen,
            "函数类型需要 ')'。");
        Expect(
            TokenKind.Arrow,
            "函数类型需要 '->'。");

        TypeSyntax returnSyntax = ParseType();

        if (returnSyntax.Type is not TypeRef returnType)
        {
            throw new CompileException(
                returnSyntax.Location,
                "函数类型的返回类型不能使用 typeof 类型表达式。");
        }

        return new TypeSyntax(
            start.Location,
            TypeRef.FunctionTypeOf(
                parameterTypes,
                returnType));
    }

    private TypeRef ParseResultType()
    {
        Token token = Expect(
            TokenKind.ResultType,
            "此处需要 Result 类型。");

        Expect(
            TokenKind.Less,
            "Result 类型需要类型实参。");

        TypeSyntax argumentSyntax = ParseType();

        if (argumentSyntax.Type is not TypeRef argumentType)
        {
            throw new CompileException(
                argumentSyntax.Location,
                "Result 的类型实参不能使用 typeof 类型表达式。");
        }

        if (!TypeRefInfo.IsValueType(argumentType))
        {
            throw Error(
                token,
                "Result 的类型实参必须是值类型。");
        }

        Expect(
            TokenKind.Greater,
            "Result 类型需要 '>'。");

        return TypeRef.ResultOf(argumentType);
    }

    private TypeSyntax ParseTypeOfType()
    {
        Token keyword = Advance();
        Expect(
            TokenKind.LeftParen,
            "typeof 类型表达式需要 '('。");
        Expression operand = ParseExpression();
        Expect(
            TokenKind.RightParen,
            "typeof 类型表达式需要 ')'。");
        return new TypeSyntax(keyword.Location, operand);
    }

    private TypeSyntax ParseFixedArrayType()
    {
        Token start = Expect(
            TokenKind.LeftBracket,
            "固定长度数组类型需要 '['。");
        TypeRef elementType = ParseArrayElementType();

        Expect(
            TokenKind.Semicolon,
            "固定长度数组类型需要 ';'。");

        Token lengthToken = Current;

        if (lengthToken.Kind != TokenKind.IntegerLiteral)
        {
            throw Error(
                lengthToken,
                "固定长度数组长度必须是非负整数常量。");
        }

        if (!int.TryParse(
                lengthToken.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int length))
        {
            throw Error(
                lengthToken,
                "固定长度数组长度超出支持范围。");
        }

        Advance();

        Expect(
            TokenKind.RightBracket,
            "固定长度数组类型需要 ']'。");

        if (Check(TokenKind.LeftBracket))
        {
            throw Error(
                Current,
                "暂不支持嵌套数组类型。");
        }

        return new TypeSyntax(
            start.Location,
            TypeRef.FixedArrayOf(elementType, length));
    }

    private bool Check(TokenKind kind)
    {
        return Current.Kind == kind;
    }

    private Token Advance()
    {
        Token token = Current;

        if (token.Kind != TokenKind.EndOfFile)
        {
            _position++;
        }

        return token;
    }

    private bool Match(TokenKind kind)
    {
        if (!Check(kind))
        {
            return false;
        }

        Advance();
        return true;
    }

    private Token Expect(TokenKind kind, string message)
    {
        if (Check(kind))
        {
            return Advance();
        }

        throw Error(Current, message);
    }

    private Token Peek(int offset)
    {
        int index = _position + offset;
        return index < _tokens.Count
            ? _tokens[index]
            : _tokens[^1];
    }

    private Token Current => _tokens[_position];

    private static CompileException Error(
        Token token,
        string message)
    {
        return new CompileException(token.Location, message);
    }
}
