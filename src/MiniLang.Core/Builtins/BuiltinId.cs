namespace MiniLang.Core.Builtins;

/// <summary>
/// 第一版内置函数重载的稳定 ID。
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
    ToStringBool = 13
}
