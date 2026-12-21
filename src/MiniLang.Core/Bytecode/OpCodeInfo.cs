namespace MiniLang.Core.Bytecode;

/// <summary>一条指令格式的定义。</summary>
public readonly record struct OpCodeDefinition(
    OpCode Code,
    string Mnemonic,
    int OperandCount);

/// <summary>
/// 操作码的文本助记符与操作数个数表。
/// 操作数个数指模块中写在操作码之后的 u32 数量（0、1 或 2）。
/// </summary>
public static class OpCodeInfo
{
    private static readonly OpCodeDefinition[] Definitions =
    [
        new(OpCode.Push, "push", 1),
        new(OpCode.Pop, "pop", 0),
        new(OpCode.Dup, "dup", 0),
        new(OpCode.LoadLocal, "load_local", 1),
        new(OpCode.StoreLocal, "store_local", 1),
        new(OpCode.LoadGlobal, "load_global", 1),
        new(OpCode.StoreGlobal, "store_global", 1),
        new(OpCode.InitGlobal, "init_global", 1),
        new(OpCode.Add, "add", 0),
        new(OpCode.Sub, "sub", 0),
        new(OpCode.Mul, "mul", 0),
        new(OpCode.Div, "div", 0),
        new(OpCode.Mod, "mod", 0),
        new(OpCode.Neg, "neg", 0),
        new(OpCode.Pow, "pow", 0),
        new(OpCode.Eq, "eq", 0),
        new(OpCode.Ne, "ne", 0),
        new(OpCode.Lt, "lt", 0),
        new(OpCode.Le, "le", 0),
        new(OpCode.Gt, "gt", 0),
        new(OpCode.Ge, "ge", 0),
        new(OpCode.Not, "not", 0),
        new(OpCode.IntToReal, "i2r", 0),
        new(OpCode.Jump, "jump", 1),
        new(OpCode.JumpIfFalse, "jump_if_false", 1),
        new(OpCode.Call, "call", 2),
        new(OpCode.CallBuiltin, "call_builtin", 2),
        new(OpCode.Return, "return", 0),
        new(OpCode.ReturnVoid, "return_void", 0),
        new(OpCode.Convert, "convert", 1),
        new(OpCode.ArrayNew, "array_new", 2),
        new(OpCode.ArrayRepeat, "array_repeat", 1),
        new(OpCode.ArrayLen, "array_len", 0),
        new(OpCode.ArrayGet, "array_get", 0),
        new(OpCode.ArraySet, "array_set", 0),
        new(OpCode.ArrayPush, "array_push", 0),
        new(OpCode.ArrayPop, "array_pop", 0),
        new(OpCode.ArrayInsert, "array_insert", 0),
        new(OpCode.ArrayRemove, "array_remove", 0),
        new(OpCode.ArrayClear, "array_clear", 0),
        new(OpCode.ArrayIsEmpty, "array_is_empty", 0),
        new(OpCode.ArrayContains, "array_contains", 0),
        new(OpCode.ArrayIndexOf, "array_index_of", 0),
        new(OpCode.ArrayNewFixed, "array_new_fixed", 2),
        new(OpCode.ArrayRepeatFixed, "array_repeat_fixed", 2),
        new(OpCode.FunctionRef, "function_ref", 1),
        new(OpCode.BuiltinRef, "builtin_ref", 1),
        new(OpCode.CallIndirect, "call_indirect", 1),
        new(OpCode.MakeClosure, "make_closure", 1),
        new(OpCode.LoadOuter, "load_outer", 2),
        new(OpCode.StoreOuter, "store_outer", 2),
        new(OpCode.ArrayNewTyped, "array_new_type", 2),
        new(OpCode.ArrayRepeatTyped, "array_repeat_type", 1),
        new(OpCode.ArrayNewFixedTyped, "array_new_fixed_type", 2),
        new(OpCode.ArrayRepeatFixedTyped, "array_repeat_fixed_type", 2),
        new(OpCode.ResultOk, "result_ok", 0),
        new(OpCode.ResultErr, "result_err", 1),
        new(OpCode.ResultIsOk, "result_is_ok", 0),
        new(OpCode.ResultIsErr, "result_is_err", 0),
        new(OpCode.ResultUnwrap, "result_unwrap", 0),
        new(OpCode.ResultUnwrapError, "result_unwrap_error", 0),
        new(OpCode.ErrorMessage, "error_message", 0),
        new(OpCode.Defer, "defer", 1),
        new(OpCode.Panic, "panic", 0),
        new(OpCode.Recover, "recover", 0),
        new(OpCode.NoPanic, "no_panic", 0),
        new(OpCode.NewObject, "new_object", 2),
        new(OpCode.DefaultValue, "default_value", 1),
        new(OpCode.CheckNotNull, "check_not_null", 0),
        new(OpCode.LoadField, "load_field", 1),
        new(OpCode.StoreField, "store_field", 1),
        new(OpCode.SetStructField, "set_struct_field", 1),
        new(OpCode.LoadReference, "load_reference", 0),
        new(OpCode.SetReferenceField, "set_reference_field", 1),
        new(OpCode.ReferenceLocal, "reference_local", 1),
        new(OpCode.ReferenceGlobal, "reference_global", 1),
        new(OpCode.ReferenceOuter, "reference_outer", 2)
    ];

    private static readonly IReadOnlyList<OpCodeDefinition> DefinitionList =
        Array.AsReadOnly(Definitions);

    private static readonly Dictionary<OpCode, OpCodeDefinition> ByCode =
        Definitions.ToDictionary(item => item.Code);

    private static readonly Dictionary<string, OpCode> ByMnemonic =
        Definitions.ToDictionary(
            item => item.Mnemonic,
            item => item.Code,
            StringComparer.Ordinal);

    /// <summary>所有操作码定义。</summary>
    public static IReadOnlyList<OpCodeDefinition> All => DefinitionList;

    /// <summary>判断枚举值是否为已定义操作码。</summary>
    public static bool IsDefined(OpCode code)
    {
        return ByCode.ContainsKey(code);
    }

    /// <summary>取得指令格式；未知操作码抛出 ArgumentOutOfRangeException。</summary>
    public static OpCodeDefinition GetDefinition(OpCode code)
    {
        if (ByCode.TryGetValue(code, out OpCodeDefinition definition))
        {
            return definition;
        }

        throw new ArgumentOutOfRangeException(
            nameof(code),
            code,
            "未知操作码。");
    }

    /// <summary>尝试取得指令格式。</summary>
    public static bool TryGetDefinition(
        OpCode code,
        out OpCodeDefinition definition)
    {
        if (ByCode.TryGetValue(code, out OpCodeDefinition found))
        {
            definition = found;
            return true;
        }

        definition = default;
        return false;
    }

    /// <summary>返回操作数 u32 的个数。</summary>
    public static int OperandCount(OpCode code)
    {
        return GetDefinition(code).OperandCount;
    }

    /// <summary>返回小写汇编助记符。</summary>
    public static string GetMnemonic(OpCode code)
    {
        return GetDefinition(code).Mnemonic;
    }

    /// <summary>按精确的小写助记符解析操作码。</summary>
    public static bool TryParseMnemonic(
        string? mnemonic,
        out OpCode code)
    {
        if (mnemonic is not null &&
            ByMnemonic.TryGetValue(mnemonic, out OpCode found))
        {
            code = found;
            return true;
        }

        code = default;
        return false;
    }
}
