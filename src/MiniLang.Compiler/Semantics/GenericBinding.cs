using MiniLang.Core;
using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler.Semantics;

/// <summary>一个模块的绑定结果视图：按名称索引的函数、泛型模板和全局变量。</summary>
internal sealed class ModuleBinding
{
    public ModuleBinding(SourceModule source)
    {
        Source = source;
    }

    public SourceModule Source { get; }

    public Dictionary<string, List<FunctionSymbol>> FunctionsByName { get; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, GenericFunctionTemplate> GenericFunctionsByName { get; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, GlobalVariableSymbol> GlobalsByName { get; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, TypeSymbol> TypesByName { get; } =
        new(StringComparer.Ordinal);
}

/// <summary>泛型函数的模板信息及其单态化缓存。</summary>
internal sealed class GenericFunctionTemplate
{
    public GenericFunctionTemplate(
        FunctionDeclaration declaration,
        ModuleBinding module,
        IReadOnlyList<string> typeParameters,
        IReadOnlyList<TypeRef> parameterTypes,
        TypeRef returnType,
        TypeRef functionType,
        string internalBaseName)
    {
        Declaration = declaration;
        Module = module;
        TypeParameters = typeParameters.ToArray();
        ParameterTypes = parameterTypes.ToArray();
        ReturnType = returnType;
        FunctionType = functionType;
        InternalBaseName = internalBaseName;
    }

    public FunctionDeclaration Declaration { get; }

    public string Name => Declaration.Name;

    public ModuleBinding Module { get; }

    public IReadOnlyList<string> TypeParameters { get; }

    public IReadOnlyList<TypeRef> ParameterTypes { get; }

    public TypeRef ReturnType { get; }

    public TypeRef FunctionType { get; }

    public string InternalBaseName { get; }

    public GenericVisibility? Visibility { get; set; }

    public Dictionary<string, FunctionSymbol> Specializations { get; } =
        new(StringComparer.Ordinal);
}

/// <summary>泛型函数声明位置可见的模块成员快照。</summary>
internal sealed class GenericVisibility
{
    public GenericVisibility(
        ModuleBinding module,
        HashSet<string> globals,
        HashSet<int> functionIds)
    {
        Module = module;
        Globals = globals;
        FunctionIds = functionIds;
    }

    public ModuleBinding Module { get; }

    public HashSet<string> Globals { get; }

    public HashSet<int> FunctionIds { get; }
}

/// <summary>等待稍后绑定函数体的泛型特化实例。</summary>
internal sealed class PendingGenericSpecialization
{
    public PendingGenericSpecialization(
        GenericFunctionTemplate template,
        FunctionDeclaration declaration,
        FunctionSymbol symbol)
    {
        Template = template;
        Declaration = declaration;
        Symbol = symbol;
    }

    public GenericFunctionTemplate Template { get; }

    public FunctionDeclaration Declaration { get; }

    public FunctionSymbol Symbol { get; }
}
