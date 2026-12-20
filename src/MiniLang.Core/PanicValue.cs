namespace MiniLang.Core;

/// <summary>
/// panic/recover 值：可以是“无 panic”状态，或携带 panic 消息。
/// </summary>
public sealed class PanicValue : IEquatable<PanicValue>
{
    private PanicValue(bool hasPanic, string message)
    {
        HasPanic = hasPanic;
        Message = message;
    }

    public static PanicValue NoPanic { get; } =
        new(hasPanic: false, string.Empty);

    public bool HasPanic { get; }

    public string Message { get; }

    public static PanicValue FromMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new PanicValue(hasPanic: true, message);
    }

    public bool Equals(PanicValue? other)
    {
        return other is not null &&
               HasPanic == other.HasPanic &&
               (!HasPanic ||
                string.Equals(
                    Message,
                    other.Message,
                    StringComparison.Ordinal));
    }

    public override bool Equals(object? obj)
    {
        return obj is PanicValue other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HasPanic
            ? HashCode.Combine(true, Message)
            : HashCode.Combine(false, string.Empty);
    }

    public override string ToString()
    {
        return HasPanic ? "<panic: " + Message + ">" : "noPanic";
    }
}
