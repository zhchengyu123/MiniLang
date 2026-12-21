using MiniLang.Core;
using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler.Semantics;

/// <summary>
/// 把泛型函数模板按类型实参替换并克隆为普通的函数声明。
/// 所有绑定注解都会在克隆结果上重新生成。
/// </summary>
internal static class GenericSpecializer
{
    public static FunctionDeclaration Specialize(
        FunctionDeclaration template,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(typeArguments);

        ParameterSyntax[] parameters = template.Parameters
            .Select(parameter => new ParameterSyntax(
                parameter.Location,
                parameter.Name,
                CloneType(parameter.Type, typeArguments)))
            .ToArray();

        TypeSyntax? returnType = template.ReturnTypeSyntax is null
            ? null
            : CloneType(template.ReturnTypeSyntax, typeArguments);

        BlockStatement body = (BlockStatement)CloneStatement(
            template.Body,
            typeArguments);

        return new FunctionDeclaration(
            template.Location,
            template.Name,
            template.NameLocation,
            parameters,
            returnType,
            body,
            Array.Empty<string>());
    }

    private static TypeSyntax CloneType(
        TypeSyntax type,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        if (type.TypeExpression is not null)
        {
            return new TypeSyntax(
                type.Location,
                CloneExpression(type.TypeExpression, typeArguments));
        }

        TypeRef? concrete = type.Type;
        if (concrete is null)
        {
            throw new InvalidOperationException(
                "类型语法既没有类型，也没有类型表达式。");
        }

        return new TypeSyntax(
            type.Location,
            Substitute(concrete, typeArguments));
    }

    private static TypeRef Substitute(
        TypeRef type,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        if (type.IsTypeParameter)
        {
            string name =
                type.TypeParameterName ??
                throw new InvalidOperationException(
                    "类型参数缺少名称。");

            if (!typeArguments.TryGetValue(
                    name,
                    out TypeRef? replacement))
            {
                throw new InvalidOperationException(
                    "类型参数 '" + name + "' 没有对应的类型实参。");
            }

            return replacement;
        }

        if (type.IsArray)
        {
            TypeRef element = Substitute(
                TypeRefInfo.GetArrayElementType(type),
                typeArguments);
            return type.FixedLength is int length
                ? TypeRef.FixedArrayOf(element, length)
                : TypeRef.DynamicArrayOf(element);
        }

        if (type.IsFunction)
        {
            FunctionTypeInfo functionType =
                type.FunctionType ??
                throw new InvalidOperationException(
                    "函数类型缺少函数签名。");
            return TypeRef.FunctionTypeOf(
                functionType.ParameterTypes
                    .Select(parameter =>
                        Substitute(parameter, typeArguments))
                    .ToArray(),
                Substitute(
                    functionType.ReturnType,
                    typeArguments));
        }

        if (type.IsResult)
        {
            TypeRef argument =
                type.ResultTypeArgument ??
                throw new InvalidOperationException(
                    "Result 类型缺少类型实参。");
            return TypeRef.ResultOf(
                Substitute(argument, typeArguments));
        }

        if (type.IsReference && type.ElementType is not null)
        {
            return TypeRef.ReferenceOf(
                Substitute(type.ElementType, typeArguments));
        }

        return type;
    }

    private static VariableDeclarationSyntax CloneVariableDeclaration(
        VariableDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        return new VariableDeclarationSyntax(
            declaration.Location,
            declaration.Name,
            declaration.NameLocation,
            declaration.Type is null
                ? null
                : CloneType(declaration.Type, typeArguments),
            CloneExpression(declaration.Initializer, typeArguments));
    }

    private static Statement CloneStatement(
        Statement statement,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        return statement switch
        {
            BlockStatement block => new BlockStatement(
                block.Location,
                block.Statements
                    .Select(item =>
                        CloneStatement(item, typeArguments))
                    .ToArray()),

            VariableDeclarationStatement variable =>
                new VariableDeclarationStatement(
                    CloneVariableDeclaration(
                        variable.Declaration,
                        typeArguments)),

            EmptyStatement empty => new EmptyStatement(empty.Location),

            IfStatement ifStatement => new IfStatement(
                ifStatement.Location,
                CloneExpression(
                    ifStatement.Condition,
                    typeArguments),
                CloneStatement(
                    ifStatement.ThenStatement,
                    typeArguments),
                ifStatement.ElseStatement is null
                    ? null
                    : CloneStatement(
                        ifStatement.ElseStatement,
                        typeArguments)),

            WhileStatement whileStatement => new WhileStatement(
                whileStatement.Location,
                CloneExpression(
                    whileStatement.Condition,
                    typeArguments),
                CloneStatement(
                    whileStatement.Body,
                    typeArguments)),

            ForStatement forStatement => new ForStatement(
                forStatement.Location,
                forStatement.Initializer is null
                    ? null
                    : CloneStatement(
                        forStatement.Initializer,
                        typeArguments),
                forStatement.Condition is null
                    ? null
                    : CloneExpression(
                        forStatement.Condition,
                        typeArguments),
                forStatement.Update is null
                    ? null
                    : CloneStatement(
                        forStatement.Update,
                        typeArguments),
                CloneStatement(
                    forStatement.Body,
                    typeArguments)),

            ReturnStatement returnStatement => new ReturnStatement(
                returnStatement.Location,
                returnStatement.Value is null
                    ? null
                    : CloneExpression(
                        returnStatement.Value,
                        typeArguments)),

            BreakStatement breakStatement =>
                new BreakStatement(breakStatement.Location),

            ContinueStatement continueStatement =>
                new ContinueStatement(continueStatement.Location),

            AssignmentStatement assignment => new AssignmentStatement(
                assignment.Location,
                assignment.Name,
                CloneExpression(assignment.Value, typeArguments),
                assignment.Qualifier),

            IndexAssignmentStatement indexAssignment =>
                new IndexAssignmentStatement(
                    indexAssignment.Location,
                    (IndexExpression)CloneExpression(
                        indexAssignment.Target,
                        typeArguments),
                    CloneExpression(
                        indexAssignment.Value,
                        typeArguments)),

            MemberAssignmentStatement memberAssignment =>
                new MemberAssignmentStatement(
                    memberAssignment.Location,
                    (MemberAccessExpression)CloneExpression(
                        memberAssignment.Target,
                        typeArguments),
                    CloneExpression(
                        memberAssignment.Value,
                        typeArguments)),

            ExpressionStatement expressionStatement =>
                new ExpressionStatement(
                    CloneExpression(
                        expressionStatement.Expression,
                        typeArguments)),

            DeferStatement deferStatement =>
                new DeferStatement(
                    deferStatement.Location,
                    (CallExpression)CloneExpression(
                        deferStatement.Call,
                        typeArguments)),

            _ => throw new InvalidOperationException(
                "未知的语句节点。")
        };
    }

    private static Expression CloneExpression(
        Expression expression,
        IReadOnlyDictionary<string, TypeRef> typeArguments)
    {
        return expression switch
        {
            IntLiteralExpression integer =>
                new IntLiteralExpression(
                    integer.Location,
                    integer.Text,
                    integer.FixedType),

            RealLiteralExpression real =>
                new RealLiteralExpression(
                    real.Location,
                    real.Text,
                    real.FixedType),

            CharLiteralExpression character =>
                new CharLiteralExpression(
                    character.Location,
                    character.Value),

            BoolLiteralExpression boolean =>
                new BoolLiteralExpression(
                    boolean.Location,
                    boolean.Value),

            StringLiteralExpression text =>
                new StringLiteralExpression(
                    text.Location,
                    text.Value),

            IdentifierExpression identifier =>
                new IdentifierExpression(
                    identifier.Location,
                    identifier.Name)
                {
                    Qualifier = identifier.Qualifier
                },

            NoPanicExpression noPanic =>
                new NoPanicExpression(noPanic.Location),

            UnaryExpression unary => new UnaryExpression(
                unary.Location,
                unary.Operator,
                CloneExpression(unary.Operand, typeArguments)),

            BinaryExpression binary => new BinaryExpression(
                binary.Location,
                binary.Operator,
                binary.OperatorLocation,
                CloneExpression(binary.Left, typeArguments),
                CloneExpression(binary.Right, typeArguments)),

            ConversionExpression conversion =>
                new ConversionExpression(
                    conversion.Location,
                    Substitute(
                        conversion.TargetType,
                        typeArguments),
                    CloneExpression(
                        conversion.Operand,
                        typeArguments)),

            TypeOfExpression typeOf => new TypeOfExpression(
                typeOf.Location,
                CloneExpression(typeOf.Operand, typeArguments)),

            CallExpression call => new CallExpression(
                call.Location,
                call.Name,
                call.Arguments
                    .Select(argument =>
                        CloneExpression(argument, typeArguments))
                    .ToArray(),
                call.Qualifier),

            FunctionLiteralExpression functionLiteral =>
                new FunctionLiteralExpression(
                    functionLiteral.Location,
                    functionLiteral.Parameters
                        .Select(parameter =>
                            new ParameterSyntax(
                                parameter.Location,
                                parameter.Name,
                                CloneType(
                                    parameter.Type,
                                    typeArguments)))
                        .ToArray(),
                    functionLiteral.ReturnType is null
                        ? null
                        : CloneType(
                            functionLiteral.ReturnType,
                            typeArguments),
                    (BlockStatement)CloneStatement(
                        functionLiteral.Body,
                        typeArguments)),

            ArrayLiteralExpression array => new ArrayLiteralExpression(
                array.Location,
                array.Elements
                    .Select(element =>
                        CloneExpression(element, typeArguments))
                    .ToArray()),

            ArrayRepeatExpression repeat => new ArrayRepeatExpression(
                repeat.Location,
                CloneExpression(repeat.Value, typeArguments),
                CloneExpression(repeat.Count, typeArguments)),

            IndexExpression index => new IndexExpression(
                index.Location,
                CloneExpression(index.Array, typeArguments),
                CloneExpression(index.Index, typeArguments)),

            MemberAccessExpression access => new MemberAccessExpression(
                access.Location,
                CloneExpression(access.Target, typeArguments),
                access.MemberName,
                access.MemberLocation),

            MemberCallExpression call => new MemberCallExpression(
                call.Location,
                CloneExpression(call.Target, typeArguments),
                call.MemberName,
                call.MemberLocation,
                call.Arguments
                    .Select(argument =>
                        CloneExpression(argument, typeArguments))
                    .ToArray()),

            NewExpression creation => new NewExpression(
                creation.Location,
                Substitute(creation.NamedType, typeArguments),
                creation.Arguments
                    .Select(argument =>
                        CloneExpression(argument, typeArguments))
                    .ToArray()),

            NullLiteralExpression nullLiteral =>
                new NullLiteralExpression(nullLiteral.Location),

            ThisExpression thisExpression =>
                new ThisExpression(thisExpression.Location),

            _ => throw new InvalidOperationException(
                "未知的表达式节点。")
        };
    }
}
