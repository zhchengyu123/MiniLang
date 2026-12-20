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
        Assert.False(TypeRefInfo.IsValueType(TypeRef.Void));
        Assert.True(TypeRefInfo.IsValid(TypeRef.Void));

        Assert.Equal("int", TypeRefInfo.ToKeyword(TypeRef.Int));
        Assert.Equal("real", TypeRefInfo.ToKeyword(TypeRef.Real));
        Assert.Equal("bool", TypeRefInfo.ToKeyword(TypeRef.Bool));
        Assert.Equal("string", TypeRefInfo.ToKeyword(TypeRef.String));
        Assert.Equal("void", TypeRefInfo.ToKeyword(TypeRef.Void));

        Assert.True(TypeRefInfo.TryParseKeyword("real", out TypeRef real));
        Assert.Equal(TypeRef.Real, real);
        Assert.False(TypeRefInfo.TryParseKeyword("Real", out _));
        Assert.False(TypeRefInfo.TryParseKeyword("nope", out _));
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
    public void BuiltinCatalog_ContainsStableIdsAndSymbols()
    {
        Assert.Equal(14, BuiltinCatalog.All.Count);
        Assert.Equal(14, BuiltinCatalog.All.Select(item => item.Id).Distinct().Count());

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
            "to_string_bool"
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

        Assert.Equal(4, BuiltinCatalog.FindOverloads("print").Count);
        Assert.Equal(3, BuiltinCatalog.FindOverloads("toString").Count);
        Assert.Empty(BuiltinCatalog.FindOverloads("notBuiltin"));
        Assert.False(BuiltinCatalog.TryGetById((BuiltinId)999, out _));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BuiltinCatalog.GetById((BuiltinId)999));
    }

    [Fact]
    public void OpCodeInfo_MapsMnemonicsAndOperandCounts()
    {
        Assert.Equal(29, OpCodeInfo.All.Count);
        Assert.Equal((byte)0x00, (byte)OpCode.Push);
        Assert.Equal((byte)0x0E, (byte)OpCode.Pow);
        Assert.Equal((byte)0x16, (byte)OpCode.IntToReal);
        Assert.Equal((byte)0x19, (byte)OpCode.Call);
        Assert.Equal((byte)0x1A, (byte)OpCode.CallBuiltin);
        Assert.Equal((byte)0x1C, (byte)OpCode.ReturnVoid);

        Assert.Equal(1, OpCodeInfo.OperandCount(OpCode.Push));
        Assert.Equal(0, OpCodeInfo.OperandCount(OpCode.Add));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.Call));
        Assert.Equal(2, OpCodeInfo.OperandCount(OpCode.CallBuiltin));
        Assert.Equal("i2r", OpCodeInfo.GetMnemonic(OpCode.IntToReal));
        Assert.Equal("call_builtin", OpCodeInfo.GetMnemonic(OpCode.CallBuiltin));

        Assert.True(OpCodeInfo.TryParseMnemonic("jump_if_false", out OpCode jump));
        Assert.Equal(OpCode.JumpIfFalse, jump);
        Assert.False(OpCodeInfo.TryParseMnemonic("PUSH", out _));
        Assert.False(OpCodeInfo.TryParseMnemonic("unknown", out _));
        Assert.True(OpCodeInfo.IsDefined(OpCode.Return));
        Assert.False(OpCodeInfo.IsDefined((OpCode)0xFF));
    }

    [Fact]
    public void SourceLocation_FormatsFileLineColumn()
    {
        var location = new SourceLocation("sample.ml", 3, 7, 20);
        Assert.Equal("sample.ml:3:7", location.ToString());
        Assert.Equal("3:7", new SourceLocation("", 3, 7, 0).ToString());
    }
}
