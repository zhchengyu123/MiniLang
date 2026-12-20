namespace MiniLang.Core.Bytecode;

/// <summary>
/// 一条字节码指令。
///
/// Operand1、Operand2 的含义由 OpCode 决定：
/// - push：常量索引；
/// - load_local/store_local：局部变量槽；
/// - load_global/store_global/init_global：全局变量槽；
/// - jump/jump_if_false：目标指令索引；
/// - call：函数索引、实参数量；
/// - call_builtin：内置函数 ID、实参数量；
/// - convert：目标类型编码；
/// - array_new：元素标量类型编码、元素数量；
/// - array_repeat：元素标量类型编码；
/// - array_new_fixed：元素标量类型编码、固定长度；
/// - array_repeat_fixed：元素标量类型编码、固定长度；
/// - function_ref：函数索引；
/// - builtin_ref：内置函数 ID；
/// - call_indirect：实参数量；
/// - make_closure：函数索引；
/// - load_outer/store_outer：父环境深度、槽索引；
/// - 其余指令：没有操作数，两个字段必须为 0。
/// </summary>
public readonly record struct Instruction(
    OpCode Code,
    int Operand1 = 0,
    int Operand2 = 0)
{
    public override string ToString()
    {
        if (Code == OpCode.Convert &&
            TypeRefInfo.TryGetScalarType(
                Operand1,
                out TypeRef targetType) &&
            TypeRefInfo.IsCastTarget(targetType))
        {
            return "convert " +
                TypeRefInfo.ToKeyword(targetType);
        }

        if (Code == OpCode.ArrayNew &&
            TypeRefInfo.TryGetScalarType(
                Operand1,
                out TypeRef newElementType) &&
            TypeRefInfo.IsValueType(newElementType))
        {
            return "array_new " +
                TypeRefInfo.ToKeyword(newElementType) +
                ", " +
                Operand2;
        }

        if (Code == OpCode.ArrayRepeat &&
            TypeRefInfo.TryGetScalarType(
                Operand1,
                out TypeRef repeatElementType) &&
            TypeRefInfo.IsValueType(repeatElementType))
        {
            return "array_repeat " +
                TypeRefInfo.ToKeyword(repeatElementType);
        }

        if (Code == OpCode.ArrayNewFixed &&
            TypeRefInfo.TryGetScalarType(
                Operand1,
                out TypeRef fixedElementType) &&
            TypeRefInfo.IsValueType(fixedElementType))
        {
            return "array_new_fixed " +
                TypeRefInfo.ToKeyword(fixedElementType) +
                ", " +
                Operand2;
        }

        if (Code == OpCode.ArrayRepeatFixed &&
            TypeRefInfo.TryGetScalarType(
                Operand1,
                out TypeRef fixedRepeatElementType) &&
            TypeRefInfo.IsValueType(fixedRepeatElementType))
        {
            return "array_repeat_fixed " +
                TypeRefInfo.ToKeyword(fixedRepeatElementType) +
                ", " +
                Operand2;
        }

        if (!OpCodeInfo.TryGetDefinition(Code, out OpCodeDefinition definition))
        {
            return "opcode_" + (byte)Code;
        }

        return definition.OperandCount switch
        {
            0 => definition.Mnemonic,
            1 => definition.Mnemonic + " " + Operand1,
            _ => definition.Mnemonic + " " + Operand1 + ", " + Operand2
        };
    }
}
