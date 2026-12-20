namespace MiniLang.Core.Builtins;

/// <summary>
/// 内置函数的完整目录，供编译器重载解析、汇编器解析和 VM 分发共用。
/// </summary>
public static class BuiltinCatalog
{
    private static readonly BuiltinDescriptor[] DescriptorArray =
    [
        new(BuiltinId.PrintInt, "print_int", "print",
            [TypeRef.Int], TypeRef.Void),
        new(BuiltinId.PrintReal, "print_real", "print",
            [TypeRef.Real], TypeRef.Void),
        new(BuiltinId.PrintBool, "print_bool", "print",
            [TypeRef.Bool], TypeRef.Void),
        new(BuiltinId.PrintString, "print_string", "print",
            [TypeRef.String], TypeRef.Void),

        new(BuiltinId.AbsInt, "abs_int", "abs",
            [TypeRef.Int], TypeRef.Int),
        new(BuiltinId.AbsReal, "abs_real", "abs",
            [TypeRef.Real], TypeRef.Real),

        new(BuiltinId.SqrtReal, "sqrt_real", "sqrt",
            [TypeRef.Real], TypeRef.Real),
        new(BuiltinId.FloorReal, "floor_real", "floor",
            [TypeRef.Real], TypeRef.Real),
        new(BuiltinId.CeilReal, "ceil_real", "ceil",
            [TypeRef.Real], TypeRef.Real),

        new(BuiltinId.ToIntReal, "to_int_real", "toInt",
            [TypeRef.Real], TypeRef.Int),
        new(BuiltinId.ToRealInt, "to_real_int", "toReal",
            [TypeRef.Int], TypeRef.Real),

        new(BuiltinId.ToStringInt, "to_string_int", "toString",
            [TypeRef.Int], TypeRef.String),
        new(BuiltinId.ToStringReal, "to_string_real", "toString",
            [TypeRef.Real], TypeRef.String),
        new(BuiltinId.ToStringBool, "to_string_bool", "toString",
            [TypeRef.Bool], TypeRef.String),

        new(BuiltinId.PrintI8, "print_i8", "print",
            [TypeRef.I8], TypeRef.Void),
        new(BuiltinId.PrintI16, "print_i16", "print",
            [TypeRef.I16], TypeRef.Void),
        new(BuiltinId.PrintI32, "print_i32", "print",
            [TypeRef.I32], TypeRef.Void),
        new(BuiltinId.PrintI64, "print_i64", "print",
            [TypeRef.I64], TypeRef.Void),
        new(BuiltinId.PrintI128, "print_i128", "print",
            [TypeRef.I128], TypeRef.Void),
        new(BuiltinId.PrintU8, "print_u8", "print",
            [TypeRef.U8], TypeRef.Void),
        new(BuiltinId.PrintU16, "print_u16", "print",
            [TypeRef.U16], TypeRef.Void),
        new(BuiltinId.PrintU32, "print_u32", "print",
            [TypeRef.U32], TypeRef.Void),
        new(BuiltinId.PrintU64, "print_u64", "print",
            [TypeRef.U64], TypeRef.Void),
        new(BuiltinId.PrintU128, "print_u128", "print",
            [TypeRef.U128], TypeRef.Void),
        new(BuiltinId.PrintF32, "print_f32", "print",
            [TypeRef.F32], TypeRef.Void),
        new(BuiltinId.PrintF64, "print_f64", "print",
            [TypeRef.F64], TypeRef.Void),
        new(BuiltinId.PrintChar, "print_char", "print",
            [TypeRef.Char], TypeRef.Void),

        new(BuiltinId.ToStringI8, "to_string_i8", "toString",
            [TypeRef.I8], TypeRef.String),
        new(BuiltinId.ToStringI16, "to_string_i16", "toString",
            [TypeRef.I16], TypeRef.String),
        new(BuiltinId.ToStringI32, "to_string_i32", "toString",
            [TypeRef.I32], TypeRef.String),
        new(BuiltinId.ToStringI64, "to_string_i64", "toString",
            [TypeRef.I64], TypeRef.String),
        new(BuiltinId.ToStringI128, "to_string_i128", "toString",
            [TypeRef.I128], TypeRef.String),
        new(BuiltinId.ToStringU8, "to_string_u8", "toString",
            [TypeRef.U8], TypeRef.String),
        new(BuiltinId.ToStringU16, "to_string_u16", "toString",
            [TypeRef.U16], TypeRef.String),
        new(BuiltinId.ToStringU32, "to_string_u32", "toString",
            [TypeRef.U32], TypeRef.String),
        new(BuiltinId.ToStringU64, "to_string_u64", "toString",
            [TypeRef.U64], TypeRef.String),
        new(BuiltinId.ToStringU128, "to_string_u128", "toString",
            [TypeRef.U128], TypeRef.String),
        new(BuiltinId.ToStringF32, "to_string_f32", "toString",
            [TypeRef.F32], TypeRef.String),
        new(BuiltinId.ToStringF64, "to_string_f64", "toString",
            [TypeRef.F64], TypeRef.String),
        new(BuiltinId.ToStringChar, "to_string_char", "toString",
            [TypeRef.Char], TypeRef.String),

        new(BuiltinId.PrintType, "print_type", "print",
            [TypeRef.Type], TypeRef.Void),
        new(BuiltinId.ToStringType, "to_string_type", "toString",
            [TypeRef.Type], TypeRef.String)
    ];

    private static readonly IReadOnlyList<BuiltinDescriptor> DescriptorList =
        Array.AsReadOnly(DescriptorArray);

    private static readonly Dictionary<BuiltinId, BuiltinDescriptor> ById =
        DescriptorArray.ToDictionary(item => item.Id);

    private static readonly Dictionary<string, BuiltinDescriptor> BySymbol =
        DescriptorArray.ToDictionary(
            item => item.Symbol,
            StringComparer.Ordinal);

    private static readonly Dictionary<string, BuiltinDescriptor[]> BySourceName =
        DescriptorArray
            .GroupBy(item => item.SourceName, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.ToArray(),
                StringComparer.Ordinal);

    /// <summary>所有内置函数重载。</summary>
    public static IReadOnlyList<BuiltinDescriptor> All => DescriptorList;

    /// <summary>根据 ID 查找描述；未知 ID 抛出 ArgumentOutOfRangeException。</summary>
    public static BuiltinDescriptor GetById(BuiltinId id)
    {
        if (ById.TryGetValue(id, out BuiltinDescriptor? descriptor))
        {
            return descriptor;
        }

        throw new ArgumentOutOfRangeException(
            nameof(id),
            id,
            "未知的内置函数 ID。");
    }

    /// <summary>根据 ID 查找描述。</summary>
    public static bool TryGetById(
        BuiltinId id,
        out BuiltinDescriptor descriptor)
    {
        if (ById.TryGetValue(id, out BuiltinDescriptor? found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    /// <summary>根据汇编符号名查找内置函数重载。</summary>
    public static bool TryGetBySymbol(
        string symbol,
        out BuiltinDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        if (BySymbol.TryGetValue(symbol, out BuiltinDescriptor? found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    /// <summary>
    /// 返回源语言中同名函数的全部重载，供类型检查器进行重载解析。
    /// 找不到时返回空列表。
    /// </summary>
    public static IReadOnlyList<BuiltinDescriptor> FindOverloads(
        string sourceName)
    {
        ArgumentNullException.ThrowIfNull(sourceName);

        return BySourceName.TryGetValue(
            sourceName,
            out BuiltinDescriptor[]? descriptors)
            ? descriptors
            : Array.Empty<BuiltinDescriptor>();
    }
}
