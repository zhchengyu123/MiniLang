namespace MiniLang.Core;

/// <summary>函数值所引用的函数种类。</summary>
public enum FunctionValueKind
{
    Null,
    UserFunction,
    Builtin
}

/// <summary>
/// 一等函数值的运行时负载：引用一个用户函数或内置函数重载。
/// 非捕获函数值不保存环境；闭包支持将在后续阶段扩展。
/// </summary>
public sealed class FunctionValue : IEquatable<FunctionValue>
{
    private FunctionValue(
        FunctionValueKind kind,
        int id,
        TypeRef type)
    {
        if (!TypeRefInfo.IsValid(type) || !type.IsFunction)
        {
            throw new ArgumentException(
                "函数值的类型必须是有效的函数类型。",
                nameof(type));
        }

        Kind = kind;
        Id = id;
        Type = type;
    }

    public FunctionValueKind Kind { get; }

    public int Id { get; }

    public TypeRef Type { get; }

    public bool IsNull => Kind == FunctionValueKind.Null;

    public static FunctionValue Null(TypeRef type)
    {
        return new FunctionValue(FunctionValueKind.Null, 0, type);
    }

    public static FunctionValue UserFunction(
        int functionId,
        TypeRef type)
    {
        if (functionId < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(functionId));
        }

        return new FunctionValue(
            FunctionValueKind.UserFunction,
            functionId,
            type);
    }

    public static FunctionValue Builtin(
        int builtinId,
        TypeRef type)
    {
        if (builtinId < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(builtinId));
        }

        return new FunctionValue(
            FunctionValueKind.Builtin,
            builtinId,
            type);
    }

    public bool Equals(FunctionValue? other)
    {
        return other is not null &&
               Kind == other.Kind &&
               Id == other.Id &&
               Type == other.Type;
    }

    public override bool Equals(object? obj)
    {
        return obj is FunctionValue other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, Id, Type);
    }

    public override string ToString()
    {
        return Kind switch
        {
            FunctionValueKind.Null =>
                "<null function " + TypeRefInfo.ToKeyword(Type) + ">",

            FunctionValueKind.UserFunction =>
                "<function #" + Id + " " +
                TypeRefInfo.ToKeyword(Type) + ">",

            FunctionValueKind.Builtin =>
                "<builtin #" + Id + " " +
                TypeRefInfo.ToKeyword(Type) + ">",

            _ => "<function>"
        };
    }
}
