using MiniLang.Core.Builtins;

namespace MiniLang.Compiler.Semantics;

/// <summary>编译器内建函数及其所属的语义组。</summary>
internal enum CompilerIntrinsic
{
    ArrayLen,
    ArrayPush,
    ArrayPop,
    ArrayInsert,
    ArrayRemove,
    ArrayClear,
    ArrayIsEmpty,
    ArrayContains,
    ArrayIndexOf,
    ResultOk,
    ResultErr,
    ResultIsOk,
    ResultIsErr,
    ResultUnwrap,
    ResultUnwrapError,
    ResultErrorMessage,
    Panic,
    Recover
}

internal enum CompilerIntrinsicDomain
{
    Array,
    Result,
    Exception
}

internal readonly record struct CompilerIntrinsicDescriptor(
    string Name,
    CompilerIntrinsic Intrinsic,
    CompilerIntrinsicDomain Domain);

/// <summary>
/// 编译器内建函数的统一登记表。
/// 数组、Result 和异常内建都从同一个表查询和保留名称。
/// </summary>
internal static class CompilerIntrinsics
{
    private static readonly CompilerIntrinsicDescriptor[] Descriptors =
    [
        new("len", CompilerIntrinsic.ArrayLen, CompilerIntrinsicDomain.Array),
        new("push", CompilerIntrinsic.ArrayPush, CompilerIntrinsicDomain.Array),
        new("pop", CompilerIntrinsic.ArrayPop, CompilerIntrinsicDomain.Array),
        new("insert", CompilerIntrinsic.ArrayInsert, CompilerIntrinsicDomain.Array),
        new("remove", CompilerIntrinsic.ArrayRemove, CompilerIntrinsicDomain.Array),
        new("clear", CompilerIntrinsic.ArrayClear, CompilerIntrinsicDomain.Array),
        new("isEmpty", CompilerIntrinsic.ArrayIsEmpty, CompilerIntrinsicDomain.Array),
        new("contains", CompilerIntrinsic.ArrayContains, CompilerIntrinsicDomain.Array),
        new("indexOf", CompilerIntrinsic.ArrayIndexOf, CompilerIntrinsicDomain.Array),
        new("ok", CompilerIntrinsic.ResultOk, CompilerIntrinsicDomain.Result),
        new("err", CompilerIntrinsic.ResultErr, CompilerIntrinsicDomain.Result),
        new("isOk", CompilerIntrinsic.ResultIsOk, CompilerIntrinsicDomain.Result),
        new("isErr", CompilerIntrinsic.ResultIsErr, CompilerIntrinsicDomain.Result),
        new("unwrap", CompilerIntrinsic.ResultUnwrap, CompilerIntrinsicDomain.Result),
        new("unwrapError", CompilerIntrinsic.ResultUnwrapError, CompilerIntrinsicDomain.Result),
        new("errorMessage", CompilerIntrinsic.ResultErrorMessage, CompilerIntrinsicDomain.Result),
        new("panic", CompilerIntrinsic.Panic, CompilerIntrinsicDomain.Exception),
        new("recover", CompilerIntrinsic.Recover, CompilerIntrinsicDomain.Exception)
    ];

    private static readonly IReadOnlyList<CompilerIntrinsicDescriptor>
        DescriptorList = Array.AsReadOnly(Descriptors);

    private static readonly Dictionary<string, CompilerIntrinsicDescriptor>
        ByName = Descriptors.ToDictionary(
            item => item.Name,
            StringComparer.Ordinal);

    public static IReadOnlyList<CompilerIntrinsicDescriptor> All =>
        DescriptorList;

    public static bool TryGet(
        string name,
        out CompilerIntrinsicDescriptor descriptor)
    {
        return ByName.TryGetValue(name, out descriptor);
    }

    public static bool Contains(string name)
    {
        return ByName.ContainsKey(name);
    }
}

/// <summary>
/// 源码中统一的保留名称策略：内置库函数和编译器内建函数都不能被
/// 用作函数名、变量名或参数名。
/// </summary>
internal static class SemanticReservedNames
{
    public static bool IsReserved(string name)
    {
        return CompilerIntrinsics.Contains(name) ||
               BuiltinCatalog.FindOverloads(name).Count > 0;
    }
}
