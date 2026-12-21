using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Numerics;

namespace MiniLang.Core.Bytecode;

/// <summary>
/// 对内存中的字节码模块执行结构、名称、类型、索引、调用和调试信息校验。
///
/// 第一版不进行静态栈类型验证；执行时的栈和类型错误由 VM 报告。
/// </summary>
public static class ModuleValidator
{
    /// <summary>校验模块；遇到第一个错误时抛出 BytecodeValidationException。</summary>
    public static void Validate(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (module.Precision <= 0)
        {
            throw Fail("模块精度必须为正整数。");
        }

        if (module.Functions.Count == 0)
        {
            throw Fail("模块至少需要一个函数。");
        }

        if (module.EntryFunctionId < 0 ||
            module.EntryFunctionId >= module.Functions.Count)
        {
            throw Fail("入口函数索引超出函数表范围。");
        }

        ValidateConstants(module);
        ValidateGlobals(module);
        ValidateFunctions(module);
        ValidateEntryFunction(module);
        ValidateDebugInfo(module);
    }

    private static void ValidateConstants(BytecodeModule module)
    {
        for (int index = 0; index < module.Constants.Count; index++)
        {
            Value value = module.Constants[index];

            if (value.Type.IsArray)
            {
                throw Fail(
                    "常量 " + index + " 不能是数组。");
            }

            if (!TypeRefInfo.IsConstantType(value.Type))
            {
                throw Fail(
                    "常量 " + index + " 的类型不能用于常量池。");
            }

            if (value.Type == TypeRef.Real)
            {
                BigReal real = value.AsReal();

                if (real.IsFinite && !real.IsZero)
                {
                    int digits = DigitCount(BigInteger.Abs(real.Coefficient));
                    if (digits > module.Precision)
                    {
                        throw Fail(
                            "常量 " + index +
                            " 的 real 有效数字超过模块精度 " +
                            module.Precision + "。");
                    }
                }
            }

            if (value.Type == TypeRef.Type &&
                (!TypeRefInfo.IsValid(value.AsType()) ||
                 TypeRefInfo.ContainsTypeParameter(value.AsType()) ||
                 TypeRefInfo.ContainsUserTypeReference(value.AsType())))
            {
                throw Fail(
                    "常量 " + index + " 包含无效的类型值。");
            }
        }
    }

    private static void ValidateGlobals(BytecodeModule module)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        for (int index = 0; index < module.Globals.Count; index++)
        {
            GlobalInfo? global = module.Globals[index];
            if (global is null)
            {
                throw Fail("全局变量 " + index + " 为 null。");
            }

            ValidateIdentifier(global.Name, "全局变量 " + index + " 的名称");

            if (!TypeRefInfo.IsValueType(global.Type) ||
                TypeRefInfo.ContainsTypeParameter(global.Type) ||
                TypeRefInfo.ContainsUserTypeReference(global.Type))
            {
                throw Fail(
                    "全局变量 '" + global.Name +
                    "' 必须是值类型。");
            }

            if (!names.Add(global.Name))
            {
                throw Fail("全局变量名称重复：'" + global.Name + "'。");
            }
        }
    }

    private static void ValidateFunctions(BytecodeModule module)
    {
        var functionNames = new HashSet<string>(StringComparer.Ordinal);

        for (int functionIndex = 0;
             functionIndex < module.Functions.Count;
             functionIndex++)
        {
            FunctionInfo? function = module.Functions[functionIndex];
            if (function is null)
            {
                throw Fail("函数 " + functionIndex + " 为 null。");
            }

            ValidateIdentifier(
                function.Name,
                "函数 " + functionIndex + " 的名称");

            if (!functionNames.Add(function.Name))
            {
                throw Fail("函数名称重复：'" + function.Name + "'。");
            }

            if (!TypeRefInfo.IsValid(function.ReturnType) ||
                TypeRefInfo.ContainsTypeParameter(function.ReturnType) ||
                TypeRefInfo.ContainsUserTypeReference(function.ReturnType))
            {
                throw Fail(
                    "函数 '" + function.Name + "' 的返回类型无效。");
            }

            var slotNames = new HashSet<string>(StringComparer.Ordinal);
            ValidateParameterSlots(function, slotNames);
            ValidateLocalSlots(function, slotNames);

            if (function.Instructions.Count == 0)
            {
                throw Fail(
                    "函数 '" + function.Name + "' 至少需要一条指令。");
            }

            for (int instructionIndex = 0;
                 instructionIndex < function.Instructions.Count;
                 instructionIndex++)
            {
                Instruction instruction =
                    function.Instructions[instructionIndex];

                ValidateInstruction(
                    module,
                    function,
                    instruction,
                    instructionIndex);
            }
        }
    }

    private static void ValidateParameterSlots(
        FunctionInfo function,
        HashSet<string> slotNames)
    {
        for (int index = 0; index < function.ParameterCount; index++)
        {
            TypeRef type = function.ParameterTypes[index];
            string name = function.ParameterNames[index];

            if (!TypeRefInfo.IsValueType(type) ||
                TypeRefInfo.ContainsTypeParameter(type) ||
                TypeRefInfo.ContainsUserTypeReference(type))
            {
                throw Fail(
                    "函数 '" + function.Name +
                    "' 的参数 " + index +
                    " 必须是值类型。");
            }

            ValidateIdentifier(
                name,
                "函数 '" + function.Name + "' 的参数 " + index + " 名称");

            if (!slotNames.Add(name))
            {
                throw Fail(
                    "函数 '" + function.Name +
                    "' 中参数/局部变量名称重复：'" + name + "'。");
            }
        }
    }

    private static void ValidateLocalSlots(
        FunctionInfo function,
        HashSet<string> slotNames)
    {
        for (int index = 0; index < function.LocalCount; index++)
        {
            TypeRef type = function.LocalTypes[index];
            string name = function.LocalNames[index];

            if (!TypeRefInfo.IsValueType(type) ||
                TypeRefInfo.ContainsTypeParameter(type) ||
                TypeRefInfo.ContainsUserTypeReference(type))
            {
                throw Fail(
                    "函数 '" + function.Name +
                    "' 的局部变量 " + index +
                    " 必须是值类型。");
            }

            ValidateIdentifier(
                name,
                "函数 '" + function.Name + "' 的局部变量 " + index + " 名称");

            if (!slotNames.Add(name))
            {
                throw Fail(
                    "函数 '" + function.Name +
                    "' 中参数/局部变量名称重复：'" + name + "'。");
            }
        }
    }

    private static void ValidateInstruction(
        BytecodeModule module,
        FunctionInfo function,
        Instruction instruction,
        int instructionIndex)
    {
        if (!OpCodeInfo.TryGetDefinition(
                instruction.Code,
                out OpCodeDefinition definition))
        {
            throw Fail(
                "函数 '" + function.Name + "' 的第 " + instructionIndex +
                " 条指令使用了未知操作码 " + (byte)instruction.Code + "。");
        }

        switch (definition.OperandCount)
        {
            case 0:
                if (instruction.Operand1 != 0 || instruction.Operand2 != 0)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条指令不接受操作数。");
                }

                break;

            case 1:
                if (instruction.Operand1 < 0 || instruction.Operand2 != 0)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条指令的操作数无效。");
                }

                break;

            case 2:
                if (instruction.Operand1 < 0 || instruction.Operand2 < 0)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条指令的操作数无效。");
                }

                break;

            default:
                throw Fail("指令格式定义无效。");
        }

        switch (instruction.Code)
        {
            case OpCode.Push:
                CheckIndex(
                    instruction.Operand1,
                    module.Constants.Count,
                    "常量索引",
                    function,
                    instructionIndex);
                break;

            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
                CheckIndex(
                    instruction.Operand1,
                    function.SlotCount,
                    "局部变量槽",
                    function,
                    instructionIndex);
                break;

            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.InitGlobal:
                CheckIndex(
                    instruction.Operand1,
                    module.Globals.Count,
                    "全局变量槽",
                    function,
                    instructionIndex);
                break;

            case OpCode.ReferenceLocal:
                CheckIndex(
                    instruction.Operand1,
                    function.SlotCount,
                    "局部变量槽",
                    function,
                    instructionIndex);
                break;

            case OpCode.ReferenceGlobal:
                CheckIndex(
                    instruction.Operand1,
                    module.Globals.Count,
                    "全局变量槽",
                    function,
                    instructionIndex);
                break;

            case OpCode.ReferenceOuter:
                if (instruction.Operand1 < 1)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条 reference_outer 指令的外层深度必须至少为 1。");
                }

                break;

            case OpCode.NewObject:
            case OpCode.DefaultValue:
                CheckIndex(
                    instruction.Operand1,
                    module.Constants.Count,
                    "类型常量",
                    function,
                    instructionIndex);

                Value instructionTypeConstant =
                    module.Constants[instruction.Operand1];

                if (!instructionTypeConstant.IsType ||
                    !TypeRefInfo.IsValid(instructionTypeConstant.AsType()) ||
                    TypeRefInfo.ContainsTypeParameter(instructionTypeConstant.AsType()) ||
                    TypeRefInfo.ContainsUserTypeReference(instructionTypeConstant.AsType()))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条指令需要有效的 type 类型常量。");
                }

                if (instruction.Code == OpCode.NewObject &&
                    !instructionTypeConstant.AsType().IsUserType)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条 new_object 指令需要 struct 或 class 类型常量。");
                }

                break;

            case OpCode.LoadField:
            case OpCode.StoreField:
            case OpCode.SetStructField:
            case OpCode.SetReferenceField:
                break;

            case OpCode.Jump:
            case OpCode.JumpIfFalse:
                CheckIndex(
                    instruction.Operand1,
                    function.Instructions.Count,
                    "跳转目标",
                    function,
                    instructionIndex);
                break;

            case OpCode.Call:
                CheckIndex(
                    instruction.Operand1,
                    module.Functions.Count,
                    "函数索引",
                    function,
                    instructionIndex);

                FunctionInfo target =
                    module.Functions[instruction.Operand1];

                if (instruction.Operand2 != target.ParameterCount)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条 call 指令的实参数量与函数 '" +
                        target.Name + "' 的参数数量不一致。");
                }

                break;

            case OpCode.CallBuiltin:
                if (!BuiltinCatalog.TryGetById(
                        (BuiltinId)instruction.Operand1,
                        out BuiltinDescriptor builtin))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条 call_builtin 使用了未知的内置函数 ID " +
                        instruction.Operand1 + "。");
                }

                if (instruction.Operand2 != builtin.Arity)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex + " 条 call_builtin 的实参数量与内置函数 '" +
                        builtin.Symbol + "' 的参数数量不一致。");
                }

                break;

            case OpCode.FunctionRef:
                CheckIndex(
                    instruction.Operand1,
                    module.Functions.Count,
                    "函数引用索引",
                    function,
                    instructionIndex);
                break;

            case OpCode.MakeClosure:
                CheckIndex(
                    instruction.Operand1,
                    module.Functions.Count,
                    "闭包函数索引",
                    function,
                    instructionIndex);
                break;

            case OpCode.LoadOuter:
            case OpCode.StoreOuter:
                if (instruction.Operand1 < 1)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条外层变量指令的深度必须至少为 1。");
                }

                break;

            case OpCode.BuiltinRef:
                if (!BuiltinCatalog.TryGetById(
                        (BuiltinId)instruction.Operand1,
                        out _))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条 builtin_ref 使用了未知的内置函数 ID " +
                        instruction.Operand1 + "。");
                }

                break;

            case OpCode.Convert:
                if (!TypeRefInfo.TryGetScalarType(
                        instruction.Operand1,
                        out TypeRef targetType) ||
                    !TypeRefInfo.IsCastTarget(targetType))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条 convert 指令的目标类型无效：" +
                        instruction.Operand1 + "。");
                }

                break;

            case OpCode.ArrayNew:
            case OpCode.ArrayRepeat:
            case OpCode.ArrayNewFixed:
            case OpCode.ArrayRepeatFixed:
                if (!TypeRefInfo.TryGetScalarType(
                        instruction.Operand1,
                        out TypeRef elementType) ||
                    !TypeRefInfo.IsValueType(elementType))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条数组创建指令的元素类型无效：" +
                        instruction.Operand1 + "。");
                }

                break;

            case OpCode.ArrayNewTyped:
            case OpCode.ArrayRepeatTyped:
            case OpCode.ArrayNewFixedTyped:
            case OpCode.ArrayRepeatFixedTyped:
                CheckIndex(
                    instruction.Operand1,
                    module.Constants.Count,
                    "数组元素类型常量",
                    function,
                    instructionIndex);

                Value typeConstant =
                    module.Constants[instruction.Operand1];

                if (!typeConstant.IsType)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条数组创建指令需要使用 type 类型常量。");
                }

                TypeRef typedElementType = typeConstant.AsType();

                if (!TypeRefInfo.IsValid(typedElementType) ||
                    !TypeRefInfo.IsValueType(typedElementType) ||
                    TypeRefInfo.ContainsTypeParameter(typedElementType) ||
                    TypeRefInfo.ContainsUserTypeReference(typedElementType) ||
                    typedElementType.IsArray)
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条数组创建指令的元素类型无效。");
                }

                break;

            case OpCode.ResultErr:
                CheckIndex(
                    instruction.Operand1,
                    module.Constants.Count,
                    "Result 类型常量",
                    function,
                    instructionIndex);

                Value resultTypeConstant =
                    module.Constants[instruction.Operand1];

                if (!resultTypeConstant.IsType ||
                    !resultTypeConstant.AsType().IsResult ||
                    TypeRefInfo.ContainsTypeParameter(
                        resultTypeConstant.AsType()) ||
                    TypeRefInfo.ContainsUserTypeReference(
                        resultTypeConstant.AsType()))
                {
                    throw Fail(
                        "函数 '" + function.Name + "' 的第 " +
                        instructionIndex +
                        " 条 result_err 指令需要使用 Result 类型常量。");
                }

                break;
        }
    }

    private static void ValidateEntryFunction(BytecodeModule module)
    {
        FunctionInfo entry = module.Functions[module.EntryFunctionId];

        if (entry.ParameterCount != 0)
        {
            throw Fail("入口函数不能有参数。");
        }

        if (entry.ReturnType != TypeRef.Void)
        {
            throw Fail("入口函数必须返回 void。");
        }
    }

    private static void ValidateDebugInfo(BytecodeModule module)
    {
        DebugInfo? debugInfo = module.DebugInfo;
        if (debugInfo is null)
        {
            return;
        }

        if (debugInfo.Files.Count == 0)
        {
            throw Fail("调试信息至少需要一个文件。");
        }

        for (int fileIndex = 0;
             fileIndex < debugInfo.Files.Count;
             fileIndex++)
        {
            if (debugInfo.Files[fileIndex] is null)
            {
                throw Fail("调试文件表包含 null 路径。");
            }
        }

        if (debugInfo.FunctionSpans.Count != module.Functions.Count)
        {
            throw Fail(
                "调试信息的函数跨度数量必须与函数表数量一致。");
        }

        for (int functionIndex = 0;
             functionIndex < module.Functions.Count;
             functionIndex++)
        {
            FunctionInfo function = module.Functions[functionIndex];
            IReadOnlyList<DebugSpan> spans =
                debugInfo.FunctionSpans[functionIndex];
            int previousInstructionIndex = -1;

            for (int spanIndex = 0;
                 spanIndex < spans.Count;
                 spanIndex++)
            {
                DebugSpan span = spans[spanIndex];

                if (span.InstructionIndex < 0 ||
                    span.InstructionIndex >= function.Instructions.Count)
                {
                    throw Fail(
                        "函数 '" + function.Name +
                        "' 的调试跨度引用了越界的指令索引。");
                }

                if (span.FileId < 0 || span.FileId >= debugInfo.Files.Count)
                {
                    throw Fail(
                        "函数 '" + function.Name +
                        "' 的调试跨度引用了越界的文件 ID。");
                }

                if (span.Line < 1 || span.Column < 1 || span.Offset < 0)
                {
                    throw Fail(
                        "函数 '" + function.Name +
                        "' 的调试跨度包含无效的位置。");
                }

                if (span.InstructionIndex <= previousInstructionIndex)
                {
                    throw Fail(
                        "函数 '" + function.Name +
                        "' 的调试跨度必须按指令索引严格递增。");
                }

                previousInstructionIndex = span.InstructionIndex;
            }
        }
    }

    private static void ValidateIdentifier(
        string? name,
        string context)
    {
        if (!IdentifierRules.IsValidIdentifier(name))
        {
            throw Fail(
                context + "不是合法标识符：'" +
                (name ?? "<null>") + "'。");
        }
    }

    private static void CheckIndex(
        int value,
        int count,
        string what,
        FunctionInfo function,
        int instructionIndex)
    {
        if (value < 0 || value >= count)
        {
            throw Fail(
                "函数 '" + function.Name + "' 的第 " +
                instructionIndex + " 条指令的" + what + " " +
                value + " 超出范围 0.." + (count - 1) + "。");
        }
    }

    private static int DigitCount(BigInteger positiveValue)
    {
        if (positiveValue.IsZero)
        {
            return 0;
        }

        return positiveValue
            .ToString(CultureInfo.InvariantCulture)
            .Length;
    }

    private static BytecodeValidationException Fail(string message)
    {
        return new BytecodeValidationException(message);
    }
}
