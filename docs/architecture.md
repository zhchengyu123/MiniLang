# MiniLang 代码结构

本文说明当前编译器、虚拟机和测试代码的主要职责划分，以及可以继续演进
的方向。语言语义和字节码格式分别见 [language.md](language.md) 和
[bytecode.md](bytecode.md)。

## 编译流水线

```text
MiniLangCompiler.Compile
  -> ModuleLoader（读取源文件、解析 import、构造依赖顺序）
  -> Binder（类型检查、符号绑定、重载解析、泛型实例化、调用图）
  -> CodeGenerator（生成 BytecodeModule）
```

模块加载（`Modules/ModuleLoader.cs`）和代码生成
（`CodeGeneration/CodeGenerator.cs`）仍是独立组件；Binder 负责的语义分析
部分按职责拆分在多个部分类文件中。

## 编译器目录

- `Diagnostics/CompilerDiagnostics.cs`
  - 统一创建 `CompileException`，格式化类型名；
  - 词法器、解析器、模块加载器和 Binder 共用该入口。
- `Semantics/Symbols.cs`
  - 函数、局部变量、全局变量符号；
  - `TypeSymbol`、`FieldSymbol` 表示用户 struct/class 及其字段；
  - 函数符号保存函数 ID、槽位、返回类型推断状态，以及实例方法的所属类型、
    方法声明和隐藏接收者信息。
- `Semantics/BindingContext.cs`
  - `FunctionContext`、`LocalScope`、`SlotAllocator`、`ReturnRecord`、
    `VariableAccess` 等函数体分析状态，以及实例方法的隐藏 `this` 参数。
- `Semantics/GenericBinding.cs`
  - `ModuleBinding`（含模块导出的函数、全局变量和用户类型）、
    `GenericFunctionTemplate`、`GenericVisibility`、
    `PendingGenericSpecialization` 等泛型绑定模型。
- `Semantics/CompilerIntrinsics.cs`
  - 数组、Result 和异常内建函数的统一登记表；
  - `SemanticReservedNames` 统一判断内置库函数和编译器内建函数的保留名。
- `Semantics/GenericSpecializer.cs`
  - 泛型函数模板的 AST 深拷贝与类型参数替换。
- `Semantics/Binder.*.cs`
  - `Binder.cs`：绑定状态、构造、入口流程、公共查询；
  - `Binder.Functions.cs`：函数准备、签名、函数体、递归检查；
  - `Binder.Declarations.cs`：全局/局部变量和参数类型；
  - `Binder.Statements.cs`：语句和 defer 语句；
  - `Binder.Expressions.cs`：表达式、数组字面量和字面量绑定；
  - `Binder.References.cs`：标识符引用、内置函数值和重载签名查询；
  - `Binder.Calls.cs`：函数调用、间接调用和实参绑定；
  - `Binder.Types.cs`：用户类型预声明、字段/方法签名解析、模块限定类型
    解析、struct 值循环检查、实例方法 FunctionSymbol 准备和方法体绑定；
  - `Binder.Members.cs`：字段访问、实例方法调用、`new`/`null`/`this`、
    方法实参和字段赋值绑定；
  - `Binder.Generics.cs`：泛型调用推导、类型统一和单态化登记；
  - `Binder.Intrinsics.cs`：数组/Result/异常内建函数的类型检查；
  - `Binder.Modules.cs`：模块成员可见性、导入解析和调用图；
  - `Binder.Validation.cs`：作用域、类型转换和公共校验工具。
- `CodeGeneration/CodeGenerator.cs`
  - 根据 Binder 写入 AST 的绑定注解生成字节码、常量、函数表和调试信息。

## 虚拟机目录

`VirtualMachine` 是部分类，执行状态和语义实现按职责拆分：

- `VirtualMachine.cs`：字段、构造、`Execute` 主循环和状态复位；
- `VirtualMachine.InstructionDispatch.cs`：指令分派和跳转；
- `VirtualMachine.Arithmetic.cs`：数值运算、比较、幂和类型转换；
- `VirtualMachine.Arrays.cs`：数组创建、下标和数组内建操作；
- `VirtualMachine.Results.cs`：`Result<T>`/`error` 相关指令；
- `VirtualMachine.RuntimeStack.cs`：局部变量、全局变量和操作数栈；
- `VirtualMachine.Calls.cs`：用户函数、内置函数、间接调用和返回；
- `VirtualMachine.Exceptions.cs`：defer 列表、panic 展开、recover 和默认值；
- `VirtualMachine.Objects.cs`：struct/class 构造、默认值、字段读写、
  null 访问 panic 检查和内部 struct 引用指令；
- `VirtualMachine.Diagnostics.cs`：跟踪输出、运行时错误和调用栈。

独立组件：

- `CallFrame.cs`：调用帧（函数、环境、栈基址、返回/展开/defer 状态）；
- `DeferredCall.cs`：延迟调用的函数值和实参；
- `PanicState.cs`：panic 值、源码位置和调用栈快照；
- `LanguagePanicException.cs`：VM 内部触发语言级展开的控制流异常。

## 测试目录

- `TestSupport.cs`
  - `TestCompiler`：编译、执行、错误断言辅助；
  - `TestWorkspace`：模块测试和示例测试共用的临时目录。
- 语义相关测试按主题拆分，例如 `GenericTests.cs`、`ResultTests.cs`、
  `ExceptionTests.cs`、`ModuleTests.cs`、`StructClassTests.cs`；
- `CompilerStructureTests.cs` 校验编译器内建表和保留名的唯一性。

## 当前边界

最近的结构拆分保持语言和字节码行为不变，主要目标是缩小单个文件、提取独立
组件和统一内建登记。当前用户类型由 Binder 在编译期解析字段布局和方法，
字节码只保存类型名、struct/class 标签和字段下标；方法编译为带隐藏接收者
参数的普通函数。仍有一些后续演进空间：

- AST 上仍保留绑定注解供代码生成读取；本次只统一了
  `CallExpression.Intrinsic` 的编译器内建注解，完整的独立 Bound AST 仍是
  后续可能的重构方向。
- `CompilerDiagnostics` 目前是统一的错误构造与类型名格式化入口，
  尚未引入批量诊断、错误码或诊断修复建议。
- `Binder.*.cs` 是同一 Binder 实例的部分类，按职责组织文件，但类型检查、
  重载解析和泛型推导仍共享 Binder 状态；若未来继续扩展语言，可再考虑把
  这些阶段提取成有明确输入/输出模型的服务。
- `ModuleLoader` 和 `CodeGenerator` 已经是独立类，后续可在需要时再按语句、
  表达式、数组和异常指令继续拆分。
- 用户类型的字段布局、方法表和默认值信息目前不由字节码序列化；进入
  运行时的默认值由编译器生成。若未来需要跨模块/跨工具共享完整类型布局，
  可以引入独立的类型元数据段。
