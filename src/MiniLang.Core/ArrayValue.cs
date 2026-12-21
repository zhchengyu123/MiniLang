using System.Numerics;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// MiniLang 的运行时数组对象。数组使用引用语义，元素可变。
/// </summary>
public sealed class ArrayValue
{
    private readonly List<Value> _items;

    /// <summary>
    /// 创建数组。固定长度数组默认以元素默认值初始化；
    /// 调用方也可以关闭初始化并由后续 Set 填充全部元素。
    /// </summary>
    public ArrayValue(
        TypeRef type,
        Func<TypeRef, Value>? elementDefaultFactory = null,
        bool initializeDefaults = true)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!type.IsArray ||
            type.ElementType is null ||
            !TypeRefInfo.IsValueType(type))
        {
            throw new ArgumentException(
                "类型不是合法的数组类型。",
                nameof(type));
        }

        Type = type;

        if (type.FixedLength is int length)
        {
            _items = new List<Value>(length);

            for (int index = 0; index < length; index++)
            {
                _items.Add(initializeDefaults
                    ? elementDefaultFactory is null
                        ? ValueDefaults.Create(type.ElementType)
                        : elementDefaultFactory(type.ElementType)
                    : default);
            }
        }
        else
        {
            _items = new List<Value>();
        }
    }

    /// <summary>数组的静态类型。</summary>
    public TypeRef Type { get; }

    /// <summary>当前元素数量。</summary>
    public int Count => _items.Count;

    /// <summary>当前元素的只读视图。</summary>
    public IReadOnlyList<Value> Items => _items;

    /// <summary>按索引读取元素。</summary>
    public Value this[int index] => _items[index];

    /// <summary>按索引写入元素。</summary>
    public void Set(int index, Value value)
    {
        EnsureElementType(value);
        _items[index] = value;
    }

    /// <summary>在末尾追加元素；固定长度数组不支持。</summary>
    public void Add(Value value)
    {
        EnsureDynamic();
        EnsureElementType(value);
        _items.Add(value);
    }

    /// <summary>在指定位置插入元素；固定长度数组不支持。</summary>
    public void Insert(int index, Value value)
    {
        EnsureDynamic();
        EnsureElementType(value);
        _items.Insert(index, value);
    }

    /// <summary>删除并返回指定位置的元素；固定长度数组不支持。</summary>
    public Value RemoveAt(int index)
    {
        EnsureDynamic();
        Value value = _items[index];
        _items.RemoveAt(index);
        return value;
    }

    /// <summary>清空数组；固定长度数组不支持。</summary>
    public void Clear()
    {
        EnsureDynamic();
        _items.Clear();
    }

    private void EnsureDynamic()
    {
        if (Type.IsFixedArray)
        {
            throw new InvalidOperationException(
                "固定长度数组不支持改变长度。");
        }
    }

    private void EnsureElementType(Value value)
    {
        TypeRef elementType =
            Type.ElementType ??
            throw new InvalidOperationException(
                "数组类型缺少元素类型。");

        if (value.Type != elementType)
        {
            throw new InvalidOperationException(
                "数组元素类型为 " +
                TypeRefInfo.ToKeyword(elementType) +
                "，不能存入 " +
                TypeRefInfo.ToKeyword(value.Type) + "。");
        }
    }

}
