# MiniLang 命令行工具

`MiniLang.Cli` 构建后的应用名为 `minilang`。它只负责参数解析、文件 I/O
和调用库，不重新实现语言或字节码逻辑。

## 1. 构建与启动

在仓库根目录：

```powershell
dotnet build MiniLang.slnx
```

可以直接运行构建输出：

```powershell
src/MiniLang.Cli/bin/Debug/net10.0/minilang.exe help
```

或通过 SDK 启动（`--` 之后的参数传给 CLI）：

```powershell
dotnet run --project src/MiniLang.Cli -- help
```

## 2. 命令

```text
minilang run <script.ml> [--trace] [--precision N] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]
minilang check <script.ml> [--precision N]
minilang compile <script.ml> -o <out.mlbc> [--precision N]
minilang exec <out.mlbc> [--trace] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]
minilang eval <source> [--trace] [--precision N] [--max-steps N] [--max-depth N] [--max-stack N] [--max-array-length N]
minilang asm <file.mlasm> -o <out.mlbc>
minilang disasm <file.mlbc> [-o <out.mlasm>]
minilang help
```

选项可以放在位置参数之前或之后。需要值的选项使用下一个参数作为值，
例如 `--precision 10`；不支持 `--precision=10`。命令和选项区分大小写。
`--precision`、`--max-steps`、`--max-depth`、`--max-stack` 和
`--max-array-length` 的 N 必须是正整数。

`run`、`exec` 和 `eval` 的默认运行限额是：最多 10000000 条指令、最多 4096 个
调用帧（含入口函数）、最多 100000 个操作数栈值、单个数组最多 1000000 个
元素。限额通过 VM 的 `VmOptions` 生效，超过时报告运行时错误。

### 2.1 `run`

读取 `.ml` 源文件，编译为模块并立即执行。

- 默认精度 50；`--precision N` 只控制 `real` 的十进制精度，不影响
  `f32`/`f64`（默认浮点字面量是 `f64`；需要测试 `real` 精度时使用
  `1.5real` 这类字面量）；
- 编译时保留调试信息，使运行时错误可以报告源位置；
- `--trace` 把逐指令跟踪写入标准错误；
- `--max-steps N` 最多执行 N 条指令（默认 10000000），在执行第 N+1 条指令前停止；
- `--max-depth N` 设置最大调用帧数（默认 4096，包含入口函数）；
- `--max-stack N` 设置最大操作数栈元素数（默认 100000）；
- `--max-array-length N` 设置单个数组的最大元素数（默认 1000000）；
- 程序 `print` 的输出写入标准输出。
- 源文件中的 `import` 路径相对于该源文件所在目录解析；导入文件会一起
  编译进单个 `.mlbc` 模块。`eval` 没有源文件路径，其 `import` 路径相对于
  当前工作目录解析。

```powershell
minilang run examples/hello.ml
minilang run examples/fib.ml --precision 20
minilang run examples/control.ml --trace --max-steps 1000
minilang run examples/fib.ml --max-depth 512 --max-stack 4096
minilang run examples/arrays.ml --max-array-length 100
minilang run examples/fixed_arrays.ml
minilang run examples/type_values.ml
minilang run examples/functions.ml
minilang run examples/closures.ml
minilang run examples/function_arrays.ml
minilang run examples/modules/main.ml
minilang run examples/generics.ml
minilang run examples/result.ml
minilang run examples/exceptions.ml
minilang run examples/structs_classes.ml
```

### 2.2 `check`

编译并检查 `.ml` 源文件，不连接 VM，也不产生输出文件或标准输出。
成功时什么都不输出，退出码为 0；失败时错误写入标准错误。

```powershell
minilang check examples/fib.ml
minilang check examples/numbers.ml --precision 30
```

### 2.3 `compile`

把 `.ml` 源文件编译为 `.mlbc`。

```powershell
minilang compile examples/fib.ml -o fib.mlbc
minilang compile examples/numbers.ml --precision 30 -o numbers.mlbc
```

编译默认包含调试信息。成功时静默写入输出文件。

### 2.4 `exec`

读取并执行 `.mlbc`。模块精度、函数和调试信息全部来自文件本身；
`exec` 不接受 `--precision`。`--trace`、`--max-steps`、`--max-depth`、
`--max-stack` 和 `--max-array-length` 与 `run` 的含义相同，默认值也相同。

```powershell
minilang exec fib.mlbc
minilang exec fib.mlbc --trace
minilang exec while_true.mlbc --max-steps 10000
minilang exec fib.mlbc --max-depth 512 --max-stack 4096
```

### 2.5 `eval`

直接编译并执行命令行参数中的完整源代码。每次调用都是独立程序，不保存
全局变量、函数或 REPL 状态。`--precision`、`--trace`、`--max-steps`、
`--max-depth`、`--max-stack` 和 `--max-array-length` 的含义与 `run` 相同。

编译错误和运行时错误的文件位置使用 `<eval>:line:column`。

```powershell
minilang eval "print(1 + 2);"
minilang eval "fn square(x: i32) -> i32 { return x * x; } print(square(5));"
minilang eval "print(1.0 / 3.0);" --precision 10
```

### 2.6 `asm`

把 `.mlasm` 汇编为 `.mlbc`。模块精度来自 `.mlasm` 的 `.precision`
（省略时为 50），`asm` 不接受 `--precision`。

```powershell
minilang asm examples/countdown.mlasm -o countdown.mlbc
```

成功时静默。汇编错误按
`path:line:column: error: message` 输出。

### 2.7 `disasm`

读取 `.mlbc`，输出规范 `.mlasm` 文本。未指定 `-o` 时写到标准输出；
指定 `-o` 时写文件，成功时标准输出为空。

```powershell
minilang disasm fib.mlbc
minilang disasm fib.mlbc -o fib.mlasm
```

输出文件使用 UTF-8 无 BOM、LF 换行；文本格式见
[assembly.md](assembly.md)。`.mlbc` 读取失败时会报告格式/校验错误，
格式错误在可确定时包含字节偏移。

### 2.8 `help`

`help`、`--help` 和 `-h` 在作为第一个参数时输出帮助并返回 0。帮助文本
写入标准输出。

## 3. 流与退出码

- 标准输出：程序 `print` 输出；`disasm` 未指定 `-o` 时的 `.mlasm` 文本；
  `help` 帮助。
- 标准错误：跟踪输出、运行时错误、编译/汇编/字节码错误、用法错误和文件
  I/O 错误。

| 退出码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 1 | 编译、汇编、字节码格式/校验或运行时错误 |
| 2 | 命令行用法错误、文件读写/编码错误 |

语言错误的典型格式：

```text
examples/hello.ml:1:7: error: ...
```

汇编错误的格式相同。运行时错误在模块带调试信息时给出源文件位置；没有
调试信息时给出函数名和指令索引。要求值的选项缺少值、未知选项、参数值
不是正整数、缺少输入文件或 `-o` 等都属于用法错误。

运行时错误如果发生在函数调用中，消息还会附带调用栈（最近的调用在最前），
每个栈帧包含函数名、指令索引以及可用时的源码位置。默认最多显示 16 个
栈帧，更深的栈帧以“省略 N 个调用帧”提示；库调用者可通过
`VmRuntimeException.CallStack` 读取完整的结构化栈帧列表。

## 4. 跟踪输出

`--trace` 把每个执行指令写到标准错误，行格式为：

```text
[step 1] $script[0] push 0 | stack: []
[step 2] $script[1] call_builtin 0, 1 | stack: [int:1]
```

其中步骤从 1 开始，方括号内是当前函数名和指令索引，后半部分是执行该
指令之前的当前栈。跟踪输出不写入标准输出，因此可以与程序输出分开
重定向。`--max-steps` 的步数统计与跟踪中的步骤一致。

## 5. 文件编码与输出约定

- `.ml` 和 `.mlasm` 输入必须是 UTF-8，可带 UTF-8 BOM；
- `.mlbc` 是二进制文件，详见 [bytecode.md](bytecode.md)；
- `disasm -o` 写出的 `.mlasm` 固定使用 UTF-8 无 BOM 和 LF；
- `compile`/`asm` 写出的 `.mlbc` 由 `BytecodeSerializer` 生成，格式确定；
- 所有输出文件路径由 `-o` 指定，成功时不额外打印成功消息。

## 6. 示例

完整流程：

```powershell
# 源程序 -> 字节码 -> 反汇编 -> 重新汇编 -> 执行
minilang compile examples/hello.ml -o hello.mlbc
minilang disasm hello.mlbc -o hello.mlasm
minilang asm hello.mlasm -o hello-roundtrip.mlbc
minilang exec hello-roundtrip.mlbc
```

当前实现提供上述命令；交互式 REPL 不在本次范围内，属于后续可选扩展。
