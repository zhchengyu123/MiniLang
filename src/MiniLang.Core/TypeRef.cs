namespace MiniLang.Core;

/// <summary>
/// 类型种类。标量值类型的数值与 .mlbc 中的类型编码保持一致：
/// 0 = int，1 = real，2 = bool，3 = string，4 = void，5..17 = 固定宽度类型和 char，
/// 18 = 数组；19 保留给固定长度数组编码；20 = 一等类型值类型；
/// 21 = 函数类型；22 = 泛型类型参数（只存在于编译器模板中）；
/// 23 = error；24 = Result；25 = panicValue；
/// 26 = 尚未解析的用户类型名（只存在于编译器语法树中）；
/// 27 = struct；28 = class；29 = 内部引用类型（方法接收者使用）。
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
    Type = 20,

    /// <summary>函数类型；参数类型和返回类型由 FunctionType 描述。</summary>
    Function = 21,

    /// <summary>泛型类型参数；只存在于编译器的泛型模板中，不能写入字节码。</summary>
    TypeParameter = 22,

    /// <summary>错误值类型。</summary>
    Error = 23,

    /// <summary>内置泛型 Result&lt;T&gt; 联合类型。</summary>
    Result = 24,

    /// <summary>panic/recover 值类型；带“无 panic”状态。</summary>
    PanicValue = 25,

    /// <summary>用户类型名占位符；只存在于编译器内部，不能写入字节码。</summary>
    UserTypeReference = 26,

    /// <summary>用户定义的 struct 类型；名称由 UserTypeName 描述。</summary>
    Struct = 27,

    /// <summary>用户定义的 class 类型；名称由 UserTypeName 描述。</summary>
    Class = 28,

    /// <summary>运行时内部引用类型（指向可变 struct 存储）；只用于方法接收者。</summary>
    Reference = 29
}

/// <summary>
/// 函数类型的参数和返回类型。参数必须是值类型，返回类型可以是 void。
/// </summary>
public sealed class FunctionTypeInfo : IEquatable<FunctionTypeInfo>
{
    public FunctionTypeInfo(
        IReadOnlyList<TypeRef> parameterTypes,
        TypeRef returnType)
    {
        ArgumentNullException.ThrowIfNull(parameterTypes);
        ArgumentNullException.ThrowIfNull(returnType);

        foreach (TypeRef parameterType in parameterTypes)
        {
            if (!TypeRefInfo.IsValueType(parameterType))
            {
                throw new ArgumentException(
                    "函数参数类型必须是值类型。",
                    nameof(parameterTypes));
            }
        }

        if (!TypeRefInfo.IsValid(returnType))
        {
            throw new ArgumentException(
                "函数返回类型无效。",
                nameof(returnType));
        }

        ParameterTypes = Array.AsReadOnly(parameterTypes.ToArray());
        ReturnType = returnType;
    }

    public IReadOnlyList<TypeRef> ParameterTypes { get; }

    public TypeRef ReturnType { get; }

    public bool Equals(FunctionTypeInfo? other)
    {
        return other is not null &&
               ReturnType == other.ReturnType &&
               ParameterTypes.SequenceEqual(other.ParameterTypes);
    }

    public override bool Equals(object? obj)
    {
        return obj is FunctionTypeInfo other && Equals(other);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ReturnType);

        foreach (TypeRef parameterType in ParameterTypes)
        {
            hash.Add(parameterType);
        }

        return hash.ToHashCode();
    }

    public override string ToString()
    {
        return "fn(" +
            string.Join(
                ", ",
                ParameterTypes.Select(TypeRefInfo.ToKeyword)) +
            ") -> " +
            TypeRefInfo.ToKeyword(ReturnType);
    }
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
        int? fixedLength = null,
        FunctionTypeInfo? functionType = null,
        string? typeParameterName = null,
        TypeRef? resultTypeArgument = null,
        string? userTypeName = null)
    {
        Kind = kind;
        ElementType = elementType;
        FixedLength = fixedLength;
        FunctionType = functionType;
        TypeParameterName = typeParameterName;
        ResultTypeArgument = resultTypeArgument;
        UserTypeName = userTypeName;
    }

    public TypeKind Kind { get; }

    /// <summary>数组元素类型；标量类型为 null。</summary>
    public TypeRef? ElementType { get; }

    /// <summary>固定长度数组的长度；可变长度数组和标量类型为 null。</summary>
    public int? FixedLength { get; }

    /// <summary>函数类型的参数和返回类型；非函数类型为 null。</summary>
    public FunctionTypeInfo? FunctionType { get; }

    /// <summary>泛型类型参数名；非类型参数为 null。</summary>
    public string? TypeParameterName { get; }

    /// <summary>Result&lt;T&gt; 的类型实参；其它类型为 null。</summary>
    public TypeRef? ResultTypeArgument { get; }

    /// <summary>
    /// 用户类型名。struct/class 使用由模块限定的规范名；
    /// UserTypeReference 使用源码中解析前写下的名字。
    /// </summary>
    public string? UserTypeName { get; }

    /// <summary>是否为数组类型。</summary>
    public bool IsArray => Kind == TypeKind.Array;

    /// <summary>是否为可变长度数组。</summary>
    public bool IsDynamicArray =>
        Kind == TypeKind.Array && FixedLength is null;

    /// <summary>是否为固定长度数组。</summary>
    public bool IsFixedArray =>
        Kind == TypeKind.Array && FixedLength is not null;

    /// <summary>是否为函数类型。</summary>
    public bool IsFunction => Kind == TypeKind.Function;

    /// <summary>是否为泛型类型参数。</summary>
    public bool IsTypeParameter => Kind == TypeKind.TypeParameter;

    /// <summary>是否为 error 类型。</summary>
    public bool IsError => Kind == TypeKind.Error;

    /// <summary>是否为 Result&lt;T&gt; 类型。</summary>
    public bool IsResult => Kind == TypeKind.Result;

    /// <summary>是否为 panicValue 类型。</summary>
    public bool IsPanicValue => Kind == TypeKind.PanicValue;

    /// <summary>是否为尚未解析的用户类型名。</summary>
    public bool IsUserTypeReference => Kind == TypeKind.UserTypeReference;

    /// <summary>是否为 struct 类型。</summary>
    public bool IsUserStruct => Kind == TypeKind.Struct;

    /// <summary>是否为 class 类型。</summary>
    public bool IsUserClass => Kind == TypeKind.Class;

    /// <summary>是否为 struct 或 class 类型。</summary>
    public bool IsUserType => IsUserStruct || IsUserClass;

    /// <summary>是否为内部引用类型。</summary>
    public bool IsReference => Kind == TypeKind.Reference;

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

    /// <summary>error 值类型。</summary>
    public static TypeRef Error { get; } = new(TypeKind.Error);

    /// <summary>panic/recover 值类型。</summary>
    public static TypeRef PanicValue { get; } = new(TypeKind.PanicValue);

    /// <summary>创建用户类型名占位符（编译器内部使用）。</summary>
    public static TypeRef UserTypeReferenceOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException(
                "用户类型名不能为空。",
                nameof(name));
        }

        return new TypeRef(
            TypeKind.UserTypeReference,
            userTypeName: name);
    }

    /// <summary>创建 struct 类型。</summary>
    public static TypeRef StructOf(string name)
    {
        ValidateUserTypeName(name);
        return new TypeRef(TypeKind.Struct, userTypeName: name);
    }

    /// <summary>创建 class 类型。</summary>
    public static TypeRef ClassOf(string name)
    {
        ValidateUserTypeName(name);
        return new TypeRef(TypeKind.Class, userTypeName: name);
    }

    /// <summary>创建指向 struct/class 存储的内部引用类型。</summary>
    public static TypeRef ReferenceOf(TypeRef referencedType)
    {
        ArgumentNullException.ThrowIfNull(referencedType);

        if (!referencedType.IsUserStruct)
        {
            throw new ArgumentException(
                "引用类型只能指向 struct。",
                nameof(referencedType));
        }

        var reference = new TypeRef(
            TypeKind.Reference,
            elementType: referencedType);

        if (!TypeRefInfo.IsValid(reference))
        {
            throw new ArgumentException(
                "引用的目标类型尚未解析。",
                nameof(referencedType));
        }

        return reference;
    }

    private static void ValidateUserTypeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!TypeRefInfo.IsValidUserTypeName(name))
        {
            throw new ArgumentException(
                "用户类型名必须是标识符或用模块名限定的标识符。",
                nameof(name));
        }
    }

    /// <summary>创建泛型类型参数。</summary>
    public static TypeRef TypeParameterOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!IdentifierRules.IsValidIdentifier(name) ||
            name.Contains('$', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "类型参数名必须是合法的源码标识符。",
                nameof(name));
        }

        return new TypeRef(
            TypeKind.TypeParameter,
            typeParameterName: name);
    }

    /// <summary>创建 Result&lt;T&gt; 类型；T 必须是值类型。</summary>
    public static TypeRef ResultOf(TypeRef valueType)
    {
        ArgumentNullException.ThrowIfNull(valueType);

        if (!TypeRefInfo.IsValueType(valueType))
        {
            throw new ArgumentException(
                "Result 的类型实参必须是值类型。",
                nameof(valueType));
        }

        return new TypeRef(
            TypeKind.Result,
            resultTypeArgument: valueType);
    }

    /// <summary>创建函数类型；参数必须是值类型，返回类型可以是 void。</summary>
    public static TypeRef FunctionTypeOf(
        IReadOnlyList<TypeRef> parameterTypes,
        TypeRef returnType)
    {
        ArgumentNullException.ThrowIfNull(parameterTypes);
        ArgumentNullException.ThrowIfNull(returnType);

        return new TypeRef(
            TypeKind.Function,
            functionType: new FunctionTypeInfo(
                parameterTypes,
                returnType));
    }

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
