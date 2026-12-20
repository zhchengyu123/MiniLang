using System.IO;
using MiniLang.Assembler;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Disassembler;
using MiniLang.Vm;
using Xunit;

namespace MiniLang.Tests;

public sealed class AssemblerDisassemblerTests
{
    [Fact]
    public void Assembler_BuildsBasicModuleAndVmExecutesIt()
    {
        BytecodeModule module = Assemble(BasicSource);

        Assert.Equal(50, module.Precision);
        Assert.Equal(0, module.EntryFunctionId);
        Assert.Equal(2, module.Constants.Count);
        Assert.Equal(Value.FromInt(1), module.Constants[0]);
        Assert.Equal(Value.FromInt(2), module.Constants[1]);
        Assert.Single(module.Globals);
        Assert.Equal(
            new GlobalInfo("g", TypeRef.Int),
            module.Globals[0]);
        Assert.Null(module.DebugInfo);

        FunctionInfo function = Assert.Single(module.Functions);
        Assert.Equal("main", function.Name);
        Assert.Equal(TypeRef.Void, function.ReturnType);
        Assert.Equal(
            new Instruction(OpCode.Push, 0),
            function.Instructions[0]);
        Assert.Equal(
            new Instruction(OpCode.StoreLocal, 0),
            function.Instructions[1]);
        Assert.Equal(
            new Instruction(OpCode.LoadLocal, 0),
            function.Instructions[2]);
        Assert.Equal(
            new Instruction(OpCode.Push, 1),
            function.Instructions[3]);
        Assert.Equal(
            new Instruction(OpCode.Add),
            function.Instructions[4]);
        Assert.Equal(
            new Instruction(OpCode.InitGlobal, 0),
            function.Instructions[5]);
        Assert.Equal(
            new Instruction(OpCode.LoadGlobal, 0),
            function.Instructions[6]);
        Assert.Equal(
            new Instruction(
                OpCode.CallBuiltin,
                (int)BuiltinId.PrintInt,
                1),
            function.Instructions[7]);
        Assert.Equal(
            new Instruction(OpCode.ReturnVoid),
            function.Instructions[8]);

        Assert.Equal("3\n", Execute(module));
    }

    [Fact]
    public void Assembler_CanonicalTextRoundTrips()
    {
        Assert.Equal(BasicSource, Disassemble(Assemble(BasicSource)));
        Assert.Equal(DebugSource, Disassemble(Assemble(DebugSource)));
    }

    [Fact]
    public void Assembler_NormalizesNonCanonicalNamesCommentsAndLayout()
    {
        string source = Text(
            "; 汇编器应忽略注释和空白布局。",
            ".precision 20",
            ".entry main",
            ".file 0 \"sample.ml\"",
            ".const zero: int = 0",
            ".func main() -> void",
            ".local value: int",
            "start: ; 自定义标签",
            "push zero",
            "store_local value",
            "jump_if_false done",
            "jump start",
            "done:",
            "return_void",
            ".endfunc");

        string expected = Text(
            ".precision 20",
            ".entry main",
            ".file 0 \"sample.ml\"",
            "",
            ".const c0: int = 0",
            "",
            ".func main() -> void",
            "    .local value: int",
            "L0:",
            "    push c0",
            "    store_local value",
            "    jump_if_false L1",
            "    jump L0",
            "L1:",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);
        Assert.NotNull(module.DebugInfo);
        Assert.Equal(expected, Disassemble(module));
    }

    [Fact]
    public void Assembler_SupportedConstantsAndCanonicalStringEscapes()
    {
        string source = Text(
            ".precision 5",
            ".entry main",
            ".const r: real = 1.23456",
            ".const inf: real = +Infinity",
            ".const nan: real = NaN",
            ".const b: bool = true",
            ".const s: string = \"a\\nb\\u4F60\"",
            ".func main() -> void",
            "    return_void",
            ".endfunc");

        string expected = Text(
            ".precision 5",
            ".entry main",
            "",
            ".const c0: real = 1.2346",
            ".const c1: real = Infinity",
            ".const c2: real = NaN",
            ".const c3: bool = true",
            ".const c4: string = \"a\\u000Ab\\u4F60\"",
            "",
            ".func main() -> void",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);

        Assert.Null(module.DebugInfo);
        Assert.Equal(expected, Disassemble(module));
        Assert.True(module.Constants[1].AsReal().IsInfinity);
        Assert.True(module.Constants[2].AsReal().IsNaN);
        Assert.Equal(
            "a\nb\u4F60",
            module.Constants[4].AsString());
    }

    [Fact]
    public void Assembler_DebugInformationRoundTrips()
    {
        BytecodeModule module = Assemble(DebugSource);

        Assert.NotNull(module.DebugInfo);
        Assert.Equal(
            new[] { "sample.ml" },
            module.DebugInfo!.Files.ToArray());
        DebugSpan span = Assert.Single(
            module.DebugInfo.FunctionSpans[0]);
        Assert.Equal(
            new DebugSpan(0, 0, 1, 1, 0),
            span);
        Assert.Equal(DebugSource, Disassemble(module));
    }

    [Fact]
    public void Assembler_FileTableAndPathsAreCanonicalized()
    {
        string source = Text(
            ".precision 40",
            ".entry main",
            ".file 1 \"b.ml\"",
            ".file 0 \"C:\\\\src\\\\sample.ml\"",
            ".func main() -> void",
            "    .loc 0 1 1 0",
            "    return_void",
            ".endfunc");
        string expected = Text(
            ".precision 40",
            ".entry main",
            ".file 0 \"C:\\\\src\\\\sample.ml\"",
            ".file 1 \"b.ml\"",
            "",
            ".func main() -> void",
            "    .loc 0 1 1 0",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);

        Assert.NotNull(module.DebugInfo);
        Assert.Equal(
            new[] { @"C:\src\sample.ml", "b.ml" },
            module.DebugInfo!.Files.ToArray());
        Assert.Equal(expected, Disassemble(module));
    }

    [Fact]
    public void Assembler_UnusedLabelsAreNotStoredOrEmitted()
    {
        string source = Text(
            ".entry main",
            ".func main() -> void",
            "unused:",
            "    return_void",
            ".endfunc");
        string expected = Text(
            ".precision 50",
            ".entry main",
            "",
            ".func main() -> void",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);

        Assert.Equal(expected, Disassemble(module));
    }

    [Fact]
    public void Assembler_ResolvesForwardCallsAndNonFirstEntryFunction()
    {
        string source = Text(
            ".entry main",
            ".const c0: int = 5",
            ".func other() -> void",
            "    return_void",
            ".endfunc",
            ".func main() -> void",
            "    call helper, 0",
            "    call_builtin print_int, 1",
            "    return_void",
            ".endfunc",
            ".func helper() -> int",
            "    push c0",
            "    return",
            ".endfunc");

        BytecodeModule module = Assemble(source);

        Assert.Equal(1, module.EntryFunctionId);
        Assert.Equal(
            new[] { "other", "main", "helper" },
            module.Functions.Select(function => function.Name).ToArray());
        Assert.Equal(
            new Instruction(OpCode.Call, 2, 0),
            module.Functions[1].Instructions[0]);
        Assert.Equal(
            new Instruction(OpCode.CallBuiltin, 0, 1),
            module.Functions[1].Instructions[1]);
        Assert.Equal("5\n", Execute(module));
    }

    [Fact]
    public void Assembler_BomIsAccepted()
    {
        BytecodeModule plain = Assemble(BasicSource);
        BytecodeModule withBom = Assemble(
            "\uFEFF" + BasicSource);

        Assert.Equal(
            BytecodeSerializer.Serialize(plain),
            BytecodeSerializer.Serialize(withBom));
    }

    [Fact]
    public void CompilerDisassemblerAssemblerRoundTripPreservesModule()
    {
        const string source =
            """
            fn add(a: i32, b: i32) -> i32 {
                return a + b;
            }
            var g = add(1, 2);
            print(g);
            """;

        BytecodeModule compiled = MiniLangCompiler.Compile(
            source,
            new CompileOptions { FilePath = "roundtrip.ml" });
        string text = Disassemble(compiled);
        BytecodeModule reassembled = Assemble(text);

        Assert.Equal(compiled.Precision, reassembled.Precision);
        Assert.Equal(
            BytecodeSerializer.Serialize(compiled),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Contains(".func $script() -> void", text);
        Assert.Contains(
            ".func add(a: i32, b: i32) -> i32",
            text);
        Assert.Contains(".file 0 \"roundtrip.ml\"", text);
        Assert.Equal("3\n", Execute(compiled));
        Assert.Equal("3\n", Execute(reassembled));
    }

    [Fact]
    public void CompilerDisassemblerAssemblerRoundTripPreservesRuntimeLocations()
    {
        const string source =
            """
            var x = 0;
            print(1 / x);
            """;

        BytecodeModule compiled = MiniLangCompiler.Compile(
            source,
            new CompileOptions { FilePath = "runtime.ml" });
        BytecodeModule reassembled = Assemble(
            Disassemble(compiled));

        VmRuntimeException compiledError =
            Assert.Throws<VmRuntimeException>(
                () => Execute(compiled));
        VmRuntimeException reassembledError =
            Assert.Throws<VmRuntimeException>(
                () => Execute(reassembled));

        Assert.Equal(
            compiledError.Message,
            reassembledError.Message);
        Assert.Contains("runtime.ml", compiledError.Message);
        Assert.Contains("runtime error", compiledError.Message);
    }

    [Fact]
    public void Disassembler_OutputUsesLfAndHasNoTrailingSpaces()
    {
        BytecodeModule compiled = MiniLangCompiler.Compile(
            "print(1);",
            new CompileOptions { FilePath = "source.ml" });
        string text = Disassemble(compiled);

        Assert.DoesNotContain("\r", text);
        Assert.False(text.Contains('\uFEFF'));
        Assert.EndsWith("\n", text);

        foreach (string line in text.Split('\n'))
        {
            Assert.Equal(line.TrimEnd(), line);
        }
    }

    [Fact]
    public void Assembler_DoesNotPerformStaticStackTypeChecking()
    {
        string source = Text(
            ".entry main",
            ".const c0: int = 1",
            ".func main() -> void",
            "    push c0",
            "    jump_if_false done",
            "    return_void",
            "done:",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);
        Assert.Throws<VmRuntimeException>(() => Execute(module));
    }

    [Fact]
    public void Assembler_ErrorsHavePathLineColumnAndDoNotContinue()
    {
        AssertError(
            Text(".precision 50"),
            2,
            "缺少必需的 .entry");
        AssertError(
            Text(
                ".entry main",
                ".precision 50",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            ".precision 必须位于 .entry 之前");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    frobnicate",
                ".endfunc"),
            3,
            "未知的指令 'frobnicate'");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    push missing",
                "    pop",
                "    return_void",
                ".endfunc"),
            3,
            "未定义的常量 'missing'");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "end:",
                ".endfunc"),
            3,
            "标签后必须有指令");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    .loc 0 1 1 0",
                "    return_void",
                ".endfunc"),
            3,
            ".loc 需要先用 .file");
        AssertError(
            Text(
                ".entry main",
                ".file 0 \"a.ml\"",
                ".func main() -> void",
                "    .loc 0 1 1 0",
                "    .loc 0 1 1 0",
                "    return_void",
                ".endfunc"),
            5,
            "最多只能有一个 .loc");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    return_void",
                "    .local x: int",
                ".endfunc"),
            4,
            ".local 必须位于");
        AssertError(
            Text(
                ".entry main",
                ".const c: int = 1",
                ".const c: int = 2",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            3,
            "常量名 'c' 重复");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "x:",
                "x:",
                "    return_void",
                ".endfunc"),
            4,
            "标签 'x' 重复");
        AssertError(
            Text(
                ".entry main",
                ".func main(a: int) -> void",
                "    .local a: int",
                "    return_void",
                ".endfunc"),
            3,
            "局部变量或参数名 'a' 在函数内重复");
        AssertError(
            Text(
                ".entry main",
                ".func main(a: int) -> void",
                "    return_void",
                ".endfunc"),
            1,
            "入口函数必须没有参数");
        AssertError(
            Text(
                ".entry main",
                ".file 1 \"a.ml\"",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "调试文件 ID");
        AssertError(
            Text(
                ".entry main",
                ".const c0: int = 1",
                ".func f(a: int) -> int",
                "    load_local a",
                "    return",
                ".endfunc",
                ".func main() -> void",
                "    push c0",
                "    call f, 0",
                "    pop",
                "    return_void",
                ".endfunc"),
            9,
            "函数 'f' 需要 1 个参数");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    jump nowhere",
                "    return_void",
                ".endfunc"),
            3,
            "未定义的标签 'nowhere'");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    call_builtin print_int, 0",
                "    return_void",
                ".endfunc"),
            3,
            "内置函数 'print_int' 需要 1 个参数");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    return_void"),
            4,
            "函数缺少 .endfunc");
    }

    [Fact]
    public void Assembler_SupportsFixedWidthConstantsAndConvert()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            "",
            ".const small: i8 = -128",
            ".const big: u128 = 340282366920938463463374607431768211455",
            ".const single: f32 = 0.1",
            ".const zero: f64 = -0.0",
            ".const notNumber: f64 = NaN",
            ".const infinite: f32 = +Infinity",
            ".const letter: char = 65",
            "",
            ".global g: i32",
            "",
            ".func main() -> void",
            "    .local x: i32",
            "    push small",
            "    call_builtin print_i8, 1",
            "    push big",
            "    call_builtin print_u128, 1",
            "    push single",
            "    convert f64",
            "    call_builtin print_f64, 1",
            "    push zero",
            "    call_builtin print_f64, 1",
            "    push notNumber",
            "    call_builtin print_f64, 1",
            "    push infinite",
            "    call_builtin print_f32, 1",
            "    push letter",
            "    call_builtin print_char, 1",
            "    push small",
            "    convert i32",
            "    store_local x",
            "    load_local x",
            "    call_builtin print_i32, 1",
            "    return_void",
            ".endfunc");

        BytecodeModule module = Assemble(source);
        string disassembly = Disassemble(module);

        Assert.Equal(7, module.Constants.Count);
        Assert.Equal(TypeRef.I8, module.Constants[0].Type);
        Assert.Equal(Value.FromChar(65), module.Constants[6]);
        Assert.Equal(
            new[] { TypeRef.I32 },
            module.Functions[0].LocalTypes.ToArray());
        Assert.Contains(".const c0: i8 = -128", disassembly);
        Assert.Contains(
            ".const c1: u128 = 340282366920938463463374607431768211455",
            disassembly);
        Assert.Contains(".const c2: f32 = 0.1", disassembly);
        Assert.Contains(".const c3: f64 = -0.0", disassembly);
        Assert.Contains(".const c4: f64 = NaN", disassembly);
        Assert.Contains(".const c5: f32 = Infinity", disassembly);
        Assert.Contains(".const c6: char = 65", disassembly);
        Assert.Contains(".global g: i32", disassembly);
        Assert.Contains("convert f64", disassembly);
        Assert.Contains("convert i32", disassembly);
        Assert.Contains("call_builtin print_char, 1", disassembly);

        BytecodeModule reassembled = Assemble(disassembly);
        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal(
            "-128\n" +
            "340282366920938463463374607431768211455\n" +
            "0.10000000149011612\n" +
            "-0.0\n" +
            "NaN\n" +
            "Infinity\n" +
            "A\n" +
            "-128\n",
            Execute(module));
    }

    [Fact]
    public void Assembler_RejectsInvalidFixedWidthText()
    {
        AssertError(
            Text(
                ".entry main",
                ".const bad: i8 = 128",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "i8 常量超出范围");
        AssertError(
            Text(
                ".entry main",
                ".const bad: u8 = -1",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "u8 常量超出范围");
        AssertError(
            Text(
                ".entry main",
                ".const bad: char = 55296",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "char 常量必须是合法的 Unicode 标量码点");
        AssertError(
            Text(
                ".entry main",
                ".const bad: f32 = 1e50",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "f32 常量字面量无效或超出范围");
        AssertError(
            Text(
                ".entry main",
                ".const bad: f64 = 1e400",
                ".func main() -> void",
                "    return_void",
                ".endfunc"),
            2,
            "f64 常量字面量无效或超出范围");
        AssertError(
            Text(
                ".entry main",
                ".func main() -> void",
                "    convert bool",
                "    return_void",
                ".endfunc"),
            3,
            "convert 指令需要有效的目标类型");
    }

    [Fact]
    public void CompilerDisassemblerAssemblerRoundTripPreservesFixedWidthTypes()
    {
        const string source = """
            var a: i32 = 40i32;
            var b: u64 = 2u64;
            var c: f32 = 0.1f32;
            var d: f64 = 1.5f64;
            var ch: char = '文';
            var e: i32 = i32(a + 2i32);
            print(e);
            print(c);
            print(d);
            print(ch);
            """;
        BytecodeModule compiled = MiniLangCompiler.Compile(
            source,
            new CompileOptions { FilePath = "fixed.ml" });
        BytecodeModule reassembled = Assemble(Disassemble(compiled));

        Assert.Equal(
            BytecodeSerializer.Serialize(compiled),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal(
            "42\n0.1\n1.5\n文\n",
            Execute(compiled));
        Assert.Equal(
            Execute(compiled),
            Execute(reassembled));
    }

    [Fact]
    public void Assembler_ArrayTypesAndOpcodesRoundTrip()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            ".const one: i32 = 1",
            ".const two: i32 = 2",
            ".global values: i32[]",
            ".func main() -> void",
            "    .local local: i32[]",
            "    push one",
            "    push two",
            "    array_new i32, 2",
            "    store_local local",
            "    load_local local",
            "    push one",
            "    array_get",
            "    call_builtin print_i32, 1",
            "    load_local local",
            "    array_len",
            "    call_builtin print_int, 1",
            "    load_local local",
            "    push two",
            "    array_contains",
            "    call_builtin print_bool, 1",
            "    push one",
            "    push one",
            "    array_repeat i32",
            "    array_len",
            "    call_builtin print_int, 1",
            "    push one",
            "    push two",
            "    array_new i32, 2",
            "    init_global values",
            "    return_void",
            ".endfunc",
            ".func echo(values: i32[]) -> i32[]",
            "    load_local values",
            "    return",
            ".endfunc");
        BytecodeModule module = Assemble(source);
        TypeRef arrayType =
            TypeRef.DynamicArrayOf(TypeRef.I32);

        Assert.Equal(arrayType, module.Globals[0].Type);
        Assert.Equal(
            arrayType,
            module.Functions[0].LocalTypes[0]);
        Assert.Equal(
            arrayType,
            module.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            arrayType,
            module.Functions[1].ReturnType);
        Assert.Equal("2\n2\ntrue\n1\n", Execute(module));

        BytecodeModule reassembled =
            Assemble(Disassemble(module));

        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal("2\n2\ntrue\n1\n", Execute(reassembled));
    }

    [Fact]
    public void Assembler_FixedArrayTypesAndOpcodesRoundTrip()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            ".const one: i32 = 1",
            ".const two: i32 = 2",
            ".global values: [i32; 2]",
            ".func main() -> void",
            "    .local local: [i32; 2]",
            "    push one",
            "    push two",
            "    array_new_fixed i32, 2",
            "    store_local local",
            "    load_local local",
            "    push one",
            "    array_get",
            "    call_builtin print_i32, 1",
            "    load_local local",
            "    array_len",
            "    call_builtin print_int, 1",
            "    load_local local",
            "    push two",
            "    array_contains",
            "    call_builtin print_bool, 1",
            "    push one",
            "    array_repeat_fixed i32, 2",
            "    array_len",
            "    call_builtin print_int, 1",
            "    load_local local",
            "    init_global values",
            "    return_void",
            ".endfunc",
            ".func echo(values: [i32; 2]) -> [i32; 2]",
            "    load_local values",
            "    return",
            ".endfunc");
        BytecodeModule module = Assemble(source);
        TypeRef fixedType =
            TypeRef.FixedArrayOf(TypeRef.I32, 2);

        Assert.Equal(fixedType, module.Globals[0].Type);
        Assert.Equal(
            fixedType,
            module.Functions[0].LocalTypes[0]);
        Assert.Equal(
            fixedType,
            module.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            fixedType,
            module.Functions[1].ReturnType);
        Assert.Equal("2\n2\ntrue\n2\n", Execute(module));

        string disassembly = Disassemble(module);
        Assert.Contains(".global values: [i32; 2]", disassembly);
        Assert.Contains("array_new_fixed i32, 2", disassembly);
        Assert.Contains("array_repeat_fixed i32, 2", disassembly);

        BytecodeModule reassembled = Assemble(disassembly);

        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal("2\n2\ntrue\n2\n", Execute(reassembled));
    }

    [Fact]
    public void Assembler_TypeValuesAndMetaTypeRoundTrip()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            ".const c0: type = [i32; 2]",
            ".const c1: type = type",
            ".const c2: type = void",
            ".func main() -> void",
            "    push c0",
            "    call_builtin print_type, 1",
            "    push c1",
            "    call_builtin to_string_type, 1",
            "    call_builtin print_string, 1",
            "    push c2",
            "    call_builtin print_type, 1",
            "    return_void",
            ".endfunc",
            ".func echoType(value: type) -> type",
            "    load_local value",
            "    return",
            ".endfunc");
        BytecodeModule module = Assemble(source);

        Assert.Equal(TypeRef.Type, module.Constants[0].Type);
        Assert.Equal(
            Value.FromType(
                TypeRef.FixedArrayOf(TypeRef.I32, 2)),
            module.Constants[0]);
        Assert.Equal(Value.FromType(TypeRef.Type), module.Constants[1]);
        Assert.Equal(Value.FromType(TypeRef.Void), module.Constants[2]);
        Assert.Equal(
            TypeRef.Type,
            module.Functions[1].ParameterTypes[0]);
        Assert.Equal(
            TypeRef.Type,
            module.Functions[1].ReturnType);
        Assert.Equal("[i32; 2]\ntype\nvoid\n", Execute(module));

        string disassembly = Disassemble(module);
        Assert.Contains(".const c0: type = [i32; 2]", disassembly);
        Assert.Contains(".const c1: type = type", disassembly);
        Assert.Contains(".func echoType(value: type) -> type", disassembly);

        BytecodeModule reassembled = Assemble(disassembly);

        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal(
            "[i32; 2]\ntype\nvoid\n",
            Execute(reassembled));
    }

    [Fact]
    public void Assembler_FunctionTypesAndFunctionInstructionsRoundTrip()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            ".const t0: type = fn(i32, i32) -> i32",
            ".const c0: i32 = 12",
            ".const c1: i32 = 30",
            ".const c2: i32 = 7",
            ".global callback: fn(i32, i32) -> i32",
            ".func main() -> void",
            "    function_ref add",
            "    push c0",
            "    push c1",
            "    call_indirect 2",
            "    call_builtin print_i32, 1",
            "    builtin_ref print_i32",
            "    push c2",
            "    call_indirect 1",
            "    return_void",
            ".endfunc",
            ".func add(a: i32, b: i32) -> i32",
            "    load_local a",
            "    load_local b",
            "    add",
            "    return",
            ".endfunc",
            ".func apply(" +
            "callback: fn(i32, i32) -> i32, a: i32, b: i32) -> i32",
            "    load_local callback",
            "    load_local a",
            "    load_local b",
            "    call_indirect 2",
            "    return",
            ".endfunc",
            ".func identity(value: i32) -> i32",
            "    load_local value",
            "    return",
            ".endfunc",
            ".func make() -> fn(i32) -> i32",
            "    function_ref identity",
            "    return",
            ".endfunc");
        BytecodeModule module = Assemble(source);
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32, TypeRef.I32 },
            TypeRef.I32);

        Assert.Equal(TypeRef.Type, module.Constants[0].Type);
        Assert.Equal(functionType, module.Constants[0].AsType());
        Assert.Equal(functionType, module.Globals[0].Type);
        Assert.Equal(
            functionType,
            module.Functions[2].ParameterTypes[0]);
        Assert.Equal("42\n7\n", Execute(module));

        string disassembly = Disassemble(module);
        Assert.Contains(
            ".const c0: type = fn(i32, i32) -> i32",
            disassembly);
        Assert.Contains(
            "function_ref add",
            disassembly);
        Assert.Contains(
            "builtin_ref print_i32",
            disassembly);
        Assert.Contains(
            "call_indirect 2",
            disassembly);
        Assert.Contains(
            "fn(i32, i32) -> i32",
            disassembly);
        Assert.Contains(
            "-> fn(i32) -> i32",
            disassembly);

        BytecodeModule reassembled = Assemble(disassembly);

        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal("42\n7\n", Execute(reassembled));
    }

    [Fact]
    public void Assembler_FunctionTypeArraysRoundTrip()
    {
        string source = Text(
            ".precision 50",
            ".entry main",
            ".const t0: type = fn(i32) -> i32",
            ".const c0: i32 = 12",
            ".global operations: (fn(i32) -> i32)[]",
            ".global fixedOperations: [(fn(i32) -> i32); 2]",
            ".global repeated: (fn(i32) -> i32)[]",
            ".global fixedRepeated: [(fn(i32) -> i32); 2]",
            ".func main() -> void",
            "    array_new_type t0, 0",
            "    init_global operations",
            "    function_ref add",
            "    array_repeat_fixed_type t0, 2",
            "    init_global fixedOperations",
            "    function_ref add",
            "    push c0",
            "    array_repeat_type t0",
            "    init_global repeated",
            "    function_ref add",
            "    function_ref add",
            "    array_new_fixed_type t0, 2",
            "    init_global fixedRepeated",
            "    return_void",
            ".endfunc",
            ".func add(value: i32) -> i32",
            "    load_local value",
            "    return",
            ".endfunc");
        BytecodeModule module = Assemble(source);
        TypeRef functionType = TypeRef.FunctionTypeOf(
            new[] { TypeRef.I32 },
            TypeRef.I32);

        Assert.Equal(
            TypeRef.DynamicArrayOf(functionType),
            module.Globals[0].Type);
        Assert.Equal(
            TypeRef.FixedArrayOf(functionType, 2),
            module.Globals[1].Type);
        Assert.Equal(
            TypeRef.DynamicArrayOf(functionType),
            module.Globals[2].Type);
        Assert.Equal(
            TypeRef.FixedArrayOf(functionType, 2),
            module.Globals[3].Type);
        Assert.Equal(string.Empty, Execute(module));

        string disassembly = Disassemble(module);

        Assert.Contains(
            ".global operations: (fn(i32) -> i32)[]",
            disassembly);
        Assert.Contains(
            ".global fixedOperations: [(fn(i32) -> i32); 2]",
            disassembly);
        Assert.Contains("array_new_type", disassembly);
        Assert.Contains("array_repeat_type", disassembly);
        Assert.Contains("array_new_fixed_type", disassembly);
        Assert.Contains("array_repeat_fixed_type", disassembly);

        BytecodeModule reassembled = Assemble(disassembly);

        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(reassembled));
        Assert.Equal(string.Empty, Execute(reassembled));
    }

    [Fact]
    public void Assembler_RejectsInvalidArrayText()
    {
        string[][] invalidSources =
        [
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const values: i32[] = 1",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".global values: i32[][]",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    array_new void, 0",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    array_repeat void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    array_new i32, -1",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const values: [i32; 2] = 1",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".global values: [[i32; 2]; 3]",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    array_new_fixed void, 0",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    array_repeat_fixed i32, -1",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".global values: (fn(i32) -> i32)[][]",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".global values: (i32)[]",
                ".func main() -> void",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const value: i32 = 1",
                ".func main() -> void",
                "    array_new_type value, 1",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const values: type = i32[]",
                ".func main() -> void",
                "    array_new_type values, 1",
                "    return_void",
                ".endfunc"
            }
        ];

        foreach (string[] lines in invalidSources)
        {
            Assert.Throws<AssemblyException>(
                () => Assemble(Text(lines)));
        }
    }

    [Fact]
    public void Assembler_RejectsInvalidFunctionText()
    {
        string[][] invalidSources =
        [
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    function_ref missing",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    builtin_ref not_a_builtin",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    call_indirect -1",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    make_closure missing",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".func main() -> void",
                "    load_outer 1",
                "    return_void",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const c0: i32 = 1",
                ".func main(callback: fn(void) -> i32) -> i32",
                "    push c0",
                "    return",
                ".endfunc"
            },
            new[]
            {
                ".precision 50",
                ".entry main",
                ".const c0: i32 = 1",
                ".func main(callback: fn(i32)) -> i32",
                "    push c0",
                "    return",
                ".endfunc"
            }
        ];

        foreach (string[] lines in invalidSources)
        {
            Assert.Throws<AssemblyException>(
                () => Assemble(Text(lines)));
        }
    }

    private static BytecodeModule Assemble(string text)
    {
        return MiniLangAssembler.Assemble(
            text,
            new AssemblyOptions { FilePath = "test.mlasm" });
    }

    private static string Disassemble(BytecodeModule module)
    {
        return MiniLangDisassembler.Disassemble(module);
    }

    private static string Execute(BytecodeModule module)
    {
        var output = new StringWriter { NewLine = "\n" };
        var vm = new VirtualMachine(
            module,
            new VmOptions { Output = output });
        vm.Execute();
        return output.ToString();
    }

    private static void AssertError(
        string source,
        int expectedLine,
        string expectedMessage)
    {
        AssemblyException exception = Assert.Throws<AssemblyException>(
            () => MiniLangAssembler.Assemble(
                source,
                new AssemblyOptions
                {
                    FilePath = "error.mlasm"
                }));

        Assert.Equal("error.mlasm", exception.FilePath);
        Assert.Equal(expectedLine, exception.Line);
        Assert.True(exception.Column > 0);
        Assert.Contains(expectedMessage, exception.ErrorMessage);
        Assert.StartsWith(
            "error.mlasm:" + expectedLine + ":",
            exception.Message);
        Assert.Contains(": error: ", exception.Message);
    }

    private static string Text(params string[] lines)
    {
        return string.Join("\n", lines) + "\n";
    }

    private static readonly string BasicSource = Text(
        ".precision 50",
        ".entry main",
        "",
        ".const c0: int = 1",
        ".const c1: int = 2",
        "",
        ".global g: int",
        "",
        ".func main() -> void",
        "    .local x: int",
        "    push c0",
        "    store_local x",
        "    load_local x",
        "    push c1",
        "    add",
        "    init_global g",
        "    load_global g",
        "    call_builtin print_int, 1",
        "    return_void",
        ".endfunc");

    private static readonly string DebugSource = Text(
        ".precision 20",
        ".entry main",
        ".file 0 \"sample.ml\"",
        "",
        ".const c0: int = 0",
        "",
        ".func main() -> void",
        "    .local x: int",
        "L0:",
        "    .loc 0 1 1 0",
        "    push c0",
        "    store_local x",
        "    load_local x",
        "    jump_if_false L1",
        "    jump L0",
        "L1:",
        "    return_void",
        ".endfunc");
}
