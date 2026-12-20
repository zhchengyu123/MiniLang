using System.IO;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class ResultTests
{
    [Fact]
    public void Results_SupportOkErrAndInspection()
    {
        const string source = """
            fn divide(a: i32, b: i32) -> Result<i32> {
                if (b == 0) {
                    return err(error("division by zero"));
                }
                return ok(a / b);
            }

            fn isFailure(value: Result<i32>) -> bool {
                return isErr(value);
            }

            var result = divide(10, 2);
            print(isOk(result));
            print(isErr(result));
            print(unwrap(result));
            print(typeof(result));
            var failed = divide(1, 0);
            print(isFailure(failed));
            print(errorMessage(unwrapError(failed)));
            var directFail: Result<i32> = err(error("bad"));
            print(isErr(directFail));
            var errorValue: error = error("message");
            print(errorValue == error("message"));
            print(errorValue != error("other"));
            print(errorMessage(errorValue));
            print(typeof(errorValue));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "true\nfalse\n5\nResult<i32>\ntrue\n" +
            "division by zero\ntrue\ntrue\ntrue\nmessage\nerror\n",
            Run(module));
        Assert.Contains(
            module.Functions,
            function => function.ReturnType ==
                        TypeRef.ResultOf(TypeRef.I32));
    }

    [Fact]
    public void Results_SupportArraysGenericsFunctionsAndNestedResults()
    {
        const string source = """
            fn unwrapOr<T>(value: Result<T>, fallback: T) -> T {
                if (isOk(value)) {
                    return unwrap(value);
                }
                return fallback;
            }

            fn wrap<T>(value: T) -> Result<T> {
                return ok(value);
            }

            fn make(flag: bool) -> Result<i32> {
                if (flag) {
                    return ok(7);
                }
                return err(error("no"));
            }

            var okValue = ok(4);
            print(unwrap(okValue));
            var failed: Result<i32> = err(error("bad"));
            print(unwrapOr(okValue, -1));
            print(unwrapOr(failed, -1));

            var results: Result<i32>[] = [ok(1), failed];
            print(isOk(results[0]));
            print(isErr(results[1]));

            var fixed: [Result<i32>; 2] = [ok(8), failed];
            print(unwrap(fixed[0]));

            var factory: fn(bool) -> Result<i32> = make;
            var produced = factory(true);
            print(unwrap(produced));

            var errors: error[] = [error("a"), error("b")];
            print(errorMessage(errors[1]));

            var nested = wrap(ok(5));
            print(unwrap(unwrap(nested)));

            var numbers: i32[] = [3, 4];
            var arrayResult = ok(numbers);
            print(len(unwrap(arrayResult)));

            var typeResult = ok(typeof(1));
            print(unwrap(typeResult));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "4\n4\n-1\ntrue\ntrue\n8\n7\nb\n5\n2\ni32\n",
            Run(module));
    }

    [Fact]
    public void Results_RejectInvalidUsage()
    {
        string[] invalidSources =
        [
            "var r = err(error(\"x\"));",
            "var r: Result<i32> = err(\"x\");",
            "fn f() -> i32 { return ok(1); }",
            "fn f() -> Result<i32> { return err(error(\"x\"), 2); }",
            "fn f() -> Result<i32> { return ok(1, 2); }",
            "fn f() -> i32 { return unwrap(1); }",
            "var x = isOk(1);",
            "var r: Result<void> = ok(1);",
            "var r: Result = ok(1);",
            "var r: Result<typeof(1)> = ok(1);",
            "var x = error(1);",
            "fn f() -> Result<i32> { return err(1); }",
            "var f = ok;",
            "fn ok(value: i32) -> i32 { return value; }",
            "var r: Result<i32>[][] = [];"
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
                FilePath = "result.ml",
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
}
