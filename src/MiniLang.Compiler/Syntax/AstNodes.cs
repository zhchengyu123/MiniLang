using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Compiler.Semantics;
using MiniLang.Numerics;

namespace MiniLang.Compiler.Syntax;

internal abstract class AstNode
{
    protected AstNode(SourceLocation location)
    {
        Location = location;
    }

    public SourceLocation Location { get; }
}

internal sealed class CompilationUnit
{
    public CompilationUnit(
        IReadOnlyList<TopLevelItem> items,
        SourceLocation endLocation)
    {
        ArgumentNullException.ThrowIfNull(items);

        Items = items.ToArray();
        EndLocation = endLocation;
    }

    public IReadOnlyList<TopLevelItem> Items { get; }

    public SourceLocation EndLocation { get; }
}

internal abstract class TopLevelItem : AstNode
{
    protected TopLevelItem(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class FunctionDeclaration : TopLevelItem
{
    public FunctionDeclaration(
        SourceLocation location,
        string name,
        SourceLocation nameLocation,
        IReadOnlyList<ParameterSyntax> parameters,
        TypeSyntax? returnType,
        BlockStatement body,
        IReadOnlyList<string>? typeParameters = null)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(body);

        Name = name;
        NameLocation = nameLocation;
        Parameters = parameters.ToArray();
        ReturnTypeSyntax = returnType;
        Body = body;
        TypeParameters = typeParameters?.ToArray() ??
                         Array.Empty<string>();
    }

    public string Name { get; }

    public SourceLocation NameLocation { get; }

    public IReadOnlyList<ParameterSyntax> Parameters { get; }

    public TypeSyntax? ReturnTypeSyntax { get; }

    public BlockStatement Body { get; }

    public IReadOnlyList<string> TypeParameters { get; }

    public FunctionSymbol? Symbol { get; set; }
}

internal sealed class GlobalVariableDeclaration : TopLevelItem
{
    public GlobalVariableDeclaration(VariableDeclarationSyntax declaration)
        : base(declaration.Location)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        Declaration = declaration;
    }

    public VariableDeclarationSyntax Declaration { get; }

    public GlobalVariableSymbol? Symbol { get; set; }
}

internal sealed class TypeDeclaration : TopLevelItem
{
    public TypeDeclaration(
        SourceLocation location,
        string name,
        SourceLocation nameLocation,
        bool isClass,
        IReadOnlyList<FieldDeclaration> fields,
        IReadOnlyList<MethodDeclaration> methods)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(methods);

        Name = name;
        NameLocation = nameLocation;
        IsClass = isClass;
        Fields = fields.ToArray();
        Methods = methods.ToArray();
    }

    public string Name { get; }

    public SourceLocation NameLocation { get; }

    public bool IsClass { get; }

    public IReadOnlyList<FieldDeclaration> Fields { get; }

    public IReadOnlyList<MethodDeclaration> Methods { get; }

    public TypeSymbol? Symbol { get; set; }
}

internal sealed class FieldDeclaration : AstNode
{
    public FieldDeclaration(
        SourceLocation location,
        string name,
        SourceLocation nameLocation,
        TypeSyntax type)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(type);
        Name = name;
        NameLocation = nameLocation;
        Type = type;
    }

    public string Name { get; }

    public SourceLocation NameLocation { get; }

    public TypeSyntax Type { get; }

    public FieldSymbol? Symbol { get; set; }
}

internal sealed class MethodDeclaration : AstNode
{
    public MethodDeclaration(
        SourceLocation location,
        string name,
        SourceLocation nameLocation,
        IReadOnlyList<ParameterSyntax> parameters,
        TypeSyntax returnType,
        BlockStatement body)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(returnType);
        ArgumentNullException.ThrowIfNull(body);

        Name = name;
        NameLocation = nameLocation;
        Parameters = parameters.ToArray();
        ReturnTypeSyntax = returnType;
        Body = body;
    }

    public string Name { get; }

    public SourceLocation NameLocation { get; }

    public IReadOnlyList<ParameterSyntax> Parameters { get; }

    public TypeSyntax ReturnTypeSyntax { get; }

    public BlockStatement Body { get; }

    public FunctionSymbol? Symbol { get; set; }
}

internal sealed class TopLevelStatementItem : TopLevelItem
{
    public TopLevelStatementItem(Statement statement)
        : base(statement.Location)
    {
        ArgumentNullException.ThrowIfNull(statement);
        Statement = statement;
    }

    public Statement Statement { get; }
}

internal sealed class ImportDeclaration : TopLevelItem
{
    public ImportDeclaration(
        SourceLocation location,
        string path,
        SourceLocation pathLocation)
        : base(location)
    {
        Path = path;
        PathLocation = pathLocation;
    }

    public string Path { get; }

    public SourceLocation PathLocation { get; }
}

internal sealed class ParameterSyntax : AstNode
{
    public ParameterSyntax(
        SourceLocation location,
        string name,
        TypeSyntax type)
        : base(location)
    {
        Name = name;
        Type = type;
    }

    public string Name { get; }

    public TypeSyntax Type { get; }
}

internal sealed class TypeSyntax : AstNode
{
    public TypeSyntax(SourceLocation location, TypeRef type)
        : base(location)
    {
        Type = type;
    }

    public TypeSyntax(SourceLocation location, Expression typeExpression)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(typeExpression);
        TypeExpression = typeExpression;
    }

    /// <summary>
    /// 已解析的类型；使用 typeof 类型表达式时在绑定阶段解析。
    /// </summary>
    public TypeRef? Type { get; private set; }

    /// <summary>typeof 类型表达式中的操作数表达式；普通类型为 null。</summary>
    public Expression? TypeExpression { get; }

    public bool IsTypeExpression => TypeExpression is not null;

    public void Resolve(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (Type is not null)
        {
            throw new InvalidOperationException(
                "类型语法已经解析。");
        }

        Type = type;
    }

    /// <summary>在解析用户类型名时替换已构造的类型。</summary>
    public void ReplaceResolvedType(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (TypeExpression is not null)
        {
            throw new InvalidOperationException(
                "类型表达式不能替换为已解析类型。");
        }

        Type = type;
    }
}

internal sealed class VariableDeclarationSyntax : AstNode
{
    public VariableDeclarationSyntax(
        SourceLocation location,
        string name,
        SourceLocation nameLocation,
        TypeSyntax? type,
        Expression initializer)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(initializer);

        Name = name;
        NameLocation = nameLocation;
        Type = type;
        Initializer = initializer;
    }

    public string Name { get; }

    public SourceLocation NameLocation { get; }

    public TypeSyntax? Type { get; }

    public Expression Initializer { get; }
}

internal abstract class Statement : AstNode
{
    protected Statement(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class BlockStatement : Statement
{
    public BlockStatement(
        SourceLocation location,
        IReadOnlyList<Statement> statements)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(statements);
        Statements = statements.ToArray();
    }

    public IReadOnlyList<Statement> Statements { get; }
}

internal sealed class VariableDeclarationStatement : Statement
{
    public VariableDeclarationStatement(VariableDeclarationSyntax declaration)
        : base(declaration.Location)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        Declaration = declaration;
    }

    public VariableDeclarationSyntax Declaration { get; }

    public LocalVariableSymbol? Symbol { get; set; }
}

internal sealed class EmptyStatement : Statement
{
    public EmptyStatement(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class IfStatement : Statement
{
    public IfStatement(
        SourceLocation location,
        Expression condition,
        Statement thenStatement,
        Statement? elseStatement)
        : base(location)
    {
        Condition = condition;
        ThenStatement = thenStatement;
        ElseStatement = elseStatement;
    }

    public Expression Condition { get; }

    public Statement ThenStatement { get; }

    public Statement? ElseStatement { get; }
}

internal sealed class WhileStatement : Statement
{
    public WhileStatement(
        SourceLocation location,
        Expression condition,
        Statement body)
        : base(location)
    {
        Condition = condition;
        Body = body;
    }

    public Expression Condition { get; }

    public Statement Body { get; }
}

internal sealed class ForStatement : Statement
{
    public ForStatement(
        SourceLocation location,
        Statement? initializer,
        Expression? condition,
        Statement? update,
        Statement body)
        : base(location)
    {
        Initializer = initializer;
        Condition = condition;
        Update = update;
        Body = body;
    }

    public Statement? Initializer { get; }

    public Expression? Condition { get; }

    public Statement? Update { get; }

    public Statement Body { get; }
}

internal sealed class ReturnStatement : Statement
{
    public ReturnStatement(SourceLocation location, Expression? value)
        : base(location)
    {
        Value = value;
    }

    public Expression? Value { get; }
}

internal sealed class BreakStatement : Statement
{
    public BreakStatement(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class ContinueStatement : Statement
{
    public ContinueStatement(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class AssignmentStatement : Statement
{
    public AssignmentStatement(
        SourceLocation location,
        string name,
        Expression value,
        string? qualifier = null)
        : base(location)
    {
        Name = name;
        Value = value;
        Qualifier = qualifier;
    }

    public string Name { get; }

    public string? Qualifier { get; }

    public Expression Value { get; }

    public VariableSymbol? Target { get; set; }

    public int CaptureDepth { get; set; }

    public FieldSymbol? Field { get; set; }

    public VariableSymbol? FieldReceiver { get; set; }

    public int FieldReceiverCaptureDepth { get; set; }
}

internal sealed class IndexAssignmentStatement : Statement
{
    public IndexAssignmentStatement(
        SourceLocation location,
        IndexExpression target,
        Expression value)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(value);
        Target = target;
        Value = value;
    }

    public IndexExpression Target { get; }

    public Expression Value { get; }
}

internal sealed class MemberAssignmentStatement : Statement
{
    public MemberAssignmentStatement(
        SourceLocation location,
        MemberAccessExpression target,
        Expression value)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(value);
        Target = target;
        Value = value;
    }

    public MemberAccessExpression Target { get; }

    public Expression Value { get; }

    /// <summary>赋值目标如果是字段，表示该字段。</summary>
    public FieldSymbol? Field { get; set; }
}

internal sealed class ExpressionStatement : Statement
{
    public ExpressionStatement(Expression expression)
        : base(expression.Location)
    {
        Expression = expression;
    }

    public Expression Expression { get; }
}

internal sealed class DeferStatement : Statement
{
    public DeferStatement(
        SourceLocation location,
        CallExpression call)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(call);
        Call = call;
    }

    public CallExpression Call { get; }
}

internal abstract class Expression : AstNode
{
    protected Expression(SourceLocation location)
        : base(location)
    {
    }

    /// <summary>由绑定阶段设置的表达式类型。</summary>
    public TypeRef Type { get; set; } = TypeRef.Void;
}

internal sealed class IntLiteralExpression : Expression
{
    public IntLiteralExpression(
        SourceLocation location,
        string text,
        TypeRef? fixedType = null)
        : base(location)
    {
        Text = text;
        FixedType = fixedType;
    }

    public string Text { get; }

    public TypeRef? FixedType { get; }

    public BigInteger Value { get; set; }
}

internal sealed class RealLiteralExpression : Expression
{
    public RealLiteralExpression(
        SourceLocation location,
        string text,
        TypeRef? fixedType = null)
        : base(location)
    {
        Text = text;
        FixedType = fixedType;
    }

    public string Text { get; }

    public TypeRef? FixedType { get; }

    public BigReal? Value { get; set; }

    public double? FloatingValue { get; set; }
}

internal sealed class CharLiteralExpression : Expression
{
    public CharLiteralExpression(SourceLocation location, int value)
        : base(location)
    {
        Value = value;
    }

    public int Value { get; }
}

internal sealed class BoolLiteralExpression : Expression
{
    public BoolLiteralExpression(SourceLocation location, bool value)
        : base(location)
    {
        Value = value;
    }

    public bool Value { get; }
}

internal sealed class StringLiteralExpression : Expression
{
    public StringLiteralExpression(SourceLocation location, string value)
        : base(location)
    {
        Value = value;
    }

    public string Value { get; }
}

internal sealed class IdentifierExpression : Expression
{
    public IdentifierExpression(SourceLocation location, string name)
        : base(location)
    {
        Name = name;
    }

    public string Name { get; }

    public string? Qualifier { get; set; }

    public VariableSymbol? Symbol { get; set; }

    public int CaptureDepth { get; set; }

    public FunctionSymbol? UserFunction { get; set; }

    public BuiltinDescriptor? Builtin { get; set; }

    public FieldSymbol? Field { get; set; }

    public VariableSymbol? FieldReceiver { get; set; }

    public int FieldReceiverCaptureDepth { get; set; }
}

internal sealed class NoPanicExpression : Expression
{
    public NoPanicExpression(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class UnaryExpression : Expression
{
    public UnaryExpression(
        SourceLocation location,
        UnaryOperator @operator,
        Expression operand)
        : base(location)
    {
        Operator = @operator;
        Operand = operand;
    }

    public UnaryOperator Operator { get; }

    public Expression Operand { get; }
}

internal sealed class BinaryExpression : Expression
{
    public BinaryExpression(
        SourceLocation location,
        BinaryOperator @operator,
        SourceLocation operatorLocation,
        Expression left,
        Expression right)
        : base(location)
    {
        Operator = @operator;
        OperatorLocation = operatorLocation;
        Left = left;
        Right = right;
    }

    public BinaryOperator Operator { get; }

    public SourceLocation OperatorLocation { get; }

    public Expression Left { get; }

    public Expression Right { get; }
}

internal sealed class ConversionExpression : Expression
{
    public ConversionExpression(
        SourceLocation location,
        TypeRef targetType,
        Expression operand)
        : base(location)
    {
        TargetType = targetType;
        Operand = operand;
    }

    public TypeRef TargetType { get; }

    public Expression Operand { get; }
}

internal sealed class TypeOfExpression : Expression
{
    public TypeOfExpression(
        SourceLocation location,
        Expression operand)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(operand);
        Operand = operand;
    }

    public Expression Operand { get; }
}

internal sealed class CallExpression : Expression
{
    public CallExpression(
        SourceLocation location,
        string name,
        IReadOnlyList<Expression> arguments,
        string? qualifier = null)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        Name = name;
        Arguments = arguments.ToArray();
        Qualifier = qualifier;
    }

    public string Name { get; }

    public string? Qualifier { get; }

    public IReadOnlyList<Expression> Arguments { get; }

    public FunctionSymbol? UserFunction { get; set; }

    public BuiltinDescriptor? Builtin { get; set; }

    public CompilerIntrinsic? Intrinsic { get; set; }

    public VariableSymbol? IndirectVariable { get; set; }

    public int IndirectCaptureDepth { get; set; }

    /// <summary>方法调用时解析到的实例方法（接收者作为隐藏的首个实参）。</summary>
    public FunctionSymbol? Method { get; set; }

    public VariableSymbol? MethodReceiverVariable { get; set; }

    public int MethodReceiverCaptureDepth { get; set; }
}

internal sealed class FunctionLiteralExpression : Expression
{
    public FunctionLiteralExpression(
        SourceLocation location,
        IReadOnlyList<ParameterSyntax> parameters,
        TypeSyntax? returnType,
        BlockStatement body)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(body);
        Parameters = parameters.ToArray();
        ReturnType = returnType;
        Body = body;
    }

    public IReadOnlyList<ParameterSyntax> Parameters { get; }

    public TypeSyntax? ReturnType { get; }

    public BlockStatement Body { get; }

    public FunctionSymbol? Symbol { get; set; }
}

internal sealed class ArrayLiteralExpression : Expression
{
    public ArrayLiteralExpression(
        SourceLocation location,
        IReadOnlyList<Expression> elements)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(elements);
        Elements = elements.ToArray();
    }

    public IReadOnlyList<Expression> Elements { get; }
}

internal sealed class ArrayRepeatExpression : Expression
{
    public ArrayRepeatExpression(
        SourceLocation location,
        Expression value,
        Expression count)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(count);
        Value = value;
        Count = count;
    }

    public Expression Value { get; }

    public Expression Count { get; }
}

internal sealed class IndexExpression : Expression
{
    public IndexExpression(
        SourceLocation location,
        Expression array,
        Expression index)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentNullException.ThrowIfNull(index);
        Array = array;
        Index = index;
    }

    public Expression Array { get; }

    public Expression Index { get; }
}

internal sealed class MemberAccessExpression : Expression
{
    public MemberAccessExpression(
        SourceLocation location,
        Expression target,
        string memberName,
        SourceLocation memberLocation)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(target);
        Target = target;
        MemberName = memberName;
        MemberLocation = memberLocation;
    }

    public Expression Target { get; }

    public string MemberName { get; }

    public SourceLocation MemberLocation { get; }

    public FieldSymbol? Field { get; set; }
}

internal sealed class MemberCallExpression : Expression
{
    public MemberCallExpression(
        SourceLocation location,
        Expression target,
        string memberName,
        SourceLocation memberLocation,
        IReadOnlyList<Expression> arguments)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(arguments);
        Target = target;
        MemberName = memberName;
        MemberLocation = memberLocation;
        Arguments = arguments.ToArray();
    }

    public Expression Target { get; }

    public string MemberName { get; }

    public SourceLocation MemberLocation { get; }

    public IReadOnlyList<Expression> Arguments { get; }

    public FunctionSymbol? Method { get; set; }
}

internal sealed class NewExpression : Expression
{
    public NewExpression(
        SourceLocation location,
        TypeRef namedType,
        IReadOnlyList<Expression> arguments)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(namedType);
        ArgumentNullException.ThrowIfNull(arguments);
        NamedType = namedType;
        Arguments = arguments.ToArray();
    }

    public TypeRef NamedType { get; }

    public IReadOnlyList<Expression> Arguments { get; }

    public TypeSymbol? Symbol { get; set; }
}

internal sealed class NullLiteralExpression : Expression
{
    public NullLiteralExpression(SourceLocation location)
        : base(location)
    {
    }
}

internal sealed class ThisExpression : Expression
{
    public ThisExpression(SourceLocation location)
        : base(location)
    {
    }

    public VariableSymbol? Receiver { get; set; }
}
