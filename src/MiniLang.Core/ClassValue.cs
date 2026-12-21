namespace MiniLang.Core;

/// <summary>
/// 运行时 class 实例。class 使用引用语义，字段可在原对象上修改。
/// class 引用可以为 null；null 由 Value 的 class 类型配合空负载表示。
/// </summary>
public sealed class ClassValue
{
    private readonly Value[] _fields;

    public ClassValue(TypeRef type, IReadOnlyList<Value> fields)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(fields);

        if (!type.IsUserClass || !TypeRefInfo.IsValid(type))
        {
            throw new ArgumentException(
                "类型不是合法的 class 类型。",
                nameof(type));
        }

        Type = type;
        _fields = new Value[fields.Count];

        for (int index = 0; index < fields.Count; index++)
        {
            _fields[index] = fields[index];
        }
    }

    public TypeRef Type { get; }

    public IReadOnlyList<Value> Fields => _fields;

    public int FieldCount => _fields.Length;

    public Value GetField(int index)
    {
        return _fields[index];
    }

    public void SetField(int index, Value value)
    {
        if ((uint)index >= (uint)_fields.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        _fields[index] = value;
    }

    public override string ToString()
    {
        return "<class " + TypeRefInfo.ToKeyword(Type) + ">";
    }
}
