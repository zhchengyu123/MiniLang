namespace MiniLang.Core;

/// <summary>
/// 类型种类。标量值类型的数值与 .mlbc 中的类型编码保持一致：
/// 0 = int，1 = real，2 = bool，3 = string，4 = void，5..17 = 固定宽度类型和 char，
/// 18 = 数组；19 保留给固定长度数组编码；20 = 一等类型值类型。
/// </summary>
public enum TypeKind
{
    Int = 0,
    Real = 1,
    Bool = 2,
    String = 3,
    Void = 4,
    I8 = 5,
    I16 = 6,
    I32 = 7,
    I64 = 8,
    I128 = 9,
    U8 = 10,
    U16 = 11,
    U32 = 12,
    U64 = 13,
    U128 = 14,
    F32 = 15,
    F64 = 16,
    Char = 17,

    /// <summary>数组类型；具体元素类型和固定长度由 TypeRef 的其他属性描述。</summary>
    Array = 18,

    /// <summary>一等类型值的类型；具体表示的类型由 Value 的类型负载描述。</summary>
    Type = 20
}

/// <summary>
/// 结构化的语言类型。
///
/// 标量类型使用静态单例；数组类型由元素类型和可选固定长度组成。
/// FixedLength 为 null 表示可变长度数组，为非负整数表示固定长度数组。
/// </summary>
public sealed record TypeRef
{
    private TypeRef(
        TypeKind kind,
        TypeRef? elementType = null,
        int? fixedLength = null)
    {
        Kind = kind;
        ElementType = elementType;
        FixedLength = fixedLength;
    }

    public TypeKind Kind { get; }

    /// <summary>数组元素类型；标量类型为 null。</summary>
    public TypeRef? ElementType { get; }

    /// <summary>固定长度数组的长度；可变长度数组和标量类型为 null。</summary>
    public int? FixedLength { get; }

    /// <summary>是否为数组类型。</summary>
    public bool IsArray => Kind == TypeKind.Array;

    /// <summary>是否为可变长度数组。</summary>
    public bool IsDynamicArray =>
        Kind == TypeKind.Array && FixedLength is null;

    /// <summary>是否为固定长度数组。</summary>
    public bool IsFixedArray =>
        Kind == TypeKind.Array && FixedLength is not null;

    public static TypeRef Int { get; } = new(TypeKind.Int);

    public static TypeRef Real { get; } = new(TypeKind.Real);

    public static TypeRef Bool { get; } = new(TypeKind.Bool);

    public static TypeRef String { get; } = new(TypeKind.String);

    public static TypeRef Void { get; } = new(TypeKind.Void);

    public static TypeRef I8 { get; } = new(TypeKind.I8);

    public static TypeRef I16 { get; } = new(TypeKind.I16);

    public static TypeRef I32 { get; } = new(TypeKind.I32);

    public static TypeRef I64 { get; } = new(TypeKind.I64);

    public static TypeRef I128 { get; } = new(TypeKind.I128);

    public static TypeRef U8 { get; } = new(TypeKind.U8);

    public static TypeRef U16 { get; } = new(TypeKind.U16);

    public static TypeRef U32 { get; } = new(TypeKind.U32);

    public static TypeRef U64 { get; } = new(TypeKind.U64);

    public static TypeRef U128 { get; } = new(TypeKind.U128);

    public static TypeRef F32 { get; } = new(TypeKind.F32);

    public static TypeRef F64 { get; } = new(TypeKind.F64);

    public static TypeRef Char { get; } = new(TypeKind.Char);

    /// <summary>一等类型值（typeof 的结果）的类型。</summary>
    public static TypeRef Type { get; } = new(TypeKind.Type);

    /// <summary>创建可变长度数组类型。</summary>
    public static TypeRef DynamicArrayOf(TypeRef elementType)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        if (!TypeRefInfo.IsValueType(elementType))
        {
            throw new ArgumentException(
                "数组元素类型必须是值类型。",
                nameof(elementType));
        }

        return new TypeRef(TypeKind.Array, elementType);
    }

    /// <summary>创建固定长度数组类型；长度必须是非负整数。</summary>
    public static TypeRef FixedArrayOf(
        TypeRef elementType,
        int length)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        if (!TypeRefInfo.IsValueType(elementType))
        {
            throw new ArgumentException(
                "数组元素类型必须是值类型。",
                nameof(elementType));
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                length,
                "数组长度不能为负数。");
        }

        return new TypeRef(
            TypeKind.Array,
            elementType,
            length);
    }

    public override string ToString()
    {
        return TypeRefInfo.ToKeyword(this);
    }
}
