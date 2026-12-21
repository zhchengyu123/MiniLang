using System.Globalization;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;

namespace MiniLang.Disassembler;

/// <summary>
/// 把字节码模块反汇编为规范的 .mlasm 文本。
/// </summary>
public static class MiniLangDisassembler
{
    /// <summary>
    /// 输出规范 .mlasm 文本：UTF-8 文本内容（无 BOM）、LF 换行、
    /// 无行尾空格，并在末尾保留一个换行。
    /// </summary>
    public static string Disassemble(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        ModuleValidator.Validate(module);

        var builder = new StringBuilder();

        builder.Append(".precision ")
            .Append(module.Precision.ToString(
                CultureInfo.InvariantCulture))
            .Append('\n');
        builder.Append(".entry ")
            .Append(module.Functions[module.EntryFunctionId].Name)
            .Append('\n');

        if (module.DebugInfo is not null)
        {
            for (int fileIndex = 0;
                 fileIndex < module.DebugInfo.Files.Count;
                 fileIndex++)
            {
                builder.Append(".file ")
                    .Append(fileIndex.ToString(
                        CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(FormatStringLiteral(
                        module.DebugInfo.Files[fileIndex]))
                    .Append('\n');
            }
        }

        SortedDictionary<string, bool> userTypes =
            CollectUserTypes(module);

        if (userTypes.Count > 0)
        {
            builder.Append('\n');

            foreach (KeyValuePair<string, bool> userType in userTypes)
            {
                builder.Append(".type ")
                    .Append(userType.Key)
                    .Append(userType.Value ? " class" : " struct")
                    .Append('\n');
            }
        }

        if (module.Constants.Count > 0)
        {
            builder.Append('\n');

            for (int constantIndex = 0;
                 constantIndex < module.Constants.Count;
                 constantIndex++)
            {
                Value value = module.Constants[constantIndex];
                builder.Append(".const c")
                    .Append(constantIndex.ToString(
                        CultureInfo.InvariantCulture))
                    .Append(": ")
                    .Append(TypeRefInfo.ToKeyword(value.Type))
                    .Append(" = ")
                    .Append(FormatConstantValue(value))
                    .Append('\n');
            }
        }

        if (module.Globals.Count > 0)
        {
            builder.Append('\n');

            foreach (GlobalInfo global in module.Globals)
            {
                builder.Append(".global ")
                    .Append(global.Name)
                    .Append(": ")
                    .Append(TypeRefInfo.ToKeyword(global.Type))
                    .Append('\n');
            }
        }

        for (int functionIndex = 0;
             functionIndex < module.Functions.Count;
             functionIndex++)
        {
            builder.Append('\n');
            AppendFunction(builder, module, functionIndex);
        }

        return builder.ToString();
    }

    private static SortedDictionary<string, bool> CollectUserTypes(
        BytecodeModule module)
    {
        var types = new SortedDictionary<string, bool>(
            StringComparer.Ordinal);

        foreach (Value value in module.Constants)
        {
            if (value.IsType)
            {
                CollectType(value.AsType(), types);
            }
        }

        foreach (GlobalInfo global in module.Globals)
        {
            CollectType(global.Type, types);
        }

        foreach (FunctionInfo function in module.Functions)
        {
            CollectType(function.ReturnType, types);

            foreach (TypeRef parameterType in function.ParameterTypes)
            {
                CollectType(parameterType, types);
            }

            foreach (TypeRef localType in function.LocalTypes)
            {
                CollectType(localType, types);
            }
        }

        return types;
    }

    private static void CollectType(
        TypeRef type,
        SortedDictionary<string, bool> types)
    {
        if (type.IsUserStruct || type.IsUserClass)
        {
            string name = type.UserTypeName ??
                throw new InvalidOperationException(
                    "用户类型缺少名称。");
            bool isClass = type.IsUserClass;

            if (types.TryGetValue(name, out bool existing))
            {
                if (existing != isClass)
                {
                    throw new InvalidOperationException(
                        "类型 '" + name +
                        "' 同时被标记为 struct 和 class。");
                }
            }
            else
            {
                types.Add(name, isClass);
            }

            return;
        }

        if (type.IsReference)
        {
            CollectType(
                TypeRefInfo.GetReferenceTarget(type),
                types);
            return;
        }

        if (type.IsArray)
        {
            CollectType(
                TypeRefInfo.GetArrayElementType(type),
                types);
            return;
        }

        if (type.IsFunction && type.FunctionType is not null)
        {
            foreach (TypeRef parameterType in
                     type.FunctionType.ParameterTypes)
            {
                CollectType(parameterType, types);
            }

            CollectType(type.FunctionType.ReturnType, types);
            return;
        }

        if (type.IsResult && type.ResultTypeArgument is not null)
        {
            CollectType(type.ResultTypeArgument, types);
        }
    }

    private static void AppendFunction(
        StringBuilder builder,
        BytecodeModule module,
        int functionIndex)
    {
        FunctionInfo function = module.Functions[functionIndex];

        builder.Append(".func ")
            .Append(function.Name)
            .Append('(');

        for (int parameterIndex = 0;
             parameterIndex < function.ParameterCount;
             parameterIndex++)
        {
            if (parameterIndex > 0)
            {
                builder.Append(", ");
            }

            builder.Append(function.ParameterNames[parameterIndex])
                .Append(": ")
                .Append(TypeRefInfo.ToKeyword(
                    function.ParameterTypes[parameterIndex]));
        }

        builder.Append(") -> ")
            .Append(TypeRefInfo.ToKeyword(function.ReturnType))
            .Append('\n');

        for (int localIndex = 0;
             localIndex < function.LocalCount;
             localIndex++)
        {
            builder.Append("    .local ")
                .Append(function.LocalNames[localIndex])
                .Append(": ")
                .Append(TypeRefInfo.ToKeyword(
                    function.LocalTypes[localIndex]))
                .Append('\n');
        }

        string[] slotNames = BuildSlotNames(function);
        Dictionary<int, string> labels = BuildLabels(function);
        Dictionary<int, DebugSpan>? debugSpans =
            BuildDebugSpanMap(module, functionIndex);

        for (int instructionIndex = 0;
             instructionIndex < function.Instructions.Count;
             instructionIndex++)
        {
            if (labels.TryGetValue(
                    instructionIndex,
                    out string? labelName))
            {
                builder.Append(labelName).Append(":\n");
            }

            if (debugSpans is not null &&
                debugSpans.TryGetValue(
                    instructionIndex,
                    out DebugSpan span))
            {
                builder.Append("    .loc ")
                    .Append(span.FileId.ToString(
                        CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(span.Line.ToString(
                        CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(span.Column.ToString(
                        CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(span.Offset.ToString(
                        CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            builder.Append("    ")
                .Append(FormatInstruction(
                    module,
                    function,
                    function.Instructions[instructionIndex],
                    slotNames,
                    labels))
                .Append('\n');
        }

        builder.Append(".endfunc\n");
    }

    private static string[] BuildSlotNames(FunctionInfo function)
    {
        var slotNames = new string[function.SlotCount];

        for (int parameterIndex = 0;
             parameterIndex < function.ParameterCount;
             parameterIndex++)
        {
            slotNames[parameterIndex] =
                function.ParameterNames[parameterIndex];
        }

        for (int localIndex = 0;
             localIndex < function.LocalCount;
             localIndex++)
        {
            slotNames[function.ParameterCount + localIndex] =
                function.LocalNames[localIndex];
        }

        return slotNames;
    }

    private static Dictionary<int, string> BuildLabels(
        FunctionInfo function)
    {
        var targets = new SortedSet<int>();

        foreach (Instruction instruction in function.Instructions)
        {
            if (instruction.Code is OpCode.Jump or
                OpCode.JumpIfFalse)
            {
                targets.Add(instruction.Operand1);
            }
        }

        var labels = new Dictionary<int, string>();
        int labelIndex = 0;

        foreach (int target in targets)
        {
            labels.Add(target, "L" + labelIndex);
            labelIndex++;
        }

        return labels;
    }

    private static Dictionary<int, DebugSpan>? BuildDebugSpanMap(
        BytecodeModule module,
        int functionIndex)
    {
        if (module.DebugInfo is null)
        {
            return null;
        }

        var map = new Dictionary<int, DebugSpan>();

        foreach (DebugSpan span in
                 module.DebugInfo.FunctionSpans[functionIndex])
        {
            map.Add(span.InstructionIndex, span);
        }

        return map;
    }

    private static string FormatInstruction(
        BytecodeModule module,
        FunctionInfo function,
        Instruction instruction,
        string[] slotNames,
        Dictionary<int, string> labels)
    {
        string mnemonic = OpCodeInfo.GetMnemonic(instruction.Code);

        return instruction.Code switch
        {
            OpCode.Push =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.LoadLocal =>
                mnemonic + " " + slotNames[instruction.Operand1],

            OpCode.StoreLocal =>
                mnemonic + " " + slotNames[instruction.Operand1],

            OpCode.ReferenceLocal =>
                mnemonic + " " + slotNames[instruction.Operand1],

            OpCode.LoadGlobal =>
                mnemonic + " " +
                module.Globals[instruction.Operand1].Name,

            OpCode.StoreGlobal =>
                mnemonic + " " +
                module.Globals[instruction.Operand1].Name,

            OpCode.InitGlobal =>
                mnemonic + " " +
                module.Globals[instruction.Operand1].Name,

            OpCode.ReferenceGlobal =>
                mnemonic + " " +
                module.Globals[instruction.Operand1].Name,

            OpCode.Jump =>
                mnemonic + " " + labels[instruction.Operand1],

            OpCode.JumpIfFalse =>
                mnemonic + " " + labels[instruction.Operand1],

            OpCode.Call =>
                mnemonic + " " +
                module.Functions[instruction.Operand1].Name +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.CallBuiltin =>
                mnemonic + " " +
                BuiltinCatalog.GetById(
                    (BuiltinId)instruction.Operand1).Symbol +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.FunctionRef =>
                mnemonic + " " +
                module.Functions[instruction.Operand1].Name,

            OpCode.BuiltinRef =>
                mnemonic + " " +
                BuiltinCatalog.GetById(
                    (BuiltinId)instruction.Operand1).Symbol,

            OpCode.CallIndirect =>
                mnemonic + " " +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.MakeClosure =>
                mnemonic + " " +
                module.Functions[instruction.Operand1].Name,

            OpCode.LoadOuter or OpCode.StoreOuter =>
                mnemonic + " " +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ReferenceOuter =>
                mnemonic + " " +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.LoadField or
            OpCode.StoreField or
            OpCode.SetStructField or
            OpCode.SetReferenceField =>
                mnemonic + " " +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.NewObject =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.DefaultValue =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.Convert =>
                mnemonic + " " +
                (TypeRefInfo.TryGetScalarType(
                    instruction.Operand1,
                    out TypeRef targetType)
                        ? TypeRefInfo.ToKeyword(targetType)
                        : "?invalid-type?"),

            OpCode.ArrayNew =>
                mnemonic + " " +
                (TypeRefInfo.TryGetScalarType(
                    instruction.Operand1,
                    out TypeRef newElementType)
                        ? TypeRefInfo.ToKeyword(newElementType)
                        : "?invalid-type?") +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayRepeat =>
                mnemonic + " " +
                (TypeRefInfo.TryGetScalarType(
                    instruction.Operand1,
                    out TypeRef repeatElementType)
                        ? TypeRefInfo.ToKeyword(repeatElementType)
                        : "?invalid-type?"),

            OpCode.ArrayNewFixed =>
                mnemonic + " " +
                (TypeRefInfo.TryGetScalarType(
                    instruction.Operand1,
                    out TypeRef fixedNewElementType)
                        ? TypeRefInfo.ToKeyword(fixedNewElementType)
                        : "?invalid-type?") +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayRepeatFixed =>
                mnemonic + " " +
                (TypeRefInfo.TryGetScalarType(
                    instruction.Operand1,
                    out TypeRef fixedRepeatElementType)
                        ? TypeRefInfo.ToKeyword(fixedRepeatElementType)
                        : "?invalid-type?") +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayNewTyped =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayRepeatTyped =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayNewFixedTyped =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ArrayRepeatFixedTyped =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture) +
                ", " +
                instruction.Operand2.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.ResultErr =>
                mnemonic + " c" +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            OpCode.Defer =>
                mnemonic + " " +
                instruction.Operand1.ToString(
                    CultureInfo.InvariantCulture),

            _ => mnemonic
        };
    }

    private static string FormatConstantValue(Value value)
    {
        if (TypeRefInfo.IsFixedInteger(value.Type))
        {
            return value.AsInteger().ToString(
                CultureInfo.InvariantCulture);
        }

        return value.Type.Kind switch
        {
            TypeKind.Int => value.AsInt().ToString(
                CultureInfo.InvariantCulture),
            TypeKind.Real => value.AsReal().ToString(),
            TypeKind.Bool => value.AsBool() ? "true" : "false",
            TypeKind.String => FormatStringLiteral(
                value.AsString()),
            TypeKind.F32 or TypeKind.F64 => value.ToString(),
            TypeKind.Char => value.AsChar().ToString(
                CultureInfo.InvariantCulture),
            TypeKind.Type => TypeRefInfo.ToKeyword(
                value.AsType()),
            _ => throw new InvalidOperationException(
                "常量值类型无效。")
        };
    }

    /// <summary>
    /// 规范字符串字面量：可打印 ASCII 原样输出；双引号和反斜杠
    /// 用短转义；其余字符用大写十六进制 \uXXXX。
    /// </summary>
    private static string FormatStringLiteral(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');

        foreach (char character in value)
        {
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;

                case '\\':
                    builder.Append("\\\\");
                    break;

                default:
                    if (character >= 0x20 && character <= 0x7E)
                    {
                        builder.Append(character);
                    }
                    else
                    {
                        builder.Append("\\u")
                            .Append(((int)character).ToString(
                                "X4",
                                CultureInfo.InvariantCulture));
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }
}
