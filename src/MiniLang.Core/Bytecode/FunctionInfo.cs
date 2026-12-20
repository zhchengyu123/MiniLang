using MiniLang.Core;

namespace MiniLang.Core.Bytecode;

/// <summary>
/// 一个函数的完整元数据。
///
/// 参数槽排在前面，局部变量槽紧随其后。ParameterTypes/ParameterNames
/// 与 LocalTypes/LocalNames 只描述非参数的局部变量；模块编码时参数先写入。
/// </summary>
public sealed class FunctionInfo
{
    public FunctionInfo(
        string name,
        TypeRef returnType,
        IReadOnlyList<TypeRef> parameterTypes,
        IReadOnlyList<string> parameterNames,
        IReadOnlyList<TypeRef> localTypes,
        IReadOnlyList<string> localNames,
        IReadOnlyList<Instruction> instructions)
    {
        ParameterTypes = CopyRequired(parameterTypes, nameof(parameterTypes));
        ParameterNames = CopyRequired(parameterNames, nameof(parameterNames));
        LocalTypes = CopyRequired(localTypes, nameof(localTypes));
        LocalNames = CopyRequired(localNames, nameof(localNames));
        Instructions = CopyRequired(instructions, nameof(instructions));

        if (ParameterTypes.Count != ParameterNames.Count)
        {
            throw new ArgumentException(
                "参数类型数量与参数名称数量不一致。");
        }

        if (LocalTypes.Count != LocalNames.Count)
        {
            throw new ArgumentException(
                "局部变量类型数量与局部变量名称数量不一致。");
        }

        Name = name;
        ReturnType = returnType;
    }

    /// <summary>函数名。</summary>
    public string Name { get; }

    /// <summary>返回类型。</summary>
    public TypeRef ReturnType { get; }

    /// <summary>参数类型，按槽顺序排列。</summary>
    public IReadOnlyList<TypeRef> ParameterTypes { get; }

    /// <summary>参数名称，按槽顺序排列。</summary>
    public IReadOnlyList<string> ParameterNames { get; }

    /// <summary>非参数局部变量类型，按槽顺序排列。</summary>
    public IReadOnlyList<TypeRef> LocalTypes { get; }

    /// <summary>非参数局部变量名称，按槽顺序排列。</summary>
    public IReadOnlyList<string> LocalNames { get; }

    /// <summary>指令序列。</summary>
    public IReadOnlyList<Instruction> Instructions { get; }

    /// <summary>参数数量。</summary>
    public int ParameterCount => ParameterTypes.Count;

    /// <summary>非参数局部变量数量。</summary>
    public int LocalCount => LocalTypes.Count;

    /// <summary>参数与局部变量总槽数。</summary>
    public int SlotCount => ParameterCount + LocalCount;

    private static T[] CopyRequired<T>(
        IReadOnlyList<T>? source,
        string parameterName)
    {
        if (source is null)
        {
            throw new ArgumentNullException(parameterName);
        }

        T[] copy = new T[source.Count];
        for (int index = 0; index < source.Count; index++)
        {
            copy[index] = source[index];
        }

        return copy;
    }
}
