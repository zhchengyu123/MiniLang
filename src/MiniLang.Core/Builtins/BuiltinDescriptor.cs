namespace MiniLang.Core.Builtins;

/// <summary>
/// 一个内置函数重载的描述。
/// Symbol 是 .mlasm 中使用的稳定符号名，SourceName 是源语言中的函数名。
/// </summary>
public sealed class BuiltinDescriptor
{
    public BuiltinDescriptor(
        BuiltinId id,
        string symbol,
        string sourceName,
        IReadOnlyList<TypeRef> parameterTypes,
        TypeRef returnType)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentNullException.ThrowIfNull(sourceName);
        ArgumentNullException.ThrowIfNull(parameterTypes);

        Id = id;
        Symbol = symbol;
        SourceName = sourceName;
        ParameterTypes = Array.AsReadOnly(parameterTypes.ToArray());
        ReturnType = returnType;
    }

    /// <summary>内置函数重载 ID。</summary>
    public BuiltinId Id { get; }

    /// <summary>汇编器/反汇编器使用的稳定符号名，例如 print_int。</summary>
    public string Symbol { get; }

    /// <summary>源语言中的函数名，例如 print。</summary>
    public string SourceName { get; }

    /// <summary>参数类型列表。</summary>
    public IReadOnlyList<TypeRef> ParameterTypes { get; }

    /// <summary>返回类型。</summary>
    public TypeRef ReturnType { get; }

    /// <summary>参数个数。</summary>
    public int Arity => ParameterTypes.Count;
}
