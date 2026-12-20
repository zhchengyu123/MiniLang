using System.Globalization;
using System.Text;
using MiniLang.Assembler;
using MiniLang.Compiler;
using MiniLang.Core.Bytecode;
using MiniLang.Disassembler;
using MiniLang.Numerics;
using MiniLang.Vm;

namespace MiniLang.Cli;

/// <summary>
/// MiniLang 命令行应用的命令解析、文件 I/O 和退出码编排。
/// 语言实现位于 Compiler、Vm 与 Core 项目中。
/// </summary>
internal static class CliApplication
{
    private const int DefaultPrecision = RealContext.DefaultPrecision;

    private static readonly UTF8Encoding StrictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static int Run(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            if (args.Length == 0)
            {
                throw new CliUsageException("缺少命令。");
            }

            string command = args[0];

            if (command is "help" or "--help" or "-h")
            {
                if (args.Length > 1)
                {
                    throw new CliUsageException(
                        "help 命令不接受额外参数。");
                }

                PrintUsage(output);
                return 0;
            }

            return command switch
            {
                "run" => RunCommand(args, output, error),
                "eval" => EvalCommand(args, output, error),
                "check" => CheckCommand(args),
                "compile" => CompileCommand(args),
                "exec" => ExecCommand(args, output, error),
                "asm" => AsmCommand(args),
                "disasm" => DisasmCommand(args, output, error),
                _ => throw new CliUsageException(
                    "未知命令 '" + command + "'。")
            };
        }
        catch (CliUsageException exception)
        {
            error.WriteLine("minilang: " + exception.Message);
            error.WriteLine();
            PrintUsage(error);
            return 2;
        }
        catch (CliIoException exception)
        {
            error.WriteLine("minilang: " + exception.Message);
            return 2;
        }
        catch (IOException exception)
        {
            error.WriteLine("minilang: I/O 错误: " + exception.Message);
            return 2;
        }
        catch (DecoderFallbackException)
        {
            error.WriteLine("minilang: 输入文本不是有效的 UTF-8。");
            return 2;
        }
        catch (CompileException exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
        catch (AssemblyException exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
        catch (BytecodeException exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
        catch (VmRuntimeException exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
        catch (Exception exception)
        {
            error.WriteLine("minilang: 内部错误: " + exception.Message);
            return 1;
        }
    }

    private static int RunCommand(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        string? scriptPath = null;
        bool trace = false;
        int precision = DefaultPrecision;
        long maxSteps = VmOptions.DefaultMaxSteps;
        int maxCallDepth = VmOptions.DefaultMaxCallDepth;
        int maxOperandStack = VmOptions.DefaultMaxOperandStack;
        int maxArrayLength = VmOptions.DefaultMaxArrayLength;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "--trace":
                    trace = true;
                    break;

                case "--precision":
                    precision = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-steps":
                    maxSteps = ParsePositiveLong(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-depth":
                    maxCallDepth = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-stack":
                    maxOperandStack = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-array-length":
                    maxArrayLength = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "run 命令不支持选项 '" + argument + "'。");
                    }

                    if (scriptPath is not null)
                    {
                        throw new CliUsageException(
                            "run 命令只能指定一个 .ml 文件。");
                    }

                    scriptPath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(scriptPath))
        {
            throw new CliUsageException(
                "run 命令需要一个 .ml 文件。");
        }

        string source = ReadSourceFile(scriptPath);
        BytecodeModule module = CompileSource(
            source,
            scriptPath,
            precision);

        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                Trace = trace,
                TraceWriter = error,
                MaxSteps = maxSteps,
                MaxCallDepth = maxCallDepth,
                MaxOperandStack = maxOperandStack,
                MaxArrayLength = maxArrayLength
            });

        vm.Execute();
        return 0;
    }

    private static int EvalCommand(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        string? source = null;
        bool trace = false;
        int precision = DefaultPrecision;
        long maxSteps = VmOptions.DefaultMaxSteps;
        int maxCallDepth = VmOptions.DefaultMaxCallDepth;
        int maxOperandStack = VmOptions.DefaultMaxOperandStack;
        int maxArrayLength = VmOptions.DefaultMaxArrayLength;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "--trace":
                    trace = true;
                    break;

                case "--precision":
                    precision = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-steps":
                    maxSteps = ParsePositiveLong(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-depth":
                    maxCallDepth = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-stack":
                    maxOperandStack = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-array-length":
                    maxArrayLength = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "eval 命令不支持选项 '" + argument + "'。");
                    }

                    if (source is not null)
                    {
                        throw new CliUsageException(
                            "eval 命令只能指定一个源代码参数。");
                    }

                    source = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(source))
        {
            throw new CliUsageException(
                "eval 命令需要一个源代码参数。");
        }

        BytecodeModule module = CompileSource(
            source,
            "<eval>",
            precision);

        var vm = new VirtualMachine(
            module,
            new VmOptions
            {
                Output = output,
                Trace = trace,
                TraceWriter = error,
                MaxSteps = maxSteps,
                MaxCallDepth = maxCallDepth,
                MaxOperandStack = maxOperandStack,
                MaxArrayLength = maxArrayLength
            });

        vm.Execute();
        return 0;
    }

    private static int CheckCommand(string[] args)
    {
        string? scriptPath = null;
        int precision = DefaultPrecision;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "--precision":
                    precision = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "check 命令不支持选项 '" + argument + "'。");
                    }

                    if (scriptPath is not null)
                    {
                        throw new CliUsageException(
                            "check 命令只能指定一个 .ml 文件。");
                    }

                    scriptPath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(scriptPath))
        {
            throw new CliUsageException(
                "check 命令需要一个 .ml 文件。");
        }

        string source = ReadSourceFile(scriptPath);
        CompileSource(source, scriptPath, precision);
        return 0;
    }

    private static int CompileCommand(string[] args)
    {
        string? scriptPath = null;
        string? outputPath = null;
        int precision = DefaultPrecision;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "--precision":
                    precision = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "-o":
                    outputPath = NextValue(
                        args,
                        ref index,
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "compile 命令不支持选项 '" + argument + "'。");
                    }

                    if (scriptPath is not null)
                    {
                        throw new CliUsageException(
                            "compile 命令只能指定一个 .ml 文件。");
                    }

                    scriptPath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(scriptPath))
        {
            throw new CliUsageException(
                "compile 命令需要一个 .ml 文件。");
        }

        if (string.IsNullOrEmpty(outputPath))
        {
            throw new CliUsageException(
                "compile 命令需要 -o <out.mlbc>。");
        }

        string source = ReadSourceFile(scriptPath);
        BytecodeModule module = CompileSource(
            source,
            scriptPath,
            precision);

        byte[] bytes = BytecodeSerializer.Serialize(module);
        WriteBytecodeFile(outputPath, bytes);
        return 0;
    }

    private static int ExecCommand(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        string? modulePath = null;
        bool trace = false;
        long maxSteps = VmOptions.DefaultMaxSteps;
        int maxCallDepth = VmOptions.DefaultMaxCallDepth;
        int maxOperandStack = VmOptions.DefaultMaxOperandStack;
        int maxArrayLength = VmOptions.DefaultMaxArrayLength;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "--trace":
                    trace = true;
                    break;

                case "--max-steps":
                    maxSteps = ParsePositiveLong(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-depth":
                    maxCallDepth = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-stack":
                    maxOperandStack = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                case "--max-array-length":
                    maxArrayLength = ParsePositiveInt(
                        NextValue(args, ref index, argument),
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "exec 命令不支持选项 '" + argument + "'。");
                    }

                    if (modulePath is not null)
                    {
                        throw new CliUsageException(
                            "exec 命令只能指定一个 .mlbc 文件。");
                    }

                    modulePath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(modulePath))
        {
            throw new CliUsageException(
                "exec 命令需要一个 .mlbc 文件。");
        }

        if (!TryLoadModule(
                modulePath,
                error,
                out BytecodeModule? module))
        {
            return 1;
        }

        var vm = new VirtualMachine(
            module!,
            new VmOptions
            {
                Output = output,
                Trace = trace,
                TraceWriter = error,
                MaxSteps = maxSteps,
                MaxCallDepth = maxCallDepth,
                MaxOperandStack = maxOperandStack,
                MaxArrayLength = maxArrayLength
            });

        vm.Execute();
        return 0;
    }

    private static int AsmCommand(string[] args)
    {
        string? assemblyPath = null;
        string? outputPath = null;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "-o":
                    outputPath = NextValue(
                        args,
                        ref index,
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "asm 命令不支持选项 '" + argument + "'。");
                    }

                    if (assemblyPath is not null)
                    {
                        throw new CliUsageException(
                            "asm 命令只能指定一个 .mlasm 文件。");
                    }

                    assemblyPath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(assemblyPath))
        {
            throw new CliUsageException(
                "asm 命令需要一个 .mlasm 文件。");
        }

        if (string.IsNullOrEmpty(outputPath))
        {
            throw new CliUsageException(
                "asm 命令需要 -o <out.mlbc>。");
        }

        string source = ReadSourceFile(assemblyPath);
        BytecodeModule module = MiniLangAssembler.Assemble(
            source,
            new AssemblyOptions
            {
                FilePath = assemblyPath
            });

        byte[] bytes = BytecodeSerializer.Serialize(module);
        WriteBytecodeFile(outputPath, bytes);
        return 0;
    }

    private static int DisasmCommand(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        string? modulePath = null;
        string? outputPath = null;

        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];

            switch (argument)
            {
                case "-o":
                    outputPath = NextValue(
                        args,
                        ref index,
                        argument);
                    break;

                default:
                    if (IsOption(argument))
                    {
                        throw new CliUsageException(
                            "disasm 命令不支持选项 '" + argument + "'。");
                    }

                    if (modulePath is not null)
                    {
                        throw new CliUsageException(
                            "disasm 命令只能指定一个 .mlbc 文件。");
                    }

                    modulePath = argument;
                    break;
            }
        }

        if (string.IsNullOrEmpty(modulePath))
        {
            throw new CliUsageException(
                "disasm 命令需要一个 .mlbc 文件。");
        }

        if (outputPath is not null && outputPath.Length == 0)
        {
            throw new CliUsageException(
                "disasm 命令的 -o 需要一个输出路径。");
        }

        if (!TryLoadModule(
                modulePath,
                error,
                out BytecodeModule? module))
        {
            return 1;
        }

        string text = MiniLangDisassembler.Disassemble(module!);

        if (outputPath is null)
        {
            output.Write(text);
        }
        else
        {
            WriteTextFile(outputPath, text);
        }

        return 0;
    }

    private static bool TryLoadModule(
        string path,
        TextWriter error,
        out BytecodeModule? module)
    {
        byte[] bytes = ReadAllBytesFile(path);

        try
        {
            module = BytecodeSerializer.Deserialize(bytes);
            return true;
        }
        catch (BytecodeException exception)
        {
            error.WriteLine(path + ": " + exception.Message);
            module = null;
            return false;
        }
    }

    private static BytecodeModule CompileSource(
        string source,
        string path,
        int precision)
    {
        return MiniLangCompiler.Compile(
            source,
            new CompileOptions
            {
                FilePath = path,
                Precision = precision,
                IncludeDebugInfo = true
            });
    }

    private static string NextValue(
        string[] args,
        ref int index,
        string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new CliUsageException(
                "选项 " + option + " 需要一个值。");
        }

        index++;
        return args[index];
    }

    private static int ParsePositiveInt(
        string value,
        string option)
    {
        if (!int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int result) ||
            result <= 0)
        {
            throw new CliUsageException(
                "选项 " + option + " 需要一个正整数，实际值为 '" +
                value + "'。");
        }

        return result;
    }

    private static long ParsePositiveLong(
        string value,
        string option)
    {
        if (!long.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long result) ||
            result <= 0)
        {
            throw new CliUsageException(
                "选项 " + option + " 需要一个正整数，实际值为 '" +
                value + "'。");
        }

        return result;
    }

    private static bool IsOption(string argument)
    {
        return argument.Length > 0 && argument[0] == '-';
    }

    private static string ReadSourceFile(string path)
    {
        byte[] bytes = ReadAllBytesFile(path);
        int offset = 0;

        if (bytes.Length >= 3 &&
            bytes[0] == 0xEF &&
            bytes[1] == 0xBB &&
            bytes[2] == 0xBF)
        {
            offset = 3;
        }

        try
        {
            return StrictUtf8.GetString(
                bytes,
                offset,
                bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            throw new CliIoException(
                "文件 '" + path + "' 不是有效的 UTF-8 文本。");
        }
    }

    private static byte[] ReadAllBytesFile(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            NotSupportedException)
        {
            throw new CliIoException(
                "无法读取文件 '" + path + "'：" +
                exception.Message);
        }
    }

    private static void WriteBytecodeFile(
        string path,
        byte[] bytes)
    {
        try
        {
            File.WriteAllBytes(path, bytes);
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            NotSupportedException)
        {
            throw new CliIoException(
                "无法写入文件 '" + path + "'：" +
                exception.Message);
        }
    }

    private static void WriteTextFile(
        string path,
        string text)
    {
        try
        {
            File.WriteAllText(
                path,
                text,
                new UTF8Encoding(false));
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            NotSupportedException)
        {
            throw new CliIoException(
                "无法写入文件 '" + path + "'：" +
                exception.Message);
        }
    }

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("MiniLang v2 命令行工具");
        writer.WriteLine();
        writer.WriteLine("用法:");
        writer.WriteLine(
            "  minilang run <script.ml> [--trace] [--precision N] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]");
        writer.WriteLine(
            "  minilang check <script.ml> [--precision N]");
        writer.WriteLine(
            "  minilang compile <script.ml> -o <out.mlbc> [--precision N]");
        writer.WriteLine(
            "  minilang exec <out.mlbc> [--trace] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]");
        writer.WriteLine(
            "  minilang eval <source> [--trace] [--precision N] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]");
        writer.WriteLine(
            "  minilang asm <file.mlasm> -o <out.mlbc>");
        writer.WriteLine(
            "  minilang disasm <file.mlbc> [-o <out.mlasm>]");
        writer.WriteLine("  minilang help");
        writer.WriteLine();
        writer.WriteLine("选项:");
        writer.WriteLine(
            "  --precision N   real 的十进制精度（默认 50），不影响 f32/f64");
        writer.WriteLine(
            "  --trace         将逐指令执行跟踪写入标准错误");
        writer.WriteLine(
            "  --max-steps N   最多执行 N 条字节码指令（默认 10000000）");
        writer.WriteLine(
            "  --max-depth N   最大调用帧数，包含入口函数（默认 4096）");
        writer.WriteLine(
            "  --max-stack N   最大操作数栈元素数（默认 100000）");
        writer.WriteLine(
            "  --max-array-length N  单个数组最大元素数（默认 1000000）");
        writer.WriteLine(
            "  -o <path>       compile/asm 的输出 .mlbc 文件，或 disasm 的输出 .mlasm 文件");
        writer.WriteLine();
        writer.WriteLine(
            "disasm 未指定 -o 时，将规范 .mlasm 文本写入标准输出。");
        writer.WriteLine();
        writer.WriteLine(
            "eval 直接执行命令行参数中的完整源代码；每次调用都是独立程序，不保留状态。");
        writer.WriteLine();
        writer.WriteLine(
            "退出码: 0 成功，1 编译/汇编/字节码/运行时错误，2 用法或文件 I/O 错误。");
    }
}
