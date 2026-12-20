namespace MiniLang.Core.Builtins;

/// <summary>
/// 内置函数重载的稳定 ID。
/// 这些数值会写入 .mlbc 的 BUILTIN 指令操作数，后续只能追加，不能重排。
/// </summary>
public enum BuiltinId
{
    // print 重载
    PrintInt = 0,
    PrintReal = 1,
    PrintBool = 2,
    PrintString = 3,

    // abs 重载
    AbsInt = 4,
    AbsReal = 5,

    // 实数数学函数
    SqrtReal = 6,
    FloorReal = 7,
    CeilReal = 8,

    // 转换函数
    ToIntReal = 9,
    ToRealInt = 10,
    ToStringInt = 11,
    ToStringReal = 12,
    ToStringBool = 13,

    // 固定宽度数值和 char 的 print 重载
    PrintI8 = 14,
    PrintI16 = 15,
    PrintI32 = 16,
    PrintI64 = 17,
    PrintI128 = 18,
    PrintU8 = 19,
    PrintU16 = 20,
    PrintU32 = 21,
    PrintU64 = 22,
    PrintU128 = 23,
    PrintF32 = 24,
    PrintF64 = 25,
    PrintChar = 26,

    // 固定宽度数值和 char 的 toString 重载
    ToStringI8 = 27,
    ToStringI16 = 28,
    ToStringI32 = 29,
    ToStringI64 = 30,
    ToStringI128 = 31,
    ToStringU8 = 32,
    ToStringU16 = 33,
    ToStringU32 = 34,
    ToStringU64 = 35,
    ToStringU128 = 36,
    ToStringF32 = 37,
    ToStringF64 = 38,
    ToStringChar = 39,

    // 一等类型值
    PrintType = 40,
    ToStringType = 41
}
