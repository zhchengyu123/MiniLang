# MiniLang v2

[![MiniLang CI](https://github.com/zhchengyu123/MiniLang/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhchengyu123/MiniLang/actions/workflows/ci.yml)

MiniLang 是一个用于教学的 C# / .NET 10 编程语言与工具链项目，包含任意精度
数值库、固定宽度数值类型、用户定义 `struct`/`class`、数组、源语言编译器、
栈式虚拟机、`.mlasm` 汇编器/反汇编器和完整命令行工具。

```text
源码（.ml）
  │
  ▼
MiniLang.Compiler（词法、语法、类型检查、代码生成）
  │
  ▼
BytecodeModule（共享字节码模型）
  ├──────────────► MiniLang.Vm（栈式虚拟机）──► 程序输出
  │
  └──► BytecodeSerializer（.mlbc）◄──► 文本工具
                                         .mlasm ──Assembler──► .mlbc
                                         .mlbc  ──Disassembler──► .mlasm

MiniLang.Cli 把编译器、虚拟机、汇编器、反汇编器和文件 I/O 组合为
minilang 命令行工具。
```

## 功能概览

- **MiniLang.Numerics**：任意精度十进制实数（`real`）数值库，使用可配置
  有效数字精度和十进制舍入，支持 NaN、正负无穷大、开方和乘方。
- **MiniLang.Compiler**：将 `.ml` 源语言编译为字节码，支持函数、闭包、
  泛型函数、`Result<T>`/`error`、`defer`/`panic`/`recover`、递归、类型推导、
  数组、文件模块、用户定义的 `struct`/`class` 与实例方法、全局/局部作用域、
  控制流、短路逻辑、内置函数
  和调试信息。
- **固定宽度数值类型**：支持 `i8`..`i128`、`u8`..`u128`、`f32`、`f64`
  和 Unicode 标量 `char`，包含类型后缀字面量、显式转换、范围检查和
  字节码/汇编往返。
- **默认数值字面量**：不带后缀的整数是 `i32`，浮点数是 `f64`；需要
  `int`、`real` 或其他宽度时使用对应后缀（如 `42int`、`1.5real`）。
  内置数学函数仍只提供 `int`/`real` 重载，调用时请选择对应类型。
- **类型值与类型表达式**：`typeof(expr)` 返回静态类型的 `type` 类型值，
  可比较、打印和传递；也支持在类型标注中写 `typeof(expr)`；查询不会
  求值操作数。
- **函数类型与闭包**：支持 `fn(i32, i32) -> i32` 函数类型、命名函数值、
  匿名函数表达式、自动函数类型推导、内置函数值，以及按引用捕获并可逃逸
  的闭包。
- **函数重载**：用户函数可以按参数类型重载，调用时按实参类型解析；通过
  函数类型标注可以消歧重载函数值。
- **模块系统**：每个 `.ml` 文件是模块，支持文件开头 `import "路径";` 和
  `模块名.成员名` 访问；编译时合并所有模块，禁止循环导入，导入模块只能
  包含声明，全局初始化按依赖顺序执行。
- **泛型函数**：支持 `fn identity<T>(value: T) -> T` 形式的顶层泛型函数，
  通过实参类型或目标函数/返回类型推导类型实参，并在编译期单态化生成具体
  函数实例。
- **struct 与 class**：支持顶层 `struct`/`class` 声明、字段、实例方法、
  `this`、按字段顺序的 `new Type(...)` 构造和 `new Type()` 默认构造。
  `struct` 使用值复制语义，`class` 使用引用语义且可由 `null` 表示空引用；
  字段、方法与用户类型可用于参数、返回值、数组、`Result<T>`、函数类型和
  泛型函数类型实参。详见 [docs/language.md](docs/language.md) 5.8 节。
- **结果与错误**：内置 `Result<T>` 联合类型（`Ok(T)` / `Err(error)`）和
  `error` 值类型；支持 `ok`/`err`/`isOk`/`isErr`/`unwrap`/`unwrapError`/
  `errorMessage`，其中 `err` 从目标类型推导 `T`；Result 可以用于数组、
  函数类型和泛型函数的类型实参。
- **Go 风格异常处理**：支持 `defer`（后进先出、注册时求值目标和实参）、
  `panic("消息")` 和 `recover()`；新增带“无 panic”状态的 `panicValue` 类型
  和 `noPanic` 常量，可用 `==`/`!=` 比较；未恢复的 panic 会输出调用栈。
- **MiniLang.Vm**：执行字节码，支持显式调用帧、运行时类型/栈检查、
  全局/局部初始化检查、逐指令跟踪，以及最大执行步数、调用帧数和
  操作数栈大小限制；支持函数值间接调用和闭包环境；运行时错误会附带调用栈。
  支持 `defer`/`panic`/`recover` 的延迟调用展开与恢复。
- **数组**：支持一维可变长度数组 `T[]` 和固定长度数组 `[T; N]`、字面量、
  下标读写、引用语义、运行时边界检查，以及 `len`/`push`/`pop`/`insert`/
  `remove`/`clear`/`isEmpty`/`contains`/`indexOf`；固定长度数组的长度属于
  类型并受编译期约束；数组元素还可以是函数类型，写作
  `(fn(i32) -> i32)[]` 或 `[(fn(i32) -> i32); N]`，也可以是
  `Result<T>` 或 `panicValue`；单个数组长度受 VM 限制。
- **MiniLang.Core**：共享类型（含函数类型、`Result<T>`、`error`、
  `panicValue`、用户类型与内部引用类型）、值（含类型值、函数值、结果值、
  panic 值、struct 值、class 引用和 null 引用）、字节码模块、
  常量池、模块校验、`.mlbc` 序列化和内置函数目录。
- **MiniLang.Assembler / Disassembler**：`.mlasm` 两遍汇编和规范文本
  反汇编；支持标签、调试位置、符号解析、函数类型/函数值指令以及
  `.mlbc` 往返。
- **MiniLang.Cli**：`run`、`check`、`compile`、`exec`、`eval`、`asm`、
  `disasm`、`help`。

## 快速开始

需要 .NET 10 SDK。

```powershell
dotnet build MiniLang.slnx
dotnet test MiniLang.slnx
```

运行示例：

```powershell
dotnet run --project src/MiniLang.Cli -- run examples/hello.ml
dotnet run --project src/MiniLang.Cli -- run examples/fib.ml
dotnet run --project src/MiniLang.Cli -- run examples/fixed_types.ml
dotnet run --project src/MiniLang.Cli -- run examples/arrays.ml
dotnet run --project src/MiniLang.Cli -- run examples/fixed_arrays.ml
dotnet run --project src/MiniLang.Cli -- run examples/type_values.ml
dotnet run --project src/MiniLang.Cli -- run examples/functions.ml
dotnet run --project src/MiniLang.Cli -- run examples/closures.ml
dotnet run --project src/MiniLang.Cli -- run examples/function_arrays.ml
dotnet run --project src/MiniLang.Cli -- run examples/modules/main.ml
dotnet run --project src/MiniLang.Cli -- run examples/generics.ml
dotnet run --project src/MiniLang.Cli -- run examples/result.ml
dotnet run --project src/MiniLang.Cli -- run examples/exceptions.ml
dotnet run --project src/MiniLang.Cli -- run examples/structs_classes.ml
dotnet run --project src/MiniLang.Cli -- compile examples/numbers.ml -o numbers.mlbc
dotnet run --project src/MiniLang.Cli -- exec numbers.mlbc
dotnet run --project src/MiniLang.Cli -- disasm numbers.mlbc
dotnet run --project src/MiniLang.Cli -- eval "print(1 + 2);"
```

也可以直接执行构建输出（Windows 下为
`src/MiniLang.Cli/bin/Debug/net10.0/minilang.exe`）。

`.mlasm` 示例：

```powershell
dotnet run --project src/MiniLang.Cli -- asm examples/countdown.mlasm -o countdown.mlbc
dotnet run --project src/MiniLang.Cli -- exec countdown.mlbc
```

## 持续集成

仓库使用 GitHub Actions 工作流
[.github/workflows/ci.yml](.github/workflows/ci.yml)。在 `main` 分支推送、
提交 Pull Request 或手动触发时，它会在 Ubuntu 上安装 .NET 10 SDK 并执行
Release 构建和完整测试。

本仓库当前是公开仓库，可使用 GitHub 提供的免费标准运行器；如果仓库改为
私有，计费方式以 GitHub 当前规则为准。

## 工程结构

```text
MiniLang.slnx
Directory.Build.props
.github/
  workflows/ci.yml          GitHub Actions CI 工作流
src/
  MiniLang.Numerics/       任意精度十进制浮点数（real）数值库
  MiniLang.Core/           类型、值、字节码模块、常量池、序列化、校验、内置函数目录
  MiniLang.Compiler/       源语言前端编译器
  MiniLang.Vm/             栈式虚拟机
  MiniLang.Assembler/      .mlasm 汇编器
  MiniLang.Disassembler/   .mlbc 反汇编器
  MiniLang.Cli/            命令行工具（应用名 minilang）
tests/
  MiniLang.Tests/          xUnit 单元测试与端到端测试
docs/
  规范文档
examples/
  可执行示例
```

依赖方向：

```text
Compiler      ─┬─► Core ─► Numerics
Vm            ─┤
Assembler     ─┤
Disassembler  ─┘

Cli ─► Compiler + Vm + Assembler + Disassembler + Core + Numerics
```

`Compiler`、`Vm`、`Assembler` 和 `Disassembler` 都直接引用 `Core` 和
`Numerics`；`Cli` 直接引用全部六个源项目。`Compiler` 和 `Vm` 之间不能
相互引用；两者通过 `Core` 共享字节码模型。

## 命令行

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

程序输出写入标准输出，跟踪和诊断写入标准错误。`disasm` 未指定 `-o` 时
写到标准输出。退出码：`0` 成功，`1` 语言/汇编/字节码/运行时错误，`2`
用法或文件 I/O 错误。详细说明见 [docs/cli.md](docs/cli.md)。

## 文档

- [docs/language.md](docs/language.md)：源语言规范；
- [docs/bytecode.md](docs/bytecode.md)：`.mlbc` 格式、操作码和内置函数 ID；
- [docs/assembly.md](docs/assembly.md)：`.mlasm` 格式与规范输出；
- [docs/cli.md](docs/cli.md)：命令行、跟踪和退出码；
- [docs/architecture.md](docs/architecture.md)：编译器、虚拟机和测试代码结构；
- [examples/README.md](examples/README.md)：示例清单与预期输出。

## 测试

测试项目包含数值库、字节码序列化、编译器、VM、CLI、汇编/反汇编和示例
端到端测试。端到端测试覆盖：

- `.ml` 示例编译为 `.mlbc` 后由 VM 执行；
- `Compiler → .mlbc → Disassembler → Assembler → VM` 往返；
- 往返前后的模块字节、程序输出和运行时错误位置一致；
- 默认数值字面量、可变长度数组和固定长度数组的编译期/运行时约束；
- 一等类型值、`typeof` 类型表达式及其字节码/汇编往返；
- 函数类型、匿名函数、函数值间接调用和用户函数重载；
- `.mlasm` 的规范文本往返、BOM、注释、调试位置和错误定位。

## 当前状态

- [x] 阶段 0：多项目解决方案骨架、`Directory.Build.props`、xUnit 测试项目、依赖方向。
- [x] 阶段 1：`MiniLang.Numerics` 任意精度十进制浮点实现。
- [x] 阶段 2：`MiniLang.Core` 契约、字节码模块、序列化与校验。
- [x] 阶段 3：`MiniLang.Compiler` 前端实现。
- [x] 阶段 4：`MiniLang.Vm` 后端实现。
- [x] 阶段 5：`MiniLang.Cli` 与脚本文件流程。
- [x] 阶段 6：`MiniLang.Assembler` 与 `MiniLang.Disassembler`。
- [x] 阶段 7：测试、示例、文档与清理。
- [x] 后续扩展：一次性 `eval`、运行时调用栈、固定宽度整数、`f32`/`f64`
  和 `char`。
- [x] 后续扩展：结构类型表示与可变长度数组 `T[]`（第一版数组函数）。
- [x] 后续扩展：默认数值字面量 `i32`/`f64` 与固定长度数组 `[T; N]`。
- [x] 后续扩展：`typeof(expr)` 类型值与类型表达式。
- [x] 后续扩展：函数类型、闭包、函数类型数组、一等函数、用户函数重载、
  文件模块系统、泛型函数、`Result<T>`/`error` 以及
  `defer`/`panic`/`recover`。
- [x] 后续扩展：用户定义 `struct`/`class`、字段、实例方法、`this`、
  按字段顺序的 `new` 构造与默认构造、可空 class 引用、`null` 和
  值/引用语义。

当前已定稿范围包含一维可变长度数组和固定长度数组；嵌套数组/二维数组、
用户定义的联合类型或泛型类型、继承/接口/约束、静态成员、显式构造函数和
用户定义运算符尚未加入。`Result<T>` 是唯一内置泛型类型。当前 `struct`
方法接收者和 struct 字段写入有 [docs/language.md](docs/language.md) 5.8 节
所述的接收者限制；panic 恢复时按值 struct 返回类型也有 5.10 节限制。
其它虚拟机运行时错误（如数组越界、除零）仍按运行时错误终止，不进入
语言级 panic/defer 展开；`panicValue`
暂不支持读取消息的内建函数，只能与 `noPanic` 比较。`eval` 目前是一次性
命令行入口，不保留会话状态。
