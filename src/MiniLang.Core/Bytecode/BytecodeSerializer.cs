using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Numerics;

namespace MiniLang.Core.Bytecode;

/// <summary>
/// MiniLang 字节码模块的 .mlbc 二进制编解码器。
///
/// 所有整数均为小端、无对齐填充；模块头固定 28 字节。
/// 详细格式说明见项目文档。
/// </summary>
public static class BytecodeSerializer
{
    private static readonly UTF8Encoding Utf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MLBC");

    private const ushort DebugFlag = 0x0001;

    private const byte DynamicArrayTypeTag = 18;

    private const byte FixedArrayTypeTag = 19;

    private const byte FunctionTypeTag = 21;

    private const byte ResultTypeTag = 24;

    private const byte StructTypeTag = 27;

    private const byte ClassTypeTag = 28;

    private const byte ReferenceTypeTag = 29;

    private const int MaxTypeNestingDepth = 64;

    /// <summary>把模块序列化为 .mlbc 字节数组。</summary>
    public static byte[] Serialize(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        ModuleValidator.Validate(module);

        using var stream = new MemoryStream();

        using (var writer = new BinaryWriter(stream, Utf8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(BytecodeModule.CurrentFormatVersion);
            writer.Write(module.HasDebugInfo ? DebugFlag : (ushort)0);
            WriteU32(writer, module.Precision);
            WriteU32(writer, module.EntryFunctionId);
            WriteU32(writer, module.Constants.Count);
            WriteU32(writer, module.Globals.Count);
            WriteU32(writer, module.Functions.Count);

            foreach (Value value in module.Constants)
            {
                WriteConstant(writer, value);
            }

            foreach (GlobalInfo global in module.Globals)
            {
                WriteString(writer, global.Name);
                WriteType(writer, global.Type);
            }

            foreach (FunctionInfo function in module.Functions)
            {
                WriteFunction(writer, function);
            }

            if (module.DebugInfo is not null)
            {
                WriteDebugInfo(writer, module.DebugInfo);
            }

            writer.Flush();
        }

        return stream.ToArray();
    }

    /// <summary>从 .mlbc 字节数组读取并校验模块。</summary>
    public static BytecodeModule Deserialize(ReadOnlySpan<byte> bytes)
    {
        var reader = new ByteReader(bytes);

        byte[] magic = reader.ReadBytes(4);
        if (!magic.AsSpan().SequenceEqual(Magic))
        {
            throw new BytecodeFormatException("无效的 MiniLang 字节码魔数。", 0);
        }

        ushort version = reader.ReadU16();
        if (version != BytecodeModule.CurrentFormatVersion)
        {
            throw new BytecodeFormatException(
                "不支持的字节码格式版本 " + version + "。",
                4);
        }

        ushort flags = reader.ReadU16();
        if ((flags & ~DebugFlag) != 0)
        {
            throw new BytecodeFormatException(
                "模块头包含未知标志位。",
                6);
        }

        bool hasDebugInfo = (flags & DebugFlag) != 0;

        int precision = reader.ReadInt32("模块精度");
        int entryFunctionId = reader.ReadInt32("入口函数索引");
        int constantCount = reader.ReadCount("常量", 2);
        int globalCount = reader.ReadCount("全局变量", 5);
        int functionCount = reader.ReadCount("函数", 17);

        var constants = new List<Value>();
        for (int index = 0; index < constantCount; index++)
        {
            constants.Add(ReadConstant(ref reader));
        }

        var globals = new List<GlobalInfo>();
        for (int index = 0; index < globalCount; index++)
        {
            string name = reader.ReadString();
            TypeRef type = ReadType(ref reader);
            globals.Add(new GlobalInfo(name, type));
        }

        var functions = new List<FunctionInfo>();
        for (int index = 0; index < functionCount; index++)
        {
            functions.Add(ReadFunction(ref reader));
        }

        DebugInfo? debugInfo = null;
        if (hasDebugInfo)
        {
            debugInfo = ReadDebugInfo(ref reader, functionCount);
        }

        reader.ExpectEnd();

        var module = new BytecodeModule(
            precision,
            entryFunctionId,
            constants,
            globals,
            functions,
            debugInfo);

        ModuleValidator.Validate(module);
        return module;
    }

    private static void WriteConstant(BinaryWriter writer, Value value)
    {
        if (value.Type.IsArray)
        {
            throw new BytecodeFormatException(
                "数组不能作为模块常量。");
        }

        int tag = TypeRefInfo.GetScalarCode(value.Type);

        if (TypeRefInfo.IsInteger(value.Type))
        {
            writer.Write((byte)tag);
            WriteInteger(writer, value.AsInteger());
            return;
        }

        if (value.Type.Kind == TypeKind.Char)
        {
            writer.Write((byte)tag);
            WriteInteger(writer, new BigInteger(value.AsChar()));
            return;
        }

        switch (value.Type.Kind)
        {
            case TypeKind.Real:
                writer.Write((byte)tag);
                WriteReal(writer, value.AsReal());
                return;

            case TypeKind.Bool:
                writer.Write((byte)tag);
                writer.Write((byte)(value.AsBool() ? 1 : 0));
                return;

            case TypeKind.String:
                writer.Write((byte)tag);
                WriteString(writer, value.AsString());
                return;

            case TypeKind.F32:
                writer.Write((byte)tag);
                writer.Write(BitConverter.SingleToInt32Bits(
                    (float)value.AsFloating()));
                return;

            case TypeKind.F64:
                writer.Write((byte)tag);
                writer.Write(BitConverter.DoubleToInt64Bits(
                    value.AsFloating()));
                return;

            case TypeKind.Type:
                writer.Write((byte)tag);
                WriteType(writer, value.AsType());
                return;

            default:
                throw new BytecodeFormatException("模块包含非值的常量类型。");
        }
    }

    private static void WriteType(
        BinaryWriter writer,
        TypeRef type,
        int depth = 0)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (TypeRefInfo.ContainsTypeParameter(type))
        {
            throw new BytecodeFormatException(
                "泛型类型参数不能写入字节码模块。");
        }

        if (TypeRefInfo.ContainsUserTypeReference(type))
        {
            throw new BytecodeFormatException(
                "尚未解析的用户类型不能写入字节码模块。");
        }

        if (!TypeRefInfo.IsValid(type))
        {
            throw new BytecodeFormatException("模块包含无效的类型。");
        }

        if (type.Kind == TypeKind.Function)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "类型嵌套层数超出限制。");
            }

            FunctionTypeInfo functionType =
                type.FunctionType ??
                throw new BytecodeFormatException(
                    "函数类型缺少函数签名。");

            writer.Write(FunctionTypeTag);
            WriteU32(writer, functionType.ParameterTypes.Count);

            foreach (TypeRef parameterType in
                     functionType.ParameterTypes)
            {
                WriteType(writer, parameterType, depth + 1);
            }

            WriteType(writer, functionType.ReturnType, depth + 1);
            return;
        }

        if (type.Kind == TypeKind.Result)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "类型嵌套层数超出限制。");
            }

            writer.Write(ResultTypeTag);
            WriteType(
                writer,
                type.ResultTypeArgument ??
                throw new BytecodeFormatException(
                    "Result 类型缺少类型实参。"),
                depth + 1);
            return;
        }

        if (type.Kind == TypeKind.Struct ||
            type.Kind == TypeKind.Class)
        {
            string name =
                type.UserTypeName ??
                throw new BytecodeFormatException(
                    "用户类型缺少名称。");
            writer.Write(type.Kind == TypeKind.Struct
                ? StructTypeTag
                : ClassTypeTag);
            WriteString(writer, name);
            return;
        }

        if (type.Kind == TypeKind.Reference)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "引用类型嵌套层数超出限制。");
            }

            writer.Write(ReferenceTypeTag);
            WriteType(
                writer,
                TypeRefInfo.GetReferenceTarget(type),
                depth + 1);
            return;
        }

        if (!type.IsArray)
        {
            writer.Write((byte)TypeRefInfo.GetScalarCode(type));
            return;
        }

        if (depth >= MaxTypeNestingDepth)
        {
            throw new BytecodeFormatException(
                "数组类型嵌套层数超出限制。");
        }

        if (type.FixedLength is int length)
        {
            writer.Write(FixedArrayTypeTag);
            WriteType(
                writer,
                TypeRefInfo.GetArrayElementType(type),
                depth + 1);
            WriteU32(writer, length);
        }
        else
        {
            writer.Write(DynamicArrayTypeTag);
            WriteType(
                writer,
                TypeRefInfo.GetArrayElementType(type),
                depth + 1);
        }
    }

    private static void WriteInteger(
        BinaryWriter writer,
        BigInteger value)
    {
        bool negative = value.Sign < 0;
        byte[] magnitude = GetMagnitudeBytes(BigInteger.Abs(value));

        writer.Write((byte)(negative ? 1 : 0));
        WriteU32(writer, magnitude.Length);
        writer.Write(magnitude);
    }

    private static void WriteReal(
        BinaryWriter writer,
        BigReal value)
    {
        writer.Write((byte)value.Kind);

        if (!value.IsFinite)
        {
            return;
        }

        bool negative = value.Coefficient.Sign < 0;
        byte[] magnitude =
            GetMagnitudeBytes(BigInteger.Abs(value.Coefficient));

        writer.Write((byte)(negative ? 1 : 0));
        WriteU32(writer, magnitude.Length);
        writer.Write(magnitude);
        writer.Write(value.Exponent);
    }

    private static void WriteFunction(
        BinaryWriter writer,
        FunctionInfo function)
    {
        WriteString(writer, function.Name);
        WriteType(writer, function.ReturnType);
        WriteU32(writer, function.ParameterCount);

        for (int index = 0; index < function.ParameterCount; index++)
        {
            WriteString(writer, function.ParameterNames[index]);
            WriteType(writer, function.ParameterTypes[index]);
        }

        WriteU32(writer, function.LocalCount);

        for (int index = 0; index < function.LocalCount; index++)
        {
            WriteString(writer, function.LocalNames[index]);
            WriteType(writer, function.LocalTypes[index]);
        }

        WriteU32(writer, function.Instructions.Count);

        foreach (Instruction instruction in function.Instructions)
        {
            WriteInstruction(writer, instruction);
        }
    }

    private static void WriteInstruction(
        BinaryWriter writer,
        Instruction instruction)
    {
        writer.Write((byte)instruction.Code);
        int operandCount = OpCodeInfo.OperandCount(instruction.Code);

        if (operandCount >= 1)
        {
            WriteU32(writer, instruction.Operand1);
        }

        if (operandCount == 2)
        {
            WriteU32(writer, instruction.Operand2);
        }
    }

    private static void WriteDebugInfo(
        BinaryWriter writer,
        DebugInfo debugInfo)
    {
        WriteU32(writer, debugInfo.Files.Count);

        foreach (string file in debugInfo.Files)
        {
            WriteString(writer, file);
        }

        for (int functionIndex = 0;
             functionIndex < debugInfo.FunctionSpans.Count;
             functionIndex++)
        {
            IReadOnlyList<DebugSpan> spans =
                debugInfo.FunctionSpans[functionIndex];

            WriteU32(writer, spans.Count);

            foreach (DebugSpan span in spans)
            {
                WriteU32(writer, span.InstructionIndex);
                WriteU32(writer, span.FileId);
                WriteU32(writer, span.Line);
                WriteU32(writer, span.Column);
                WriteU32(writer, span.Offset);
            }
        }
    }

    private static void WriteString(
        BinaryWriter writer,
        string value)
    {
        byte[] bytes;

        try
        {
            bytes = Utf8.GetBytes(value);
        }
        catch (EncoderFallbackException)
        {
            throw new BytecodeFormatException(
                "字符串包含无法编码为 UTF-8 的字符。");
        }

        WriteU32(writer, bytes.Length);
        writer.Write(bytes);
    }

    private static void WriteU32(BinaryWriter writer, int value)
    {
        if (value < 0)
        {
            throw new BytecodeFormatException("序列化时遇到负的 u32 值。");
        }

        writer.Write((uint)value);
    }

    private static byte[] GetMagnitudeBytes(BigInteger magnitude)
    {
        if (magnitude.IsZero)
        {
            return Array.Empty<byte>();
        }

        byte[] bytes = magnitude.ToByteArray();
        int length = bytes.Length;

        // 正数转字节数组时，最高位可能补 0x00 以维持符号；去掉该字节。
        while (length > 0 && bytes[length - 1] == 0)
        {
            length--;
        }

        if (length == bytes.Length)
        {
            return bytes;
        }

        byte[] result = new byte[length];
        Array.Copy(bytes, result, length);
        return result;
    }

    private static Value ReadConstant(ref ByteReader reader)
    {
        int tagPosition = reader.Position;
        int tag = reader.ReadU8();

        if (!TypeRefInfo.TryGetScalarType(tag, out TypeRef type))
        {
            throw new BytecodeFormatException(
                "未知的常量类型标签 " + tag + "。",
                tagPosition);
        }

        try
        {
            if (TypeRefInfo.IsFixedInteger(type))
            {
                return Value.FromFixedInteger(
                    type,
                    ReadInteger(ref reader));
            }

            if (type.Kind == TypeKind.Char)
            {
                BigInteger codePoint = ReadInteger(ref reader);

                if (codePoint < 0 ||
                    codePoint > TypeRefInfo.MaxUnicodeCodePoint ||
                    !TypeRefInfo.IsValidUnicodeScalar((int)codePoint))
                {
                    throw new BytecodeFormatException(
                        "char 常量不是合法的 Unicode 标量值。",
                        tagPosition);
                }

                return Value.FromChar((int)codePoint);
            }

            switch (type.Kind)
            {
                case TypeKind.Int:
                    return Value.FromInt(ReadInteger(ref reader));

                case TypeKind.Real:
                    return Value.FromReal(ReadReal(ref reader));

                case TypeKind.Bool:
                    return Value.FromBool(ReadBoolean(ref reader));

                case TypeKind.String:
                    return Value.FromString(reader.ReadString());

                case TypeKind.F32:
                {
                    uint bits = reader.ReadU32();
                    return Value.FromF32(
                        BitConverter.Int32BitsToSingle(
                            unchecked((int)bits)));
                }

                case TypeKind.F64:
                    return Value.FromF64(
                        BitConverter.Int64BitsToDouble(
                            reader.ReadI64()));

                case TypeKind.Type:
                    return Value.FromType(ReadType(ref reader));

                default:
                    throw new BytecodeFormatException(
                        "无效的常量类型标签 " + tag + "。",
                        tagPosition);
            }
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new BytecodeFormatException(
                "常量值超出类型范围：" + exception.Message,
                tagPosition);
        }
    }

    private static TypeRef ReadType(
        ref ByteReader reader,
        int depth = 0)
    {
        int tagPosition = reader.Position;
        int tag = reader.ReadU8();

        if (tag == DynamicArrayTypeTag ||
            tag == FixedArrayTypeTag)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "数组类型嵌套层数超出限制。",
                    tagPosition);
            }

            TypeRef elementType = ReadType(ref reader, depth + 1);

            try
            {
                if (tag == DynamicArrayTypeTag)
                {
                    return TypeRef.DynamicArrayOf(elementType);
                }

                int length = reader.ReadInt32("数组长度");
                return TypeRef.FixedArrayOf(elementType, length);
            }
            catch (ArgumentException exception)
            {
                throw new BytecodeFormatException(
                    "无效的数组类型：" + exception.Message,
                    tagPosition);
            }
        }

        if (tag == FunctionTypeTag)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "类型嵌套层数超出限制。",
                    tagPosition);
            }

            int parameterCount = reader.ReadCount(
                "函数类型参数",
                1);
            var parameterTypes = new TypeRef[parameterCount];

            for (int index = 0;
                 index < parameterCount;
                 index++)
            {
                parameterTypes[index] = ReadType(
                    ref reader,
                    depth + 1);
            }

            TypeRef returnType = ReadType(
                ref reader,
                depth + 1);

            try
            {
                return TypeRef.FunctionTypeOf(
                    parameterTypes,
                    returnType);
            }
            catch (ArgumentException exception)
            {
                throw new BytecodeFormatException(
                    "无效的函数类型：" + exception.Message,
                    tagPosition);
            }
        }

        if (tag == ResultTypeTag)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "类型嵌套层数超出限制。",
                    tagPosition);
            }

            TypeRef valueType = ReadType(
                ref reader,
                depth + 1);

            try
            {
                return TypeRef.ResultOf(valueType);
            }
            catch (ArgumentException exception)
            {
                throw new BytecodeFormatException(
                    "无效的 Result 类型：" + exception.Message,
                    tagPosition);
            }
        }

        if (tag == StructTypeTag ||
            tag == ClassTypeTag)
        {
            string name = reader.ReadString();

            if (!TypeRefInfo.IsValidUserTypeName(name))
            {
                throw new BytecodeFormatException(
                    "无效的用户类型名 '" + name + "'。",
                    tagPosition);
            }

            return tag == StructTypeTag
                ? TypeRef.StructOf(name)
                : TypeRef.ClassOf(name);
        }

        if (tag == ReferenceTypeTag)
        {
            if (depth >= MaxTypeNestingDepth)
            {
                throw new BytecodeFormatException(
                    "引用类型嵌套层数超出限制。",
                    tagPosition);
            }

            TypeRef targetType = ReadType(
                ref reader,
                depth + 1);

            try
            {
                return TypeRef.ReferenceOf(targetType);
            }
            catch (ArgumentException exception)
            {
                throw new BytecodeFormatException(
                    "无效的引用类型：" + exception.Message,
                    tagPosition);
            }
        }

        if (!TypeRefInfo.TryGetScalarType(tag, out TypeRef scalar))
        {
            throw new BytecodeFormatException(
                "未知的类型标签 " + tag + "。",
                tagPosition);
        }

        return scalar;
    }

    private static BigInteger ReadInteger(ref ByteReader reader)
    {
        int sign = reader.ReadU8();
        if (sign != 0 && sign != 1)
        {
            throw new BytecodeFormatException(
                "整数常量的符号字节无效。",
                reader.Position - 1);
        }

        int length = reader.ReadCount("整数常量幅值", 1);
        byte[] magnitudeBytes = reader.ReadBytes(length);

        if (length == 0)
        {
            if (sign != 0)
            {
                throw new BytecodeFormatException("整数常量不能是负零。");
            }

            return BigInteger.Zero;
        }

        if (magnitudeBytes[length - 1] == 0)
        {
            throw new BytecodeFormatException(
                "整数常量幅值不是规范的小端编码。");
        }

        BigInteger magnitude = new(
            magnitudeBytes,
            isUnsigned: true,
            isBigEndian: false);

        return sign == 0 ? magnitude : -magnitude;
    }

    private static bool ReadBoolean(ref ByteReader reader)
    {
        int value = reader.ReadU8();
        if (value != 0 && value != 1)
        {
            throw new BytecodeFormatException(
                "bool 常量字节必须是 0 或 1。",
                reader.Position - 1);
        }

        return value == 1;
    }

    private static BigReal ReadReal(ref ByteReader reader)
    {
        int kind = reader.ReadU8();

        switch (kind)
        {
            case 0:
                return ReadFiniteReal(ref reader);

            case 1:
                return BigReal.NaN;

            case 2:
                return BigReal.PositiveInfinity;

            case 3:
                return BigReal.NegativeInfinity;

            default:
                throw new BytecodeFormatException(
                    "未知的 real 种类 " + kind + "。",
                    reader.Position - 1);
        }
    }

    private static BigReal ReadFiniteReal(ref ByteReader reader)
    {
        int sign = reader.ReadU8();
        if (sign != 0 && sign != 1)
        {
            throw new BytecodeFormatException(
                "real 常量的符号字节无效。",
                reader.Position - 1);
        }

        int length = reader.ReadCount("real 常量系数幅值", 1);
        byte[] magnitudeBytes = reader.ReadBytes(length);
        long exponent = reader.ReadI64();

        if (length == 0)
        {
            if (sign != 0 || exponent != 0)
            {
                throw new BytecodeFormatException(
                    "real 零必须是规范表示：符号 0、长度 0、指数 0。");
            }

            return BigReal.Zero;
        }

        if (magnitudeBytes[length - 1] == 0)
        {
            throw new BytecodeFormatException(
                "real 常量系数幅值不是规范的小端编码。");
        }

        BigInteger magnitude = new(
            magnitudeBytes,
            isUnsigned: true,
            isBigEndian: false);

        BigInteger coefficient =
            sign == 0 ? magnitude : -magnitude;

        BigReal real = BigReal.FromFinite(coefficient, exponent);

        if (real.Coefficient != coefficient ||
            real.Exponent != exponent)
        {
            throw new BytecodeFormatException(
                "real 常量不是规范表示（系数不能含十进制尾零）。");
        }

        return real;
    }

    private static FunctionInfo ReadFunction(ref ByteReader reader)
    {
        string name = reader.ReadString();
        TypeRef returnType = ReadType(ref reader);

        int parameterCount = reader.ReadCount("参数", 5);
        var parameterTypes = new TypeRef[parameterCount];
        var parameterNames = new string[parameterCount];

        for (int index = 0; index < parameterCount; index++)
        {
            parameterNames[index] = reader.ReadString();
            parameterTypes[index] = ReadType(ref reader);
        }

        int localCount = reader.ReadCount("局部变量", 5);
        var localTypes = new TypeRef[localCount];
        var localNames = new string[localCount];

        for (int index = 0; index < localCount; index++)
        {
            localNames[index] = reader.ReadString();
            localTypes[index] = ReadType(ref reader);
        }

        int instructionCount = reader.ReadCount("指令", 1);
        var instructions = new Instruction[instructionCount];

        for (int index = 0; index < instructionCount; index++)
        {
            int opcodeByte = reader.ReadU8();
            OpCode opcode = (OpCode)opcodeByte;

            if (!OpCodeInfo.TryGetDefinition(
                    opcode,
                    out OpCodeDefinition definition))
            {
                throw new BytecodeFormatException(
                    "未知操作码 " + opcodeByte + "。",
                    reader.Position - 1);
            }

            int operand1 = 0;
            int operand2 = 0;

            if (definition.OperandCount >= 1)
            {
                operand1 = reader.ReadInt32("指令操作数");
            }

            if (definition.OperandCount >= 2)
            {
                operand2 = reader.ReadInt32("指令操作数");
            }

            instructions[index] =
                new Instruction(opcode, operand1, operand2);
        }

        return new FunctionInfo(
            name,
            returnType,
            parameterTypes,
            parameterNames,
            localTypes,
            localNames,
            instructions);
    }

    private static DebugInfo ReadDebugInfo(
        ref ByteReader reader,
        int functionCount)
    {
        int fileCount = reader.ReadCount("调试文件", 4);
        var files = new string[fileCount];

        for (int index = 0; index < fileCount; index++)
        {
            files[index] = reader.ReadString();
        }

        var functionSpans =
            new IReadOnlyList<DebugSpan>[functionCount];

        for (int functionIndex = 0;
             functionIndex < functionCount;
             functionIndex++)
        {
            int spanCount = reader.ReadCount("调试跨度", 20);
            var spans = new DebugSpan[spanCount];

            for (int spanIndex = 0; spanIndex < spanCount; spanIndex++)
            {
                int instructionIndex =
                    reader.ReadInt32("调试跨度指令索引");
                int fileId = reader.ReadInt32("调试跨度文件 ID");
                int line = reader.ReadInt32("调试跨度行号");
                int column = reader.ReadInt32("调试跨度列号");
                int offset = reader.ReadInt32("调试跨度偏移");

                spans[spanIndex] = new DebugSpan(
                    instructionIndex,
                    fileId,
                    line,
                    column,
                    offset);
            }

            functionSpans[functionIndex] = Array.AsReadOnly(spans);
        }

        return new DebugInfo(files, functionSpans);
    }

    /// <summary>用于读取 .mlbc 字节流的小端读取器。</summary>
    private ref struct ByteReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _position;

        public ByteReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _position = 0;
        }

        public int Position => _position;

        public int Remaining => _data.Length - _position;

        public byte ReadU8()
        {
            Ensure(1);
            return _data[_position++];
        }

        public ushort ReadU16()
        {
            Ensure(2);
            ushort value = (ushort)(
                _data[_position] |
                (_data[_position + 1] << 8));
            _position += 2;
            return value;
        }

        public uint ReadU32()
        {
            Ensure(4);
            uint value =
                (uint)_data[_position] |
                ((uint)_data[_position + 1] << 8) |
                ((uint)_data[_position + 2] << 16) |
                ((uint)_data[_position + 3] << 24);
            _position += 4;
            return value;
        }

        public long ReadI64()
        {
            Ensure(8);
            ulong value = 0;

            for (int index = 0; index < 8; index++)
            {
                value |= (ulong)_data[_position + index] << (index * 8);
            }

            _position += 8;
            return unchecked((long)value);
        }

        public int ReadInt32(string what)
        {
            uint raw = ReadU32();

            if (raw > int.MaxValue)
            {
                throw Error(what + " 超出 32 位有符号整数范围。");
            }

            return (int)raw;
        }

        public int ReadCount(string what, int minimumBytesPerEntry)
        {
            int count = ReadInt32(what);

            if (minimumBytesPerEntry > 0 &&
                count > Remaining / minimumBytesPerEntry)
            {
                throw Error(what + " 的数量超出剩余字节可表示的范围。");
            }

            return count;
        }

        public byte[] ReadBytes(int length)
        {
            if (length < 0)
            {
                throw Error("字节长度为负。");
            }

            if (length > Remaining)
            {
                throw Error("字节流意外结束。");
            }

            byte[] result = _data.Slice(_position, length).ToArray();
            _position += length;
            return result;
        }

        public string ReadString()
        {
            int length = ReadCount("字符串字节长度", 1);
            int start = _position;
            byte[] bytes = ReadBytes(length);

            try
            {
                return Utf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new BytecodeFormatException(
                    "字符串不是合法的 UTF-8 编码。",
                    start);
            }
        }

        public void ExpectEnd()
        {
            if (_position != _data.Length)
            {
                throw Error("字节流末尾存在多余数据。");
            }
        }

        private void Ensure(int count)
        {
            if (count < 0 || Remaining < count)
            {
                throw Error("字节流意外结束。");
            }
        }

        private BytecodeFormatException Error(string message)
        {
            return new BytecodeFormatException(message, _position);
        }
    }
}
