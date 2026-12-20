namespace MiniLang.Core;

/// <summary>
/// 内置 Result&lt;T&gt; 联合值：Ok(value) 或 Err(error)。
/// </summary>
public sealed class ResultValue : IEquatable<ResultValue>
{
    private ResultValue(
        TypeRef type,
        bool isOk,
        Value value,
        Value error)
    {
        Type = type;
        IsOk = isOk;
        Value = value;
        Error = error;
    }

    public TypeRef Type { get; }

    public bool IsOk { get; }

    public Value Value { get; }

    public Value Error { get; }

    public static ResultValue Ok(Value value)
    {
        if (!TypeRefInfo.IsValueType(value.Type))
        {
            throw new ArgumentException(
                "Result.Ok 需要值类型。",
                nameof(value));
        }

        return new ResultValue(
            TypeRef.ResultOf(value.Type),
            isOk: true,
            value,
            default);
    }

    public static ResultValue ErrorOf(TypeRef resultType, Value error)
    {
        ArgumentNullException.ThrowIfNull(resultType);

        if (!resultType.IsResult)
        {
            throw new ArgumentException(
                "Result.Err 需要 Result 类型。",
                nameof(resultType));
        }

        if (!error.IsError)
        {
            throw new ArgumentException(
                "Result.Err 需要 error 值。",
                nameof(error));
        }

        return new ResultValue(
            resultType,
            isOk: false,
            default,
            error);
    }

    public bool Equals(ResultValue? other)
    {
        if (other is null ||
            Type != other.Type ||
            IsOk != other.IsOk)
        {
            return false;
        }

        return IsOk
            ? Value.Equals(other.Value)
            : Error.Equals(other.Error);
    }

    public override bool Equals(object? obj)
    {
        return obj is ResultValue other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            Type,
            IsOk,
            IsOk ? Value : Error);
    }

    public override string ToString()
    {
        return IsOk
            ? "<ok " + Value + ">"
            : "<err " + Error + ">";
    }
}
