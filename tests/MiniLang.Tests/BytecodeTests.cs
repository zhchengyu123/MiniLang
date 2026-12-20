using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;
using Xunit;

namespace MiniLang.Tests;

public sealed class BytecodeTests
{
    private static readonly RealContext Context = RealContext.Default;

    [Fact]
    public void ModuleValidator_AcceptsSampleModule()
    {
        ModuleValidator.Validate(CreateSampleModule());
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsSampleModule()
    {
        BytecodeModule original = CreateSampleModule();
        byte[] bytes = BytecodeSerializer.Serialize(original);

        Assert.Equal("MLBC", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal((byte)1, bytes[4]);
        Assert.Equal((byte)0, bytes[5]);
        Assert.Equal((byte)1, bytes[6]);
        Assert.Equal((byte)0, bytes[7]);

        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(original, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal(new BigInteger(42), loaded.Constants[0].AsInt());
        Assert.True(loaded.Constants[4].AsReal().IsNaN);
        Assert.Equal("你好, MiniLang", loaded.Constants[10].AsString());
        Assert.Equal("$script", loaded.Functions[0].Name);
        Assert.Equal("add", loaded.Functions[1].Name);
        Assert.Equal("sample.ml", loaded.DebugInfo!.Files[0]);
        Assert.Equal(3, loaded.DebugInfo.FunctionSpans[0].Count);
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsModuleWithoutDebugInfo()
    {
        FunctionInfo entry = Entry(new Instruction(OpCode.ReturnVoid));
        var module = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[] { entry });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal((byte)0, bytes[6]);
        Assert.Null(loaded.DebugInfo);
    }

    [Fact]
    public void ModuleValidator_RejectsInvalidEntrySignatures()
    {
        var withParameter = new FunctionInfo(
            "main",
            TypeRef.Void,
            new[] { TypeRef.Int },
            new[] { "x" },
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.ReturnVoid) });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(CreateModule(new[] { withParameter })));

        FunctionInfo withValueReturn = new(
            "$script",
            TypeRef.Int,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.Return) });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(CreateModule(new[] { withValueReturn })));
    }

    [Fact]
    public void ModuleValidator_RejectsInvalidInstructionReferences()
    {
        var unknownOpcode = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction((OpCode)0xFF),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(unknownOpcode));

        var badJump = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.Jump, 5),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(badJump));

        var matchingCallee = new FunctionInfo(
            "callee",
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.ReturnVoid) });

        var badCall = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.Call, 1, 1),
                    new Instruction(OpCode.ReturnVoid)),
                matchingCallee
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(badCall));

        var badBuiltin = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.CallBuiltin, 999, 1),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(badBuiltin));
    }

    [Fact]
    public void ModuleValidator_RejectsNameAndTypeErrors()
    {
        FunctionInfo entry = Entry(new Instruction(OpCode.ReturnVoid));

        var duplicateFunction = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                entry,
                Entry(new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(duplicateFunction));

        var duplicateParameters = new FunctionInfo(
            "f",
            TypeRef.Void,
            new[] { TypeRef.Int, TypeRef.Int },
            new[] { "a", "a" },
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.ReturnVoid) });

        var duplicateParameterModule = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[] { entry, duplicateParameters });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(duplicateParameterModule));

        var invalidGlobalName = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            new[] { new GlobalInfo("1bad", TypeRef.Int) },
            new[] { entry });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidGlobalName));

        var voidGlobal = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            new[] { new GlobalInfo("g", TypeRef.Void) },
            new[] { entry });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(voidGlobal));
    }

    [Fact]
    public void ModuleValidator_RejectsRealConstantsBeyondPrecision()
    {
        BigReal constant = BigReal.FromFinite(new BigInteger(1234), 0);
        var module = new BytecodeModule(
            2,
            0,
            new[] { Value.FromReal(constant) },
            Array.Empty<GlobalInfo>(),
            new[] { Entry(new Instruction(OpCode.ReturnVoid)) });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(module));
    }

    [Fact]
    public void ModuleValidator_RejectsInvalidDebugSpans()
    {
        FunctionInfo entry = Entry(new Instruction(OpCode.ReturnVoid));
        var debug = new DebugInfo(
            new[] { "sample.ml" },
            new IReadOnlyList<DebugSpan>[]
            {
                new[]
                {
                    new DebugSpan(0, 0, 1, 1, 0),
                    new DebugSpan(0, 0, 1, 1, 0)
                }
            });

        var module = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[] { entry },
            debug);

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(module));
    }

    [Fact]
    public void BytecodeSerializer_RejectsMalformedBytecode()
    {
        byte[] bytes = BytecodeSerializer.Serialize(CreateSampleModule());

        byte[] wrongMagic = bytes.ToArray();
        wrongMagic[0] = 0;
        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(wrongMagic));

        byte[] wrongVersion = bytes.ToArray();
        wrongVersion[4] = 2;
        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(wrongVersion));

        byte[] reservedFlags = bytes.ToArray();
        reservedFlags[6] |= 0x02;
        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(reservedFlags));

        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(bytes[..^1]));

        byte[] withTrailingByte = bytes.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(withTrailingByte));

        Assert.Throws<BytecodeFormatException>(
            () => BytecodeSerializer.Deserialize(ReadOnlySpan<byte>.Empty));

        byte[] invalidEntryId = bytes.ToArray();
        invalidEntryId[12] = 99;
        Assert.Throws<BytecodeValidationException>(
            () => BytecodeSerializer.Deserialize(invalidEntryId));
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsFixedWidthTypes()
    {
        var constants = new List<Value>
        {
            Value.FromFixedInteger(TypeRef.I8, -128),
            Value.FromFixedInteger(TypeRef.I16, -32768),
            Value.FromFixedInteger(TypeRef.I32, int.MinValue),
            Value.FromFixedInteger(TypeRef.I64, long.MaxValue),
            Value.FromFixedInteger(
                TypeRef.I128,
                (BigInteger.One << 127) - BigInteger.One),
            Value.FromFixedInteger(TypeRef.U8, 255),
            Value.FromFixedInteger(TypeRef.U16, ushort.MaxValue),
            Value.FromFixedInteger(TypeRef.U32, uint.MaxValue),
            Value.FromFixedInteger(
                TypeRef.U64,
                (BigInteger.One << 64) - BigInteger.One),
            Value.FromFixedInteger(
                TypeRef.U128,
                (BigInteger.One << 128) - BigInteger.One),
            Value.FromF32(0.1f),
            Value.FromF32(float.NaN),
            Value.FromF64(-0.0),
            Value.FromF64(1.0 / 3.0),
            Value.FromChar(65),
            Value.FromChar(0x1F600)
        };

        var globals = new[]
        {
            new GlobalInfo("small", TypeRef.I8),
            new GlobalInfo("large", TypeRef.U128),
            new GlobalInfo("single", TypeRef.F32),
            new GlobalInfo("symbol", TypeRef.Char)
        };

        var entry = new FunctionInfo(
            "$script",
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.ReturnVoid) });

        var convert = new FunctionInfo(
            "convert",
            TypeRef.F64,
            new[] { TypeRef.I32, TypeRef.Char },
            new[] { "value", "symbol" },
            new[] { TypeRef.F32 },
            new[] { "scratch" },
            new[]
            {
                new Instruction(OpCode.LoadLocal, 0),
                new Instruction(
                    OpCode.Convert,
                    TypeRefInfo.GetScalarCode(TypeRef.F64)),
                new Instruction(OpCode.Return)
            });

        var module = new BytecodeModule(
            50,
            0,
            constants,
            globals,
            new[] { entry, convert });
        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal(
            new BigInteger(-128),
            loaded.Constants[0].AsInteger());
        Assert.True(float.IsNaN(
            (float)loaded.Constants[11].AsFloating()));
        Assert.Equal("NaN", loaded.Constants[11].ToString());
        Assert.Equal("-0.0", loaded.Constants[12].ToString());
        Assert.Equal(0x1F600, loaded.Constants[15].AsChar());
        Assert.Equal(OpCode.Convert, loaded.Functions[1].Instructions[1].Code);
    }

    [Fact]
    public void ModuleValidator_RejectsInvalidConvertTarget()
    {
        var module = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(
                        OpCode.Convert,
                        TypeRefInfo.GetScalarCode(TypeRef.Bool)),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(module));
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsStructuralArrayTypes()
    {
        TypeRef dynamicArray =
            TypeRef.DynamicArrayOf(TypeRef.I32);
        TypeRef nestedArray = TypeRef.DynamicArrayOf(
            TypeRef.DynamicArrayOf(TypeRef.String));
        TypeRef fixedArray =
            TypeRef.FixedArrayOf(TypeRef.F64, 3);

        var use = new FunctionInfo(
            "use",
            nestedArray,
            new[]
            {
                dynamicArray,
                TypeRef.FixedArrayOf(TypeRef.U8, 2)
            },
            new[] { "values", "bytes" },
            new[]
            {
                fixedArray,
                TypeRef.DynamicArrayOf(TypeRef.Char)
            },
            new[] { "scratch", "chars" },
            new[] { new Instruction(OpCode.ReturnVoid) });

        var module = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            new[]
            {
                new GlobalInfo("values", dynamicArray)
            },
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid)),
                use
            });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal(
            "string[][]",
            TypeRefInfo.ToKeyword(
                loaded.Functions[1].ReturnType));
        Assert.Equal(
            "[f64; 3]",
            TypeRefInfo.ToKeyword(
                loaded.Functions[1].LocalTypes[0]));
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsTypeValuesAndMetaType()
    {
        TypeRef typeArray = TypeRef.DynamicArrayOf(TypeRef.Type);
        var module = new BytecodeModule(
            50,
            0,
            new[]
            {
                Value.FromType(
                    TypeRef.FixedArrayOf(TypeRef.I32, 2)),
                Value.FromType(TypeRef.Void),
                Value.FromType(TypeRef.Type)
            },
            new[]
            {
                new GlobalInfo("types", typeArray),
                new GlobalInfo("meta", TypeRef.Type)
            },
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid))
            });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal("[i32; 2]", loaded.Constants[0].ToString());
        Assert.Equal("void", loaded.Constants[1].ToString());
        Assert.Equal("type", loaded.Constants[2].ToString());
        Assert.Equal("type[]", TypeRefInfo.ToKeyword(loaded.Globals[0].Type));
        Assert.Equal(TypeRef.Type, loaded.Globals[1].Type);
    }

    [Fact]
    public void ModuleValidator_RejectsArrayConstants()
    {
        var array = new ArrayValue(
            TypeRef.DynamicArrayOf(TypeRef.Int));
        var module = new BytecodeModule(
            50,
            0,
            new[] { Value.FromArray(array) },
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(module));
    }

    [Fact]
    public void ModuleValidator_ValidatesArrayCreationOperands()
    {
        var valid = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(
                        OpCode.ArrayNew,
                        TypeRefInfo.GetScalarCode(TypeRef.I32),
                        0),
                    new Instruction(
                        OpCode.ArrayRepeat,
                        TypeRefInfo.GetScalarCode(TypeRef.String)),
                    new Instruction(
                        OpCode.ArrayNewFixed,
                        TypeRefInfo.GetScalarCode(TypeRef.I32),
                        0),
                    new Instruction(
                        OpCode.ArrayRepeatFixed,
                        TypeRefInfo.GetScalarCode(TypeRef.String),
                        0),
                    new Instruction(
                        OpCode.ArrayNew,
                        TypeRefInfo.GetScalarCode(TypeRef.Type),
                        0),
                    new Instruction(OpCode.ReturnVoid))
            });

        ModuleValidator.Validate(valid);

        var invalidElement = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(
                        OpCode.ArrayNew,
                        TypeRefInfo.GetScalarCode(TypeRef.Void),
                        0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidElement));

        var invalidRepeat = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayRepeat, 18),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidRepeat));

        var invalidFixedElement = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(
                        OpCode.ArrayNewFixed,
                        TypeRefInfo.GetScalarCode(TypeRef.Void),
                        0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidFixedElement));

        var invalidFixedRepeat = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayRepeatFixed, 18, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidFixedRepeat));

        var negativeCount = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(
                        OpCode.ArrayNew,
                        TypeRefInfo.GetScalarCode(TypeRef.I32),
                        -1),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(negativeCount));
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsFunctionTypes()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32, TypeRef.I32 },
            TypeRef.I32);
        var use = new FunctionInfo(
            "use",
            TypeRef.Void,
            new[] { functionType },
            new[] { "callback" },
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { new Instruction(OpCode.ReturnVoid) });
        var module = new BytecodeModule(
            50,
            0,
            new[] { Value.FromType(functionType) },
            new[] { new GlobalInfo("callback", functionType) },
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid)),
                use
            });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal(
            functionType,
            loaded.Constants[0].AsType());
        Assert.Equal(
            functionType,
            loaded.Globals[0].Type);
        Assert.Equal(
            functionType,
            loaded.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            "fn(i32, i32) -> i32",
            TypeRefInfo.ToKeyword(
                loaded.Functions[1].ParameterTypes[0]));
    }

    [Fact]
    public void BytecodeSerializer_RoundTripsFunctionTypeArrays()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32 },
            TypeRef.I32);
        TypeRef dynamicArray =
            TypeRef.DynamicArrayOf(functionType);
        TypeRef fixedArray =
            TypeRef.FixedArrayOf(functionType, 2);
        var use = new FunctionInfo(
            "use",
            TypeRef.Void,
            new[] { dynamicArray },
            new[] { "operations" },
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[]
            {
                new Instruction(OpCode.ArrayNewTyped, 0, 0),
                new Instruction(OpCode.ReturnVoid)
            });
        var make = new FunctionInfo(
            "make",
            dynamicArray,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[]
            {
                new Instruction(OpCode.ArrayNewFixedTyped, 0, 0),
                new Instruction(OpCode.Return)
            });
        var module = new BytecodeModule(
            50,
            0,
            new[] { Value.FromType(functionType) },
            new[]
            {
                new GlobalInfo("operations", dynamicArray),
                new GlobalInfo("fixedOperations", fixedArray)
            },
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid)),
                use,
                make
            });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);

        AssertModulesEqual(module, loaded);
        Assert.Equal(bytes, BytecodeSerializer.Serialize(loaded));
        Assert.Equal(
            dynamicArray,
            loaded.Globals[0].Type);
        Assert.Equal(
            fixedArray,
            loaded.Globals[1].Type);
        Assert.Equal(
            dynamicArray,
            loaded.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            "(fn(i32) -> i32)[]",
            TypeRefInfo.ToKeyword(loaded.Globals[0].Type));
        Assert.Equal(
            "[(fn(i32) -> i32); 2]",
            TypeRefInfo.ToKeyword(loaded.Globals[1].Type));
    }

    [Fact]
    public void ModuleValidator_ValidatesFunctionReferenceOperands()
    {
        var valid = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.FunctionRef, 0),
                    new Instruction(
                        OpCode.BuiltinRef,
                        (int)BuiltinId.PrintI32),
                    new Instruction(OpCode.CallIndirect, 0),
                    new Instruction(OpCode.MakeClosure, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        ModuleValidator.Validate(valid);

        var invalidFunction = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.FunctionRef, 1),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidFunction));

        var invalidBuiltin = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.BuiltinRef, 999),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidBuiltin));

        var negativeArgumentCount = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.CallIndirect, -1),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(negativeArgumentCount));

        var invalidClosure = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.MakeClosure, 1),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidClosure));

        var invalidOuterDepth = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.LoadOuter, 0, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidOuterDepth));
    }

    [Fact]
    public void ModuleValidator_ValidatesTypedArrayCreationOperands()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32 },
            TypeRef.I32);
        var valid = new BytecodeModule(
            50,
            0,
            new[] { Value.FromType(functionType) },
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayNewTyped, 0, 0),
                    new Instruction(OpCode.ArrayRepeatTyped, 0),
                    new Instruction(OpCode.ArrayNewFixedTyped, 0, 2),
                    new Instruction(OpCode.ArrayRepeatFixedTyped, 0, 2),
                    new Instruction(OpCode.ReturnVoid))
            });

        ModuleValidator.Validate(valid);

        var notTypeConstant = new BytecodeModule(
            50,
            0,
            new[] { Value.FromInt(1) },
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayNewTyped, 0, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(notTypeConstant));

        var arrayElementType = new BytecodeModule(
            50,
            0,
            new[]
            {
                Value.FromType(TypeRef.DynamicArrayOf(TypeRef.I32))
            },
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayNewTyped, 0, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(arrayElementType));

        var invalidConstantIndex = new BytecodeModule(
            50,
            0,
            new[] { Value.FromType(functionType) },
            Array.Empty<GlobalInfo>(),
            new[]
            {
                Entry(
                    new Instruction(OpCode.ArrayNewTyped, 1, 0),
                    new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(invalidConstantIndex));
    }

    [Fact]
    public void ModuleValidator_RejectsGenericTypeParametersInModuleTypes()
    {
        TypeRef typeParameter = TypeRef.TypeParameterOf("T");
        var module = new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            new[]
            {
                new GlobalInfo("value", typeParameter)
            },
            new[]
            {
                Entry(new Instruction(OpCode.ReturnVoid))
            });

        Assert.Throws<BytecodeValidationException>(
            () => ModuleValidator.Validate(module));
    }

    private static FunctionInfo Entry(params Instruction[] instructions)
    {
        return new FunctionInfo(
            "$script",
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            instructions);
    }

    private static BytecodeModule CreateModule(FunctionInfo[] functions)
    {
        return new BytecodeModule(
            50,
            0,
            Array.Empty<Value>(),
            Array.Empty<GlobalInfo>(),
            functions);
    }

    private static BytecodeModule CreateSampleModule()
    {
        var constants = new List<Value>
        {
            Value.FromInt(42),
            Value.FromInt(
                BigInteger.Parse("-123456789012345678901234567890")),
            Value.FromReal(BigReal.Parse("2.5", Context)),
            Value.FromReal(BigReal.Zero),
            Value.FromReal(BigReal.NaN),
            Value.FromReal(BigReal.PositiveInfinity),
            Value.FromReal(BigReal.NegativeInfinity),
            Value.FromReal(BigReal.Parse("1e-3", Context)),
            Value.FromBool(true),
            Value.FromBool(false),
            Value.FromString("你好, MiniLang"),
            Value.FromString(string.Empty)
        };

        var globals = new List<GlobalInfo>
        {
            new("g", TypeRef.Int),
            new("r", TypeRef.Real)
        };

        var script = new FunctionInfo(
            "$script",
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[]
            {
                new Instruction(OpCode.Push, 0),
                new Instruction(
                    OpCode.CallBuiltin,
                    (int)BuiltinId.PrintInt,
                    1),
                new Instruction(OpCode.ReturnVoid)
            });

        var add = new FunctionInfo(
            "add",
            TypeRef.Int,
            new[] { TypeRef.Int, TypeRef.Int },
            new[] { "a", "b" },
            new[] { TypeRef.Int },
            new[] { "sum" },
            new[]
            {
                new Instruction(OpCode.LoadLocal, 0),
                new Instruction(OpCode.LoadLocal, 1),
                new Instruction(OpCode.Add),
                new Instruction(OpCode.StoreLocal, 2),
                new Instruction(OpCode.LoadLocal, 2),
                new Instruction(OpCode.Return)
            });

        var debug = new DebugInfo(
            new[] { "sample.ml", "lib.ml" },
            new IReadOnlyList<DebugSpan>[]
            {
                new[]
                {
                    new DebugSpan(0, 0, 1, 1, 0),
                    new DebugSpan(1, 0, 2, 5, 10),
                    new DebugSpan(2, 0, 3, 1, 20)
                },
                new[]
                {
                    new DebugSpan(0, 1, 10, 1, 100),
                    new DebugSpan(5, 1, 10, 20, 140)
                }
            });

        return new BytecodeModule(
            RealContext.DefaultPrecision,
            0,
            constants,
            globals,
            new[] { script, add },
            debug);
    }

    private static void AssertModulesEqual(
        BytecodeModule expected,
        BytecodeModule actual)
    {
        Assert.Equal(expected.Precision, actual.Precision);
        Assert.Equal(expected.EntryFunctionId, actual.EntryFunctionId);
        Assert.Equal(
            expected.Constants.ToArray(),
            actual.Constants.ToArray());
        Assert.Equal(
            expected.Globals.ToArray(),
            actual.Globals.ToArray());
        Assert.Equal(expected.Functions.Count, actual.Functions.Count);

        for (int index = 0; index < expected.Functions.Count; index++)
        {
            FunctionInfo expectedFunction = expected.Functions[index];
            FunctionInfo actualFunction = actual.Functions[index];

            Assert.Equal(expectedFunction.Name, actualFunction.Name);
            Assert.Equal(expectedFunction.ReturnType, actualFunction.ReturnType);
            Assert.Equal(
                expectedFunction.ParameterTypes.ToArray(),
                actualFunction.ParameterTypes.ToArray());
            Assert.Equal(
                expectedFunction.ParameterNames.ToArray(),
                actualFunction.ParameterNames.ToArray());
            Assert.Equal(
                expectedFunction.LocalTypes.ToArray(),
                actualFunction.LocalTypes.ToArray());
            Assert.Equal(
                expectedFunction.LocalNames.ToArray(),
                actualFunction.LocalNames.ToArray());
            Assert.Equal(
                expectedFunction.Instructions.ToArray(),
                actualFunction.Instructions.ToArray());
        }

        if (expected.DebugInfo is null)
        {
            Assert.Null(actual.DebugInfo);
            return;
        }

        Assert.NotNull(actual.DebugInfo);
        Assert.Equal(
            expected.DebugInfo.Files.ToArray(),
            actual.DebugInfo!.Files.ToArray());
        Assert.Equal(
            expected.DebugInfo.FunctionSpans.Count,
            actual.DebugInfo.FunctionSpans.Count);

        for (int index = 0;
             index < expected.DebugInfo.FunctionSpans.Count;
             index++)
        {
            Assert.Equal(
                expected.DebugInfo.FunctionSpans[index].ToArray(),
                actual.DebugInfo.FunctionSpans[index].ToArray());
        }
    }
}
