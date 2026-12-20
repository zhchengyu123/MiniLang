namespace MiniLang.Compiler.Syntax;

/// <summary>一元运算符。</summary>
internal enum UnaryOperator
{
    Negate,
    LogicalNot
}

/// <summary>二元运算符。</summary>
internal enum BinaryOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
    Power,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    LogicalAnd,
    LogicalOr
}
