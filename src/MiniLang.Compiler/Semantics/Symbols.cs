using MiniLang.Core;
using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler.Semantics;

/// <summary>变量符号的公共基类。</summary>
internal abstract class VariableSymbol
{
    protected VariableSymbol(string name, TypeRef type)
    {
        Name = name;
        Type = type;
    }

    /// <summary>源码中的变量名。</summary>
    public string Name { get; }

    /// <summary>变量类型。</summary>
    public TypeRef Type { get; }
}

/// <summary>全局变量符号；Slot 是模块 Globals 表中的槽号。</summary>
internal sealed class GlobalVariableSymbol : VariableSymbol
{
    public GlobalVariableSymbol(
        string name,
        TypeRef type,
        int slot)
        : base(name, type)
    {
        Slot = slot;
    }

    public int Slot { get; }
}

/// <summary>
/// 局部变量或参数符号。
/// Name 是源码名，SlotName 是写入函数元数据的唯一名称
/// （块遮蔽时可能带 '$' 后缀）。
/// </summary>
internal sealed class LocalVariableSymbol : VariableSymbol
{
    public LocalVariableSymbol(
        string name,
        string slotName,
        TypeRef type,
        int slot)
        : base(name, type)
    {
        SlotName = slotName;
        Slot = slot;
    }

    public string SlotName { get; }

    public int Slot { get; }
}

/// <summary>
/// 用户函数（以及隐式入口 $script）的符号。
/// explicit 返回类型的函数在预处理阶段就可用；
/// 省略返回类型的函数要在函数体分析完成后才变为可调用。
/// </summary>
internal sealed class FunctionSymbol
{
    public FunctionSymbol(
        string name,
        string moduleName,
        int functionId,
        SourceLocation location,
        TypeRef returnType,
        IReadOnlyList<TypeRef> parameterTypes,
        IReadOnlyList<string> parameterNames,
        bool isReturnTypeInferred,
        bool isSignatureAvailable,
        bool isSignatureDeferred = false)
    {
        ArgumentNullException.ThrowIfNull(parameterTypes);
        ArgumentNullException.ThrowIfNull(parameterNames);
        ArgumentNullException.ThrowIfNull(moduleName);

        Name = name;
        ModuleName = moduleName;
        FunctionId = functionId;
        Location = location;
        ReturnType = returnType;
        ParameterTypes = parameterTypes.ToArray();
        ParameterNames = parameterNames.ToArray();
        IsReturnTypeInferred = isReturnTypeInferred;
        IsSignatureAvailable = isSignatureAvailable;
        IsSignatureDeferred = isSignatureDeferred;

        if (ParameterTypes.Count != ParameterNames.Count)
        {
            throw new ArgumentException(
                "函数参数类型数量与参数名称数量不一致。");
        }
    }

    public string Name { get; }

    /// <summary>模块函数表中的唯一名称；重载函数使用带序号的名字。</summary>
    public string ModuleName { get; }

    public int FunctionId { get; }

    public SourceLocation Location { get; }

    public TypeRef ReturnType { get; private set; }

    public bool IsReturnTypeInferred { get; }

    public bool IsSignatureAvailable { get; private set; }

    /// <summary>签名是否包含需要绑定阶段解析的 typeof 类型表达式。</summary>
    public bool IsSignatureDeferred { get; }

    public IReadOnlyList<TypeRef> ParameterTypes { get; private set; }

    public IReadOnlyList<string> ParameterNames { get; }

    public FunctionDeclaration? Declaration { get; set; }

    /// <summary>实例方法的声明；普通函数为 null。</summary>
    public MethodDeclaration? MethodDeclaration { get; set; }

    /// <summary>实例方法所属的类型；普通函数为 null。</summary>
    public TypeSymbol? OwnerType { get; set; }

    /// <summary>是否为 struct/class 的实例方法。</summary>
    public bool IsMethod => OwnerType is not null;

    /// <summary>方法签名中位于源码参数之前的隐藏接收者参数数量。</summary>
    public int ReceiverParameterCount => IsMethod ? 1 : 0;

    /// <summary>源码可见的参数数量。</summary>
    public int SourceParameterCount =>
        ParameterTypes.Count - ReceiverParameterCount;

    /// <summary>绑定后按槽顺序排列的参数符号。</summary>
    public List<LocalVariableSymbol> Parameters { get; } = new();

    /// <summary>绑定后按槽顺序排列的局部变量符号。</summary>
    public List<LocalVariableSymbol> Locals { get; } = new();

    public void SetInferredReturnType(TypeRef returnType)
    {
        if (!IsReturnTypeInferred)
        {
            throw new InvalidOperationException(
                "只有省略返回类型的函数才能设置推导返回类型。");
        }

        ReturnType = returnType;
        IsSignatureAvailable = true;
    }

    /// <summary>
    /// 设置延迟解析的函数签名。推导返回类型的函数只设置参数类型，
    /// 等待函数体完成后由 SetInferredReturnType 设置返回类型。
    /// </summary>
    public void SetDeferredSignature(
        IReadOnlyList<TypeRef> parameterTypes,
        TypeRef? returnType)
    {
        ArgumentNullException.ThrowIfNull(parameterTypes);

        if (!IsSignatureDeferred)
        {
            throw new InvalidOperationException(
                "函数签名不包含待解析的类型表达式。");
        }

        if (parameterTypes.Count != ParameterNames.Count)
        {
            throw new ArgumentException(
                "函数参数类型数量与参数名称数量不一致。",
                nameof(parameterTypes));
        }

        ParameterTypes = parameterTypes.ToArray();

        if (IsReturnTypeInferred)
        {
            if (returnType is not null)
            {
                throw new ArgumentException(
                    "推导返回类型的函数不能同时设置返回类型。",
                    nameof(returnType));
            }

            return;
        }

        if (returnType is null)
        {
            throw new ArgumentException(
                "显式返回类型的函数必须提供返回类型。",
                nameof(returnType));
        }

        ReturnType = returnType;
        IsSignatureAvailable = true;
    }

    public void MarkSignatureAvailable()
    {
        IsSignatureAvailable = true;
    }
}

/// <summary>用户定义 struct/class 的编译期符号。</summary>
internal sealed class TypeSymbol
{
    public TypeSymbol(
        string name,
        string canonicalName,
        SourceModule module,
        bool isClass,
        TypeDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(declaration);

        Name = name;
        CanonicalName = canonicalName;
        Module = module;
        IsClass = isClass;
        Declaration = declaration;
        Type = isClass
            ? TypeRef.ClassOf(canonicalName)
            : TypeRef.StructOf(canonicalName);
    }

    public string Name { get; }

    public string CanonicalName { get; }

    public SourceModule Module { get; }

    public bool IsClass { get; }

    public bool IsStruct => !IsClass;

    public TypeRef Type { get; }

    public TypeDeclaration Declaration { get; }

    public List<FieldSymbol> Fields { get; } = new();

    public Dictionary<string, FieldSymbol> FieldsByName { get; } =
        new(StringComparer.Ordinal);

    public List<FunctionSymbol> Methods { get; } = new();

    public Dictionary<string, FunctionSymbol> MethodsByName { get; } =
        new(StringComparer.Ordinal);

    /// <summary>方法内部使用的函数名前缀，避免与顶层函数名冲突。</summary>
    public string FunctionPrefix =>
        CanonicalName.Replace('.', '$');
}

/// <summary>struct/class 字段的编译期符号。</summary>
internal sealed class FieldSymbol
{
    public FieldSymbol(
        TypeSymbol owner,
        string name,
        TypeRef type,
        int index,
        SourceLocation location)
    {
        Owner = owner;
        Name = name;
        Type = type;
        Index = index;
        Location = location;
    }

    public TypeSymbol Owner { get; }

    public string Name { get; }

    public TypeRef Type { get; }

    public int Index { get; }

    public SourceLocation Location { get; }
}
