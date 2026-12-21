namespace MiniLang.Core;

/// <summary>
/// 指向可变 struct 存储位置的内部引用。它只作为实例方法的隐式
/// this 接收者传递，不会暴露给源码层。
/// </summary>
public sealed class ReferenceValue
{
    private readonly Func<Value> _getter;
    private readonly Action<Value> _setter;

    public ReferenceValue(
        TypeRef targetType,
        Func<Value> getter,
        Action<Value> setter)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentNullException.ThrowIfNull(getter);
        ArgumentNullException.ThrowIfNull(setter);

        if (!TypeRefInfo.IsUserStruct(targetType) ||
            !TypeRefInfo.IsValid(targetType))
        {
            throw new ArgumentException(
                "struct 引用必须指向有效的 struct 类型。",
                nameof(targetType));
        }

        TargetType = targetType;
        Type = TypeRef.ReferenceOf(targetType);
        _getter = getter;
        _setter = setter;
    }

    /// <summary>引用值自身的类型（内部引用类型）。</summary>
    public TypeRef Type { get; }

    /// <summary>被引用的 struct 类型。</summary>
    public TypeRef TargetType { get; }

    public Value GetValue()
    {
        return _getter();
    }

    public void SetValue(Value value)
    {
        if (value.Type != TargetType)
        {
            throw new InvalidOperationException(
                "不能把类型为 " +
                TypeRefInfo.ToKeyword(value.Type) +
                " 的值存入 " +
                TypeRefInfo.ToKeyword(TargetType) +
                " 引用。");
        }

        _setter(value);
    }
}
