using System.IO;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class GenericTests
{
    [Fact]
    public void Generics_InstantiateByInferredArgumentTypes()
    {
        const string source = """
            fn identity<T>(value: T) -> T {
                return value;
            }

            fn add<T>(a: T, b: T) -> T {
                return a + b;
            }

            print(identity(1));
            print(identity(1.5));
            print(identity(true));
            print(identity("hello"));
            print(add(1int, 2int));
            print(add(1.5real, 2.5real));
            print(add(1int, 2.5real));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "1\n1.5\ntrue\nhello\n3\n4.0\n3.5\n",
            Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "identity$g1",
                "identity$g2",
                "identity$g3",
                "identity$g4",
                "add$g5",
                "add$g6"
            },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(
            TypeRef.I32,
            module.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.F64,
            module.Functions[2].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.Bool,
            module.Functions[3].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.String,
            module.Functions[4].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.Int,
            module.Functions[5].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.Real,
            module.Functions[6].ParameterTypes[0]);
        Assert.All(
            module.Functions,
            function => Assert.False(
                TypeRefInfo.ContainsTypeParameter(
                    function.ReturnType)));
    }

    [Fact]
    public void Generics_SupportFunctionTypesArraysClosuresAndExpectedTypes()
    {
        const string source = """
            fn increment(value: i32) -> i32 {
                return value + 1;
            }

            fn identity<T>(value: T) -> T {
                return value;
            }

            fn apply<T>(callback: fn(T) -> T, value: T) -> T {
                return callback(value);
            }

            fn first<T>(values: T[], index: i32) -> T {
                return values[index];
            }

            fn makeArray<T>() -> T[] {
                return [];
            }

            fn wrap<T>(value: T) -> fn() -> T {
                return fn () -> T { return value; };
            }

            fn show<T>(value: T) -> void {
                print(value);
            }

            print(apply(increment, 10));
            var values: i32[] = [3, 7, 11];
            print(first(values, 1));
            var empty: i32[] = makeArray();
            print(len(empty));
            var factory: fn() -> i32[] = makeArray;
            print(len(factory()));
            var wrapped = wrap(42);
            print(wrapped());
            show(true);
            var identityInt: fn(i32) -> i32 = identity;
            print(identityInt(8));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal(
            "11\n7\n0\n0\n42\ntrue\n8\n",
            Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "increment",
                "apply$g1",
                "first$g2",
                "makeArray$g3",
                "wrap$g4",
                "show$g5",
                "identity$g6",
                "$fn8"
            },
            module.Functions.Select(function => function.Name).ToArray());
    }

    [Fact]
    public void Generics_SupportRecursionAndDeclarationOrderVisibility()
    {
        const string source = """
            fn caller() -> i32 {
                return generic(1);
            }

            var before: i32 = 5;

            fn generic<T>(value: T) -> T {
                print(before);
                return value;
            }

            fn forward<T>(value: T) -> i32 {
                return helper(1);
            }

            fn helper(value: i32) -> i32 {
                return value + 1;
            }

            fn countDown<T>(value: T, n: i32) -> i32 {
                if (n <= 0) {
                    return 0;
                }
                return countDown(value, n - 1);
            }

            print(caller());
            print(forward(true));
            print(countDown(false, 3));
            """;

        Assert.Equal(
            "5\n1\n2\n0\n",
            Run(Compile(source)));
    }

    [Fact]
    public void Generics_SupportFunctionReferencesInTypedContexts()
    {
        const string source = """
            fn invoke(callback: fn(i32) -> i32, value: i32) -> i32 {
                return callback(value);
            }

            fn identity<T>(value: T) -> T {
                return value;
            }

            print(invoke(identity, 5));
            var callbacks: (fn(i32) -> i32)[] = [identity];
            var callback = callbacks[0];
            print(callback(6));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal("5\n6\n", Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "invoke",
                "identity$g1"
            },
            module.Functions.Select(function => function.Name).ToArray());
    }

    [Fact]
    public void Generics_SupportMultipleTypeParameters()
    {
        const string source = """
            fn firstOf<A, B>(a: A, b: B) -> A {
                var copy: B = b;
                return a;
            }

            fn secondOf<A, B>(a: A, b: B) -> B {
                return b;
            }

            print(firstOf(1, "x"));
            print(secondOf(1.5, true));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal("1\ntrue\n", Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "firstOf$g1",
                "secondOf$g2"
            },
            module.Functions.Select(function => function.Name).ToArray());
    }

    [Fact]
    public void Generics_SupportTypeOfInBodiesAndFunctionTypeArguments()
    {
        const string source = """
            fn identity<T>(value: T) -> T {
                return value;
            }

            fn typeName<T>(value: T) -> type {
                return typeof(value);
            }

            fn increment(value: i32) -> i32 {
                return value + 1;
            }

            print(typeName(1));
            print(typeName("x"));
            var callback: fn(i32) -> i32 = increment;
            var copied = identity(callback);
            print(copied(7));
            """;

        BytecodeModule module = Compile(source);

        Assert.Equal("i32\nstring\n8\n", Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "increment",
                "typeName$g1",
                "typeName$g2",
                "identity$g3"
            },
            module.Functions.Select(function => function.Name).ToArray());
    }

    [Fact]
    public void Generics_RejectInvalidDeclarationsAndInstantiations()
    {
        string[] invalidSources =
        [
            "fn identity<T>(value: T) { return value; }",
            "fn f<T>(value: i32) -> i32 { return value; }",
            "fn f<T>(value: T) -> T { return value; } " +
            "fn f(value: i32) -> i32 { return value; }",
            "fn f<T>(value: T) -> T { return value; } " +
            "fn f<T>(value: T) -> T { return value; }",
            "fn f<T, T>(value: T) -> T { return value; }",
            "fn f<T>(value: typeof(1)) -> T { return value; }",
            "fn f<T>(value: T) -> T { return value; } var g = f;",
            "fn f<T>(value: T) -> T { return value; } " +
            "var g: fn(i32) -> i64 = f;",
            "fn make<T>() -> T[] { return []; } var x = make();",
            "fn add<T>(a: T, b: T) -> T { return a + b; } " +
            "print(add(true, false));",
            "fn f<T>(value: T) -> T { print(later); return value; } " +
            "var later: i32 = 1; print(f(1));",
            "fn f<T>(value: T) -> i32 { return helper(value); } " +
            "fn helper(value: i32) { return value; } print(f(1));",
            "fn f<T>(value: T) -> T { return value; } print(f());",
            "var f = fn<T>(value: T) -> T { return value; };",
            "fn f<print>(value: print) -> print { return value; }"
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
                FilePath = "generics.ml",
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
