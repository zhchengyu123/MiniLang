using System.IO;
using MiniLang.Compiler;
using MiniLang.Core.Bytecode;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

/// <summary>测试共用的编译、执行和错误断言辅助。</summary>
internal static class TestCompiler
{
    public const long DefaultMaxSteps = 200_000;

    public static BytecodeModule Compile(
        string source,
        string filePath = "test.ml",
        bool includeDebugInfo = false,
        int precision = 50)
    {
        return MiniLangCompiler.Compile(
            source,
            new CompileOptions
            {
                FilePath = filePath,
                IncludeDebugInfo = includeDebugInfo,
                Precision = precision
            });
    }

    public static CompileException CompileError(string source)
    {
        return Assert.Throws<CompileException>(
            () => Compile(source));
    }

    public static string Run(
        BytecodeModule module,
        long maxSteps = DefaultMaxSteps)
    {
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = maxSteps
            });
        vm.Execute();
        return output.ToString();
    }

    public static string Run(
        string source,
        int precision = 50,
        long maxSteps = DefaultMaxSteps)
    {
        return Run(
            Compile(source, precision: precision),
            maxSteps);
    }

    public static VmRuntimeException RunError(
        string source,
        int precision = 50,
        long maxSteps = DefaultMaxSteps)
    {
        BytecodeModule module = Compile(source, precision: precision);
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = TextWriter.Null,
                MaxSteps = maxSteps
            });
        return Assert.Throws<VmRuntimeException>(
            () => vm.Execute());
    }

    public static (string Output, VmRuntimeException Error)
        RunExpectingError(
        BytecodeModule module,
        long maxSteps = DefaultMaxSteps)
    {
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                MaxSteps = maxSteps
            });
        VmRuntimeException error =
            Assert.Throws<VmRuntimeException>(() => vm.Execute());
        return (output.ToString(), error);
    }
}

/// <summary>测试共用的临时工作目录。</summary>
internal sealed class TestWorkspace : IDisposable
{
    public TestWorkspace()
    {
        Root = Path.Combine(
            Path.GetTempPath(),
            "MiniLangTests_" + Guid.NewGuid().ToString("N"));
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
