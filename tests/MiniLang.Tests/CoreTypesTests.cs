using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;
using Xunit;

namespace MiniLang.Tests;

public sealed class CoreTypesTests
{
    [Fact]
    public void TypeRefInfo_MapsKeywordsAndValueTypes()
    {
        Assert.True(TypeRefInfo.IsValueType(TypeRef.Int));
        Assert.True(TypeRefInfo.IsValueType(TypeRef.String));
        Assert.True(TypeRefInfo.IsValueType(TypeRef.Type));
        Assert.False(TypeRefInfo.IsValueType(TypeRef.Void));
        Assert.True(TypeRefInfo.IsValid(TypeRef.Void));

        Assert.Equal("int", TypeRefInfo.ToKeyword(TypeRef.Int));
        Assert.Equal("real", TypeRefInfo.ToKeyword(TypeRef.Real));
        Assert.Equal("bool", TypeRefInfo.ToKeyword(TypeRef.Bool));
        Assert.Equal("string", TypeRefInfo.ToKeyword(TypeRef.String));
        Assert.Equal("type", TypeRefInfo.ToKeyword(TypeRef.Type));
        Assert.Equal("void", TypeRefInfo.ToKeyword(TypeRef.Void));

        Assert.True(TypeRefInfo.TryParseKeyword("real", out TypeRef real));
        Assert.Equal(TypeRef.Real, real);
        Assert.True(TypeRefInfo.TryParseKeyword("type", out TypeRef metaType));
        Assert.Equal(TypeRef.Type, metaType);
        Assert.False(TypeRefInfo.TryParseKeyword("Real", out _));
        Assert.False(TypeRefInfo.TryParseKeyword("nope", out _));
    }

    [Fact]
    public void TypeRefInfo_DescribesFixedWidthTypesAndConversions()
    {
        (string Keyword, TypeRef Type)[] types =
        [
            ("i8", TypeRef.I8),
            ("i16", TypeRef.I16),
            ("i32", TypeRef.I32),
            ("i64", TypeRef.I64),
            ("i128", TypeRef.I128),
            ("u8", TypeRef.U8),
            ("u16", TypeRef.U16),
            ("u32", TypeRef.U32),
            ("u64", TypeRef.U64),
            ("u128", TypeRef.U128),
            ("f32", TypeRef.F32),
            ("f64", TypeRef.F64),
            ("char", TypeRef.Char)
        ];

        Assert.Equal(TypeRefInfo.GetScalarCode(TypeRef.I8), 5);
        Assert.Equal(TypeRefInfo.GetScalarCode(TypeRef.Char), 17);

        foreach ((string keyword, TypeRef type) in types)
        {
            Assert.True(TypeRefInfo.IsValid(type));
            Assert.True(TypeRefInfo.IsValueType(type));
            Assert.Equal(keyword, TypeRefInfo.ToKeyword(type));
            Assert.True(TypeRefInfo.TryParseKeyword(keyword, out TypeRef parsed));
            Assert.Equal(type, parsed);
        }

        Assert.True(TypeRefInfo.IsFixedInteger(TypeRef.I64));
        Assert.True(TypeRefInfo.IsInteger(TypeRef.Int));
        Assert.True(TypeRefInfo.IsInteger(TypeRef.U128));
        Assert.False(TypeRefInfo.IsInteger(TypeRef.Char));
        Assert.True(TypeRefInfo.IsSignedInteger(TypeRef.I8));
        Assert.False(TypeRefInfo.IsSignedInteger(TypeRef.U8));
        Assert.True(TypeRefInfo.IsUnsignedInteger(TypeRef.U8));
        Assert.True(TypeRefInfo.IsFloat(TypeRef.F32));
        Assert.True(TypeRefInfo.IsFloat(TypeRef.F64));
        Assert.False(TypeRefInfo.IsFloat(TypeRef.Int));
        Assert.True(TypeRefInfo.IsNumeric(TypeRef.F64));
        Assert.False(TypeRefInfo.IsNumeric(TypeRef.Char));

        Assert.True(TypeRefInfo.TryGetFixedIntegerRange(
            TypeRef.I8,
            out BigInteger min,
            out BigInteger max));
        Assert.Equal(new BigInteger(-128), min);
        Assert.Equal(new BigInteger(127), max);

        Assert.True(TypeRefInfo.TryGetFixedIntegerRange(
            TypeRef.U128,
            out min,
            out max));
        Assert.Equal(BigInteger.Zero, min);
        Assert.Equal((BigInteger.One << 128) - BigInteger.One, max);
        Assert.False(TypeRefInfo.TryGetFixedIntegerRange(
            TypeRef.Int,
            out _,
            out _));

        Assert.True(TypeRefInfo.CanExplicitConvert(
            TypeRef.Int,
            TypeRef.I8));
        Assert.True(TypeRefInfo.CanExplicitConvert(
            TypeRef.F64,
            TypeRef.U128));
        Assert.True(TypeRefInfo.CanExplicitConvert(
            TypeRef.Char,
            TypeRef.I32));
        Assert.True(TypeRefInfo.CanExplicitConvert(
            TypeRef.U8,
            TypeRef.Char));
        Assert.False(TypeRefInfo.CanExplicitConvert(
            TypeRef.Char,
            TypeRef.F64));
        Assert.False(TypeRefInfo.CanExplicitConvert(
            TypeRef.Bool,
            TypeRef.Int));

        Assert.True(TypeRefInfo.IsValidUnicodeScalar('A'));
        Assert.True(TypeRefInfo.IsValidUnicodeScalar(0x10FFFF));
        Assert.False(TypeRefInfo.IsValidUnicodeScalar(0xD800));
        Assert.False(TypeRefInfo.IsValidUnicodeScalar(0x110000));
        Assert.False(TypeRefInfo.IsValidUnicodeScalar(-1));
    }

    [Fact]
    public void IdentifierRules_AcceptModuleAndAssemblyNames()
    {
        Assert.True(IdentifierRules.IsValidIdentifier("abc"));
        Assert.True(IdentifierRules.IsValidIdentifier("_x"));
        Assert.True(IdentifierRules.IsValidIdentifier("$script"));
        Assert.True(IdentifierRules.IsValidIdentifier("x$1"));
        Assert.True(IdentifierRules.IsValidIdentifier("变量"));
        Assert.True(IdentifierRules.IsValidIdentifier("a1_"));

        Assert.False(IdentifierRules.IsValidIdentifier(null));
        Assert.False(IdentifierRules.IsValidIdentifier(""));
        Assert.False(IdentifierRules.IsValidIdentifier("1abc"));
        Assert.False(IdentifierRules.IsValidIdentifier("a-b"));
        Assert.False(IdentifierRules.IsValidIdentifier("a b"));
        Assert.False(IdentifierRules.IsValidIdentifier("a.b"));
    }

    [Fact]
    public void Value_FactoriesAccessorsAndEquality()
    {
        Value intValue = Value.FromInt(new BigInteger(42));
        Value realValue = Value.FromReal(BigReal.Parse("2.5", RealContext.Default));
        Value boolValue = Value.FromBool(true);
        Value stringValue = Value.FromString("MiniLang");

        Assert.Equal(TypeRef.Int, intValue.Type);
        Assert.True(intValue.IsInt);
        Assert.Equal(new BigInteger(42), intValue.AsInt());
        Assert.Equal("42", intValue.ToString());

        Assert.Equal(TypeRef.Real, realValue.Type);
        Assert.True(realValue.IsReal);
        Assert.Equal("2.5", realValue.AsReal().ToString());
        Assert.Equal("2.5", realValue.ToString());

        Assert.Equal(TypeRef.Bool, boolValue.Type);
        Assert.True(boolValue.IsBool);
        Assert.True(boolValue.AsBool());
        Assert.Equal("true", boolValue.ToString());
        Assert.Equal("false", Value.FromBool(false).ToString());

        Assert.Equal(TypeRef.String, stringValue.Type);
        Assert.True(stringValue.IsString);
        Assert.Equal("MiniLang", stringValue.AsString());
        Assert.Equal("MiniLang", stringValue.ToString());

        Assert.Throws<InvalidOperationException>(() => intValue.AsString());
        Assert.Throws<InvalidOperationException>(() => realValue.AsInt());
        Assert.Throws<InvalidOperationException>(() => boolValue.AsReal());

        Assert.Equal(Value.FromInt(7), Value.FromInt(7));
        Assert.NotEqual(Value.FromInt(7), Value.FromInt(8));
        Assert.Equal(Value.FromString("x"), Value.FromString("x"));
        Assert.NotEqual(Value.FromString("x"), Value.FromString("X"));
        Assert.Equal(
            Value.FromReal(BigReal.NaN).GetHashCode(),
            Value.FromReal(BigReal.NaN).GetHashCode());
        Assert.True(Value.FromReal(BigReal.NaN).Equals(Value.FromReal(BigReal.NaN)));
    }

    [Fact]
    public void Value_SupportsFixedWidthTypesAndChar()
    {
        Value i8 = Value.FromFixedInteger(TypeRef.I8, -128);
        Value u8 = Value.FromFixedInteger(TypeRef.U8, 255);
        Value f32 = Value.FromF32(0.1f);
        Value f64 = Value.FromF64(1.0);
        Value ch = Value.FromChar(65);

        Assert.Equal(TypeRef.I8, i8.Type);
        Assert.Equal(new BigInteger(-128), i8.AsInteger());
        Assert.Equal("-128", i8.ToString());
        Assert.Equal("255", u8.ToString());
        Assert.Equal((double)0.1f, f32.AsFloating());
        Assert.Equal("0.1", f32.ToString());
        Assert.Equal("1.0", f64.ToString());
        Assert.Equal("A", ch.ToString());
        Assert.Equal(65, ch.AsChar());

        Assert.Equal("NaN", Value.FromF32(float.NaN).ToString());
        Assert.Equal("Infinity", Value.FromF64(double.PositiveInfinity).ToString());
        Assert.Equal("-Infinity", Value.FromF64(double.NegativeInfinity).ToString());
        Assert.NotEqual(Value.FromF64(0.0), Value.FromF64(-0.0));
        Assert.Equal(Value.FromF64(-0.0), Value.FromF64(-0.0));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => Value.FromFixedInteger(TypeRef.I8, 128));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Value.FromFixedInteger(TypeRef.U8, -1));
        Assert.Throws<ArgumentException>(
            () => Value.FromFixedInteger(TypeRef.Int, 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Value.FromChar(0xD800));
        Assert.Throws<InvalidOperationException>(() => i8.AsFloating());
        Assert.Throws<InvalidOperationException>(() => f32.AsInteger());
    }

    [Fact]
    public void Value_SupportsFirstClassTypeValues()
    {
        TypeRef represented =
            TypeRef.FixedArrayOf(TypeRef.I32, 2);
        Value value = Value.FromType(represented);
        Value same = Value.FromType(
            TypeRef.FixedArrayOf(TypeRef.I32, 2));
        Value different = Value.FromType(
            TypeRef.FixedArrayOf(TypeRef.I32, 3));

        Assert.Equal(TypeRef.Type, value.Type);
        Assert.True(value.IsType);
        Assert.Equal(represented, value.AsType());
        Assert.Equal("[i32; 2]", value.ToString());
        Assert.Equal(value, same);
        Assert.NotEqual(value, different);
        Assert.Equal(value.GetHashCode(), same.GetHashCode());

        Value typeType = Value.FromType(TypeRef.Type);
        Value voidType = Value.FromType(TypeRef.Void);
        Assert.Equal("type", typeType.ToString());
        Assert.Equal("void", voidType.ToString());

        Assert.Throws<InvalidOperationException>(() => value.AsString());
        Assert.Throws<InvalidOperationException>(() => Value.FromInt(1).AsType());

        TypeRef typeArray = TypeRef.DynamicArrayOf(TypeRef.Type);
        Assert.Equal("type[]", TypeRefInfo.ToKeyword(typeArray));
        Assert.Equal(
            20,
            TypeRefInfo.GetScalarCode(TypeRef.Type));
        Assert.True(
            TypeRefInfo.TryGetScalarType(
                20,
                out TypeRef scalarType));
        Assert.Equal(TypeRef.Type, scalarType);
    }

    [Fact]
    public void Value_SupportsFirstClassFunctionValues()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32, TypeRef.I32 },
            TypeRef.I32);
        FunctionValue reference = FunctionValue.UserFunction(
            7,
            functionType);
        Value value = Value.FromFunction(reference);
        Value same = Value.FromFunction(FunctionValue.UserFunction(
            7,
            TypeRef.FunctionTypeOf(
                new[] { TypeRef.I32, TypeRef.I32 },
                TypeRef.I32)));
        Value different = Value.FromFunction(FunctionValue.UserFunction(
            8,
            functionType));

        Assert.Equal(functionType, value.Type);
        Assert.True(value.IsFunction);
        Assert.Same(reference, value.AsFunction());
        Assert.Equal(value, same);
        Assert.NotEqual(value, different);
        Assert.Equal(value.GetHashCode(), same.GetHashCode());
        Assert.Contains(
            "fn(i32, i32) -> i32",
            value.ToString());

        Value nullFunction = Value.FromFunction(
            FunctionValue.Null(functionType));
        Assert.True(nullFunction.IsFunction);
        Assert.True(nullFunction.AsFunction().IsNull);

        Assert.Throws<InvalidOperationException>(
            () => Value.FromInt(1).AsFunction());
        Assert.Throws<ArgumentException>(
            () => Value.FromFunction(
                FunctionValue.UserFunction(1, TypeRef.I32)));
        Assert.Throws<ArgumentException>(
            () => FunctionValue.Null(TypeRef.I32));
    }

    [Fact]
    public void FunctionEnvironment_SupportsSharedMutableSlotsAndParentChain()
    {
        var parent = new FunctionEnvironment(
            parent: null,
            new[] { TypeRef.I32 },
            new[] { "value" });
        var child = new FunctionEnvironment(
            parent,
            new[] { TypeRef.I32 },
            new[] { "count" });

        parent.SetValue(0, Value.FromInt(10));
        child.SetValue(0, Value.FromInt(20));

        Assert.Same(parent, child.Parent);
        Assert.Equal(1, parent.SlotCount);
        Assert.True(parent.IsInitialized(0));
        Assert.Equal(TypeRef.I32, parent.GetSlotType(0));
        Assert.Equal("value", parent.GetSlotName(0));
        Assert.Equal(
            new System.Numerics.BigInteger(10),
            parent.GetValue(0).AsInteger());
        Assert.Equal(
            new System.Numerics.BigInteger(20),
            child.GetValue(0).AsInteger());
        Assert.Throws<ArgumentOutOfRangeException>(
            () => child.GetValue(1));

        TypeRef functionType = TypeRef.FunctionTypeOf(
            Array.Empty<TypeRef>(),
            TypeRef.I32);
        FunctionValue first = FunctionValue.UserFunction(
            4,
            functionType,
            parent);
        FunctionValue sameEnvironment = FunctionValue.UserFunction(
            4,
            functionType,
            parent);
        FunctionValue otherEnvironment = FunctionValue.UserFunction(
            4,
            functionType,
            child);

        Assert.Equal(first, sameEnvironment);
        Assert.NotEqual(first, otherEnvironment);
        Assert.Same(parent, first.Environment);
    }

    [Fact]
    public void TypeRef_StructuralFunctionTypes()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32, TypeRef.F64 },
            TypeRef.Bool);
        TypeRef same = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32, TypeRef.F64 },
            TypeRef.Bool);
        TypeRef different = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32 },
            TypeRef.Bool);
        TypeRef returnsVoid = TypeRef.FunctionTypeOf(
            Array.Empty<TypeRef>(),
            TypeRef.Void);
        TypeRef nested = TypeRef.FunctionTypeOf(
            new[] { functionType },
            TypeRef.I32);

        Assert.Equal(TypeKind.Function, functionType.Kind);
        Assert.True(functionType.IsFunction);
        Assert.True(TypeRefInfo.IsFunction(functionType));
        Assert.True(TypeRefInfo.IsValueType(functionType));
        Assert.True(TypeRefInfo.IsValid(functionType));
        Assert.False(TypeRefInfo.IsNumeric(functionType));
        Assert.False(TypeRefInfo.IsCastTarget(functionType));
        Assert.False(
            TypeRefInfo.CanExplicitConvert(
                functionType,
                functionType));
        Assert.Equal(functionType, same);
        Assert.Equal(functionType.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(functionType, different);
        Assert.Equal(
            "fn(i32, f64) -> bool",
            TypeRefInfo.ToKeyword(functionType));
        Assert.Equal(
            "fn() -> void",
            TypeRefInfo.ToKeyword(returnsVoid));
        Assert.Equal(
            "fn(fn(i32, f64) -> bool) -> i32",
            TypeRefInfo.ToKeyword(nested));
        Assert.Throws<ArgumentException>(
            () => TypeRef.FunctionTypeOf(
                new[] { TypeRef.Void },
                TypeRef.I32));
        Assert.Throws<ArgumentException>(
            () => TypeRefInfo.GetScalarCode(functionType));
        Assert.False(TypeRefInfo.TryGetScalarType(21, out _));
    }

    [Fact]
    public void TypeRef_SupportsFunctionTypeArrays()
    {
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32 },
            TypeRef.I32);
        TypeRef dynamicArray =
            TypeRef.DynamicArrayOf(functionType);
        TypeRef fixedArray =
            TypeRef.FixedArrayOf(functionType, 2);
        TypeRef returnsArray = TypeRef.FunctionTypeOf(
            Array.Empty<TypeRef>(),
            TypeRef.DynamicArrayOf(TypeRef.I32));
        TypeRef acceptsArray = TypeRef.FunctionTypeOf(
            new[] { dynamicArray },
            TypeRef.I32);

        Assert.True(dynamicArray.IsArray);
        Assert.True(fixedArray.IsArray);
        Assert.Equal(functionType, dynamicArray.ElementType);
        Assert.Equal(functionType, fixedArray.ElementType);
        Assert.True(TypeRefInfo.IsValueType(dynamicArray));
        Assert.True(TypeRefInfo.IsValid(dynamicArray));
        Assert.Equal(
            "(fn(i32) -> i32)[]",
            TypeRefInfo.ToKeyword(dynamicArray));
        Assert.Equal(
            "[(fn(i32) -> i32); 2]",
            TypeRefInfo.ToKeyword(fixedArray));
        Assert.Equal(
            "fn() -> i32[]",
            TypeRefInfo.ToKeyword(returnsArray));
        Assert.Equal(
            "fn((fn(i32) -> i32)[]) -> i32",
            TypeRefInfo.ToKeyword(acceptsArray));
        Assert.Throws<ArgumentException>(
            () => TypeRefInfo.GetScalarCode(dynamicArray));

        var array = new ArrayValue(fixedArray);
        Assert.Equal(2, array.Count);
        Assert.True(array[0].IsFunction);
        Assert.True(array[0].AsFunction().IsNull);

        array.Set(
            0,
            Value.FromFunction(FunctionValue.UserFunction(
                3,
                functionType)));

        Assert.Equal(3, array[0].AsFunction().Id);
        Assert.True(array[1].AsFunction().IsNull);
    }

    [Fact]
    public void TypeRef_SupportsGenericTypeParameters()
    {
        TypeRef typeParameter = TypeRef.TypeParameterOf("T");
        TypeRef array = TypeRef.DynamicArrayOf(typeParameter);
        TypeRef function = TypeRef.FunctionTypeOf(
            new[] { typeParameter },
            typeParameter);

        Assert.True(typeParameter.IsTypeParameter);
        Assert.True(TypeRefInfo.IsTypeParameter(typeParameter));
        Assert.True(TypeRefInfo.IsValid(typeParameter));
        Assert.True(TypeRefInfo.IsValueType(typeParameter));
        Assert.Equal("T", TypeRefInfo.ToKeyword(typeParameter));
        Assert.Equal("T[]", TypeRefInfo.ToKeyword(array));
        Assert.Equal(
            "fn(T) -> T",
            TypeRefInfo.ToKeyword(function));
        Assert.True(TypeRefInfo.ContainsTypeParameter(array));
        Assert.True(TypeRefInfo.ContainsTypeParameter(function));
        Assert.False(TypeRefInfo.ContainsTypeParameter(TypeRef.I32));
        Assert.False(TypeRefInfo.IsNumeric(typeParameter));
        Assert.False(TypeRefInfo.IsCastTarget(typeParameter));
        Assert.False(
            TypeRefInfo.CanExplicitConvert(
                typeParameter,
                typeParameter));
        Assert.Throws<ArgumentException>(
            () => TypeRefInfo.GetScalarCode(typeParameter));
        Assert.Throws<ArgumentException>(
            () => TypeRef.TypeParameterOf("T$"));
    }

    [Fact]
    public void TypeRef_SupportsResultAndErrorTypes()
    {
        TypeRef result = TypeRef.ResultOf(TypeRef.I32);
        TypeRef typeParameter = TypeRef.TypeParameterOf("T");
        TypeRef genericResult = TypeRef.ResultOf(typeParameter);
        TypeRef nested = TypeRef.ResultOf(result);

        Assert.True(result.IsResult);
        Assert.True(TypeRefInfo.IsResult(result));
        Assert.True(TypeRefInfo.IsValid(result));
        Assert.True(TypeRefInfo.IsValueType(result));
        Assert.Equal("Result<i32>", TypeRefInfo.ToKeyword(result));
        Assert.Equal(
            "Result<Result<i32>>",
            TypeRefInfo.ToKeyword(nested));
        Assert.True(
            TypeRefInfo.ContainsTypeParameter(genericResult));
        Assert.Equal(
            "Result<T>",
            TypeRefInfo.ToKeyword(genericResult));
        Assert.True(TypeRef.Error.IsError);
        Assert.True(TypeRefInfo.IsValid(TypeRef.Error));
        Assert.True(TypeRefInfo.IsValueType(TypeRef.Error));
        Assert.Equal("error", TypeRefInfo.ToKeyword(TypeRef.Error));
        Assert.Equal(23, TypeRefInfo.GetScalarCode(TypeRef.Error));
        Assert.True(
            TypeRefInfo.TryGetScalarType(
                23,
                out TypeRef decodedError));
        Assert.Equal(TypeRef.Error, decodedError);
        Assert.True(
            TypeRefInfo.CanExplicitConvert(
                TypeRef.String,
                TypeRef.Error));
        Assert.Throws<ArgumentException>(
            () => TypeRef.ResultOf(TypeRef.Void));
    }

    [Fact]
    public void TypeRef_SupportsPanicValueAndNoPanicEquality()
    {
        TypeRef panicType = TypeRef.PanicValue;

        Assert.True(panicType.IsPanicValue);
        Assert.True(TypeRefInfo.IsPanicValue(panicType));
        Assert.True(TypeRefInfo.IsValid(panicType));
        Assert.True(TypeRefInfo.IsValueType(panicType));
        Assert.Equal("panicValue", TypeRefInfo.ToKeyword(panicType));
        Assert.Equal(25, TypeRefInfo.GetScalarCode(panicType));
        Assert.True(
            TypeRefInfo.TryGetScalarType(
                25,
                out TypeRef decoded));
        Assert.Equal(TypeRef.PanicValue, decoded);
        Assert.True(
            TypeRefInfo.TryParseKeyword(
                "panicValue",
                out TypeRef parsed));
        Assert.Equal(TypeRef.PanicValue, parsed);

        Value noPanic = Value.FromNoPanic();
        Value panicked = Value.FromPanic(
            PanicValue.FromMessage("boom"));
        Assert.True(noPanic.IsPanicValue);
        Assert.True(noPanic.Equals(Value.FromNoPanic()));
        Assert.True(panicked.Equals(Value.FromPanic(
            PanicValue.FromMessage("boom"))));
        Assert.False(noPanic.Equals(panicked));
        Assert.False(panicked.Equals(noPanic));
    }

    [Fact]
    public void BuiltinCatalog_ContainsStableIdsAndSymbols()
    {
        Assert.Equal(42, BuiltinCatalog.All.Count);
        Assert.Equal(42, BuiltinCatalog.All.Select(item => item.Id).Distinct().Count());

        string[] expectedSymbols =
        [
            "print_int",
            "print_real",
            "print_bool",
            "print_string",
            "abs_int",
            "abs_real",
            "sqrt_real",
            "floor_real",
            "ceil_real",
            "to_int_real",
            "to_real_int",
            "to_string_int",
            "to_string_real",
            "to_string_bool",
            "print_i8",
            "print_i16",
            "print_i32",
            "print_i64",
            "print_i128",
            "print_u8",
            "print_u16",
            "print_u32",
            "print_u64",
            "print_u128",
            "print_f32",
            "print_f64",
            "print_char",
            "to_string_i8",
            "to_string_i16",
            "to_string_i32",
            "to_string_i64",
            "to_string_i128",
            "to_string_u8",
            "to_string_u16",
            "to_string_u32",
            "to_string_u64",
            "to_string_u128",
            "to_string_f32",
            "to_string_f64",
            "to_string_char",
            "print_type",
            "to_string_type"
        ];

        Assert.Equal(
            expectedSymbols,
            BuiltinCatalog.All.Select(item => item.Symbol).ToArray());

        BuiltinDescriptor printInt = BuiltinCatalog.GetById(BuiltinId.PrintInt);
        Assert.Equal("print", printInt.SourceName);
        Assert.Equal("print_int", printInt.Symbol);
        Assert.Equal(TypeRef.Void, printInt.ReturnType);
        Assert.Equal(1, printInt.Arity);

        Assert.True(
            BuiltinCatalog.TryGetBySymbol("sqrt_real", out BuiltinDescriptor sqrt));
        Assert.Equal(BuiltinId.SqrtReal, sqrt.Id);
        Assert.Equal(TypeRef.Real, sqrt.ParameterTypes[0]);
        Assert.Equal(TypeRef.Real, sqrt.ReturnType);

        Assert.Equal(18, BuiltinCatalog.FindOverloads("print").Count);
        Assert.Equal(17, BuiltinCatalog.FindOverloads("toString").Count);
        Assert.Empty(BuiltinCatalog.FindOverloads("notBuiltin"));
        Assert.False(BuiltinCatalog.TryGetById((BuiltinId)999, out _));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BuiltinCatalog.GetById((BuiltinId)999));
    }

    [Fact]
    public void OpCodeInfo_MapsMnemonicsAndOperandCounts()
    {
        Assert.Equal(77, OpCodeInfo.All.Count);
        Assert.Equal((byte)0x00, (byte)OpCode.Push);
        Assert.Equal((byte)0x0E, (byte)OpCode.Pow);
        Assert.Equal((byte)0x16, (byte)OpCode.IntToReal);
        Assert.Equal((byte)0x19, (byte)OpCode.Call);
        Assert.Equal((byte)0x1A, (byte)OpCode.CallBuiltin);
        Assert.Equal((byte)0x1C, (byte)OpCode.ReturnVoid);
        Assert.Equal((byte)0x1D, (byte)OpCode.Convert);
        Assert.Equal((byte)0x1E, (byte)OpCode.ArrayNew);
        Assert.Equal((byte)0x2A, (byte)OpCode.ArrayIndexOf);
        Assert.Equal((byte)0x2B, (byte)OpCode.ArrayNewFixed);
        Assert.Equal((byte)0x2C, (byte)OpCode.ArrayRepeatFixed);
        Assert.Equal((byte)0x2D, (byte)OpCode.FunctionRef);
        Assert.Equal((byte)0x2E, (byte)OpCode.BuiltinRef);
        Assert.Equal((byte)0x2F, (byte)OpCode.CallIndirect);
        Assert.Equal((byte)0x30, (byte)OpCode.MakeClosure);
        Assert.Equal((byte)0x31, (byte)OpCode.LoadOuter);
        Assert.Equal((byte)0x32, (byte)OpCode.StoreOuter);
        Assert.Equal((byte)0x33, (byte)OpCode.ArrayNewTyped);
        Assert.Equal((byte)0x34, (byte)OpCode.ArrayRepeatTyped);
        Assert.Equal((byte)0x35, (byte)OpCode.ArrayNewFixedTyped);
        Assert.Equal((byte)0x36, (byte)OpCode.ArrayRepeatFixedTyped);
        Assert.Equal((byte)0x37, (byte)OpCode.ResultOk);
        Assert.Equal((byte)0x38, (byte)OpCode.ResultErr);
        Assert.Equal((byte)0x39, (byte)OpCode.ResultIsOk);
        Assert.Equal((byte)0x3A, (byte)OpCode.ResultIsErr);
        Assert.Equal((byte)0x3B, (byte)OpCode.ResultUnwrap);
        Assert.Equal((byte)0x3C, (byte)OpCode.ResultUnwrapError);
        Assert.Equal((byte)0x3D, (byte)OpCode.ErrorMessage);
        Assert.Equal((byte)0x3E, (byte)OpCode.Defer);
        Assert.Equal((byte)0x3F, (byte)OpCode.Panic);
        Assert.Equal((byte)0x40, (byte)OpCode.Recover);
        Assert.Equal((byte)0x41, (byte)OpCode.NoPanic);

        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.Push));
        Assert.Equal(0, OpCodeInfo.OperandCount(OpCode.Add));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.Call));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.CallBuiltin));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.Convert));
        Assert.Equal("i2r", OpCodeInfo.GetMnemonic(OpCode.IntToReal));
        Assert.Equal("call_builtin", OpCodeInfo.GetMnemonic(OpCode.CallBuiltin));
        Assert.Equal("convert", OpCodeInfo.GetMnemonic(OpCode.Convert));
        Assert.Equal("array_new", OpCodeInfo.GetMnemonic(OpCode.ArrayNew));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayNew));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.ArrayRepeat));
        Assert.Equal("array_new_fixed", OpCodeInfo.GetMnemonic(OpCode.ArrayNewFixed));
        Assert.Equal("array_repeat_fixed", OpCodeInfo.GetMnemonic(OpCode.ArrayRepeatFixed));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayNewFixed));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayRepeatFixed));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.FunctionRef));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.BuiltinRef));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.CallIndirect));
        Assert.Equal("function_ref", OpCodeInfo.GetMnemonic(OpCode.FunctionRef));
        Assert.Equal("builtin_ref", OpCodeInfo.GetMnemonic(OpCode.BuiltinRef));
        Assert.Equal("call_indirect", OpCodeInfo.GetMnemonic(OpCode.CallIndirect));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.MakeClosure));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.LoadOuter));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.StoreOuter));
        Assert.Equal("make_closure", OpCodeInfo.GetMnemonic(OpCode.MakeClosure));
        Assert.Equal("load_outer", OpCodeInfo.GetMnemonic(OpCode.LoadOuter));
        Assert.Equal("store_outer", OpCodeInfo.GetMnemonic(OpCode.StoreOuter));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayNewTyped));
        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.ArrayRepeatTyped));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayNewFixedTyped));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.ArrayRepeatFixedTyped));
        Assert.Equal("array_new_type", OpCodeInfo.GetMnemonic(OpCode.ArrayNewTyped));
        Assert.Equal("array_repeat_type", OpCodeInfo.GetMnemonic(OpCode.ArrayRepeatTyped));
        Assert.Equal("array_new_fixed_type", OpCodeInfo.GetMnemonic(OpCode.ArrayNewFixedTyped));
        Assert.Equal("array_repeat_fixed_type", OpCodeInfo.GetMnemonic(OpCode.ArrayRepeatFixedTyped));

        Assert.True(OpCodeInfo.TryParseMnemonic("jump_if_false", out OpCode jump));
        Assert.Equal(OpCode.JumpIfFalse, jump);
        Assert.False(OpCodeInfo.TryParseMnemonic("PUSH", out _));
        Assert.False(OpCodeInfo.TryParseMnemonic("unknown", out _));
        Assert.True(OpCodeInfo.IsDefined(OpCode.Return));
        Assert.False(OpCodeInfo.IsDefined((OpCode)0xFF));
        Assert.Equal(
            "array_new i32, 2",
            new Instruction(
                OpCode.ArrayNew,
                TypeRefInfo.GetScalarCode(TypeRef.I32),
                2).ToString());
        Assert.Equal(
            "array_repeat f64",
            new Instruction(
                OpCode.ArrayRepeat,
                TypeRefInfo.GetScalarCode(TypeRef.F64)).ToString());
        Assert.Equal(
            "array_new_fixed i32, 3",
            new Instruction(
                OpCode.ArrayNewFixed,
                TypeRefInfo.GetScalarCode(TypeRef.I32),
                3).ToString());
        Assert.Equal(
            "array_repeat_fixed f64, 2",
            new Instruction(
                OpCode.ArrayRepeatFixed,
                TypeRefInfo.GetScalarCode(TypeRef.F64),
                2).ToString());
        Assert.Equal(
            "function_ref 3",
            new Instruction(OpCode.FunctionRef, 3).ToString());
        Assert.Equal(
            "builtin_ref 16",
            new Instruction(OpCode.BuiltinRef, 16).ToString());
        Assert.Equal(
            "call_indirect 2",
            new Instruction(OpCode.CallIndirect, 2).ToString());
    }

    [Fact]
    public void TypeRef_StructuralArraysAndKeywordFormatting()
    {
        TypeRef dynamicArray =
            TypeRef.DynamicArrayOf(TypeRef.I32);

        Assert.Equal(TypeKind.Array, dynamicArray.Kind);
        Assert.True(dynamicArray.IsArray);
        Assert.True(dynamicArray.IsDynamicArray);
        Assert.False(dynamicArray.IsFixedArray);
        Assert.Equal(TypeRef.I32, dynamicArray.ElementType);
        Assert.Null(dynamicArray.FixedLength);
        Assert.True(TypeRefInfo.IsValid(dynamicArray));
        Assert.True(TypeRefInfo.IsValueType(dynamicArray));
        Assert.False(TypeRefInfo.IsNumeric(dynamicArray));
        Assert.False(TypeRefInfo.IsCastTarget(dynamicArray));
        Assert.False(
            TypeRefInfo.CanExplicitConvert(
                dynamicArray,
                dynamicArray));
        Assert.Equal("i32[]", TypeRefInfo.ToKeyword(dynamicArray));
        Assert.Equal(
            dynamicArray,
            TypeRef.DynamicArrayOf(TypeRef.I32));

        TypeRef fixedArray =
            TypeRef.FixedArrayOf(TypeRef.F64, 4);

        Assert.True(fixedArray.IsFixedArray);
        Assert.Equal(4, fixedArray.FixedLength);
        Assert.Equal("[f64; 4]", TypeRefInfo.ToKeyword(fixedArray));

        TypeRef nested =
            TypeRef.DynamicArrayOf(dynamicArray);

        Assert.Equal("i32[][]", TypeRefInfo.ToKeyword(nested));
        Assert.True(TypeRefInfo.IsValid(nested));

        Assert.Throws<ArgumentException>(
            () => TypeRef.DynamicArrayOf(TypeRef.Void));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TypeRef.FixedArrayOf(TypeRef.Int, -1));
        Assert.Throws<ArgumentException>(
            () => TypeRefInfo.GetScalarCode(dynamicArray));
        Assert.False(TypeRefInfo.TryGetScalarType(18, out _));
    }

    [Fact]
    public void Value_ArrayReferenceSemanticsAndTypeChecks()
    {
        TypeRef arrayType =
            TypeRef.DynamicArrayOf(TypeRef.I32);
        var array = new ArrayValue(arrayType);
        array.Add(Value.FromFixedInteger(TypeRef.I32, 1));

        Value first = Value.FromArray(array);
        Value sameReference = Value.FromArray(array);
        Value other = Value.FromArray(new ArrayValue(arrayType));

        Assert.Equal(arrayType, first.Type);
        Assert.True(first.IsArray);
        Assert.Same(array, first.AsArray());
        Assert.Equal(first, sameReference);
        Assert.NotEqual(first, other);
        Assert.Throws<InvalidOperationException>(
            () => array.Add(Value.FromInt(2)));
        Assert.Throws<InvalidOperationException>(
            () => first.AsInt());
        Assert.Throws<ArgumentException>(
            () => new ArrayValue(TypeRef.Int));

        array.Set(0, Value.FromFixedInteger(TypeRef.I32, 2));
        Assert.Equal(
            new BigInteger(2),
            array[0].AsInteger());

        TypeRef fixedType =
            TypeRef.FixedArrayOf(TypeRef.Bool, 2);
        var fixedArray = new ArrayValue(fixedType);

        Assert.Equal(2, fixedArray.Count);
        Assert.False(fixedArray[0].AsBool());
        Assert.Throws<InvalidOperationException>(
            () => fixedArray.Add(Value.FromBool(true)));
        Assert.Throws<InvalidOperationException>(
            () => fixedArray.Clear());

        fixedArray.Set(0, Value.FromBool(true));
        Assert.True(fixedArray[0].AsBool());

        var nested = new ArrayValue(
            TypeRef.DynamicArrayOf(arrayType));
        Assert.Equal(0, nested.Count);
    }

    [Fact]
    public void SourceLocation_FormatsFileLineColumn()
    {
        var location = new SourceLocation("sample.ml", 3, 7, 20);
        Assert.Equal("sample.ml:3:7", location.ToString());
        Assert.Equal("3:7", new SourceLocation("", 3, 7, 0).ToString());
    }
}
