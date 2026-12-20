using System.IO;
using System.Text;
using MiniLang.Cli;
using MiniLang.Core.Bytecode;
using Xunit;

namespace MiniLang.Tests;

public sealed class CliTests
{
    [Fact]
    public void Cli_Run_ExecutesScript()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "print(1 + 2);");

        CliResult result = Invoke("run", sourcePath);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("3\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Run_ReadsUtf8Bom()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(
            temp,
            "print(7);",
            withBom: true);

        CliResult result = Invoke("run", sourcePath);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("7\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Run_PrecisionOptionControlsRealFormatting()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(
            temp,
            "print(1.0real / 3.0real);");

        CliResult result = Invoke(
            "run",
            "--precision",
            "10",
            sourcePath);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("0.3333333333\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Run_TraceWritesToStandardError()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "print(1);");

        CliResult result = Invoke("run", sourcePath, "--trace");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("1\n", result.Output);
        Assert.Contains("[step 1]", result.Error);
        Assert.Contains("$script[", result.Error);
    }

    [Fact]
    public void Cli_Run_MaxStepsReturnsRuntimeErrorCode()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "while (true) { }");

        CliResult result = Invoke(
            "run",
            sourcePath,
            "--max-steps",
            "50");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("最大执行步数", result.Error);
    }

    [Fact]
    public void Cli_Run_MaxDepthReturnsRuntimeErrorCode()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(
            temp,
            """
            fn recurse(n: i32) -> i32 {
                return recurse(n + 1);
            }
            print(recurse(0));
            """);

        CliResult result = Invoke(
            "run",
            sourcePath,
            "--max-depth",
            "8");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("最大调用深度", result.Error);
    }

    [Fact]
    public void Cli_Run_MaxStackReturnsRuntimeErrorCode()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(
            temp,
            "print(1 + 2);");

        CliResult result = Invoke(
            "run",
            sourcePath,
            "--max-stack",
            "1");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("最大操作数栈", result.Error);
    }

    [Fact]
    public void Cli_Eval_MaxArrayLengthReturnsRuntimeErrorCode()
    {
        CliResult result = Invoke(
            "eval",
            "var a: i32[] = [1i32; 3];",
            "--max-array-length",
            "2");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("最大数组长度", result.Error);
    }

    [Fact]
    public void Cli_Eval_CompilesAndRunsSourceText()
    {
        CliResult result = Invoke("eval", "print(1 + 2);");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("3\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Eval_OptionsAreForwarded()
    {
        CliResult precision = Invoke(
            "eval",
            "print(1.0real / 3.0real);",
            "--precision",
            "10");
        Assert.Equal(0, precision.ExitCode);
        Assert.Equal("0.3333333333\n", precision.Output);
        Assert.Equal(string.Empty, precision.Error);

        CliResult fixedPrecision = Invoke(
            "eval",
            "print(1.0f64 / 3.0f64);",
            "--precision",
            "5");
        Assert.Equal(0, fixedPrecision.ExitCode);
        Assert.Equal("0.3333333333333333\n", fixedPrecision.Output);
        Assert.Equal(string.Empty, fixedPrecision.Error);

        CliResult trace = Invoke(
            "eval",
            "print(1);",
            "--trace");
        Assert.Equal(0, trace.ExitCode);
        Assert.Equal("1\n", trace.Output);
        Assert.Contains("[step 1]", trace.Error);

        CliResult limit = Invoke(
            "eval",
            "while (true) { }",
            "--max-steps",
            "50");
        Assert.Equal(1, limit.ExitCode);
        Assert.Equal(string.Empty, limit.Output);
        Assert.Contains("最大执行步数", limit.Error);

        CliResult depth = Invoke(
            "eval",
            """
            fn recurse(n: i32) -> i32 {
                return recurse(n + 1);
            }
            print(recurse(0));
            """,
            "--max-depth",
            "8");
        Assert.Equal(1, depth.ExitCode);
        Assert.Equal(string.Empty, depth.Output);
        Assert.Contains("最大调用深度", depth.Error);

        CliResult stack = Invoke(
            "eval",
            "print(1 + 2);",
            "--max-stack",
            "1");
        Assert.Equal(1, stack.ExitCode);
        Assert.Equal(string.Empty, stack.Output);
        Assert.Contains("最大操作数栈", stack.Error);
    }

    [Fact]
    public void Cli_Eval_CompileErrorUsesEvalLocation()
    {
        CliResult result = Invoke("eval", "print(1 + );");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("<eval>", result.Error);
        Assert.Contains("error:", result.Error);
    }

    [Fact]
    public void Cli_Eval_ReportsRuntimeCallStack()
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

        CliResult result = Invoke("eval", source);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains("调用栈", result.Error);
        Assert.Contains("at inner[", result.Error);
        Assert.Contains("at outer[", result.Error);
        Assert.Contains("<eval>", result.Error);
    }

    [Fact]
    public void Cli_Eval_SupportsFixedWidthTypesAndChar()
    {
        CliResult result = Invoke(
            "eval",
            "var x: i32 = 40i32; print(x + 2i32); print('A'); print(1.0f64 / 4.0f64);");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("42\nA\n0.25\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Eval_SupportsArrays()
    {
        CliResult result = Invoke(
            "eval",
            "var a: i32[] = [1i32, 2i32]; push(a, 3i32); " +
            "print(len(a)); print(a[2]); a[2] = 9i32; " +
            "print(contains(a, 9i32)); print(pop(a));");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("3\n3\ntrue\n9\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Eval_SupportsFixedArraysAndDefaultLiteralTypes()
    {
        CliResult result = Invoke(
            "eval",
            "var a: [i32; 2] = [1, 2]; print(a[0]); " +
            "print(len(a)); print(1 + 2); print(1.0 / 4.0); " +
            "print(typeof(a));");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("1\n2\n3\n0.25\n[i32; 2]\n", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void Cli_Check_ValidAndInvalidScripts()
    {
        using var temp = new TempDirectory();
        string validPath = CreateSource(
            temp,
            "var x = 1; print(x);",
            fileName: "valid.ml");
        CliResult valid = Invoke("check", validPath);

        Assert.Equal(0, valid.ExitCode);
        Assert.Equal(string.Empty, valid.Output);
        Assert.Equal(string.Empty, valid.Error);

        string invalidPath = CreateSource(
            temp,
            "var x: int = 1.0;",
            fileName: "invalid.ml");
        CliResult invalid = Invoke("check", invalidPath);

        Assert.Equal(1, invalid.ExitCode);
        Assert.Equal(string.Empty, invalid.Output);
        Assert.Contains(invalidPath, invalid.Error);
        Assert.Contains("error:", invalid.Error);
    }

    [Fact]
    public void Cli_CompileAndExec_ProducesRunnableModule()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "print(\"hello\");");
        string modulePath = temp.GetPath("out.mlbc");

        CliResult compile = Invoke(
            "compile",
            sourcePath,
            "-o",
            modulePath);

        Assert.Equal(0, compile.ExitCode);
        Assert.Equal(string.Empty, compile.Output);
        Assert.Equal(string.Empty, compile.Error);
        Assert.True(File.Exists(modulePath));

        CliResult execute = Invoke("exec", modulePath);

        Assert.Equal(0, execute.ExitCode);
        Assert.Equal("hello\n", execute.Output);
        Assert.Equal(string.Empty, execute.Error);
    }

    [Fact]
    public void Cli_Compile_UsesPrecisionAndWritesDebugInformation()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "var x = 1.2345real;");
        string modulePath = temp.GetPath("out.mlbc");

        CliResult compile = Invoke(
            "compile",
            sourcePath,
            "--precision",
            "3",
            "-o",
            modulePath);

        Assert.Equal(0, compile.ExitCode);
        Assert.Equal(string.Empty, compile.Output);
        Assert.Equal(string.Empty, compile.Error);

        BytecodeModule module = BytecodeSerializer.Deserialize(
            File.ReadAllBytes(modulePath));

        Assert.Equal(3, module.Precision);
        Assert.NotNull(module.DebugInfo);
        Assert.Equal(
            "1.23",
            module.Constants.Single().AsReal().ToString());
    }

    [Fact]
    public void Cli_Exec_RuntimeErrorUsesCompiledDebugLocation()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "print(1 / 0);");
        string modulePath = temp.GetPath("out.mlbc");

        CliResult compile = Invoke(
            "compile",
            sourcePath,
            "-o",
            modulePath);
        Assert.Equal(0, compile.ExitCode);

        CliResult execute = Invoke("exec", modulePath);

        Assert.Equal(1, execute.ExitCode);
        Assert.Equal(string.Empty, execute.Output);
        Assert.Contains(sourcePath, execute.Error);
        Assert.Contains("runtime error", execute.Error);
    }

    [Fact]
    public void Cli_Exec_ResourceLimitsAreForwarded()
    {
        using var temp = new TempDirectory();
        string depthSource = CreateSource(
            temp,
            """
            fn recurse(n: i32) -> i32 {
                return recurse(n + 1);
            }
            print(recurse(0));
            """,
            fileName: "depth.ml");
        string depthModule = temp.GetPath("depth.mlbc");
        Assert.Equal(
            0,
            Invoke(
                "compile",
                depthSource,
                "-o",
                depthModule).ExitCode);

        CliResult depth = Invoke(
            "exec",
            depthModule,
            "--max-depth",
            "8");
        Assert.Equal(1, depth.ExitCode);
        Assert.Equal(string.Empty, depth.Output);
        Assert.Contains("最大调用深度", depth.Error);

        string stackSource = CreateSource(
            temp,
            "print(1 + 2);",
            fileName: "stack.ml");
        string stackModule = temp.GetPath("stack.mlbc");
        Assert.Equal(
            0,
            Invoke(
                "compile",
                stackSource,
                "-o",
                stackModule).ExitCode);

        CliResult stack = Invoke(
            "exec",
            stackModule,
            "--max-stack",
            "1");
        Assert.Equal(1, stack.ExitCode);
        Assert.Equal(string.Empty, stack.Output);
        Assert.Contains("最大操作数栈", stack.Error);
    }

    [Fact]
    public void Cli_Exec_MalformedBytecodeReturnsLanguageErrorCode()
    {
        using var temp = new TempDirectory();
        string modulePath = temp.GetPath("bad.mlbc");
        File.WriteAllBytes(modulePath, new byte[] { 1, 2, 3, 4 });

        CliResult result = Invoke("exec", modulePath);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains(modulePath, result.Error);
        Assert.Contains("字节码", result.Error);
    }

    [Fact]
    public void Cli_AsmAndDisasm_RoundTripCanonicalText()
    {
        using var temp = new TempDirectory();
        string text = Text(
            ".precision 50",
            ".entry main",
            "",
            ".const c0: int = 42",
            "",
            ".func main() -> void",
            "    push c0",
            "    call_builtin print_int, 1",
            "    return_void",
            ".endfunc");
        string assemblyPath = CreateSource(
            temp,
            text,
            fileName: "source.mlasm");
        string modulePath = temp.GetPath("source.mlbc");

        CliResult assemble = Invoke(
            "asm",
            assemblyPath,
            "-o",
            modulePath);
        Assert.Equal(0, assemble.ExitCode);
        Assert.Equal(string.Empty, assemble.Output);
        Assert.Equal(string.Empty, assemble.Error);
        Assert.True(File.Exists(modulePath));

        CliResult execute = Invoke("exec", modulePath);
        Assert.Equal(0, execute.ExitCode);
        Assert.Equal("42\n", execute.Output);
        Assert.Equal(string.Empty, execute.Error);

        CliResult disassemble = Invoke("disasm", modulePath);
        Assert.Equal(0, disassemble.ExitCode);
        Assert.Equal(text, disassemble.Output);
        Assert.Equal(string.Empty, disassemble.Error);

        string textPath = temp.GetPath("roundtrip.mlasm");
        CliResult writeDisassembly = Invoke(
            "disasm",
            modulePath,
            "-o",
            textPath);
        Assert.Equal(0, writeDisassembly.ExitCode);
        Assert.Equal(string.Empty, writeDisassembly.Output);
        Assert.Equal(string.Empty, writeDisassembly.Error);

        byte[] bytes = File.ReadAllBytes(textPath);
        Assert.False(
            bytes.Length >= 3 &&
            bytes[0] == 0xEF &&
            bytes[1] == 0xBB &&
            bytes[2] == 0xBF);
        string written = new UTF8Encoding(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true)
            .GetString(bytes);
        Assert.Equal(text, written);
        Assert.DoesNotContain("\r", written);

        string modulePath2 = temp.GetPath("roundtrip.mlbc");
        CliResult reassemble = Invoke(
            "asm",
            textPath,
            "-o",
            modulePath2);
        Assert.Equal(0, reassemble.ExitCode);

        CliResult execute2 = Invoke("exec", modulePath2);
        Assert.Equal(0, execute2.ExitCode);
        Assert.Equal("42\n", execute2.Output);
    }

    [Fact]
    public void Cli_Asm_ReportsAssemblyErrorLocation()
    {
        using var temp = new TempDirectory();
        string assemblyPath = CreateSource(
            temp,
            Text(
                ".entry main",
                ".func main() -> void",
                "    push missing",
                "    pop",
                "    return_void",
                ".endfunc"),
            fileName: "broken.mlasm");
        string modulePath = temp.GetPath("broken.mlbc");

        CliResult result = Invoke(
            "asm",
            assemblyPath,
            "-o",
            modulePath);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains(assemblyPath, result.Error);
        Assert.Contains(":3:", result.Error);
        Assert.Contains("error:", result.Error);
        Assert.Contains("未定义的常量 'missing'", result.Error);
        Assert.False(File.Exists(modulePath));
    }

    [Fact]
    public void Cli_Disasm_MalformedBytecodeReturns1()
    {
        using var temp = new TempDirectory();
        string modulePath = temp.GetPath("bad.mlbc");
        File.WriteAllBytes(modulePath, new byte[] { 1, 2, 3, 4 });

        CliResult result = Invoke("disasm", modulePath);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Contains(modulePath, result.Error);
        Assert.Contains("字节码", result.Error);
    }

    [Fact]
    public void Cli_UsageErrorsReturn2()
    {
        using var temp = new TempDirectory();
        string sourcePath = CreateSource(temp, "print(1);");

        string[][] cases =
        [
            Array.Empty<string>(),
            new[] { "unknown" },
            new[] { "run" },
            new[] { "run", sourcePath, "--unknown" },
            new[] { "run", sourcePath, "--precision", "0" },
            new[] { "run", sourcePath, "--max-steps", "0" },
            new[] { "run", sourcePath, "--precision" },
            new[] { "run", sourcePath, "--max-depth", "0" },
            new[] { "run", sourcePath, "--max-stack", "0" },
            new[] { "run", sourcePath, "--max-array-length", "0" },
            new[] { "eval" },
            new[] { "eval", "print(1);", "print(2);" },
            new[] { "eval", "print(1);", "--precision", "0" },
            new[] { "eval", "print(1);", "--unknown" },
            new[] { "compile", sourcePath },
            new[] { "check", sourcePath, "--trace" },
            new[] { "exec", "dummy.mlbc", "--precision", "10" },
            new[] { "asm" },
            new[] { "asm", sourcePath },
            new[] { "asm", sourcePath, "-o" },
            new[] { "disasm" },
            new[] { "disasm", "dummy.mlbc", "--precision", "10" },
            new[] { "disasm", "dummy.mlbc", "-o" }
        ];

        foreach (string[] args in cases)
        {
            CliResult result = Invoke(args);

            Assert.Equal(2, result.ExitCode);
            Assert.Equal(string.Empty, result.Output);
            Assert.Contains("minilang:", result.Error);
        }
    }

    [Fact]
    public void Cli_FileErrorsReturn2()
    {
        using var temp = new TempDirectory();

        CliResult missingSource = Invoke(
            "run",
            temp.GetPath("missing.ml"));
        Assert.Equal(2, missingSource.ExitCode);
        Assert.Equal(string.Empty, missingSource.Output);
        Assert.Contains("无法读取", missingSource.Error);

        string invalidUtf8Path = temp.GetPath("invalid-utf8.ml");
        File.WriteAllBytes(
            invalidUtf8Path,
            new byte[] { 0xFF, 0xFE, 0x00, 0x41 });
        CliResult invalidUtf8 = Invoke("run", invalidUtf8Path);
        Assert.Equal(2, invalidUtf8.ExitCode);
        Assert.Equal(string.Empty, invalidUtf8.Output);
        Assert.Contains("UTF-8", invalidUtf8.Error);

        string sourcePath = CreateSource(
            temp,
            "print(1);",
            fileName: "valid.ml");
        string missingDirectoryOutput = Path.Combine(
            temp.Root,
            "missing-directory",
            "out.mlbc");
        CliResult unwritable = Invoke(
            "compile",
            sourcePath,
            "-o",
            missingDirectoryOutput);
        Assert.Equal(2, unwritable.ExitCode);
        Assert.Equal(string.Empty, unwritable.Output);
        Assert.Contains("无法写入", unwritable.Error);

        CliResult missingModule = Invoke(
            "exec",
            temp.GetPath("missing.mlbc"));
        Assert.Equal(2, missingModule.ExitCode);
        Assert.Equal(string.Empty, missingModule.Output);
        Assert.Contains("无法读取", missingModule.Error);

        CliResult missingAssembly = Invoke(
            "asm",
            temp.GetPath("missing.mlasm"),
            "-o",
            temp.GetPath("unused.mlbc"));
        Assert.Equal(2, missingAssembly.ExitCode);
        Assert.Equal(string.Empty, missingAssembly.Output);
        Assert.Contains("无法读取", missingAssembly.Error);
    }

    [Fact]
    public void Cli_HelpPrintsUsage()
    {
        CliResult result = Invoke("help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("minilang run", result.Output);
        Assert.Contains("minilang check", result.Output);
        Assert.Contains("minilang compile", result.Output);
        Assert.Contains("minilang exec", result.Output);
        Assert.Contains("minilang eval", result.Output);
        Assert.Contains("minilang asm", result.Output);
        Assert.Contains("minilang disasm", result.Output);
        Assert.Contains("--max-depth", result.Output);
        Assert.Contains("--max-stack", result.Output);
        Assert.Contains("--max-array-length", result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    private static CliResult Invoke(params string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        int exitCode = CliApplication.Run(args, output, error);
        return new CliResult(
            exitCode,
            output.ToString(),
            error.ToString());
    }

    private static string CreateSource(
        TempDirectory temp,
        string source,
        string fileName = "test.ml",
        bool withBom = false)
    {
        string path = temp.GetPath(fileName);
        File.WriteAllText(
            path,
            source,
            new UTF8Encoding(withBom));
        return path;
    }

    private static string Text(params string[] lines)
    {
        return string.Join("\n", lines) + "\n";
    }

    private readonly record struct CliResult(
        int ExitCode,
        string Output,
        string Error);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "MiniLangCliTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string GetPath(string fileName)
        {
            return Path.Combine(Root, fileName);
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
