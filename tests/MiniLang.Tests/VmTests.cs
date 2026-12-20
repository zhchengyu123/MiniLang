using System.IO;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class VmTests
{
    private const long DefaultMaxSteps = 200_000;

    [Fact]
    public void Vm_PrintsAllValueKinds()
    {
        const string source = """
            print(1);
            print(1.5);
            print(true);
            print("hello");
            print("");
            """;

        Assert.Equal(
            "1\n1.5\ntrue\nhello\n\n",
            Run(source));
    }

    [Fact]
    public void Vm_IntegerArithmeticAndPowers()
    {
        const string source = """
            print(7 + 3);
            print(7 - 3);
            print(7 * 3);
            print(7 / 2);
            print(-7 / 2);
            print(-7 % 2);
            print(7 % -2);
            print(2 ** 10);
            print(2.0 ** -3);
            """;

        Assert.Equal(
            "10\n4\n21\n3\n-3\n-1\n1\n1024\n0.125\n",
            Run(source));
    }

    [Fact]
    public void Vm_RealSpecialValuesPrecisionAndComparisons()
    {
        const string source = """
            var zero = 0.0real;
            var nan = zero / zero;
            print(nan);
            print(1.0real / zero);
            print(-1.0real / zero);
            print(nan == nan);
            print(nan != nan);
            print(nan < 1.0real);
            print(1.0real / 3.0real);
            """;

        Assert.Equal(
            "NaN\nInfinity\n-Infinity\nfalse\ntrue\nfalse\n0.3333333333\n",
            Run(source, precision: 10));
    }

    [Fact]
    public void Vm_FunctionsRecursionAndVoid()
    {
        const string source = """
            fn fact(n: i32) -> i32 {
                if (n <= 1) {
                    return 1;
                }
                return n * fact(n - 1);
            }
            fn greet() {
                print("hi");
            }
            print(fact(5));
            greet();
            """;

        Assert.Equal("120\nhi\n", Run(source));
    }

    [Fact]
    public void Vm_ControlFlowLoopsContinueAndBreak()
    {
        const string source = """
            var sum = 0;
            for (var i = 0; i < 10; i = i + 1) {
                if (i == 3) {
                    continue;
                }
                if (i == 7) {
                    break;
                }
                sum = sum + i;
            }
            print(sum);
            var count = 0;
            while (count < 3) {
                count = count + 1;
            }
            print(count);
            """;

        Assert.Equal("18\n3\n", Run(source));
    }

    [Fact]
    public void Vm_EqualityAndRelationalOperators()
    {
        const string source = """
            print("a" == "a");
            print("a" != "b");
            print("a" == "b");
            print(true == false);
            print(true != false);
            print(3 > 2);
            print(2 >= 2);
            print(3 < 2);
            print(2 <= 2);
            """;

        Assert.Equal(
            "true\ntrue\nfalse\nfalse\ntrue\ntrue\ntrue\nfalse\ntrue\n",
            Run(source));
    }

    [Fact]
    public void Vm_ShortCircuitEvaluation()
    {
        const string source = """
            fn no() -> bool {
                print("no");
                return false;
            }
            fn yes() -> bool {
                print("yes");
                return true;
            }
            print(no() && yes());
            print(yes() || no());
            print(!false);
            """;

        Assert.Equal(
            "no\nfalse\nyes\ntrue\ntrue\n",
            Run(source));
    }

    [Fact]
    public void Vm_EvaluationOrderIsLeftToRight()
    {
        const string source = """
            fn trace(value: i32) -> i32 {
                print(value);
                return value;
            }
            fn pair(a: i32, b: i32) -> i32 {
                return a * 10 + b;
            }
            print(pair(trace(1), trace(2)));
            print(trace(3) * trace(4));
            """;

        Assert.Equal(
            "1\n2\n12\n3\n4\n12\n",
            Run(source));
    }

    [Fact]
    public void Vm_BuiltinsAndConversions()
    {
        const string source = """
            print(toString(123));
            print(toString(2.5));
            print(toString(123int));
            print(toString(2.5real));
            print(toString(true));
            print(toInt(2.9real));
            print(toReal(3int));
            print(abs(-5int));
            print(abs(-2.5real));
            print(floor(-2.3real));
            print(ceil(-2.3real));
            print(sqrt(2.25real));
            print(sqrt(-1.0real));
            """;

        Assert.Equal(
            "123\n2.5\n123\n2.5\ntrue\n2\n3.0\n5\n2.5\n-3.0\n-2.0\n1.5\nNaN\n",
            Run(source));
    }

    [Fact]
    public void Vm_ImplicitConversionsAndMixedNumericOperators()
    {
        const string source = """
            print(1int + 2.0real);
            print(1.5real + 2.5real);
            print(1.5real - 0.5real);
            print(1.5real * 2.0real);
            var x: real = 3int;
            print(x);
            print(1int == 2.0real);
            fn f(v: real) -> real {
                return v;
            }
            print(f(4int));
            """;

        Assert.Equal(
            "3.0\n4.0\n1.0\n3.0\n3.0\nfalse\n4.0\n",
            Run(source));
    }

    [Fact]
    public void Vm_FixedWidthIntegersAndConversions()
    {
        const string source = """
            fn add32(a: i32, b: i32) -> i32 {
                return a + b;
            }
            fn choose(flag: bool) -> char {
                if (flag) {
                    return 'A';
                }
                return 'B';
            }
            var a: u8 = 200u8;
            print(a + 20u8);
            print(a - 50u8);
            print(7u8 * 9u8);
            print(a / 7u8);
            print(a % 7u8);
            print(-128i8);
            print(int(i8(-128)));
            print(u64(18446744073709551615u64));
            print(i128(170141183460469231731687303715884105727int));
            print(u128(340282366920938463463374607431768211455int));
            print(f64(42));
            print(i32(f64(3.9)));
            print(int(f64(-3.9)));
            print(int(char('A')));
            print(char(66));
            print(2i8 ** 6);
            print(2i32 ** 3i32);
            print(2.0f64 ** 3i32);
            print(8i8 / 3i8);
            print(-8i8 % 3i8);
            print(add32(40i32, 2i32));
            print(choose(true));
            print(i16(u8(200)));
            print(toString(1.5f32));
            """;

        Assert.Equal(
            "220\n150\n63\n28\n4\n-128\n-128\n" +
            "18446744073709551615\n" +
            "170141183460469231731687303715884105727\n" +
            "340282366920938463463374607431768211455\n" +
            "42.0\n3\n-3\n65\nB\n64\n8\n8.0\n2\n-2\n42\nA\n200\n1.5\n",
            Run(source));
    }

    [Fact]
    public void Vm_FixedFloatsAndChars()
    {
        const string source = """
            print(f32(1.0f32) / 3.0f32);
            print(f64(0.1f32));
            print(f64(1.0) / 3.0f64);
            print(f64(2.0) ** -1);
            print(f32(2.0f32) ** 10);
            print(0.0f64 / 0.0f64);
            print(1.0f64 / 0.0f64);
            var n: f64 = 0.0f64 / 0.0f64;
            print(n == n);
            print(n != n);
            print(n < 1.0f64);
            var z: f64 = -0.0f64;
            print(z);
            print(z == 0.0f64);
            print(1.0f64 / z);
            print(real(f32(0.1f32)));
            var a: char = 'A';
            var b: char = 'B';
            print(a);
            print(toString(a));
            print(a < b);
            print(int('😀'));
            print('😀');
            print(char(65));
            """;

        Assert.Equal(
            "0.33333334\n" +
            "0.10000000149011612\n" +
            "0.3333333333333333\n" +
            "0.5\n" +
            "1024.0\n" +
            "NaN\n" +
            "Infinity\n" +
            "false\n" +
            "true\n" +
            "false\n" +
            "-0.0\n" +
            "true\n" +
            "-Infinity\n" +
            "0.10000000149011612\n" +
            "A\n" +
            "A\n" +
            "true\n" +
            "128512\n" +
            "😀\n" +
            "A\n",
            Run(source));
    }

    [Fact]
    public void Vm_FixedWidthRuntimeErrors()
    {
        (string Source, string Message)[] cases =
        [
            ("print(127i8 + 1i8);", "超出 i8"),
            ("print(u8(0) - 1u8);", "超出 u8"),
            ("print(i8(-128) / -1i8);", "超出 i8"),
            ("print(2i8 ** 8);", "超出 i8"),
            ("print(i8(128));", "超出 i8"),
            ("print(u8(-1));", "超出 u8"),
            ("print(i8(128.0f64));", "超出 i8"),
            ("print(-(-128i8));", "超出 i8"),
            ("print(int(1.0f64 / 0.0f64));", "非有限"),
            ("print(char(55296));", "Unicode 标量"),
            ("print(u8(char(256)));", "超出 u8"),
            ("print(f64(10) ** 1000001);", "资源限制")
        ];

        foreach ((string source, string message) in cases)
        {
            VmRuntimeException error = RunError(source);
            Assert.Contains(message, error.ErrorMessage);
        }
    }

    [Fact]
    public void Vm_IfElseAndInferredReturnType()
    {
        const string source = """
            fn choose(flag: bool) -> i32 {
                if (flag) {
                    return 1;
                } else {
                    return 2;
                }
            }
            fn mixed(flag: bool) {
                if (flag) {
                    return 1int;
                } else {
                    return 2.5real;
                }
            }
            print(choose(true));
            print(choose(false));
            print(mixed(true));
            print(mixed(false));
            """;

        Assert.Equal("1\n2\n1.0\n2.5\n", Run(source));
    }

    [Fact]
    public void Vm_LocalScopesAndShadowing()
    {
        const string source = """
            var x = 1;
            {
                var x = 2;
                print(x);
            }
            print(x);
            fn f(x: i32) -> i32 {
                {
                    var x = x + 10;
                    return x;
                }
            }
            print(f(5));
            """;

        Assert.Equal("2\n1\n15\n", Run(source));
    }

    [Fact]
    public void Vm_LoopsWithContinueBreakAndReturn()
    {
        const string source = """
            var count = 0;
            for (;;) {
                count = count + 1;
                if (count == 3) {
                    break;
                }
            }
            print(count);
            var i = 0;
            var sum = 0;
            while (i < 5) {
                i = i + 1;
                if (i == 2) {
                    continue;
                }
                sum = sum + i;
            }
            print(sum);
            fn find() -> i32 {
                var n = 0;
                while (true) {
                    if (n == 4) {
                        return n;
                    }
                    n = n + 1;
                }
                return -1;
            }
            print(find());
            """;

        Assert.Equal("3\n13\n4\n", Run(source));
    }

    [Fact]
    public void Vm_GlobalInitializationAndStore()
    {
        const string source = """
            var g = 1;
            fn read() -> i32 {
                return g;
            }
            print(read());
            g = 2;
            print(read());
            """;

        Assert.Equal("1\n2\n", Run(source));
    }

    [Fact]
    public void Vm_UninitializedGlobalReadIsRuntimeError()
    {
        const string source = """
            var a = read();
            var b = 1;
            fn read() -> i32 {
                return b;
            }
            """;

        VmRuntimeException error = RunError(source);
        Assert.Contains("全局变量 'b' 尚未初始化", error.ErrorMessage);
    }

    [Fact]
    public void Vm_RuntimeErrorsForInvalidOperations()
    {
        VmRuntimeException division =
            RunError("print(1 / 0);");
        Assert.Contains("整数除法的除数为零", division.ErrorMessage);

        VmRuntimeException modulo =
            RunError("print(1 % 0);");
        Assert.Contains("整数取模的除数为零", modulo.ErrorMessage);

        VmRuntimeException negativePower =
            RunError("print(2 ** -1);");
        Assert.Contains("指数不能为负", negativePower.ErrorMessage);

        VmRuntimeException invalidToInt =
            RunError("print(toInt(1.0real / 0.0real));");
        Assert.Contains("非有限", invalidToInt.ErrorMessage);
    }

    [Fact]
    public void Vm_RuntimeErrorIncludesCallStack()
    {
        const string source = """
            fn inner(value: i32) -> i32 {
                return 10 / value;
            }
            fn outer(value: i32) -> i32 {
                return inner(value);
            }
            print(outer(0));
            """;

        BytecodeModule module = Compile(
            source,
            includeDebugInfo: true);
        var vm = new VirtualMachine(
            module,
            new VmOptions { Output = TextWriter.Null });
        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Equal("inner", error.FunctionName);
        Assert.Equal(3, error.CallStack.Count);
        Assert.Equal("inner", error.CallStack[0].FunctionName);
        Assert.Equal("outer", error.CallStack[1].FunctionName);
        Assert.Equal("$script", error.CallStack[2].FunctionName);
        Assert.All(
            error.CallStack,
            frame => Assert.NotNull(frame.Location));
        Assert.Equal(2, error.CallStack[0].Location!.Value.Line);
        Assert.Equal(5, error.CallStack[1].Location!.Value.Line);
        Assert.Equal(7, error.CallStack[2].Location!.Value.Line);
        Assert.Contains("调用栈", error.Message);
        Assert.Contains("at inner[", error.Message);
        Assert.Contains("at outer[", error.Message);
        Assert.Contains("at $script[", error.Message);
    }

    [Fact]
    public void Vm_RuntimeErrorTruncatesLongCallStack()
    {
        const string source = """
            fn recurse(n: i32) -> i32 {
                return recurse(n + 1);
            }
            print(recurse(0));
            """;
        BytecodeModule module = Compile(source);
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxCallDepth = 20
            });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Equal(20, error.CallStack.Count);
        Assert.Contains("调用栈", error.Message);
        Assert.Contains("省略 4 个调用帧", error.Message);
    }

    [Fact]
    public void Vm_MaxStepsStopsInfiniteLoop()
    {
        BytecodeModule module = Compile("while (true) { }");
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxSteps = 50
            });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Contains("最大执行步数", error.ErrorMessage);
        Assert.Equal("$script", error.FunctionName);
        Assert.NotNull(error.InstructionIndex);
    }

    [Fact]
    public void Vm_DefaultStepLimitStopsInfiniteLoop()
    {
        BytecodeModule module = Compile("while (true) { }");
        var vm = new VirtualMachine(
            module,
            new VmOptions { Output = TextWriter.Null });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Contains(
            "最大执行步数 " + VmOptions.DefaultMaxSteps,
            error.ErrorMessage);
    }

    [Fact]
    public void VmOptions_ProvideDefaultResourceLimits()
    {
        var options = new VmOptions();

        Assert.Equal(
            VmOptions.DefaultMaxCallDepth,
            options.MaxCallDepth);
        Assert.Equal(
            VmOptions.DefaultMaxOperandStack,
            options.MaxOperandStack);
        Assert.Equal(
            VmOptions.DefaultMaxSteps,
            options.MaxSteps);
        Assert.Equal(
            VmOptions.DefaultMaxArrayLength,
            options.MaxArrayLength);
    }

    [Fact]
    public void Vm_RejectsInvalidResourceLimits()
    {
        BytecodeModule module = Compile("var x = 1;");

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxCallDepth = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxCallDepth = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxOperandStack = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxOperandStack = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxSteps = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxArrayLength = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VirtualMachine(
                module,
                new VmOptions { MaxArrayLength = -1 }));
    }

    [Fact]
    public void Vm_MaxCallDepthStopsRunawayRecursion()
    {
        const string source = """
            fn recurse(n: i32) -> i32 {
                return recurse(n + 1);
            }
            print(recurse(0));
            """;
        BytecodeModule module = Compile(source);
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxCallDepth = 8
            });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Contains("最大调用深度", error.ErrorMessage);
        Assert.Equal("recurse", error.FunctionName);
    }

    [Fact]
    public void Vm_MaxOperandStackStopsRunawayStackUse()
    {
        BytecodeModule module = Compile("print(1 + 2);");
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxOperandStack = 1
            });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Contains("最大操作数栈", error.ErrorMessage);
    }

    [Fact]
    public void Vm_TraceIsSeparateAndCountsExecutedInstructions()
    {
        BytecodeModule module = Compile("print(1 + 2);");
        var output = new StringWriter { NewLine = "\n" };
        var trace = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                Trace = true,
                TraceWriter = trace,
                MaxSteps = DefaultMaxSteps
            });

        VmExecutionResult result = vm.Execute();
        string traceText = trace.ToString();
        string[] traceLines = traceText.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("3\n", output.ToString());
        Assert.NotEmpty(traceText);
        Assert.Contains("[step 1]", traceText);
        Assert.Contains("$script[", traceText);
        Assert.Contains(" | stack: [", traceText);
        Assert.Equal(result.StepCount, (long)traceLines.Length);
    }

    [Fact]
    public void Vm_RuntimeErrorIncludesDebugLocation()
    {
        const string source = """
            print(1);
            print(1 / 0);
            """;

        var output = new StringWriter { NewLine = "\n" };
        BytecodeModule module =
            Compile(source, includeDebugInfo: true);
        var vm = new VirtualMachine(
            module,
            new VmOptions { Output = output });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Equal("1\n", output.ToString());
        Assert.True(error.Location.HasValue);
        Assert.Equal("test.ml", error.Location.Value.FilePath);
        Assert.Equal(2, error.Location.Value.Line);
        Assert.Equal("$script", error.FunctionName);
        Assert.NotNull(error.InstructionIndex);
        Assert.Contains("runtime error", error.Message);
    }

    [Fact]
    public void Vm_RuntimeErrorWithoutDebugInfoUsesFunctionAndInstruction()
    {
        const string source = """
            print(1);
            print(1 / 0);
            """;

        BytecodeModule module =
            Compile(source, includeDebugInfo: false);
        var vm = new VirtualMachine(
            module,
            new VmOptions { Output = TextWriter.Null });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.Null(error.Location);
        Assert.Equal("$script", error.FunctionName);
        Assert.NotNull(error.InstructionIndex);
        Assert.Contains("$script[", error.Message);
    }

    [Fact]
    public void Vm_ExecutesDupAndPop()
    {
        FunctionInfo entry = VoidEntry(
            new Instruction(OpCode.Push, 0),
            new Instruction(OpCode.Dup),
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.ReturnVoid));

        BytecodeModule module = CreateModule(
            new[] { Value.FromInt(5) },
            new[] { entry });

        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = DefaultMaxSteps
            });

        VmExecutionResult result = vm.Execute();

        Assert.Equal("5\n", output.ToString());
        Assert.Equal(5, result.StepCount);
    }

    [Fact]
    public void Vm_RejectsInvalidStackOperationsAndReturnShape()
    {
        BytecodeModule arithmeticTypeMismatch = CreateModule(
            new[] { Value.FromInt(1), Value.FromBool(true) },
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.Push, 0),
                    new Instruction(OpCode.Push, 1),
                    new Instruction(OpCode.Add),
                    new Instruction(OpCode.Pop),
                    new Instruction(OpCode.ReturnVoid))
            });
        Assert.Contains(
            "算术运算",
            ExecuteHandcrafted(arithmeticTypeMismatch).ErrorMessage);

        BytecodeModule stackUnderflow = CreateModule(
            Array.Empty<Value>(),
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.Pop),
                    new Instruction(OpCode.ReturnVoid))
            });
        Assert.Contains(
            "操作数栈下溢",
            ExecuteHandcrafted(stackUnderflow).ErrorMessage);

        BytecodeModule returnStackImbalance = CreateModule(
            new[] { Value.FromInt(1) },
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.Push, 0),
                    new Instruction(OpCode.ReturnVoid))
            });
        Assert.Contains(
            "操作数栈不平衡",
            ExecuteHandcrafted(returnStackImbalance).ErrorMessage);

        BytecodeModule fallthrough = CreateModule(
            new[] { Value.FromInt(1) },
            new[]
            {
                VoidEntry(new Instruction(OpCode.Push, 0))
            });
        Assert.Contains(
            "执行到末尾",
            ExecuteHandcrafted(fallthrough).ErrorMessage);
    }

    [Fact]
    public void Vm_RejectsUninitializedSlotsAndInvalidCallArguments()
    {
        var localEntry = new FunctionInfo(
            "$script",
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[] { TypeRef.Int },
            new[] { "x" },
            new[]
            {
                new Instruction(OpCode.LoadLocal, 0),
                new Instruction(OpCode.Pop),
                new Instruction(OpCode.ReturnVoid)
            });
        BytecodeModule uninitializedLocal = CreateModule(
            Array.Empty<Value>(),
            new[] { localEntry });
        Assert.Contains(
            "局部变量 'x' 尚未初始化",
            ExecuteHandcrafted(uninitializedLocal).ErrorMessage);

        BytecodeModule uninitializedGlobal = CreateModule(
            Array.Empty<Value>(),
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.LoadGlobal, 0),
                    new Instruction(OpCode.Pop),
                    new Instruction(OpCode.ReturnVoid))
            },
            new[] { new GlobalInfo("g", TypeRef.Int) });
        Assert.Contains(
            "全局变量 'g' 尚未初始化",
            ExecuteHandcrafted(uninitializedGlobal).ErrorMessage);

        FunctionInfo callee = new(
            "f",
            TypeRef.Int,
            new[] { TypeRef.Int },
            new[] { "x" },
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            new[]
            {
                new Instruction(OpCode.LoadLocal, 0),
                new Instruction(OpCode.Return)
            });
        BytecodeModule invalidUserCall = CreateModule(
            new[] { Value.FromBool(true) },
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.Push, 0),
                    new Instruction(OpCode.Call, 1, 1),
                    new Instruction(OpCode.Pop),
                    new Instruction(OpCode.ReturnVoid)),
                callee
            });
        Assert.Contains(
            "实参类型",
            ExecuteHandcrafted(invalidUserCall).ErrorMessage);

        BytecodeModule invalidBuiltinCall = CreateModule(
            new[] { Value.FromBool(true) },
            new[]
            {
                VoidEntry(
                    new Instruction(OpCode.Push, 0),
                    new Instruction(
                        OpCode.CallBuiltin,
                        (int)BuiltinId.SqrtReal,
                        1),
                    new Instruction(OpCode.Pop),
                    new Instruction(OpCode.ReturnVoid))
            });
        Assert.Contains(
            "实参类型",
            ExecuteHandcrafted(invalidBuiltinCall).ErrorMessage);
    }

    [Fact]
    public void Vm_ArrayOperationsAndReferenceSemantics()
    {
        const string source = """
            var a: i32[] = [1i32, 2i32, 3i32];
            var alias: i32[] = a;
            alias[1] = 20i32;
            push(alias, 4i32);
            print(a[1]);
            print(len(a));
            print(a[3]);
            print(contains(a, 20i32));
            print(indexOf(a, 20i32));
            print(indexOf(a, 99i32));
            insert(a, 1, 7i32);
            print(a[1]);
            print(remove(a, 1));
            print(len(a));
            print(pop(a));
            clear(a);
            print(len(a));
            print(isEmpty(a));
            """;

        Assert.Equal(
            "20\n4\n4\ntrue\n1\n-1\n7\n7\n4\n4\n0\ntrue\n",
            Run(source));
    }

    [Fact]
    public void Vm_ArraysSupportAllScalarElementTypes()
    {
        const string source = """
            var a: int[] = [1int, 2int];
            var b: real[] = [1.5real, 2.5real];
            var c: bool[] = [true, false];
            var d: string[] = ["x", "y"];
            var e: i8[] = [-1i8];
            var f: i16[] = [2i16];
            var g: i32[] = [3i32];
            var h: i64[] = [4i64];
            var i: i128[] = [5i128];
            var j: u8[] = [6u8];
            var k: u16[] = [7u16];
            var l: u32[] = [8u32];
            var m: u64[] = [9u64];
            var n: u128[] = [10u128];
            var o: f32[] = [1.5f32];
            var p: f64[] = [2.5f64];
            var q: char[] = ['A'];
            print(len(a));
            print(b[1]);
            print(c[0]);
            print(d[1]);
            print(e[0]);
            print(f[0]);
            print(g[0]);
            print(h[0]);
            print(i[0]);
            print(j[0]);
            print(k[0]);
            print(l[0]);
            print(m[0]);
            print(n[0]);
            print(o[0]);
            print(p[0]);
            print(q[0]);
            print(contains(c, false));
            print(indexOf(d, "y"));
            print(contains(b, 2.5real));
            print(contains(q, 'A'));
            """;

        Assert.Equal(
            "2\n2.5\ntrue\ny\n-1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n" +
            "1.5\n2.5\nA\ntrue\n1\ntrue\ntrue\n",
            Run(source));
    }

    [Fact]
    public void Vm_ArrayFunctionsValuesAndAssignmentContexts()
    {
        const string source = """
            fn make() -> i32[] {
                return [1i32, 2i32];
            }
            fn empty() -> i32[] {
                return [];
            }
            fn inferred() {
                return [7i32];
            }
            fn sum(values: i32[]) -> i32 {
                var total: i32 = 0i32;
                for (var i: int = 0int; i < len(values); i = i + 1int) {
                    total = total + values[i];
                }
                return total;
            }
            fn fill(values: i32[]) {
                push(values, 3i32);
            }
            fn take(values: i32[]) {
                print(len(values));
            }
            var a: i32[] = make();
            fill(a);
            print(sum(a));
            var b: i32[] = empty();
            print(isEmpty(b));
            a = [];
            print(isEmpty(a));
            insert(a, 0, 5i32);
            print(a[0]);
            var c: i32[] = inferred();
            print(c[0]);
            take([]);
            """;

        Assert.Equal("6\ntrue\ntrue\n5\n7\n0\n", Run(source));
    }

    [Fact]
    public void Vm_ArrayIndexesAndRepeatLiterals()
    {
        const string source = """
            var a: i32[] = [10i32, 20i32, 30i32];
            var small: u8 = 1u8;
            var large: u128 = 2u128;
            print(a[small]);
            print(a[large]);
            print(a[1 + 1]);
            var repeated: i32[] = [5i32; 3];
            print(len(repeated));
            print(repeated[2]);
            var zero: i32[] = [0i32; 0];
            print(isEmpty(zero));
            insert(a, len(a), 40i32);
            print(a[3]);
            print(indexOf(a, 40i32));
            """;

        Assert.Equal("20\n30\n30\n3\n5\ntrue\n40\n3\n", Run(source));
    }

    [Fact]
    public void Vm_ArrayContainsUsesScalarEquality()
    {
        const string source = """
            var zero: f32 = 0.0f32;
            var nan: f32 = zero / zero;
            var values: f32[] = [nan, 1.0f32];
            print(contains(values, nan));
            print(indexOf(values, nan));
            var negZero: f32 = -0.0f32;
            var zeros: f32[] = [negZero];
            print(contains(zeros, 0.0f32));
            """;

        Assert.Equal("false\n-1\ntrue\n", Run(source));
    }

    [Fact]
    public void Vm_ReportsArrayRuntimeErrors()
    {
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: i32[] = [1i32]; print(a[1]);")
                .ErrorMessage);
        Assert.Contains(
            "不能为负数",
            RunError(
                "var a: i32[] = [1i32]; print(a[-1]);")
                .ErrorMessage);
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: i32[] = [1i32]; a[1] = 2i32;")
                .ErrorMessage);
        Assert.Contains(
            "空数组",
            RunError(
                "var a: i32[] = []; print(pop(a));")
                .ErrorMessage);
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: i32[] = []; print(remove(a, 0));")
                .ErrorMessage);
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: i32[] = [1i32]; insert(a, 2, 2i32);")
                .ErrorMessage);
        Assert.Contains(
            "不能为负数",
            RunError(
                "var a: i32[] = [1i32; -1];")
                .ErrorMessage);
        Assert.Contains(
            "最大数组长度",
            RunError(
                "var a: i32[] = [1i32; 1000001];")
                .ErrorMessage);
    }

    [Fact]
    public void Vm_FixedArrayOperationsAndReferenceSemantics()
    {
        const string source = """
            var a: [i32; 3] = [1, 2, 3];
            var alias: [i32; 3] = a;
            alias[1] = 20;
            print(len(a));
            print(a[1]);
            print(a[2]);
            a[0] = 10;
            print(a[0]);
            print(contains(a, 20));
            print(indexOf(a, 20));
            print(isEmpty(a));
            var b: [i32; 2] = [7; 2];
            print(len(b));
            print(b[1]);
            var c: [i32; 0] = [];
            print(len(c));
            print(isEmpty(c));
            var d: [i32; 2] = [1, 2];
            d = [3, 4];
            print(d[1]);
            """;

        Assert.Equal(
            "3\n20\n3\n10\ntrue\n1\nfalse\n2\n7\n0\ntrue\n4\n",
            Run(source));
    }

    [Fact]
    public void Vm_FixedArraysWorkInFunctionsAndWithScalarTypes()
    {
        const string source = """
            fn make() -> [i32; 2] {
                return [4, 5];
            }
            fn sum(values: [i32; 2]) -> i32 {
                return values[0] + values[1];
            }
            fn count(values: [i32; 2]) -> int {
                return len(values);
            }
            var a: [i32; 2] = make();
            var b: [i32; 2] = a;
            b[0] = 10;
            print(sum(a));
            print(count(a));
            print(count([1, 2]));
            var numbers: [f64; 2] = [1.5, 2.5];
            print(numbers[1]);
            var words: [string; 2] = ["a", "b"];
            print(words[1]);
            var letters: [char; 1] = ['Z'];
            print(letters[0]);
            var flags: [bool; 2] = [true, false];
            print(flags[1]);
            var ints: [int; 2] = [1int, 2int];
            print(ints[1]);
            var reals: [real; 2] = [1.5real, 2.5real];
            print(reals[1]);
            """;

        Assert.Equal(
            "15\n2\n2\n2.5\nb\nZ\nfalse\n2\n2.5\n",
            Run(source));
    }

    [Fact]
    public void Vm_DefaultNumericLiteralsUseI32AndF64()
    {
        Assert.Equal(
            "3\n2.5\n",
            Run("print(1 + 2); print(1.5 + 1.0);"));
        Assert.Equal(
            "2147483649\n",
            Run("print(2147483648int + 1int);"));
        Assert.Contains(
            "i32",
            RunError("print(2147483647 + 1);").ErrorMessage);
    }

    [Fact]
    public void Vm_ReportsFixedArrayRuntimeErrors()
    {
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: [i32; 2] = [1, 2]; print(a[2]);")
                .ErrorMessage);
        Assert.Contains(
            "不能为负数",
            RunError(
                "var a: [i32; 2] = [1, 2]; print(a[-1]);")
                .ErrorMessage);
        Assert.Contains(
            "超出范围",
            RunError(
                "var a: [i32; 2] = [1, 2]; a[2] = 3;")
                .ErrorMessage);
        Assert.Contains(
            "最大数组长度",
            RunError(
                "var a: [i32; 1000001] = [1; 1000001];")
                .ErrorMessage);
    }

    [Fact]
    public void Vm_TypeOfReportsStaticTypesWithoutEvaluation()
    {
        const string source = """
            fn sideEffect() -> i32 {
                print("called");
                return 1;
            }
            var dynamicValues: i32[] = [];
            var fixedValues: [i32; 2] = [1, 2];
            print(typeof(1));
            print(typeof(1.5));
            print(typeof(1int));
            print(typeof(1.5real));
            print(typeof('A'));
            print(typeof(true));
            print(typeof("x"));
            print(typeof(dynamicValues));
            print(typeof(fixedValues));
            print(typeof(1 / 0));
            print(typeof(sideEffect()));
            print(typeof(print(1)));
            var typeName = typeof(fixedValues);
            print(typeName);
            """;

        Assert.Equal(
            "i32\nf64\nint\nreal\nchar\nbool\nstring\n" +
            "i32[]\n[i32; 2]\ni32\ni32\nvoid\n[i32; 2]\n",
            Run(source));
    }

    [Fact]
    public void Vm_TypeValuesSupportVariablesArraysEqualityAndBuiltins()
    {
        const string source = """
            fn describe(value: type) -> string {
                return toString(value);
            }
            fn typeOfOne() -> type {
                return typeof(1);
            }
            var t: type = typeof(1);
            var types: type[] = [typeof(1), typeof(1.5)];
            var fixedTypes: [type; 2] = [typeof(1), typeof(1.5)];
            print(t == typeof(1));
            print(t != typeof(1int));
            print(types[0] == typeof(1));
            print(types[1]);
            print(fixedTypes[1]);
            print(describe(typeof(types)));
            print(typeOfOne() == typeof(1));
            """;

        Assert.Equal(
            "true\ntrue\ntrue\nf64\nf64\ntype[]\ntrue\n",
            Run(source));
    }

    [Fact]
    public void Vm_TypeExpressionsResolveWithoutEvaluatingOperands()
    {
        const string source = """
            fn sideEffect() -> i32 {
                print("called");
                return 1;
            }
            var sample = 1;
            var inferred: typeof(sample) = 2;
            var effect: typeof(sideEffect()) = 5;
            var fixedValues: [i32; 2] = [1, 2];
            var fixedCopy: typeof(fixedValues) = [3, 4];
            fn identity(value: typeof(sample)) -> typeof(sample) {
                var local: typeof(value) = value;
                return local;
            }
            fn show(value: typeof(sample)) {
                print(value);
            }
            fn fact(n: typeof(sample)) -> typeof(sample) {
                if (n <= 1) {
                    return 1;
                }
                return n * fact(n - 1);
            }
            print(inferred);
            print(effect);
            print(fixedCopy[1]);
            print(identity(6));
            var typeValue = typeof(1);
            var typeCopy: typeof(typeValue) = typeValue;
            print(typeCopy == typeValue);
            show(7);
            print(fact(5));
            """;

        Assert.Equal("2\n5\n4\n6\ntrue\n7\n120\n", Run(source));
    }

    [Fact]
    public void Vm_FirstClassFunctionsNamedAnonymousAndBuiltin()
    {
        const string source = """
            var globalValue = 10;
            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }
            fn apply(operation: fn(i32) -> i32, value: i32) -> i32 {
                return operation(value);
            }
            fn choose(flag: bool) -> fn(i32) -> i32 {
                if (flag) {
                    return fn (x: i32) -> i32 {
                        return x + globalValue;
                    };
                }
                return fn (x: i32) {
                    return x - 1;
                };
            }
            fn getOperation() -> fn(i32, i32) -> i32 {
                return add;
            }
            fn square(value: i32) {
                return value * value;
            }
            var named: fn(i32, i32) -> i32 = add;
            var alias: typeof(named) = named;
            var inferred = add;
            var anonymous = fn (a: i32, b: i32) -> i32 {
                return a * b;
            };
            var increments = choose(true);
            var decrements = choose(false);
            var returned = getOperation();
            var squared = square;
            var root = sqrt;
            var printer: fn(i32) -> void = print;
            print(named(2, 3));
            print(alias(3, 4));
            print(inferred(4, 5));
            print(anonymous(6, 7));
            print(apply(increments, 5));
            print(decrements(5));
            print(returned(6, 7));
            print(squared(5));
            print(root(4.0real));
            printer(9);
            print(named == add);
            print(typeof(named));
            """;

        Assert.Equal(
            "5\n7\n9\n42\n15\n4\n13\n25\n2.0\n9\ntrue\n" +
            "fn(i32, i32) -> i32\n",
            Run(source));
    }

    [Fact]
    public void Vm_BuiltinFunctionValuesDisambiguateByFunctionType()
    {
        const string source = """
            var absInt: fn(int) -> int = abs;
            var absReal: fn(real) -> real = abs;
            var toText: fn(f64) -> string = toString;
            var p: fn(i32) -> void = print;
            fn apply(operation: fn(i32) -> void, value: i32) {
                operation(value);
            }
            print(absInt(-5int));
            print(absReal(-2.5real));
            print(toText(1.5));
            p(7);
            apply(print, 8);
            """;

        Assert.Equal("5\n2.5\n1.5\n7\n8\n", Run(source));
    }

    [Fact]
    public void Vm_UserFunctionOverloadsResolveByArgumentTypes()
    {
        const string source = """
            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }
            fn add(a: i64, b: i64) -> i64 {
                return a + b;
            }
            fn add(a: f64, b: f64) -> f64 {
                return a + b;
            }
            fn choose(value: int) -> i32 {
                return 1;
            }
            fn choose(value: real) -> real {
                return 2.0real;
            }
            fn apply(
                operation: fn(i32, i32) -> i32,
                a: i32,
                b: i32) -> i32 {
                return operation(a, b);
            }
            var operation: fn(i64, i64) -> i64 = add;
            print(add(1, 2));
            print(add(3i64, 4i64));
            print(add(1.5, 2.5));
            print(choose(1int));
            print(choose(2.0real));
            print(operation(7i64, 8i64));
            print(apply(add, 9, 10));
            """;

        Assert.Equal(
            "3\n7\n4.0\n1\n2.0\n15\n19\n",
            Run(source));
    }

    [Fact]
    public void Vm_OverloadedFunctionsSupportForwardCalls()
    {
        const string source = """
            print(add(1, 2));
            print(add(1.5, 2.5));
            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }
            fn add(a: f64, b: f64) -> f64 {
                return a + b;
            }
            """;

        Assert.Equal("3\n4.0\n", Run(source));
    }

    [Fact]
    public void Vm_ClosuresCaptureByReferenceAndEscape()
    {
        const string source = """
            fn makeCounter() -> fn() -> i32 {
                var count = 0;
                return fn () -> i32 {
                    count = count + 1;
                    return count;
                };
            }

            fn invoke(callback: fn() -> i32) -> i32 {
                return callback();
            }

            var first = makeCounter();
            var second = makeCounter();
            print(first());
            print(first());
            print(second());
            print(invoke(first));
            """;

        Assert.Equal("1\n2\n1\n3\n", Run(source));
    }

    [Fact]
    public void Vm_ClosuresCaptureParametersAndNestedEnvironments()
    {
        const string source = """
            fn makeAdder(base: i32) -> fn(i32) -> i32 {
                return fn (value: i32) -> i32 {
                    return base + value;
                };
            }

            fn makeNested() -> fn() -> i32 {
                var x = 0;
                var middle = fn () -> fn() -> i32 {
                    var y = 10;
                    return fn () -> i32 {
                        x = x + 1;
                        y = y + 1;
                        return x + y;
                    };
                };
                return middle();
            }

            var addFive = makeAdder(5);
            print(addFive(10));
            var nested = makeNested();
            print(nested());
            print(nested());
            """;

        Assert.Equal("15\n12\n14\n", Run(source));
    }

    [Fact]
    public void Vm_ClosuresCaptureScriptLocals()
    {
        const string source = """
            {
                var value = 5;
                var read = fn () -> i32 { return value; };
                var bump = fn () -> i32 {
                    value = value + 1;
                    return value;
                };
                print(read());
                print(bump());
                print(read());
            }
            """;

        Assert.Equal("5\n6\n6\n", Run(source));
    }

    [Fact]
    public void Vm_ClosureEqualityIncludesEnvironment()
    {
        const string source = """
            fn make() -> fn() -> i32 {
                return fn () -> i32 { return 1; };
            }

            var first = make();
            var second = make();
            var alias = first;
            print(first == second);
            print(first == alias);
            print(typeof(first));
            """;

        Assert.Equal("false\ntrue\nfn() -> i32\n", Run(source));
    }

    [Fact]
    public void Vm_ClosureCanRecurseThroughCapturedVariable()
    {
        const string source = """
            fn makeFactorial() -> fn(i32) -> i32 {
                var factorial: fn(i32) -> i32 =
                    fn (n: i32) -> i32 { return 1; };
                factorial = fn (n: i32) -> i32 {
                    if (n <= 1) {
                        return 1;
                    }
                    return n * factorial(n - 1);
                };
                return factorial;
            }

            var factorial = makeFactorial();
            print(factorial(5));
            """;

        Assert.Equal("120\n", Run(source));
    }

    [Fact]
    public void Vm_FunctionArraysSupportLiteralsIndexingAndIntrinsics()
    {
        const string source = """
            fn increment(value: i32) -> i32 { return value + 1; }
            fn square(value: i32) -> i32 { return value * value; }

            var operations: (fn(i32) -> i32)[] = [increment, square];
            var first = operations[0];
            print(first(3));
            print(indexOf(operations, square));
            print(contains(operations, increment));

            operations[1] = increment;
            var second = operations[1];
            print(second(3));
            print(contains(operations, square));

            push(operations, square);
            print(len(operations));
            print(isEmpty(operations));
            var popped = pop(operations);
            print(popped(5));

            var printers: (fn(i32) -> void)[] = [print, print];
            var printer = printers[1];
            printer(7);

            var fixed: [(fn(i32) -> i32); 2] = [increment; 2];
            var fixedOperation = fixed[1];
            print(fixedOperation(9));

            var empty: (fn(i32) -> i32)[] = [];
            print(len(empty));
            print(typeof(operations));
            """;

        Assert.Equal(
            "4\n1\ntrue\n4\nfalse\n3\nfalse\n25\n7\n10\n0\n" +
            "(fn(i32) -> i32)[]\n",
            Run(source));
    }

    [Fact]
    public void Vm_FunctionArraysHoldEscapingClosures()
    {
        const string source = """
            fn makeOperations(base: i32) -> (fn(i32) -> i32)[] {
                return [
                    fn (value: i32) -> i32 { return base + value; },
                    fn (value: i32) -> i32 { return base * value; }
                ];
            }

            var operations = makeOperations(10);
            var addTen = operations[0];
            var timesTen = operations[1];
            print(addTen(3));
            print(timesTen(3));
            print(contains(operations, addTen));
            print(indexOf(operations, timesTen));

            var other = makeOperations(10);
            var otherAddTen = other[0];
            print(addTen == otherAddTen);
            """;

        Assert.Equal("13\n30\ntrue\n1\nfalse\n", Run(source));
    }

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

    private static string Run(
        string source,
        int precision = 50)
    {
        BytecodeModule module = Compile(source, precision: precision);
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = DefaultMaxSteps
            });
        vm.Execute();
        return output.ToString();
    }

    private static VmRuntimeException RunError(string source)
    {
        BytecodeModule module = Compile(source);
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxSteps = DefaultMaxSteps
            });
        return Assert.Throws<VmRuntimeException>(
            () => vm.Execute());
    }

    private static BytecodeModule CreateModule(
        Value[] constants,
        FunctionInfo[] functions,
        GlobalInfo[]? globals = null)
    {
        return new BytecodeModule(
            50,
            0,
            constants,
            globals ?? Array.Empty<GlobalInfo>(),
            functions);
    }

    private static FunctionInfo VoidEntry(
        params Instruction[] instructions)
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

    private static VmRuntimeException ExecuteHandcrafted(
        BytecodeModule module)
    {
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxSteps = DefaultMaxSteps
            });
        return Assert.Throws<VmRuntimeException>(
            () => vm.Execute());
    }
}
