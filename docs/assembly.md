# MiniLang `.mlasm` 汇编格式

`.mlasm` 是 MiniLang 字节码的文本表示，由
[MiniLangAssembler](../src/MiniLang.Assembler/MiniLangAssembler.cs)
汇编为 `.mlbc`，由
[MiniLangDisassembler](../src/MiniLang.Disassembler/MiniLangDisassembler.cs)
反汇编生成。它不是源语言：没有类型推导、变量初始化语法或隐式转换。

- 输入：UTF-8，可带 UTF-8 BOM。
- 注释：分号 `;` 到行尾。字符串中的分号不是注释。
- 空白：空格、制表符和空行可自由使用；标签和指令必须各自独占一行。
- 标识符：首字符为 Unicode 字母、`_` 或 `$`，后续为字母、数字、`_` 或
  `$`；区分大小写。与源语言不同，汇编标识符允许 `$`。
- 指令助记符和伪指令区分大小写，必须使用小写形式。
- 汇编错误格式：`path:line:column: error: message`。遇到第一个错误就停止。

## 1. 文件结构

一个 `.mlasm` 文件按顺序包含：

1. 可选的 `.precision`；
2. 必需的 `.entry`；
3. 零个或多个 `.file`；
4. 零个或多个 `.type`；
5. 零个或多个 `.const` / `.global`；
6. 一个或多个 `.func ... .endfunc` 函数块。

`.precision` 如果出现，必须在 `.entry` 之前且最多一次；`.entry` 必须出现
恰好一次。`.file` 只能出现在 `.entry` 之后、任何 `.const`/`.global`/
`.func` 之前。`.type` 必须位于第一个 `.func` 之前；规范输出把它们放在
`.file` 之后、`.const` 之前。`.const` 和 `.global` 只能出现在第一个
`.func` 之前；两者之间可以任意交错。

函数可以依次声明多个；第一个函数开始后不能再出现 `.const`/`.global`。
`.func` 不能嵌套，每个 `.func` 必须有匹配的 `.endfunc`。

### 1.1 `.precision`

```text
.precision 50
```

设置模块的实数精度（有效十进制数字位数），必须为正整数，默认 50。
该精度只影响 `real`，不影响 `f32`/`f64`。

### 1.2 `.entry`

```text
.entry main
```

指定入口函数。入口函数必须在函数表中存在、没有参数并返回 `void`；它不必
是函数表中的第一个函数。

### 1.3 `.file`

```text
.file 0 "sample.ml"
```

声明调试文件表。`id` 从 0 开始，所有 `.file` 的 ID 必须恰好覆盖
`0..n-1` 且不能重复；声明顺序不必等于 ID 顺序，规范输出按 ID 升序排列。
路径使用与字符串常量相同的双引号转义规则。只有声明了 `.file` 的模块才有
调试信息；调试信息存在时至少有一个文件。由带 `import` 的源程序合并而来
的模块可以有多个 `.file`：入口文件通常是 ID 0，随后是被导入文件；每个
指令的 `.loc` 文件 ID 指向该指令所在源文件。`.mlasm` 本身没有 `import`
指令，模块合并后的函数和全局名直接使用内部名。

### 1.3.1 `.type`

用户类型名必须在汇编文本中先声明其种类；字节码的类型标签区分 `struct`
和 `class`，但汇编类型语法只写类型名：

```text
.type Point struct
.type Person class
.type shapes.Point struct
```

- 类型名可以是简单标识符或 `module.Type` 形式（模块限定名只允许一个 `.`）。
- 同一个类型名在汇编文件中只能声明一次；未声明的用户类型出现在类型位置
  或 `.const` 的类型值中会报错。
- `.type` 只声明名称和种类，不声明字段或方法。字段名、字段类型布局和方法
  表在字节码中不保存；字段访问由编译器降为字段下标，`.type` 只用于让
  汇编器重建类型标签。
- 反汇编器会收集模块中出现的所有用户类型，在 `.file` 之后按名称排序输出
  `.type` 行，因此编译器产出的 `.mlbc` 经过反汇编后可以再次汇编。

### 1.4 `.const`

```text
.const c0: int = 42
.const r: real = 1.5
.const small: i8 = -128
.const big: u128 = 340282366920938463463374607431768211455
.const single: f32 = 0.1
.const letter: char = 65
.const ok: bool = true
.const message: string = "hello"
.const meta: type = [i32; 2]
.const metaType: type = type
.const voidType: type = void
.const callbackType: type = fn(i32, i32) -> i32
.const resultType: type = Result<i32>
```

每个 `.const` 向常量池追加一个条目，**不进行去重**。常量名只在汇编文本中
使用，不写入模块；反汇编时会按池顺序重新命名为 `c0`、`c1` 等。常量名在
常量命名空间中唯一。

`Result<T>`、`error` 和 `panicValue` 只能以类型值常量的形式出现（例如
`.const resultType: type = Result<i32>`）；它们对应的运行时值不能直接写成
常量池常量。

类型与字面量：

- `int`：任意十进制整数，可带 `+` 或 `-`；不允许小数点或指数；
- `real`：整数、小数点形式、指数形式，或 `NaN`、`Infinity`、
  `+Infinity`、`-Infinity`；按模块精度舍入；
- 固定宽度整数（`i8`..`i128`、`u8`..`u128`）：十进制整数，可带 `+`
  或 `-`，必须落在类型范围内；
- `f32`/`f64`：十进制整数、小数点形式、指数形式，或 `NaN`、`Infinity`、
  `+Infinity`、`-Infinity`；按 IEEE 754 单精度/双精度解析，溢出报错；
- `char`：十进制 Unicode 标量码点（例如 `65` 表示 `'A'`），必须是合法
  标量值；汇编文本和反汇编输出都使用码点形式，而不是字符字面量；
- `bool`：`true` 或 `false`；
- `string`：双引号字符串，支持 `\"`、`\\`、`\n`、`\r`、`\t`、`\uXXXX`。
- `type`：一个类型名或类型语法，例如 `i32`、`i32[]`、`[i32; 2]`、
  `fn(i32) -> i32`、`(fn(i32) -> i32)[]`、`Result<i32>`、`Point`、`type`；
  类型值可以表示 `void`、数组、函数类型、`Result<T>`、`error`、
  `panicValue`、`.type` 声明的用户类型和 `type` 自身。

数组类型记作 `T[]`（可变长度）或 `[T; N]`（固定长度，例如 `[i32; 2]`）；
函数类型作为数组元素时必须写作 `(fn(...) -> ...)[]` 或
`[(fn(...) -> ...); N]`；`Result<T>` 数组写作 `Result<T>[]` 或
`[Result<T>; N]`；用户类型数组写作 `Point[]` 或 `[Point; N]`。
数组本身是运行时值，不能用于 `.const`；类型值常量可以
表示数组、函数类型、`Result<T>`、`error`、`panicValue` 和用户类型。
可变长度数组由 `array_new` /
`array_repeat` 创建，固定长度数组由 `array_new_fixed` /
`array_repeat_fixed` 创建（仅标量元素类型）；函数元素数组和 `Result<T>`
元素数组、用户类型元素数组使用
`array_new_type` / `array_repeat_type` / `array_new_fixed_type` /
`array_repeat_fixed_type`，第一个操作数是 `.const` 中表示元素类型的
`type` 值常量。用户类型元素数组的元素类型必须是 `.type` 声明的类型名。
嵌套数组类型尚未开放。
固定长度类型 `[T; N]` 中的分号属于类型语法；它位于方括号内，不会被当作
行注释。

函数类型记作 `fn(T1, T2) -> R`，参数类型不能是 `void`，返回类型可以是
`void`；参数和返回类型可以嵌套函数类型。函数类型可用作全局变量、函数
参数、局部变量、返回类型、数组元素类型和类型值常量；参数和返回类型
也可以使用 `.type` 声明的用户类型。

`push` 只接受常量名，不能直接写立即数：

```text
push c0
```

### 1.5 `.global`

```text
.global counter: int
```

按声明顺序建立全局槽。全局变量名必须唯一，类型必须是任意值类型
（不能是 `void`，可以是数组、函数类型或 `type`）；全局变量没有初始值，运行时由
`init_global` 初始化。导入模块的全局变量使用 `模块名$变量名` 形式的
  内部名，入口模块全局变量保持原名。类型可以是 `Result<T>`、`error` 或
  `panicValue`、用户类型、数组或函数类型；用户类型必须在 `.type` 中声明。

### 1.6 `.func` / `.local` / `.endfunc`

```text
.func add(a: int, b: int) -> int
    .local temp: int
    ...
.endfunc
```

- 函数名、参数名/类型和返回类型必须全部显式写出。
- 参数按从左到右先占槽，`.local` 按声明顺序随后占槽。
- 参数与局部变量不能同名；模块函数名不能重复（源语言重载由编译器改写为
  唯一内部名）。
- 返回类型可以是 `void`；参数和局部变量类型不能是 `void`。
- 参数、局部变量和返回类型可以是数组类型，例如 `values: i32[]`；
  也支持固定长度数组，例如 `values: [i32; 2]`；数组元素可以是标量类型
  、`Result<T>` 或括号包裹的函数类型，例如 `(fn(i32) -> i32)[]`、
  `Result<i32>[]`，当前不支持嵌套数组。
- 参数和返回类型也可以是函数类型，例如
  `.func apply(callback: fn(i32, i32) -> i32) -> void`；函数类型参数不能是
  `void`。
- 参数、局部变量和返回类型也可以使用 `.type` 声明的用户类型；数组元素
  可以是用户类型。内部引用类型写作 `&Type`，其中 `Type` 必须是 `.type`
  声明的 `struct` 类型；该类型只用于 struct 实例方法的隐藏接收者参数，源语言不开放
  `&Type` 语法。
- 模块函数名必须唯一。入口模块的重载函数使用 `add$1`、`add$2` 这样的
  内部名称；导入模块的函数使用 `模块名$函数名`（重载时再加 `$1`、`$2`
  后缀）；泛型函数实例使用 `name$gN`（导入模块为 `模块名$name$gN`）；
  匿名函数使用 `$fnN` 名称。泛型模板本身不会输出，只输出具体实例化后的
  普通函数。汇编文本不执行源语言泛型实例化、重载或模块解析，而是直接按
  这些唯一模块函数名调用和引用。用户类型的实例方法编译成普通函数，内部名
  为 `$method$` 加类型前缀再加 `$方法名`（模块类型前缀中的 `.` 替换为
  `$`），并把隐藏接收者放在参数表第一位：class 方法接收者参数类型为所属
  class，struct 方法接收者参数类型为 `&Type`。例如：
  `.func $method$Point$move(this: &Point, dx: i32) -> void`。
- `.local` 必须出现在第一个标签、第一个 `.loc` 或第一条指令之前。
- 每个函数至少需要一条指令。
- 函数体内不能出现其他 `.func`，也不能出现 `.precision`/`.entry`/`.file`/
  `.const`/`.global`。

### 1.7 标签

标签单独占一行：

```text
loop:
    load_local i
    ...
    jump loop
```

- 标签在函数内唯一，作用域限于当前函数；
- 可以前向或后向引用；
- 标签指向下一条实际指令，`.loc` 可以出现在标签和指令之间；
- 标签后必须有指令（不能停在 `.endfunc` 或文件末尾）；
- 未被引用的标签不会写入模块，反汇编时也不会输出。

### 1.8 `.loc` 调试位置

```text
.loc 0 12 5 123
```

格式为 `.loc fileId line column offset`：

- `fileId` 必须是 `.file` 文件表中的有效 ID；
- `line` 和 `column` 从 1 开始，`offset` 从 0 开始；
- 绑定到下一条指令；
- 同一指令最多一个 `.loc`；即使中间夹着标签，连续两个 `.loc` 仍然报错；
- `.loc` 后必须有一条指令，不能停在 `.endfunc` 前；
- 没有 `.file` 时不能使用 `.loc`。

## 2. 指令格式

每条指令独占一行，操作码之后的操作数使用空格分隔；多操作数使用逗号：

```text
push c0
load_local x
jump L0
jump_if_false L1
call add, 2
call_builtin print_int, 1
return_void
```

操作数形式：

| 指令 | 操作数 | 说明 |
| --- | --- | --- |
| `push` | 常量名 | 压入对应常量 |
| `pop`、`dup` | 无 | 栈操作 |
| `load_local`、`store_local` | 局部变量名 | 槽索引由参数/局部变量声明解析 |
| `load_global`、`store_global`、`init_global` | 全局变量名 | 全局槽索引 |
| `add`、`sub`、`mul`、`div`、`mod`、`neg`、`pow` | 无 | 数值运算 |
| `eq`、`ne`、`lt`、`le`、`gt`、`ge` | 无 | 比较 |
| `not`、`i2r` | 无 | 布尔非、int 转 real |
| `convert` | 类型名 | 显式类型转换，例如 `convert i32`、`convert char`、`convert error` |
| `array_new` | 元素类型名, 元素数量 | 创建可变长度数组；先按顺序压入元素，再执行指令 |
| `array_repeat` | 元素类型名 | 创建重复元素数组；先压入元素，再压入重复数量 |
| `array_new_fixed` | 元素类型名, 固定长度 | 创建固定长度数组；先按顺序压入元素，再执行指令 |
| `array_repeat_fixed` | 元素类型名, 固定长度 | 创建重复元素固定长度数组；先压入元素，再执行指令 |
| `array_new_type` | 类型常量名, 元素数量 | 按 `type` 值常量创建可变长度数组 |
| `array_repeat_type` | 类型常量名 | 按 `type` 值常量创建重复元素数组；先压入元素和数量 |
| `array_new_fixed_type` | 类型常量名, 固定长度 | 按 `type` 值常量创建固定长度数组 |
| `array_repeat_fixed_type` | 类型常量名, 固定长度 | 按 `type` 值常量创建重复元素固定数组 |
| `array_len`、`array_get`、`array_set`、`array_push`、`array_pop`、`array_insert`、`array_remove`、`array_clear`、`array_is_empty`、`array_contains`、`array_index_of` | 无 | 数组操作；栈效果见 [bytecode.md](bytecode.md) |
| `jump`、`jump_if_false` | 标签名 | 目标为函数内指令索引 |
| `call` | 函数名, 参数数量 | 目标函数必须存在，数量必须匹配 |
| `call_builtin` | 内置符号名, 参数数量 | 符号和数量必须匹配 |
| `function_ref` | 函数名 | 压入用户函数值；函数名是模块函数名 |
| `builtin_ref` | 内置符号名 | 压入内置函数值 |
| `call_indirect` | 实参数量 | 弹出函数值和实参并调用 |
| `defer` | 实参数量 | 弹出函数值和实参，注册到当前调用帧的延迟列表 |
| `panic` | 无 | 弹出 string 并触发语言级 panic |
| `recover`、`no_panic` | 无 | 压入 panicValue 或 noPanic |
| `result_ok` | 无 | 把栈顶值包装为 Result.Ok |
| `result_err` | Result 类型常量名 | 把栈顶 error 包装为 Result.Err |
| `result_is_ok`、`result_is_err`、`result_unwrap`、`result_unwrap_error`、`error_message` | 无 | Result/error 操作 |
| `make_closure` | 函数名 | 创建闭包并捕获当前环境；函数名是模块函数名 |
| `load_outer` | 父环境深度, 槽索引 | 读取外层环境中的变量；两个操作数均为非负十进制整数 |
| `store_outer` | 父环境深度, 槽索引 | 写入外层环境中的变量；两个操作数均为非负十进制整数 |
| `new_object` | 类型常量名, 字段数量 | 按 `type` 值常量创建 struct/class 实例 |
| `default_value` | 类型常量名 | 压入指定类型的默认值 |
| `check_not_null` | 无 | 检查栈顶 class 引用非 null；null 时触发语言级 panic |
| `load_field` | 字段下标 | 读取 struct/class 字段；下标为非负整数 |
| `store_field` | 字段下标 | 写入 class 字段；下标为非负整数 |
| `set_struct_field` | 字段下标 | 复制 struct 并替换字段；下标为非负整数 |
| `load_reference` | 无 | 解引用内部 struct 引用 |
| `set_reference_field` | 字段下标 | 通过内部引用替换 struct 字段；下标为非负整数 |
| `reference_local`、`reference_global` | 局部变量名 / 全局变量名 | 创建指向变量槽的 struct 引用 |
| `reference_outer` | 父环境深度, 槽索引 | 创建指向外层变量槽的 struct 引用；两个操作数均为非负十进制整数 |
| `return`、`return_void` | 无 | 函数返回 |

内置符号名与 ID 的完整对应表见 [bytecode.md](bytecode.md)，例如
`print_int`、`print_i32`、`print_f64`、`print_char`、`abs_real`、
`sqrt_real`、`to_string_int`、`to_string_char`、`print_type`、
`to_string_type`。

汇编器不进行静态栈类型检查。符号、索引、调用数量和内置符号会在第二遍
解析；栈形状和实际类型由 VM 在运行时检查。因此，某些结构合法但栈类型
不匹配的 `.mlasm` 仍能汇编成功，但执行时会报告运行时错误。

`array_new`/`array_repeat`/`array_new_fixed`/`array_repeat_fixed` 的元素
类型操作数只接受标量类型名（包括 `type`、`error`、`panicValue`），例如
`array_new i32, 2`、
`array_repeat i32`、`array_new_fixed i32, 2`、`array_repeat_fixed i32, 2`、
`array_new type, 2`。函数元素数组和 `Result<T>` 数组使用
`array_new_type` 等指令，用户类型数组也使用这些按类型常量创建数组的指令；
其第一个
操作数是 `.const` 中表示元素类型的 `type` 值常量名，例如：

```text
.const functionType: type = fn(i32) -> i32
array_new_type functionType, 2
array_repeat_type functionType
array_new_fixed_type functionType, 2
array_repeat_fixed_type functionType, 2
```

数组元素值在运行时按元素类型检查；函数数组的元素使用函数值引用相等，
Result 数组按状态和负载比较，用户 struct 按字段、class 按引用身份比较。

用户类型相关指令使用 `.type` 声明的类型名作为类型常量描述，以及非负字段
下标。例如：

```text
.type Point struct
.const pointType: type = Point
new_object pointType, 2
load_field 0
store_field 1
set_struct_field 0
reference_local point
reference_outer 1, 0
```

`new_object` 的类型常量必须表示用户 struct/class，第二操作数是字段数量；
`default_value` 的类型常量是任意类型值；字段指令的下标在 VM 运行时按
实例字段数量检查。汇编器不保存字段布局，无法在汇编阶段检查字段下标或
字段数量。

`function_ref`、`builtin_ref`、`make_closure` 和 `call_indirect` 用于一等
函数值：

```text
function_ref add
builtin_ref print_i32
make_closure $fn2
load_outer 1, 0
store_outer 1, 0
call_indirect 2
```

`function_ref` 创建不捕获环境的命名用户函数值；`make_closure` 创建闭包，
捕获执行 `make_closure` 时当前调用帧的环境。`load_outer`/`store_outer`
的第一个操作数是父环境深度（必须至少为 1），第二个操作数是目标槽索引；
汇编器只检查数字格式和深度，槽范围、初始化状态和类型由 VM 在运行时检查。
`call_indirect` 的栈布局是函数值在实参下方；函数值类型、实参数量和实参
类型由 VM 在运行时检查。模块函数表中的重载内部名（`add$1`、`add$2`）
和匿名函数内部名（`$fnN`）可以直接出现在 `.func`、`call` 和
`function_ref`/`make_closure` 中。

`defer N` 的栈布局是函数值在实参之前，执行后把函数值和 N 个实参登记到
当前调用帧的延迟列表；`panic` 需要一个 string 栈值，`recover` 和
`no_panic` 各压入一个 `panicValue`。这些指令的运行时展开、恢复和默认
返回值语义与 [language.md](language.md) 5.10 节及
[bytecode.md](bytecode.md) 的操作码说明一致。`result_err` 的唯一操作数是
`.const` 中表示 `Result<T>` 的 `type` 值常量名；其余 `result_*`/`error_*`
指令没有操作数。

## 3. 字面量细节

- `int` 常量支持任意精度和可选符号，例如 `-12345678901234567890`；
- `real` 常量支持 `.5`、`1.`、`1.25`、`1e3`、`-1.5e-3`，以及
  `NaN`、`Infinity`、`+Infinity`、`-Infinity`；解析时按 `.precision`
  舍入（默认 50）；
- 固定宽度整数常量解析十进制整数并检查类型范围；例如 `-128` 只对
  `i8` 及更宽的有符号类型合法；
- `f32`/`f64` 常量使用十进制或指数形式以及 `NaN`/`Infinity` 形式；
  解析为对应 IEEE 754 值，超出浮点范围的有限字面量报错；
- `char` 常量使用十进制码点，范围是 `0..0x10FFFF` 且排除代理码点
  `0xD800..0xDFFF`；
- `bool` 只接受小写 `true`、`false`；
- `string` 和 `.file` 路径使用双引号；支持的转义为
  `\"`、`\\`、`\n`、`\r`、`\t`、`\uXXXX`；
- `type` 常量使用类型语法，例如 `[i32; 2]` 或 `type`；
- 函数类型使用 `fn(参数类型, ...) -> 返回类型` 语法，例如
  `fn(i32, i32) -> i32`。
- 未知转义、未闭合字符串、未知字符、未知指令/伪指令都会产生带
  行列号的汇编错误。

## 4. 符号解析与两遍处理

汇编器按两遍处理：

1. 解析所有行，建立 `.file` 表、用户类型表、常量、全局变量、函数、参数、
   局部变量、标签和指令中间表示，并绑定 `.loc` 到下一条指令；
2. 解析第二遍引用的常量、全局、局部槽、标签、函数和内置符号，构造
   真实操作数，生成 `BytecodeModule`，最后调用 `ModuleValidator.Validate`。

因此可以实现：

- 调用在函数定义之前出现的函数；
- 跳转到后面定义的标签；
- `.entry` 指向文件中任何位置声明的入口函数。

但所有符号都必须在对应命名空间中存在，且调用数量、内置符号、索引和
跳转目标必须合法。

名字空间彼此独立：常量名、全局名、函数名、用户类型名、参数/局部变量名和
函数内标签各自在自己的名字空间内检查唯一性。一个名称可以出现在不同类型
的名字空间中。

## 5. 规范 `.mlasm` 输出

反汇编器生成确定的规范文本：

- UTF-8 文本内容（不写 BOM）、LF 换行、无行尾空格；
- 文件末尾保留一个换行；
- 顺序固定为 `.precision`、`.entry`、`.file`（若有）、`.type`（若有）、
  `.const`、`.global`、函数；`.type` 按类型名排序输出，每条输出
  `.type Name struct` 或 `.type Name class`；
- 每个非空的 `.const` 段、`.global` 段和每个函数块之前各保留一个空行
  （空段不输出）；`const` 段按常量池顺序写，`global` 段按全局槽顺序写，
  函数按函数表顺序写，函数之间也有空行；
- 常量名固定生成 `c0`、`c1`...；跳转目标标签按目标指令索引升序固定生成
  `L0`、`L1`...，且只生成被 `jump`/`jump_if_false` 引用的标签；
- `.precision` 总是输出；
- 函数头参数写成 `name: <类型>`，多个参数用 `, ` 分隔：
  `.func add(a: int, b: int) -> int`；
- `.func`、`.endfunc` 和标签顶格；
- `.local`、`.loc` 和指令缩进 4 个空格；
- `.local` 在标签/指令之前；如果有 `.loc`，输出在标签之后、指令之前；
- 只有调试信息中存在跨度的指令才输出 `.loc`；
- 字符串和 `.file` 路径中可打印 ASCII 原样输出，双引号和反斜杠使用
  `\"`、`\\`，其余字符使用大写十六进制 `\uXXXX`（例如换行是
  `\u000A`）；
- `real` 常量使用与 `toString(real)` / `print(real)` 相同的格式；
  `int` 和固定宽度整数使用十进制，固定宽度浮点使用能够唯一还原该值的
  最短十进制表示（有限整数值补 `.0`），`char` 使用十进制码点，
  `bool` 使用 `true`/`false`，`type` 输出其表示类型的规范名称。
- 用户类型在函数签名、全局变量、常量类型值、数组和函数类型中输出为
  `.type` 中声明的名称；导入模块的类型输出 `module.Type` 形式。
- 用户类型指令输出字段下标、类型常量名和引用槽信息；例如
  `new_object c3, 2`、`load_field 0`、`reference_local p`。
- 数组类型输出为 `T[]` 或 `[T; N]` 形式；`array_new i32, 2`、
  `array_repeat i32`、`array_new_fixed i32, 2` 和
  `array_repeat_fixed i32, 2` 使用第 2 节的文本形式。
- 函数元素数组类型输出为 `(fn(...) -> ...)[]` 或
  `[(fn(...) -> ...); N]` 形式；`array_new_type` 等指令输出目标类型值
  常量的规范名称（如 `c0`）。
- 函数类型输出为 `fn(i32, i32) -> i32` 形式；`function_ref` 输出目标函数的
  模块函数名，`builtin_ref` 输出内置函数符号，`make_closure` 输出目标
  函数的模块函数名，`load_outer`/`store_outer` 输出数字深度和槽索引，
  `call_indirect` 输出实参数量。

因此，对于任意合法模块 `M`，`Assemble(Disassemble(M))` 应产生与 `M`
等价的数据；对于规范文本 `T`，`Disassemble(Assemble(T))` 应等于 `T`。

## 6. 示例

下面的文本是规范格式示例：打印全局变量中保存的 42。

```text
.precision 50
.entry main
.file 0 "sample.ml"

.const c0: int = 42

.global result: int

.func main() -> void
    .local x: int
    .loc 0 3 5 12
    push c0
    store_local x
    load_local x
    init_global result
    load_global result
    call_builtin print_int, 1
    return_void
.endfunc
```

数组示例：

```text
.precision 50
.entry main
.const one: i32 = 1

.global values: i32[]

.func main() -> void
    push one
    push one
    array_repeat i32
    init_global values
    load_global values
    array_len
    call_builtin print_int, 1
    return_void
.endfunc
```

上面的程序创建一个只含一个 `i32` 元素的可变长度数组，并打印其长度（`1`）。

固定长度数组示例：

```text
.precision 50
.entry main
.const one: i32 = 1
.const two: i32 = 2

.global values: [i32; 2]

.func main() -> void
    push one
    push two
    array_new_fixed i32, 2
    init_global values
    load_global values
    array_len
    call_builtin print_int, 1
    return_void
.endfunc
```

上面的程序创建一个长度为 2 的固定长度数组，并打印其长度（`2`）。

对应的汇编命令行示例：

```powershell
dotnet run --project src/MiniLang.Cli -- asm program.mlasm -o program.mlbc
dotnet run --project src/MiniLang.Cli -- exec program.mlbc
dotnet run --project src/MiniLang.Cli -- disasm program.mlbc
```

更多 CLI 选项和退出码见 [cli.md](cli.md)。
