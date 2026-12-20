using System.IO;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class ExceptionTests
{
    [Fact]
    public void Defers_RunInLifoOrderWithCapturedArgumentsTargetsAndBuiltins()
    {
        const string source = """
            fn show(value: string) -> void {
                print(value);
            }

            fn showInt(value: i32) -> void {
                print(value);
            }

            fn runDefer() -> void {
                var x: i32 = 1;
                defer showInt(x);
                x = 2;
                print(x);
                defer show("first");
                defer show("second");
            }

            fn targetCapture() -> void {
                var handler: fn() -> void =
                    fn() -> void { print("first target"); };
                defer handler();
                handler = fn() -> void { print("second target"); };
                print("body");
            }

            fn builtinDefer() -> void {
                defer print("builtin");
                print("body2");
            }

            fn loopDefer() -> void {
                for (var i: i32 = 0; i < 3; i = i + 1) {
                    defer showInt(i);
                }
                print("loop end");
            }

            fn early(flag: bool) -> i32 {
                defer show("early defer");
                if (flag) {
                    return 1;
                }
                return 2;
            }

            fn genericTarget<T>(value: T) -> void {
                print("generic target");
            }

            fn deferGeneric() -> void {
                defer genericTarget(1);
                print("before");
            }

            fn valueReturn(x: i32) -> i32 {
                return x + 1;
            }

            fn discardResults() -> void {
                defer valueReturn(1);
                defer print("discard");
                print("discard body");
            }

            fn closureDefer() -> void {
                var message: string = "initial";
                var handler: fn() -> void =
                    fn() -> void { print(message); };
                defer handler();
                message = "updated";
            }

            runDefer();
            targetCapture();
            builtinDefer();
            loopDefer();
            print(early(true));
            deferGeneric();
            discardResults();
            closureDefer();
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "2\nsecond\nfirst\n1\nbody\nfirst target\n" +
            "body2\nbuiltin\nloop end\n2\n1\n0\n" +
            "early defer\n1\nbefore\ngeneric target\n" +
            "discard body\ndiscard\nupdated\n",
            Run(module));
    }

    [Fact]
    public void Panic_UnwindsFramesRunsDefersAndReportsCallStack()
    {
        const string source = """
            fn show(value: string) -> void {
                print(value);
            }

            fn leaf() -> void {
                defer show("leaf");
                panic("boom");
            }

            fn middle() -> void {
                defer show("middle");
                leaf();
            }

            fn top() -> void {
                defer show("top");
                middle();
            }

            top();
            """;

        BytecodeModule module = Compile(source);
        (string output, VmRuntimeException error) = RunExpectingError(module);

        Assert.Equal("leaf\nmiddle\ntop\n", output);
        Assert.Equal("boom", error.ErrorMessage);
        Assert.Contains("panic: boom", error.Message);
        Assert.Equal(
            new[] { "leaf", "middle", "top", "$script" },
            error.CallStack
                .Select(frame => frame.FunctionName)
                .ToArray());
    }

    [Fact]
    public void Recover_OnlyWorksWhenCalledDirectlyFromDeferredFunction()
    {
        const string source = """
            fn tryRecover() -> panicValue {
                return recover();
            }

            fn handler() -> void {
                var p: panicValue = tryRecover();
                if (p != noPanic) {
                    print("unexpected recovery");
                } else {
                    print("still panicking");
                }
            }

            fn work() -> void {
                defer handler();
                panic("indirect panic");
            }

            work();
            """;

        BytecodeModule module = Compile(source);
        (string output, VmRuntimeException error) = RunExpectingError(module);

        Assert.Equal("still panicking\n", output);
        Assert.Equal("indirect panic", error.ErrorMessage);
        Assert.Contains("panic: indirect panic", error.Message);
    }

    [Fact]
    public void Recover_StopsPanicAndReturnsDefaultsForVoidAndNonVoidFunctions()
    {
        const string source = """
            fn handler() -> void {
                var p: panicValue = recover();
                if (p != noPanic) {
                    print("recovered");
                } else {
                    print("none");
                }
            }

            fn work() -> void {
                defer handler();
                panic("boom");
            }

            fn safe() -> i32 {
                defer handler();
                panic("safe boom");
                return 1;
            }

            fn topHandler() -> void {
                var p: panicValue = recover();
                if (p != noPanic) {
                    print("top recovered");
                }
            }

            work();
            print("after work");
            print(safe());
            print(recover() == noPanic);
            defer topHandler();
            panic("top");
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "recovered\nafter work\nrecovered\n0\ntrue\ntop recovered\n",
            Run(module));
    }

    [Fact]
    public void DeferredCalls_CanRecoverPanicDuringNormalReturnOrReplacePanic()
    {
        const string source = """
            fn show(value: string) -> void {
                print(value);
            }

            fn handler() -> void {
                var p: panicValue = recover();
                if (p != noPanic) {
                    print("caught");
                }
            }

            fn badDefer() -> void {
                panic("defer panic");
            }

            fn returnWithPanic() -> i32 {
                defer handler();
                defer badDefer();
                return 5;
            }

            fn innerDefer() -> void {
                defer show("inner defer");
                panic("second");
            }

            fn work() -> void {
                defer show("outer defer");
                defer innerDefer();
                panic("first");
            }

            print(returnWithPanic());
            work();
            """;

        BytecodeModule module = Compile(source);
        (string output, VmRuntimeException error) = RunExpectingError(module);

        Assert.Equal("caught\n0\ninner defer\nouter defer\n", output);
        Assert.Equal("second", error.ErrorMessage);
        Assert.Contains("panic: second", error.Message);
    }

    [Fact]
    public void PanicValues_SupportNoPanicEqualityArraysResultsAndGenerics()
    {
        const string source = """
            var p: panicValue = noPanic;
            print(p == noPanic);
            print(p != noPanic);
            print(typeof(noPanic));

            var arr: panicValue[] = [noPanic, noPanic];
            print(arr[0] == noPanic);

            var r: Result<panicValue> = ok(noPanic);
            print(isOk(r));
            print(unwrap(r) == noPanic);

            fn cleanup() -> void {
                print("cleanup");
            }

            fn guard<T>(value: T) -> T {
                defer cleanup();
                return value;
            }

            fn isNoPanic<T>(value: T) -> bool {
                var local: panicValue = noPanic;
                return local == noPanic;
            }

            fn recoverCheck<T>(value: T) -> bool {
                return recover() == noPanic;
            }

            print(guard(5));
            print(isNoPanic(1));
            print(recoverCheck(2));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "true\nfalse\npanicValue\ntrue\ntrue\ntrue\n" +
            "cleanup\n5\ntrue\ntrue\n",
            Run(module));
    }

    [Fact]
    public void ResultUnwrapFailure_IsRecoverableByDeferredFunction()
    {
        const string source = """
            fn handler() -> void {
                var p: panicValue = recover();
                if (p != noPanic) {
                    print("unwrap recovered");
                }
            }

            fn work() -> void {
                defer handler();
                var r: Result<i32> = err(error("bad"));
                print(unwrap(r));
            }

            work();
            print("after");
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal("unwrap recovered\nafter\n", Run(module));
    }

    [Fact]
    public void Exceptions_RejectInvalidSyntaxAndUsage()
    {
        string[] invalidSources =
        [
            "panic(1);",
            "panic();",
            "recover(1);",
            "var f = panic;",
            "var f = recover;",
            "var x = noPanic == 1;",
            "defer;",
            "defer show;",
            "defer show() + 1;",
            "defer panic(\"x\");",
            "defer recover();",
            "defer error(\"x\");",
            "defer ok(1);",
            "defer print(\"x\")",
            "fn f() -> void { var x: panicValue = panic(\"x\"); }",
            "fn panic() -> void { }",
            "fn recover() -> void { }",
            "var noPanic = 1;",
            "var defer = 1;",
            "var p: panicValue = 1;"
        ];

        foreach (string source in invalidSources)
        {
            Assert.Throws<CompileException>(
                () => Compile(source));
        }
    }

    private static BytecodeModule Compile(string source)
    {
        return MiniLangCompiler.Compile(
            source,
            new CompileOptions
            {
                FilePath = "exceptions.ml",
                IncludeDebugInfo = false
            });
    }

    private static string Run(BytecodeModule module)
    {
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = 200_000
            });
        vm.Execute();
        return output.ToString();
    }

    private static (string Output, VmRuntimeException Error)
        RunExpectingError(BytecodeModule module)
    {
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = 200_000
            });
        VmRuntimeException error =
            Assert.Throws<VmRuntimeException>(() => vm.Execute());
        return (output.ToString(), error);
    }
}
