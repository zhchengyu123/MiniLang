namespace MiniLang.Core;

/// <summary>
/// 函数调用环境。保存当前函数调用的参数/局部变量槽，并通过 Parent
/// 链接到创建闭包时的词法外层环境。
/// </summary>
public sealed class FunctionEnvironment
{
    private readonly Value[] _values;
    private readonly bool[] _initialized;
    private readonly TypeRef[] _slotTypes;
    private readonly string[] _slotNames;

    public FunctionEnvironment(
        FunctionEnvironment? parent,
        IReadOnlyList<TypeRef> slotTypes,
        IReadOnlyList<string> slotNames)
    {
        ArgumentNullException.ThrowIfNull(slotTypes);
        ArgumentNullException.ThrowIfNull(slotNames);

        if (slotTypes.Count != slotNames.Count)
        {
            throw new ArgumentException(
                "环境的槽类型数量与名称数量不一致。");
        }

        Parent = parent;
        _values = new Value[slotTypes.Count];
        _initialized = new bool[slotTypes.Count];
        _slotTypes = slotTypes.ToArray();
        _slotNames = slotNames.ToArray();
    }

    public FunctionEnvironment? Parent { get; }

    public int SlotCount => _values.Length;

    public TypeRef GetSlotType(int slot)
    {
        ValidateSlot(slot);
        return _slotTypes[slot];
    }

    public string GetSlotName(int slot)
    {
        ValidateSlot(slot);
        return _slotNames[slot];
    }

    public bool IsInitialized(int slot)
    {
        ValidateSlot(slot);
        return _initialized[slot];
    }

    public Value GetValue(int slot)
    {
        ValidateSlot(slot);
        return _values[slot];
    }

    public void SetValue(int slot, Value value)
    {
        ValidateSlot(slot);
        _values[slot] = value;
        _initialized[slot] = true;
    }

    private void ValidateSlot(int slot)
    {
        if (slot < 0 || slot >= _values.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                "环境槽索引超出范围。");
        }
    }
}
