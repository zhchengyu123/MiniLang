# MiniLang 文档

本目录收录 MiniLang v2 的规范文档：

| 文档 | 内容 |
| --- | --- |
| [language.md](language.md) | 源语言词法、语法、类型、用户 struct/class 与实例方法、数组、函数、模块、泛型、Result/error、异常处理、控制流、表达式、内置函数和运行时语义 |
| [bytecode.md](bytecode.md) | `.mlbc` 版本 1 二进制格式、结构类型编码、操作码、内置函数 ID 和调试段 |
| [assembly.md](assembly.md) | `.mlasm` 文本格式、数组类型与指令、伪指令、标签、调试位置和规范输出 |
| [cli.md](cli.md) | `minilang` 命令、选项、跟踪输出、退出码和文件编码 |
| [architecture.md](architecture.md) | 编译器、虚拟机、测试代码的职责划分与结构演进说明 |

相关入口：

- [仓库 README](../README.md)：项目结构、构建、测试和快速开始；
- [示例](../examples/README.md)：可执行的 `.ml` 与 `.mlasm` 示例；
- [tests/MiniLang.Tests](../tests/MiniLang.Tests)：单元测试和端到端测试。

当前实现的范围以本目录文档和测试为准。当前源语言开放一维可变长度数组
`T[]`、固定长度数组 `[T; N]`、函数类型数组、`typeof` 类型值和类型
表达式，以及顶层 `struct`/`class` 声明、字段、实例方法和 `new`/`null`；
嵌套数组/二维数组是后续扩展。函数类型、闭包、函数值（含内置函数值）、
用户函数重载、文件模块系统、泛型函数、`Result<T>`/`error` 以及
`defer`/`panic`/`recover` 已经开放。交互式 REPL 也是后续可选扩展；单次
`eval` 命令已由命令行工具提供。
