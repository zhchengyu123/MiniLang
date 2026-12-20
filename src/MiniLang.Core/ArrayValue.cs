using System.Numerics;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// MiniLang 的运行时数组对象。数组使用引用语义，元素可变。
/// </summary>
public sealed class ArrayValue
{
    private readonly List<Value> _items;

    /// <summary>创建数组；固定长度数组以元素默认值初始化。</summary>
    public ArrayValue(TypeRef type)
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
                _items.Add(CreateDefaultValue(type.ElementType));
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

    private static Value CreateDefaultValue(TypeRef type)
    {
        switch (type.Kind)
        {
            case TypeKind.Int:
                return Value.FromInt(BigInteger.Zero);

            case TypeKind.Real:
                return Value.FromReal(BigReal.Zero);

            case TypeKind.Bool:
                return Value.FromBool(false);

            case TypeKind.String:
                return Value.FromString(string.Empty);

            case TypeKind.I8:
            case TypeKind.I16:
            case TypeKind.I32:
            case TypeKind.I64:
            case TypeKind.I128:
            case TypeKind.U8:
            case TypeKind.U16:
            case TypeKind.U32:
            case TypeKind.U64:
            case TypeKind.U128:
                return Value.FromFixedInteger(type, BigInteger.Zero);

            case TypeKind.F32:
                return Value.FromF32(0.0f);

            case TypeKind.F64:
                return Value.FromF64(0.0);

            case TypeKind.Char:
                return Value.FromChar(0);

            case TypeKind.Type:
                return Value.FromType(TypeRef.Void);

            case TypeKind.Function:
                return Value.FromFunction(FunctionValue.Null(type));

            case TypeKind.Error:
                return Value.FromError(string.Empty);

            case TypeKind.Result:
                return Value.FromResult(ResultValue.ErrorOf(
                    type,
                    Value.FromError(string.Empty)));

            case TypeKind.PanicValue:
                return Value.FromPanic(PanicValue.NoPanic);

            case TypeKind.Array:
                return Value.FromArray(new ArrayValue(type));

            default:
                throw new InvalidOperationException(
                    "类型不能作为数组元素默认值：" +
                    TypeRefInfo.ToKeyword(type) + "。");
        }
    }
}
