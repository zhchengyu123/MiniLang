using System.IO;
using MiniLang.Cli;
using Xunit;

namespace MiniLang.Tests;

public sealed class ExamplesTests
{
    private static readonly (string FileName, string ExpectedOutput)[]
        SourceExamples =
    [
        (
            "hello.ml",
            "Hello, MiniLang!\ntrue\n3.14159\n"
        ),
        (
            "fib.ml",
            "55\n"
        ),
        (
            "numbers.ml",
            "1267650600228229401496703205376\n" +
            "1267650600228229401496703205377\n" +
            "0.3\n" +
            "0.25\n" +
            "3.0\n" +
            "2\n" +
            "7\n"
        ),
        (
            "control.ml",
            "16\n3\n2\n1\n"
        ),
        (
            "fixed_types.ml",
            "120\n127\n250\n1.5\n0.3333333333333333\n" +
            "A\nA\n127.0\n"
        ),
        (
            "arrays.ml",
            "3\n20\n40\n40\n3\n15\n15\n" +
            "true\n2\ntrue\n3\n"
        ),
        (
            "fixed_arrays.ml",
            "3\n20\n25\ntrue\n2\n2\n7\n0\n"
        ),
        (
            "type_values.ml",
            "[i32; 2]\ntrue\nf64\n40\ntype\n30\n"
        ),
        (
            "functions.ml",
            "5\n4.0\n5\n14\n9\n9\nfn(i32, i32) -> i32\n"
        ),
        (
            "closures.ml",
            "1\n2\n15\n3\n7\n"
        ),
        (
            "function_arrays.ml",
            "16\n2\ntrue\n1\n7\n3\n(fn(i32) -> i32)[]\n" +
            "[(fn(i32) -> i32); 2]\n16\n130\n14\n"
        ),
        (
            Path.Combine("modules", "main.ml"),
            "5\n13\n3\n14\n12\n9\n"
        ),
        (
            "generics.ml",
            "1\n1.5\ntrue\nhello\n11\n7\n0\n3\n4.0\n3.5\n42\n9\n"
        ),
        (
            "result.ml",
            "true\n5\ntrue\ndivision by zero\n-1\ntrue\ntrue\n5\ni32\n"
        ),
        (
            "exceptions.ml",
            "true\npanicValue\ntrue\nbefore panic\nrecovered\ndefer one\n" +
            "after\ncleanup\n5\n"
        )
    ];

    [Fact]
    public void Examples_SourceProgramsRunWithExpectedOutput()
    {
        string examples = Path.Combine(
            FindRepositoryRoot(),
            "examples");

        foreach ((string fileName, string expectedOutput) in
                 SourceExamples)
        {
            CliResult result = Invoke(
                "run",
                Path.Combine(examples, fileName));

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(expectedOutput, result.Output);
            Assert.Equal(string.Empty, result.Error);
        }
    }

    [Fact]
    public void Examples_CompilerDisassemblerAssemblerPipeline()
    {
        using var temp = new TempDirectory();
        string examples = Path.Combine(
            FindRepositoryRoot(),
            "examples");

        foreach ((string fileName, string expectedOutput) in
                 SourceExamples)
        {
            string sourcePath = Path.Combine(examples, fileName);
            string tempName = fileName
                .Replace('/', '_')
                .Replace('\\', '_');
            string compiledPath = temp.GetPath(
                tempName + ".compiled.mlbc");
            string textPath = temp.GetPath(
                tempName + ".disasm.mlasm");
            string reassembledPath = temp.GetPath(
                tempName + ".reassembled.mlbc");

            AssertSuccess(Invoke(
                "compile",
                sourcePath,
                "-o",
                compiledPath));
            AssertOutput(
                Invoke("exec", compiledPath),
                expectedOutput);
            AssertSuccess(Invoke(
                "disasm",
                compiledPath,
                "-o",
                textPath));
            AssertSuccess(Invoke(
                "asm",
                textPath,
                "-o",
                reassembledPath));
            AssertOutput(
                Invoke("exec", reassembledPath),
                expectedOutput);

            Assert.Equal(
                File.ReadAllBytes(compiledPath),
                File.ReadAllBytes(reassembledPath));
        }
    }

    [Fact]
    public void Examples_AssemblyProgramRunsAndRoundTrips()
    {
        using var temp = new TempDirectory();
        string textPath = Path.Combine(
            FindRepositoryRoot(),
            "examples",
            "countdown.mlasm");
        string compiledPath = temp.GetPath("countdown.mlbc");
        string disassemblyPath = temp.GetPath(
            "countdown.roundtrip.mlasm");
        string reassembledPath = temp.GetPath(
            "countdown.roundtrip.mlbc");
        const string expectedOutput = "3\n2\n1\n";

        AssertSuccess(Invoke(
            "asm",
            textPath,
            "-o",
            compiledPath));
        AssertOutput(
            Invoke("exec", compiledPath),
            expectedOutput);
        AssertSuccess(Invoke(
            "disasm",
            compiledPath,
            "-o",
            disassemblyPath));
        AssertSuccess(Invoke(
            "asm",
            disassemblyPath,
            "-o",
            reassembledPath));
        AssertOutput(
            Invoke("exec", reassembledPath),
            expectedOutput);

        Assert.Equal(
            File.ReadAllBytes(compiledPath),
            File.ReadAllBytes(reassembledPath));
    }

    private static void AssertSuccess(CliResult result)
    {
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
        Assert.Equal(string.Empty, result.Error);
    }

    private static void AssertOutput(
        CliResult result,
        string expectedOutput)
    {
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expectedOutput, result.Output);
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

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory =
            new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName,
                    "MiniLang.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "找不到包含 MiniLang.slnx 的仓库根目录。");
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
                "MiniLangExamplesTests_" +
                Guid.NewGuid().ToString("N"));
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
