using System.Numerics;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;
using Xunit;

namespace MiniLang.Tests;

public sealed class CompilerTests
{
    private static BytecodeModule Compile(
        string source,
        bool includeDebugInfo = false,
        int precision = 50)
    {
        return MiniLangCompiler.Compile(
            source,
            new CompileOptions
            {
                FilePath = "test.ml",
                IncludeDebugInfo = includeDebugInfo,
                Precision = precision
            });
    }

    private static CompileException CompileError(string source)
    {
        return Assert.Throws<CompileException>(() => Compile(source));
    }

    private static FunctionInfo GetFunction(
        BytecodeModule module,
        string name)
    {
        return module.Functions.Single(
            function => function.Name == name);
    }

    private static void AssertInstructions(
        FunctionInfo function,
        params Instruction[] expected)
    {
        Assert.Equal(expected, function.Instructions.ToArray());
    }

    [Fact]
    public void Compile_EmptySource_ProducesVoidEntry()
    {
        BytecodeModule module = Compile(string.Empty);

        Assert.Equal(0, module.EntryFunctionId);
        Assert.Single(module.Functions);

        FunctionInfo entry = module.Functions[0];
        Assert.Equal("$script", entry.Name);
        Assert.Equal(TypeRef.Void, entry.ReturnType);
        Assert.Empty(entry.ParameterTypes);
        Assert.Empty(entry.ParameterNames);
        Assert.Empty(entry.LocalTypes);
        Assert.Empty(entry.LocalNames);
        AssertInstructions(
            entry,
            new Instruction(OpCode.ReturnVoid));

        Assert.Empty(module.Constants);
        Assert.Empty(module.Globals);
        Assert.Null(module.DebugInfo);
    }

    [Fact]
    public void Compile_EmptyStatementsAndBlocks_GenerateNoCode()
    {
        BytecodeModule module = Compile("; {}");

        AssertInstructions(
            module.Functions[0],
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_GlobalInitializationAndPrint_GeneratesExpectedEntry()
    {
        const string source = """
            var x = 40 + 2;
            print(x);
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(
            new[] { Value.FromInt(40), Value.FromInt(2) },
            module.Constants.ToArray());
        Assert.Equal(
            new[] { new GlobalInfo("x", TypeRef.Int) },
            module.Globals.ToArray());
        AssertInstructions(
            entry,
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.Add),
            new Instruction(OpCode.InitGlobal, 0),
            new Instruction(OpCode.LoadGlobal, 0),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_LocalShadowing_GeneratesUniqueSlotNames()
    {
        const string source = """
            fn f() -> int {
                var x = 1;
                {
                    var x = x + 1;
                    return x;
                }
            }
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo function = GetFunction(module, "f");

        Assert.Equal(
            new[] { "x", "x$1" },
            function.LocalNames.ToArray());
        Assert.Equal(
            new[] { TypeRef.Int, TypeRef.Int },
            function.LocalTypes.ToArray());
        AssertInstructions(
            function,
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.StoreLocal, 0),
            new Instruction(OpCode.LoadLocal, 0),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Add),
            new Instruction(OpCode.StoreLocal, 1),
            new Instruction(OpCode.LoadLocal, 1),
            new Instruction(OpCode.Return),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.Return));
    }

    [Fact]
    public void Compile_TopLevelBlockLocal_ShadowsGlobalWithoutBecomingGlobal()
    {
        const string source = """
            var x = 1;
            {
                var x = 2;
                print(x);
            }
            print(x);
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(
            new[] { new GlobalInfo("x", TypeRef.Int) },
            module.Globals.ToArray());
        Assert.Equal(new[] { "x" }, entry.LocalNames.ToArray());
        Assert.Equal(new[] { TypeRef.Int }, entry.LocalTypes.ToArray());
        AssertInstructions(
            entry,
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.InitGlobal, 0),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.StoreLocal, 0),
            new Instruction(OpCode.LoadLocal, 0),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            new Instruction(OpCode.LoadGlobal, 0),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_ExplicitFunctionForwardCallAndRecursion()
    {
        const string source = """
            fn main() -> int {
                return fact(5);
            }
            fn fact(n: int) -> int {
                if (n <= 1) {
                    return 1;
                }
                return n * fact(n - 1);
            }
            print(main());
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];
        FunctionInfo main = GetFunction(module, "main");
        FunctionInfo fact = GetFunction(module, "fact");

        Assert.Equal(
            new[] { "$script", "main", "fact" },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(new[] { "n" }, fact.ParameterNames.ToArray());
        Assert.Equal(new[] { TypeRef.Int }, fact.ParameterTypes.ToArray());
        Assert.Contains(new Instruction(OpCode.Call, 2, 1), main.Instructions);
        Assert.Contains(new Instruction(OpCode.Call, 2, 1), fact.Instructions);
        Assert.Contains(new Instruction(OpCode.Call, 1, 0), entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            entry.Instructions);
    }

    [Fact]
    public void Compile_InfersMixedNumericReturnType()
    {
        const string source = """
            fn f(c: bool) {
                if (c) {
                    return 1;
                } else {
                    return 2.5;
                }
            }
            print(f(true));
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];
        FunctionInfo function = GetFunction(module, "f");

        Assert.Equal(TypeRef.Real, function.ReturnType);
        Assert.True(function.Instructions.Any(
            instruction => instruction.Code == OpCode.IntToReal));
        Assert.Contains(new Instruction(OpCode.Call, 1, 1), entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintReal,
                1),
            entry.Instructions);
    }

    [Fact]
    public void Compile_VoidFunctionsAllowReturnAndNaturalEnd()
    {
        const string source = """
            fn f() {
                return;
            }
            fn g() -> void {
                return;
            }
            fn h() {
            }
            f();
            g();
            h();
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(TypeRef.Void, GetFunction(module, "f").ReturnType);
        Assert.Equal(TypeRef.Void, GetFunction(module, "g").ReturnType);
        Assert.Equal(TypeRef.Void, GetFunction(module, "h").ReturnType);
        AssertInstructions(
            entry,
            new Instruction(OpCode.Call, 1, 0),
            new Instruction(OpCode.Call, 2, 0),
            new Instruction(OpCode.Call, 3, 0),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_FunctionArgumentAndReturnConversions()
    {
        const string source = """
            fn f(x: real) -> real {
                return x;
            }
            print(f(1));
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        AssertInstructions(
            entry,
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.IntToReal),
            new Instruction(OpCode.Call, 1, 1),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintReal,
                1),
            new Instruction(OpCode.ReturnVoid));
        Assert.Equal(
            TypeRef.Real,
            GetFunction(module, "f").ReturnType);
    }

    [Fact]
    public void Compile_PowerPrecedenceAndAssociativity()
    {
        const string source = """
            var x = -2 ** 2;
            var y = 2 ** 3 ** 2;
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            new[] { Value.FromInt(2), Value.FromInt(3) },
            module.Constants.ToArray());
        AssertInstructions(
            module.Functions[0],
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Pow),
            new Instruction(OpCode.Neg),
            new Instruction(OpCode.InitGlobal, 0),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Pow),
            new Instruction(OpCode.Pow),
            new Instruction(OpCode.InitGlobal, 1),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_BuiltinOverloadsAndImplicitConversion()
    {
        const string source = """
            var a = sqrt(1);
            var b = abs(-1);
            var c = abs(-1.0);
            var d = toString(1 == 1);
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            new[] { TypeRef.Real, TypeRef.Int, TypeRef.Real, TypeRef.String },
            module.Globals.Select(global => global.Type).ToArray());
        Assert.Equal(
            new[]
            {
                Value.FromInt(1),
                Value.FromReal(BigReal.Parse("1.0", RealContext.Default))
            },
            module.Constants.ToArray());
        AssertInstructions(
            module.Functions[0],
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.IntToReal),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.SqrtReal,
                1),
            new Instruction(OpCode.InitGlobal, 0),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Neg),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.AbsInt,
                1),
            new Instruction(OpCode.InitGlobal, 1),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.Neg),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.AbsReal,
                1),
            new Instruction(OpCode.InitGlobal, 2),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Eq),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.ToStringBool,
                1),
            new Instruction(OpCode.InitGlobal, 3),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_PrintOverloads()
    {
        const string source = """
            print(1);
            print(1.0);
            print(true);
            print("x");
            """;

        BytecodeModule module = Compile(source);
        AssertInstructions(
            module.Functions[0],
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.CallBuiltin, 0, 1),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.CallBuiltin, 1, 1),
            new Instruction(OpCode.Push, 2),
            new Instruction(OpCode.CallBuiltin, 2, 1),
            new Instruction(OpCode.Push, 3),
            new Instruction(OpCode.CallBuiltin, 3, 1),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_ForLoop_DeclaresScopedLocalAndContinue()
    {
        const string source = """
            var sum = 0;
            for (var i = 0; i < 5; i = i + 1) {
                if (i == 2) {
                    continue;
                }
                sum = sum + i;
            }
            print(sum);
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(
            new[] { new GlobalInfo("sum", TypeRef.Int) },
            module.Globals.ToArray());
        Assert.Equal(new[] { "i" }, entry.LocalNames.ToArray());
        Assert.Equal(new[] { TypeRef.Int }, entry.LocalTypes.ToArray());
        Assert.Contains(new Instruction(OpCode.StoreLocal, 0), entry.Instructions);
        Assert.Contains(new Instruction(OpCode.LoadLocal, 0), entry.Instructions);
        Assert.Contains(new Instruction(OpCode.StoreGlobal, 0), entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            entry.Instructions);
    }

    [Fact]
    public void Compile_ForInitVariableIsScopedToLoop()
    {
        const string source = """
            for (var i = 0; i < 1; i = i + 1) {
            }
            print(i);
            """;

        CompileException error = CompileError(source);
        Assert.Contains("i", error.ErrorMessage);

        BytecodeModule infiniteLoop = Compile("for (;;) { break; }");
        Assert.Empty(infiniteLoop.Globals);
        Assert.Empty(infiniteLoop.Functions[0].LocalNames);
    }

    [Fact]
    public void Compile_ParameterCanBeReassigned()
    {
        const string source = """
            fn f(x: int) -> int {
                x = x + 1;
                return x;
            }
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo function = GetFunction(module, "f");

        Assert.Contains(new Instruction(OpCode.StoreLocal, 0), function.Instructions);
        Assert.Contains(new Instruction(OpCode.LoadLocal, 0), function.Instructions);
        Assert.Contains(new Instruction(OpCode.Add), function.Instructions);
    }

    [Fact]
    public void Compile_BooleanOperatorsParenthesesAndShortCircuit()
    {
        const string source = """
            var a = (1 + 2) * 3;
            var b = !(true && false) || true;
            var c = 1 < 2.0;
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(
            new[] { TypeRef.Int, TypeRef.Bool, TypeRef.Bool },
            module.Globals.Select(global => global.Type).ToArray());
        Assert.True(entry.Instructions.Any(
            instruction => instruction.Code == OpCode.JumpIfFalse));
        Assert.True(entry.Instructions.Any(
            instruction => instruction.Code == OpCode.Jump));
        Assert.Contains(new Instruction(OpCode.Not), entry.Instructions);
        Assert.Contains(new Instruction(OpCode.Lt), entry.Instructions);
    }

    [Fact]
    public void Compile_NestedBlockShadowsParameter()
    {
        const string source = """
            fn f(x: int) -> int {
                {
                    var x = 2;
                    return x;
                }
            }
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo function = GetFunction(module, "f");

        Assert.Equal(new[] { "x" }, function.ParameterNames.ToArray());
        Assert.Equal(new[] { "x$1" }, function.LocalNames.ToArray());
    }

    [Fact]
    public void Compile_AdditionalBuiltinsAndScientificRealLiteral()
    {
        const string source = """
            var a = floor(1.5);
            var b = ceil(1.2);
            var c = toInt(2.9);
            var d = toReal(3);
            var e = 1e3;
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];

        Assert.Equal(
            new[]
            {
                TypeRef.Real,
                TypeRef.Real,
                TypeRef.Int,
                TypeRef.Real,
                TypeRef.Real
            },
            module.Globals.Select(global => global.Type).ToArray());
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.FloorReal,
                1),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.CeilReal,
                1),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.ToIntReal,
                1),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.ToRealInt,
                1),
            entry.Instructions);
        Assert.Equal(
            "1000.0",
            module.Constants.Last().AsReal().ToString());
    }

    [Fact]
    public void Compile_InfersStringReturnTypeAndUsesStringFallback()
    {
        const string source = """
            fn f() {
                return "x";
            }
            var y = f();
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo function = GetFunction(module, "f");

        Assert.Equal(TypeRef.String, function.ReturnType);
        Assert.Equal(TypeRef.String, module.Globals.Single().Type);
        Assert.Equal(
            new[] { Value.FromString("x"), Value.FromString("") },
            module.Constants.ToArray());
    }

    [Fact]
    public void Compile_RejectsVariableUseOutsideScope()
    {
        Assert.Throws<CompileException>(() => Compile("""
            fn f() -> int {
                print(x);
                var x = 1;
                return x;
            }
            """));

        Assert.Throws<CompileException>(() => Compile("""
            fn f() -> int {
                {
                    var x = 1;
                }
                return x;
            }
            """));

        Assert.Throws<CompileException>(
            () => Compile("var x = x;"));
    }

    [Fact]
    public void Compile_DebugInfo_IsConsistentWithFunctionsAndInstructions()
    {
        const string source = """
            fn f() -> int {
                return 1;
            }
            print(f());
            """;

        BytecodeModule module = Compile(source, includeDebugInfo: true);

        Assert.NotNull(module.DebugInfo);
        Assert.Equal(
            new[] { "test.ml" },
            module.DebugInfo!.Files.ToArray());
        Assert.Equal(
            module.Functions.Count,
            module.DebugInfo.FunctionSpans.Count);

        for (int functionIndex = 0;
             functionIndex < module.Functions.Count;
             functionIndex++)
        {
            FunctionInfo function = module.Functions[functionIndex];
            IReadOnlyList<DebugSpan> spans =
                module.DebugInfo.FunctionSpans[functionIndex];

            Assert.Equal(function.Instructions.Count, spans.Count);

            for (int spanIndex = 0; spanIndex < spans.Count; spanIndex++)
            {
                DebugSpan span = spans[spanIndex];
                Assert.Equal(spanIndex, span.InstructionIndex);
                Assert.Equal(0, span.FileId);
                Assert.True(span.Line >= 1);
                Assert.True(span.Column >= 1);
                Assert.True(span.Offset >= 0);
            }
        }
    }

    [Fact]
    public void Compile_PrecisionAndBigInteger()
    {
        BytecodeModule rounded = Compile(
            "var x = 1.2345;",
            precision: 3);
        Assert.Equal(3, rounded.Precision);
        Assert.Equal(
            "1.23",
            rounded.Constants.Single().AsReal().ToString());

        BytecodeModule exact = Compile("var x = 1.2345;");
        Assert.Equal(
            "1.2345",
            exact.Constants.Single().AsReal().ToString());

        const string bigIntegerSource =
            "var x = 123456789012345678901234567890;";
        BytecodeModule bigInteger = Compile(bigIntegerSource);
        Assert.Equal(
            BigInteger.Parse("123456789012345678901234567890"),
            bigInteger.Constants.Single().AsInt());

        CompileException tooLarge = CompileError(
            "var x = 1e999999999999999999999999999999;");
        Assert.Contains("超出", tooLarge.ErrorMessage);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => MiniLangCompiler.Compile(
                string.Empty,
                new CompileOptions { Precision = 0 }));
    }

    [Fact]
    public void Compile_HandlesBomCommentsAndStringEscapes()
    {
        string source =
            "\uFEFF// 行注释\r\n" +
            "/* 块\n注释 */\r\n" +
            "var 变量 = 1; // 尾部\r\n" +
            "print(变量);\r\n";

        BytecodeModule module = Compile(source);
        Assert.Equal("变量", module.Globals.Single().Name);
        Assert.Equal(TypeRef.Int, module.Globals.Single().Type);

        string stringSource = "print(\"A\\n\\u4F60\");";
        BytecodeModule stringModule = Compile(stringSource);

        Assert.Equal(
            "A\n你",
            stringModule.Constants.Single().AsString());
        AssertInstructions(
            stringModule.Functions[0],
            new Instruction(OpCode.Push, 0),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintString,
                1),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_ValueExpressionStatementsDiscardValues()
    {
        BytecodeModule module = Compile("1 + 2;");

        AssertInstructions(
            module.Functions[0],
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Push, 1),
            new Instruction(OpCode.Add),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.ReturnVoid));
    }

    [Fact]
    public void Compile_RejectsMalformedPrograms()
    {
        string[] invalidSources =
        [
            "var x = 1",
            "var x = @;",
            "var x = \"abc;",
            "var x = \"\\q\";",
            "var x = 1; /*",
            "if (true) var x = 1;",
            "fn outer() { fn inner() {} }",
            "var x;",
            "return;",
            "break;",
            "continue;",
            "else ;",
            "var x: void = 1;",
            "1 = 2;",
            "print(1)"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }

        CompileException controlFlow =
            Assert.Throws<CompileException>(
                () => Compile("if (true) var x = 1;"));
        Assert.Contains("控制流", controlFlow.ErrorMessage);

        CompileException topLevelReturn =
            Assert.Throws<CompileException>(
                () => Compile("return;"));
        Assert.Contains("顶层", topLevelReturn.ErrorMessage);
    }

    [Fact]
    public void Compile_EnforcesReservedAndUniqueNames()
    {
        string[] invalidSources =
        [
            "var print = 1;",
            "fn toString() -> int { return 1; }",
            "fn f(print: int) -> int { return 1; }",
            "fn f() -> int { var print = 1; return print; }",
            "fn f() -> int { return 1; }\nfn f() -> int { return 2; }",
            "var x = 1;\nvar x = 2;",
            "fn f(a: int, a: int) -> int { return 1; }",
            "fn f(x: int) -> int { var x = 1; return x; }",
            "fn f() -> int { var x = 1; var x = 2; return x; }"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }
    }

    [Fact]
    public void Compile_FunctionAndVariableNamespacesAreIndependent()
    {
        const string source = """
            var f = 1;
            fn f() -> int {
                return 2;
            }
            var y = f();
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            new[] { "f", "y" },
            module.Globals.Select(global => global.Name).ToArray());
        Assert.Equal(
            new[] { "$script", "f" },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Contains(
            new Instruction(OpCode.Call, 1, 0),
            module.Functions[0].Instructions);
    }

    [Fact]
    public void Compile_ReturnRulesAndPathAnalysis()
    {
        string[] validSources =
        [
            "fn f() -> int { while (true) { } return 1; }",
            "fn f() { return; }",
            "fn f(c: bool) { if (c) { return; } }",
            "fn f() -> real { return 1; }"
        ];

        foreach (string source in validSources)
        {
            Compile(source);
        }

        string[] invalidSources =
        [
            "fn f() -> int { }",
            "fn f() -> int { if (true) { return 1; } }",
            "fn f() { if (true) { return 1; } }",
            "fn f() -> int { while (true) { return 1; } }",
            "fn f() -> void { return 1; }",
            "fn f() -> int { return; }",
            "fn f(c: bool) { if (c) { return; } else { return 1; } }",
            "fn f() { return true; return \"x\"; }"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }
    }

    [Fact]
    public void Compile_GlobalVisibilityAndInitializationOrder()
    {
        const string validForwardSource = """
            var x = make();
            fn make() -> int {
                return 1;
            }
            """;

        BytecodeModule forward = Compile(validForwardSource);
        Assert.Equal("x", forward.Globals.Single().Name);
        Assert.Contains(
            new Instruction(OpCode.Call, 1, 0),
            forward.Functions[0].Instructions);

        const string validFunctionVisibilitySource = """
            var g = 1;
            fn f() -> int {
                return g;
            }
            """;
        BytecodeModule functionVisibility =
            Compile(validFunctionVisibilitySource);
        Assert.Contains(
            new Instruction(OpCode.LoadGlobal, 0),
            GetFunction(functionVisibility, "f").Instructions);

        const string validOrderSource = """
            var a = 1;
            var b = a + 1;
            """;
        BytecodeModule ordered = Compile(validOrderSource);
        Assert.Equal(
            new[] { "a", "b" },
            ordered.Globals.Select(global => global.Name).ToArray());
        Assert.Contains(
            new Instruction(OpCode.InitGlobal, 0),
            ordered.Functions[0].Instructions);
        Assert.Contains(
            new Instruction(OpCode.InitGlobal, 1),
            ordered.Functions[0].Instructions);
        Assert.Contains(
            new Instruction(OpCode.LoadGlobal, 0),
            ordered.Functions[0].Instructions);

        string[] invalidSources =
        [
            "fn f() -> int { return g; }\nvar g = 1;",
            "var a = b;\nvar b = 1;",
            "var a = make();\nfn make() { return 1; }"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }
    }

    [Fact]
    public void Compile_RecursionRulesForInferredFunctions()
    {
        CompileException forwardInferred = Assert.Throws<CompileException>(
            () => Compile("""
                fn main() -> int {
                    return helper();
                }
                fn helper() {
                    return 1;
                }
                """));
        Assert.Contains("省略了返回类型", forwardInferred.ErrorMessage);

        CompileException inferredCycle = Assert.Throws<CompileException>(
            () => Compile("""
                fn b() {
                    return a();
                }
                fn a() -> int {
                    return b();
                }
                """));
        Assert.Contains("递归", inferredCycle.ErrorMessage);

        Compile("""
            fn a() -> int {
                return b();
            }
            fn b() -> int {
                return a();
            }
            """);

        Assert.Throws<CompileException>(
            () => Compile("fn f() { return f(); }"));
    }

    [Fact]
    public void Compile_RejectsTypeAndConversionErrors()
    {
        string[] invalidSources =
        [
            "var x: int = 1.0;",
            "var x = 1;\nx = 1.5;",
            "var x = 1 % 2.0;",
            "var x = 2.0 ** 3.0;",
            "var x = true + false;",
            "var x = 1 == true;",
            "var x = \"a\" < \"b\";",
            "if (1) { }",
            "var x = print(1);",
            "var x = 1 < 2;\nvar y = x + 1;"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }

        BytecodeModule valid = Compile("""
            var a: real = 1;
            var b = 1 + 2.0;
            var c = 2 ** 3;
            var d = 2.0 ** 3;
            var e = true == false;
            var f = "a" == "b";
            var g = 1 == 2.0;
            var h = 5 % 2;
            """);

        Assert.Equal(
            new[]
            {
                TypeRef.Real,
                TypeRef.Real,
                TypeRef.Int,
                TypeRef.Real,
                TypeRef.Bool,
                TypeRef.Bool,
                TypeRef.Bool,
                TypeRef.Int
            },
            valid.Globals.Select(global => global.Type).ToArray());
        Assert.True(valid.Functions[0].Instructions.Any(
            instruction => instruction.Code == OpCode.IntToReal));
    }

    [Fact]
    public void Compile_FixedWidthTypesAndLiterals()
    {
        const string source = """
            var a: i8 = -128i8;
            var b: u8 = 255u8;
            var c: i128 = 170141183460469231731687303715884105727i128;
            var d: u128 = 340282366920938463463374607431768211455u128;
            var e: f32 = 0.1f32;
            var f: f64 = 1.5f64;
            var g: char = '\u0041';
            var h: char = '😀';
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            new[]
            {
                TypeRef.I8,
                TypeRef.U8,
                TypeRef.I128,
                TypeRef.U128,
                TypeRef.F32,
                TypeRef.F64,
                TypeRef.Char,
                TypeRef.Char
            },
            module.Globals.Select(global => global.Type).ToArray());
        Assert.Equal(
            new BigInteger(-128),
            module.Constants.Single(
                value => value.Type == TypeRef.I8).AsInteger());
        Assert.Equal(
            new BigInteger(255),
            module.Constants.Single(
                value => value.Type == TypeRef.U8).AsInteger());
        Assert.Equal(
            (BigInteger.One << 127) - BigInteger.One,
            module.Constants.Single(
                value => value.Type == TypeRef.I128).AsInteger());
        Assert.Equal(
            (BigInteger.One << 128) - BigInteger.One,
            module.Constants.Single(
                value => value.Type == TypeRef.U128).AsInteger());
        Assert.Equal(
            (double)0.1f,
            module.Constants.Single(
                value => value.Type == TypeRef.F32).AsFloating());
        Assert.Equal(
            1.5,
            module.Constants.Single(
                value => value.Type == TypeRef.F64).AsFloating());
        Assert.Equal(
            new[] { 65, 0x1F600 },
            module.Constants
                .Where(value => value.Type == TypeRef.Char)
                .Select(value => value.AsChar())
                .ToArray());
    }

    [Fact]
    public void Compile_FixedWidthConversionsAndBuiltins()
    {
        const string source = """
            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }
            var value: i32 = add(40i32, 2i32);
            var wide: i64 = i64(value);
            var floating: f64 = f64(wide);
            var back: i32 = i32(floating);
            var letter: char = char(65);
            print(floating);
            print(toString(letter));
            """;

        BytecodeModule module = Compile(source);
        FunctionInfo entry = module.Functions[0];
        FunctionInfo add = GetFunction(module, "add");

        Assert.Equal(TypeRef.I32, add.ReturnType);
        Assert.Equal(
            new[] { TypeRef.I32, TypeRef.I32 },
            add.ParameterTypes.ToArray());
        Assert.Equal(
            new[]
            {
                TypeRef.I32,
                TypeRef.I64,
                TypeRef.F64,
                TypeRef.I32,
                TypeRef.Char
            },
            module.Globals.Select(global => global.Type).ToArray());
        Assert.Contains(
            new Instruction(
                OpCode.Convert,
                TypeRefInfo.GetScalarCode(TypeRef.I64)),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.Convert,
                TypeRefInfo.GetScalarCode(TypeRef.F64)),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.Convert,
                TypeRefInfo.GetScalarCode(TypeRef.I32)),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.Convert,
                TypeRefInfo.GetScalarCode(TypeRef.Char)),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintF64,
                1),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.ToStringChar,
                1),
            entry.Instructions);
        Assert.Contains(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintString,
                1),
            entry.Instructions);
    }

    [Fact]
    public void Compile_RejectsInvalidFixedWidthSources()
    {
        string[] invalidSources =
        [
            "var x: i8 = 128i8;",
            "var x: u8 = -1u8;",
            "var x: i8 = 1.5i8;",
            "var x = 1x8;",
            "var x: u8 = 1u8;\nvar y = -x;",
            "var x = 'A' + 'B';",
            "var x = 1i8 + 1i16;",
            "var x = 1i8 + 1;",
            "var x = 1.0f32 + 1.0f64;",
            "var x: bool = bool(1);",
            "var x = f64('A');",
            "var x: char = char(true);",
            "var x: char = 'ab';",
            "var x: f32 = 1e50f32;",
            "var x: f64 = 1e400f64;"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }
    }

    [Fact]
    public void Compile_ArraysUseStructuralTypesAndOpcodes()
    {
        const string source = """
            var a: i32[] = [1i32, 2i32];
            var b: i32[] = [];
            var c: i32[] = [5i32; 3];
            a[0] = 9i32;
            print(len(a));
            push(a, 3i32);
            a[1] = a[0] + 1i32;
            print(contains(a, 9i32));
            print(indexOf(a, 9i32));
            print(isEmpty(b));
            insert(a, 0, 7i32);
            print(remove(a, 0));
            print(pop(a));
            clear(a);
            """;

        BytecodeModule module = Compile(source);
        TypeRef arrayType =
            TypeRef.DynamicArrayOf(TypeRef.I32);

        Assert.Equal(
            new[] { arrayType, arrayType, arrayType },
            module.Globals.Select(global => global.Type).ToArray());

        FunctionInfo entry = module.Functions[0];
        int i32Code = TypeRefInfo.GetScalarCode(TypeRef.I32);

        Assert.Contains(
            new Instruction(OpCode.ArrayNew, i32Code, 2),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayNew, i32Code, 0),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayRepeat, i32Code),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayGet),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArraySet),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayLen),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayPush),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayPop),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayInsert),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayRemove),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayClear),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayIsEmpty),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayContains),
            entry.Instructions);
        Assert.Contains(
            new Instruction(OpCode.ArrayIndexOf),
            entry.Instructions);
    }

    [Fact]
    public void Compile_ArraysWorkInFunctionsAndInference()
    {
        const string source = """
            fn make() -> i32[] {
                return [1i32, 2i32];
            }
            fn empty() -> i32[] {
                return [];
            }
            fn inferred() {
                return [4i32];
            }
            fn change(values: i32[]) {
                values[0] = 10i32;
                push(values, 3i32);
            }
            var a: i32[] = make();
            var b: i32[] = empty();
            var c: i32[] = inferred();
            change(a);
            """;

        BytecodeModule module = Compile(source);
        TypeRef arrayType =
            TypeRef.DynamicArrayOf(TypeRef.I32);

        Assert.Equal(arrayType, GetFunction(module, "make").ReturnType);
        Assert.Equal(arrayType, GetFunction(module, "empty").ReturnType);
        Assert.Equal(arrayType, GetFunction(module, "inferred").ReturnType);
        Assert.Equal(
            new[] { arrayType },
            GetFunction(module, "change").ParameterTypes.ToArray());
        Assert.Contains(
            new Instruction(
                OpCode.ArrayNew,
                TypeRefInfo.GetScalarCode(TypeRef.I32),
                0),
            GetFunction(module, "empty").Instructions);
    }

    [Fact]
    public void Compile_RejectsInvalidArraySources()
    {
        string[] invalidSources =
        [
            "var a: i32[][] = [];",
            "var a: void[] = [];",
            "var a = [1i32, 2];",
            "var a = [];",
            "var x = 1; print(x[0]);",
            "var a = [1i32]; print(a[1.0]);",
            "var a: i32[] = [1i32]; push(a, 1);",
            "var a: i32[] = [1i32]; a[0] = 1;",
            "var a: i32[] = [1i32]; print(a);",
            "var a: i32[] = [1i32]; var b: i32[] = [1i32]; print(a == b);",
            "var a = [[1i32]];",
            "var a: int[] = [1]; var b: i32[] = a;",
            "var a: real[] = [1, 2.0];",
            "var a: i32[] = [1i32]; pop(a, 1);",
            "var a: i32[] = [1i32]; insert(a, 1.0, 1i32);",
            "var a: i32[] = [1i32]; remove(a);",
            "var len = 1;",
            "fn push() { }"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(() => Compile(source));
        }
    }
}
