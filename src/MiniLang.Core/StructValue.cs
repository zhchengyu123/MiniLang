namespace MiniLang.Core;

/// <summary>
/// 运行时 struct 值。struct 使用值语义，因此字段不可变；
/// 修改字段会创建一个新的 StructValue。
/// </summary>
public sealed class StructValue : IEquatable<StructValue>
{
    private readonly Value[] _fields;

    public StructValue(TypeRef type, IReadOnlyList<Value> fields)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(fields);

        if (!type.IsUserStruct || !TypeRefInfo.IsValid(type))
        {
            throw new ArgumentException(
                "类型不是合法的 struct 类型。",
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

    /// <summary>返回把指定字段替换为新值后的 struct 值。</summary>
    public StructValue WithField(int index, Value value)
    {
        if ((uint)index >= (uint)_fields.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var fields = new Value[_fields.Length];
        Array.Copy(_fields, fields, _fields.Length);
        fields[index] = value;
        return new StructValue(Type, fields);
    }

    public bool Equals(StructValue? other)
    {
        if (other is null || Type != other.Type ||
            _fields.Length != other._fields.Length)
        {
            return false;
        }

        for (int index = 0; index < _fields.Length; index++)
        {
            if (!_fields[index].Equals(other._fields[index]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj)
    {
        return obj is StructValue other && Equals(other);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Type);

        foreach (Value field in _fields)
        {
            hash.Add(field);
        }

        return hash.ToHashCode();
    }

    public override string ToString()
    {
        return "<struct " + TypeRefInfo.ToKeyword(Type) + ">";
    }
}
