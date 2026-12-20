using System.IO;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class ModuleTests
{
    [Fact]
    public void Modules_LoadTransitiveImportsAndInitializeDependenciesFirst()
    {
        using var workspace = new Workspace();
        string utilPath = workspace.Write(
            "util.ml",
            """
            fn twice(value: i32) -> i32 {
                return value * 2;
            }
            """);
        string mathPath = workspace.Write(
            Path.Combine("lib", "math.ml"),
            """
            import "../util.ml";

            var factor: i32 = 3;

            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }

            fn scaledAdd(a: i32, b: i32) -> i32 {
                return util.twice(a + b) + factor;
            }
            """);
        const string mainSource = """
            import "lib/math.ml";
            import "util.ml";

            print(math.add(2, 3));
            print(math.scaledAdd(2, 3));
            print(math.factor);
            math.factor = 4;
            print(math.scaledAdd(2, 3));
            print(util.twice(6));

            var operation: fn(i32, i32) -> i32 = math.add;
            print(operation(4, 5));
            """;
        string mainPath = workspace.Write("main.ml", mainSource);
        BytecodeModule module = CompileMain(mainPath, mainSource);

        Assert.Equal(
            "5\n13\n3\n14\n12\n9\n",
            Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "util$twice",
                "math$add",
                "math$scaledAdd"
            },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(
            new[] { "math$factor", "operation" },
            module.Globals.Select(global => global.Name).ToArray());
        Assert.NotNull(module.DebugInfo);
        Assert.Equal(
            new[] { mainPath, utilPath, mathPath },
            module.DebugInfo!.Files.ToArray());
        Assert.Equal(
            new[] { 0, 1, 2 },
            module.DebugInfo.FunctionSpans
                .SelectMany(spans => spans)
                .Select(span => span.FileId)
                .Distinct()
                .OrderBy(fileId => fileId)
                .ToArray());
    }

    [Fact]
    public void Modules_SupportQualifiedOverloadsAndFunctionVariables()
    {
        using var workspace = new Workspace();
        workspace.Write(
            "math.ml",
            """
            var handler: fn(i32) -> i32 = increment;

            fn increment(value: i32) -> i32 {
                return value + 1;
            }

            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }

            fn add(a: f64, b: f64) -> f64 {
                return a + b;
            }
            """);
        const string mainSource = """
            import "math.ml";

            print(math.add(1, 2));
            print(math.add(1.5, 2.5));
            var integerAdd: fn(i32, i32) -> i32 = math.add;
            print(integerAdd(7, 8));
            var realAdd: fn(f64, f64) -> f64 = math.add;
            print(realAdd(1.5, 2.5));
            print(math.handler(4));
            var handler = math.handler;
            print(handler(9));
            fn add(a: i32, b: i32) -> i32 {
                return a - b;
            }
            print(add(10, 3));
            """;
        BytecodeModule module = CompileMain(
            workspace.Write("main.ml", mainSource),
            mainSource);

        Assert.Equal(
            "3\n4.0\n15\n4.0\n5\n10\n7\n",
            Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "math$increment",
                "math$add$1",
                "math$add$2",
                "add"
            },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(
            new[]
            {
                "math$handler",
                "integerAdd",
                "realAdd",
                "handler"
            },
            module.Globals.Select(global => global.Name).ToArray());
    }

    [Fact]
    public void Modules_SupportQualifiedGenericFunctions()
    {
        using var workspace = new Workspace();
        workspace.Write(
            "math.ml",
            """
            var offset: i32 = 10;

            fn identity<T>(value: T) -> T {
                print(offset);
                return value;
            }
            """);
        const string mainSource = """
            import "math.ml";

            print(math.identity(1));
            var identityInt: fn(i32) -> i32 = math.identity;
            print(identityInt(2));
            """;
        BytecodeModule module = CompileMain(
            workspace.Write("main.ml", mainSource),
            mainSource);

        Assert.Equal(
            "10\n1\n10\n2\n",
            Run(module));
        Assert.Equal(
            new[]
            {
                "$script",
                "math$identity$g1"
            },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(
            new[] { "math$offset", "identityInt" },
            module.Globals.Select(global => global.Name).ToArray());
    }

    [Fact]
    public void Modules_SupportGenericDefersAndPanicRecovery()
    {
        using var workspace = new Workspace();
        workspace.Write(
            "math.ml",
            """
            var message: string = "module cleanup";

            fn cleanup() -> void {
                print(message);
            }

            fn identity<T>(value: T) -> T {
                defer cleanup();
                return value;
            }
            """);
        const string mainSource = """
            import "math.ml";

            fn handler() -> void {
                var p: panicValue = recover();
                if (p != noPanic) {
                    print("module recovered");
                }
            }

            fn work() -> void {
                defer math.cleanup();
                defer handler();
                panic("boom");
            }

            print(math.identity(3));
            work();
            print("after");
            """;
        BytecodeModule module = CompileMain(
            workspace.Write("main.ml", mainSource),
            mainSource);

        Assert.Equal(
            "module cleanup\n3\nmodule recovered\n" +
            "module cleanup\nafter\n",
            Run(module));
    }

    [Fact]
    public void Modules_RejectInvalidImportsAndUses()
    {
        AssertModuleError(
            "无法读取导入文件",
            """
            import "missing.ml";
            """);

        AssertModuleError(
            "检测到循环导入",
            """
            import "a.ml";
            """,
            ("a.ml", """
                import "b.ml";
                """),
            ("b.ml", """
                import "a.ml";
                """));

        AssertModuleError(
            "被重复导入",
            """
            import "lib.ml";
            import "lib.ml";
            """,
            ("lib.ml", "fn value() -> i32 { return 1; }"));

        AssertModuleError(
            "不能作为模块名",
            """
            import "bad-name.ml";
            """,
            ("bad-name.ml", "fn value() -> i32 { return 1; }"));

        AssertModuleError(
            "模块名 'math' 冲突",
            """
            import "one/math.ml";
            import "two/math.ml";
            """,
            (Path.Combine("one", "math.ml"),
                "fn value() -> i32 { return 1; }"),
            (Path.Combine("two", "math.ml"),
                "fn value() -> i32 { return 2; }"));

        AssertModuleError(
            "不能包含顶层执行语句",
            """
            import "side.ml";
            """,
            ("side.ml", "print(1);"));

        AssertModuleError(
            "import 语句必须位于文件开头",
            """
            var x = 1;
            import "lib.ml";
            """,
            ("lib.ml", "fn value() -> i32 { return 1; }"));

        AssertModuleError(
            "未导入的模块 'math'",
            """
            print(math.add(1, 2));
            """);

        AssertModuleError(
            "未导入的模块 'common'",
            """
            import "a.ml";
            print(common.value);
            """,
            (Path.Combine("a.ml"),
                """
                import "common.ml";
                fn a() -> i32 { return common.value; }
                """),
            (Path.Combine("common.ml"),
                "var value: i32 = 1;"));

        AssertModuleError(
            "不能给模块 'math' 的函数名 'add' 赋值",
            """
            import "math.ml";
            math.add = 1;
            """,
            ("math.ml", "fn add(a: i32, b: i32) -> i32 { return a + b; }"));
    }

    [Fact]
    public void Modules_RuntimeErrorsUseImportedFileDebugLocations()
    {
        using var workspace = new Workspace();
        string utilPath = workspace.Write(
            "util.ml",
            """
            fn fail() -> i32 {
                return 1 / 0;
            }
            """);
        const string mainSource = """
            import "util.ml";
            print(util.fail());
            """;
        BytecodeModule module = CompileMain(
            workspace.Write("main.ml", mainSource),
            mainSource);
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxSteps = 200_000
            });

        VmRuntimeException error = Assert.Throws<VmRuntimeException>(
            () => vm.Execute());

        Assert.True(error.Location.HasValue);
        Assert.Equal(utilPath, error.Location.Value.FilePath);
        Assert.Equal("util$fail", error.FunctionName);
        Assert.Contains("runtime error", error.Message);
    }

    private static BytecodeModule CompileMain(
        string mainPath,
        string mainSource)
    {
        return MiniLangCompiler.Compile(
            mainSource,
            new CompileOptions
            {
                FilePath = mainPath,
                IncludeDebugInfo = true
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

    private static void AssertModuleError(
        string expectedMessage,
        string mainSource,
        params (string Path, string Source)[] files)
    {
        using var workspace = new Workspace();

        foreach ((string relativePath, string source) in files)
        {
            workspace.Write(relativePath, source);
        }

        string mainPath = workspace.Write("main.ml", mainSource);
        CompileException exception = Assert.Throws<CompileException>(
            () => MiniLangCompiler.Compile(
                mainSource,
                new CompileOptions
                {
                    FilePath = mainPath,
                    IncludeDebugInfo = true
                }));

        Assert.Contains(expectedMessage, exception.ErrorMessage);
    }

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "MiniLangModuleTests_" +
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string Write(string relativePath, string content)
        {
            string path = Path.Combine(Root, relativePath);
            string? directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 临时目录清理失败不影响测试结果。
            }
        }
    }
}
