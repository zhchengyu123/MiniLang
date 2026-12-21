# MiniLang `.mlbc` 字节码格式（版本 1）

`.mlbc` 是 MiniLang 的二进制模块格式，由
[BytecodeSerializer](../src/MiniLang.Core/Bytecode/BytecodeSerializer.cs)
读写。格式采用小端字节序、无对齐填充；同一个模块的序列化结果是确定的。

源语言的 `import` 在编译时展开：被导入模块的全局变量和函数合并进一个
字节码模块；`.mlbc` 不保存单独的 import 表。导入模块的函数和全局变量
使用 `模块名$成员名` 形式的唯一内部名，入口文件保留原成员名。
泛型函数模板也不进入字节码：编译器按具体类型实参单态化，只为每个
被使用的实例生成普通函数；类型参数类型（TypeKind 22）只是编译器内部
表示，不能出现在模块类型中。

## 1. 总体结构

| 顺序 | 部分 | 说明 |
| --- | --- | --- |
| 1 | 模块头 | 固定 28 字节 |
| 2 | 常量池 | 数量由模块头给出 |
| 3 | 全局变量表 | 数量由模块头给出 |
| 4 | 函数表 | 数量由模块头给出 |
| 5 | 调试信息（可选） | 仅当模块头 flags 的 bit 0 为 1 |

文件末尾不能有多余字节。所有字符串都是“u32 字节长度 + UTF-8 字节”的
形式，严格按 UTF-8 解码；写入时出现无法编码的字符是格式错误。

> 物理编码使用 u32 的计数、索引和操作数，解码器要求这些值在
> `0..Int32.MaxValue` 范围内，因为内存中的模型使用非负 `int`。

## 2. 模块头

| 偏移 | 大小 | 类型 | 字段 | 说明 |
| --- | --- | --- | --- | --- |
| 0 | 4 | ASCII | magic | 固定为 `MLBC` |
| 4 | 2 | u16 | version | 当前为 1 |
| 6 | 2 | u16 | flags | bit 0 = 有调试信息，其余位必须为 0 |
| 8 | 4 | u32 | precision | 模块 real 精度，必须大于 0 |
| 12 | 4 | u32 | entryFunctionId | 入口函数在函数表中的索引 |
| 16 | 4 | u32 | constantCount | 常量池条目数 |
| 20 | 4 | u32 | globalCount | 全局变量数 |
| 24 | 4 | u32 | functionCount | 函数数 |

模块至少有一个函数；入口函数必须没有参数并且返回 `void`。

格式读取过程中遇到的错误使用 `BytecodeFormatException`，其中
`Offset` 指向出错的字节偏移（能确定时）。读取完成后还会调用
`ModuleValidator.Validate`，结构/引用错误使用
`BytecodeValidationException`。

## 3. 类型编码

类型编码是递归的。标量类型使用一个字节的标量编码；数组类型和函数类型
使用独立标签，后跟子类型编码：

```text
标量类型:       [u8 scalarCode]
可变长度数组:   [u8 18][elementType]
固定长度数组:   [u8 19][elementType][u32 length]
函数类型:       [u8 21][u32 parameterCount][parameterType]*[returnType]
struct 类型:    [u8 27][string canonicalTypeName]
class 类型:     [u8 28][string canonicalTypeName]
内部引用类型:   [u8 29][targetType]
```

标量编码如下：

| 数值 | 类型 |
| --- | --- |
| 0 | `int` |
| 1 | `real` |
| 2 | `bool` |
| 3 | `string` |
| 4 | `void` |
| 5 | `i8` |
| 6 | `i16` |
| 7 | `i32` |
| 8 | `i64` |
| 9 | `i128` |
| 10 | `u8` |
| 11 | `u16` |
| 12 | `u32` |
| 13 | `u64` |
| 14 | `u128` |
| 15 | `f32` |
| 16 | `f64` |
| 17 | `char` |
| 20 | `type` |
| 23 | `error` |
| 25 | `panicValue` |

数组标签 18/19 不是标量编码；数组类型可以按上述规则递归嵌套。解码器限制
类型嵌套深度为 64 层。函数类型标签 21 后跟参数数量和每个参数的类型编码，
最后是返回类型编码；参数类型必须是值类型，返回类型可以是 `void`。函数
类型可以嵌套在参数/返回类型中。当前源语言开放可变长度数组 `T[]` 和固定
长度数组 `[T; N]`，数组元素可以是标量类型、用户 `struct`/`class`、
`Result<T>` 或函数类型；
函数类型数组和 `Result<T>` 数组使用类型值常量作为创建指令的元素类型
描述符。嵌套数组由结构类型和字节码格式保留，供后续阶段使用。

`Result<T>` 使用类型标签 24，后跟一个完整类型编码作为类型实参；类型实参
必须是值类型。`error` 和 `panicValue` 使用标量编码 23 和 25。数组元素
也可以是 `Result<T>`，此时使用类型值常量作为元素描述符。数组元素类型
仍不能是 `void` 或另一个数组。

用户 `struct` 使用类型标签 27，`class` 使用 28，后面是完整的规范类型名
（入口模块为 `TypeName`，导入模块为 `module.TypeName`）。字节码不保存
字段名、字段类型布局或方法表；编译器在生成代码时把字段访问降为字段下标。
类型值常量可以表示用户类型。内部引用类型标签 29 只用于实例方法的隐藏
接收者参数：它的目标类型必须是用户 struct；`struct` 方法的接收者使用
`ReferenceOf(structType)`，`class` 方法直接使用 class 类型。编译器内部的
未解析用户类型占位符（TypeKind 26）没有字节码标签，模块校验和序列化都
会拒绝它。

泛型类型参数是编译器内部类型（TypeKind 22），没有字节码类型标签；泛型
模板会在编译时单态化，模块中只能出现具体类型。模块校验会拒绝包含类型参数
的常量、全局变量和函数类型。

全局变量、函数参数、局部变量和返回值字段使用完整的递归类型编码。
常量池只允许标量值（0..3、5..17 和 20）；其中 20 表示一等类型值。
`Result<T>`、`error` 和 `panicValue` 的运行时值不能作为常量池常量。
`void` 只能作为函数返回类型，数组不能作为常量。`type` 类型编码 20
用于类型值本身，数组元素也可以使用它。类型值的负载可以是函数类型，
使用标签 21 编码，也可以表示 `Result<T>`、`error` 和 `panicValue` 类型；
用户类型也可以作为类型值负载。函数值、Result 值、error 值、panicValue 值
以及用户 struct/class 运行时值本身不是常量。

模块格式版本仍为 1；只含标量类型的旧模块使用相同的标量编码。数组类型
使用新增的 18/19 标签；类型值类型使用 20 标签；函数类型使用 21 标签。
`Result<T>` 使用 24 标签；`error`/`panicValue` 使用标量标签 23/25。
用户 `struct`/`class` 使用 27/28 标签，内部引用类型使用 29 标签。

## 4. 常量池

每个常量先写一个类型标签字节，再写对应值：

### 4.1 int

```text
[u8 type=0][u8 sign][u32 magnitudeLength][magnitudeLength bytes]
```

- `sign` 只能是 0（非负）或 1（负）；
- 幅值是最小端无符号 `BigInteger` 字节串；
- 零的表示是 `sign=0, magnitudeLength=0, 无字节`；
- 非零幅值不能带有高位补零字节；
- 负数零不允许。

### 4.2 real

```text
[u8 type=1][u8 realKind]
```

`realKind`：

| 数值 | 含义 |
| --- | --- |
| 0 | 有限值，后面继续写有限部分 |
| 1 | NaN |
| 2 | 正无穷大 |
| 3 | 负无穷大 |

有限值：

```text
[u8 sign][u32 coefficientLength][coefficientLength bytes][i64 exponent]
```

- `sign` 为 0 或 1；
- 系数幅值是 little-endian 无符号 `BigInteger`；
- `exponent` 是 64 位有符号整数，按 little-endian 补码编码；
- 零必须编码为 `sign=0, coefficientLength=0, exponent=0`；
- 非零系数不能含十进制尾零（即必须使用规范化的十进制表示），也不能
  带高位补零字节；
- NaN/无穷大不再写符号、系数或指数。

### 4.3 bool 和 string

```text
bool:   [u8 type=2][u8 value=0或1]
string: [u8 type=3][string UTF-8]
```

### 4.4 固定宽度整数和 char

固定宽度整数常量的类型标签分别是 5..14；`char` 的类型标签是 17。
值部分与 4.1 的 `int` 整数编码相同：

```text
[u8 type=5..14或17][u8 sign][u32 magnitudeLength][magnitudeLength bytes]
```

- 固定宽度整数的值必须落在对应类型的范围内；
- `char` 的值是 Unicode 标量码点，不能是代理码点或超过 `0x10FFFF`。

### 4.5 f32 和 f64

固定宽度浮点常量直接保存 IEEE 754 位模式（小端）：

```text
f32: [u8 type=15][u32 bits]
f64: [u8 type=16][u64 bits]
```

运行时使用 IEEE 754 binary32/binary64 语义；NaN 在 `Value` 中会被
规范化保存，因此模块序列化结果是确定的。

### 4.6 type 类型值常量

类型值常量的类型标签是 20，后面跟一个完整的类型编码，表示该类型值
所代表的类型：

```text
[u8 type=20][type encoding]
```

- 类型值可以表示 `void`、数组类型、函数类型、`Result<T>`、`error`、
  `panicValue` 或 `type` 自身；
- 表示的类型必须通过类型编码校验；数组不能直接作为常量，但类型值可以
  表示数组类型；
- 源程序中的类型值常量来自 `typeof(expr)` 对应的静态类型，操作数表达式
  不会在运行时求值。

## 5. 全局变量表

按槽顺序逐项写入：

```text
[string name][type encoding]
```

全局变量名必须合法且唯一；类型必须是值类型。数组类型使用第 3 节的
递归类型编码；数组本身不能作为常量。全局槽按模块初始化依赖顺序排列
（被导入模块在前，入口模块最后），模块内按源码声明顺序排列；导入模块
的全局名使用 `模块名$变量名`，入口模块全局名保持原名。

## 6. 函数表

按函数表顺序逐项写入：

```text
[string name]
[type encoding returnType]
[u32 parameterCount]
  parameterCount × ([string name][type encoding])
[u32 localCount]
  localCount × ([string name][type encoding])
[u32 instructionCount]
  instructionCount × instruction
```

- 函数名必须合法且唯一。源语言的重载函数在模块中使用唯一的内部名称
  （源名加 `$1`、`$2` 等后缀）；导入模块的顶层函数内部名为
  `模块名$函数名`（重载时再加 `$1`、`$2` 后缀）；匿名函数使用 `$fnN`
  形式的内部名称；泛型函数实例在普通内部名后追加 `$gN`；实例方法的内部名
  为 `$method$` 加所属类型前缀（规范名中的 `.` 替换为 `$`）再加 `$方法名`。
  函数表顺序为 `$script`，随后按模块初始化依赖顺序（被导入模块在前、入口
  模块最后）为每个模块追加普通顶层函数和该模块各类型的实例方法（模块内
  按源码声明顺序，类型的每个方法额外函数），最后是泛型实例化函数和匿名
  函数，按绑定发现顺序追加。
- 参数先占槽，随后是局部变量；参数和局部变量名在整个函数内必须唯一。
- 参数类型不能是 `void`，返回类型可以是 `void`。
- 参数、局部变量和返回类型都可以是数组、函数类型或用户类型；类型使用第
  3 节的递归编码。实例方法把隐藏接收者作为第一个参数写入函数元数据：
  `class` 方法参数类型为所属 class，`struct` 方法参数类型为
  `ReferenceOf(structType)`；源码方法的参数排在其后。方法调用与普通函数
  调用一样使用 `call`，接收者作为第一个实参，调用前由编译器保证 class
  接收者非 null（struct 接收者由引用指令创建）。方法不会进入源语言的
  函数值表，也不支持方法重载。
- 函数至少包含一条指令。

每条指令：

```text
[u8 opcode]
[u32 operand1]  // 仅当操作码定义需要 1 或 2 个操作数
[u32 operand2]  // 仅当操作码定义需要 2 个操作数
```

无操作数指令不写任何操作数字节。`Return`/`ReturnVoid` 以及栈平衡由
虚拟机在运行时检查；模块格式校验不进行静态栈类型分析。

## 7. 操作码

| 字节 | 助记符 | 操作数 | 含义 |
| --- | --- | --- | --- |
| `0x00` | `push` | 1 | 压入常量池索引 |
| `0x01` | `pop` | 0 | 丢弃栈顶 |
| `0x02` | `dup` | 0 | 复制栈顶 |
| `0x03` | `load_local` | 1 | 压入局部槽 |
| `0x04` | `store_local` | 1 | 弹出并存入局部槽 |
| `0x05` | `load_global` | 1 | 压入全局槽 |
| `0x06` | `store_global` | 1 | 弹出并存入全局槽 |
| `0x07` | `init_global` | 1 | 弹出值并标记全局槽已初始化 |
| `0x08` | `add` | 0 | 数值加法 |
| `0x09` | `sub` | 0 | 数值减法 |
| `0x0A` | `mul` | 0 | 数值乘法 |
| `0x0B` | `div` | 0 | 数值除法 |
| `0x0C` | `mod` | 0 | 整数取模（int 和固定宽度整数） |
| `0x0D` | `neg` | 0 | 数值取负 |
| `0x0E` | `pow` | 0 | 乘方（底数为数值，指数为整数类型） |
| `0x0F` | `eq` | 0 | 相等比较 |
| `0x10` | `ne` | 0 | 不等比较 |
| `0x11` | `lt` | 0 | 小于比较 |
| `0x12` | `le` | 0 | 小于等于比较 |
| `0x13` | `gt` | 0 | 大于比较 |
| `0x14` | `ge` | 0 | 大于等于比较 |
| `0x15` | `not` | 0 | 布尔非 |
| `0x16` | `i2r` | 0 | int 转 real |
| `0x17` | `jump` | 1 | 无条件跳到函数内指令索引 |
| `0x18` | `jump_if_false` | 1 | 弹出 bool，为 false 时跳转 |
| `0x19` | `call` | 2 | 函数索引、实参数量 |
| `0x1A` | `call_builtin` | 2 | 内置函数 ID、实参数量 |
| `0x1B` | `return` | 0 | 从有返回值函数返回 |
| `0x1C` | `return_void` | 0 | 从 void 函数返回 |
| `0x1D` | `convert` | 1 | 显式类型转换；操作数是目标类型编码 |
| `0x1E` | `array_new` | 2 | 创建可变长度数组；元素标量类型编码、元素数量 |
| `0x1F` | `array_repeat` | 1 | 创建重复元素数组；元素标量类型编码 |
| `0x20` | `array_len` | 0 | 取得数组长度 |
| `0x21` | `array_get` | 0 | 按下标读取数组元素 |
| `0x22` | `array_set` | 0 | 按下标写入数组元素 |
| `0x23` | `array_push` | 0 | 在数组末尾追加元素 |
| `0x24` | `array_pop` | 0 | 弹出并返回数组末尾元素 |
| `0x25` | `array_insert` | 0 | 在指定位置插入元素 |
| `0x26` | `array_remove` | 0 | 删除并返回指定位置元素 |
| `0x27` | `array_clear` | 0 | 清空数组 |
| `0x28` | `array_is_empty` | 0 | 判断数组是否为空 |
| `0x29` | `array_contains` | 0 | 判断数组是否包含元素 |
| `0x2A` | `array_index_of` | 0 | 查找元素第一个下标，不存在返回 -1 |
| `0x2B` | `array_new_fixed` | 2 | 创建固定长度数组；元素标量类型编码、固定长度 |
| `0x2C` | `array_repeat_fixed` | 2 | 创建重复元素固定长度数组；元素标量类型编码、固定长度 |
| `0x2D` | `function_ref` | 1 | 压入用户函数值；操作数是函数索引 |
| `0x2E` | `builtin_ref` | 1 | 压入内置函数值；操作数是内置函数 ID |
| `0x2F` | `call_indirect` | 1 | 调用函数值；操作数是实参数量 |
| `0x30` | `make_closure` | 1 | 创建闭包并捕获当前环境；操作数是函数索引 |
| `0x31` | `load_outer` | 2 | 读取外层环境变量；操作数是父环境深度、槽索引 |
| `0x32` | `store_outer` | 2 | 写入外层环境变量；操作数是父环境深度、槽索引 |
| `0x33` | `array_new_type` | 2 | 按类型值常量创建可变长度数组；类型常量索引、元素数量 |
| `0x34` | `array_repeat_type` | 1 | 按类型值常量创建重复元素数组；类型常量索引 |
| `0x35` | `array_new_fixed_type` | 2 | 按类型值常量创建固定长度数组；类型常量索引、固定长度 |
| `0x36` | `array_repeat_fixed_type` | 2 | 按类型值常量创建重复元素固定数组；类型常量索引、固定长度 |
| `0x37` | `result_ok` | 0 | 把栈顶值包装为 `Result.Ok` |
| `0x38` | `result_err` | 1 | 把栈顶 error 包装为 `Result.Err`；操作数是 Result 类型值常量索引 |
| `0x39` | `result_is_ok` | 0 | 判断 Result 是否 Ok |
| `0x3A` | `result_is_err` | 0 | 判断 Result 是否 Err |
| `0x3B` | `result_unwrap` | 0 | 解包成功值；Err 时触发语言级 panic |
| `0x3C` | `result_unwrap_error` | 0 | 解包错误值；Ok 时触发语言级 panic |
| `0x3D` | `error_message` | 0 | 取得 error 的消息字符串 |
| `0x3E` | `defer` | 1 | 注册延迟调用；操作数是实参数量，栈顶为函数值和实参 |
| `0x3F` | `panic` | 0 | 弹出 string 并触发语言级 panic |
| `0x40` | `recover` | 0 | 尝试恢复 panic，压入 `panicValue` |
| `0x41` | `no_panic` | 0 | 压入 `noPanic` 值 |
| `0x42` | `new_object` | 2 | 按类型值常量创建 struct/class 实例；类型常量索引、字段数量 |
| `0x43` | `default_value` | 1 | 压入指定类型的默认值；类型常量索引 |
| `0x44` | `check_not_null` | 0 | 检查栈顶 class 引用非 null；null 时触发语言级 panic |
| `0x45` | `load_field` | 1 | 读取 struct/class 字段；字段下标 |
| `0x46` | `store_field` | 1 | 写入 class 字段；字段下标 |
| `0x47` | `set_struct_field` | 1 | 复制 struct 并替换字段，压入新 struct；字段下标 |
| `0x48` | `load_reference` | 0 | 解引用内部 struct 引用，压入被引用的 struct 值 |
| `0x49` | `set_reference_field` | 1 | 通过内部引用替换 struct 字段；字段下标 |
| `0x4A` | `reference_local` | 1 | 创建指向当前函数局部变量槽的 struct 引用；槽索引 |
| `0x4B` | `reference_global` | 1 | 创建指向全局变量槽的 struct 引用；全局槽索引 |
| `0x4C` | `reference_outer` | 2 | 创建指向外层环境局部变量槽的 struct 引用；环境深度、槽索引 |

操作数语义：

- `push` 的索引必须在常量池内；
- `load_local`/`store_local` 的槽索引必须在当前函数的总槽数内；
- `load_global`/`store_global`/`init_global` 的索引必须在全局表内；
- `jump`/`jump_if_false` 的目标在当前函数指令范围内；
- `call` 的函数索引必须在函数表内，第二操作数必须等于目标函数的参数个数；
- `call_builtin` 的内置函数 ID 必须存在，第二操作数必须等于该内置函数的参数个数。
- `function_ref` 的函数索引必须在函数表内；它压入引用该函数的函数值，
  函数值类型由目标函数的参数/返回类型组成；该函数值不捕获环境。
- `builtin_ref` 的内置函数 ID 必须存在；它压入引用该内置重载的函数值。
- `make_closure` 的函数索引必须在函数表内；它压入引用目标函数的函数值，
  并把当前调用帧的环境作为该闭包的父环境。闭包环境会随着闭包值传递到
  函数参数、返回值和全局变量中；命名函数值不携带环境。
- 每个调用帧都有一个环境，环境包含当前函数的参数/局部变量槽和指向外层
  环境的 `parent` 链接。`load_outer`/`store_outer` 的第一个操作数是父
  环境深度（至少为 1），第二个操作数是目标槽索引。槽范围、初始化状态和
  类型由 VM 在运行时检查；外层环境链不足以到达指定深度时产生运行时错误。
  `store_outer` 的栈效果是 `[value] -> []`，`load_outer` 的栈效果是
  `[] -> [value]`。
- `call_indirect` 的栈布局为 `[functionValue, arg0, ..., argN-1] -> [result]`；
  函数值类型必须带函数类型，实参数量和类型在运行时检查。用户函数调用
  占用一次调用深度；内置函数调用遵循普通内置调用规则。通过闭包函数值调用
  用户函数时，新调用帧的环境父链接指向该闭包捕获的环境；命名函数调用帧
  没有父环境。
- `convert` 的目标必须是数值类型（`int`、`real`、`i8`..`i128`、
  `u8`..`u128`、`f32`/`f64`）、`char` 或 `error`；实际栈值能否转换由 VM
  在运行时检查。`error` 只接受 `string` 源值。
- `array_new` 的第一个操作数必须是合法标量值类型编码，第二个操作数是
  元素数量；它弹出栈顶按顺序排列的 `count` 个值，创建一个可变长度数组。
  `array_repeat` 的第一个操作数必须是合法标量值类型编码；栈顶依次是重复
  数量（任意整数类型）和元素值，创建全部元素相同的可变长度数组。
- 其余数组指令的栈效果为：
  - `array_len`: `[array] -> [int]`；
  - `array_get`: `[array, index] -> [value]`；
  - `array_set`: `[array, index, value] -> []`；
  - `array_push`: `[array, value] -> []`；
  - `array_pop`: `[array] -> [value]`；
  - `array_insert`: `[array, index, value] -> []`；
  - `array_remove`: `[array, index] -> [value]`；
  - `array_clear`: `[array] -> []`；
  - `array_is_empty`: `[array] -> [bool]`；
  - `array_contains`: `[array, value] -> [bool]`；
  - `array_index_of`: `[array, value] -> [int]`。
- `array_new_fixed` 的第一个操作数是元素标量类型编码，第二个操作数是
  固定长度；它弹出栈顶按顺序排列的 length 个值，创建固定长度数组。
  `array_repeat_fixed` 的第一个操作数是元素标量类型编码，第二个操作数是
  固定长度；栈顶是元素值，创建固定长度数组。
- `array_new_type`/`array_new_fixed_type` 的第一个操作数是常量池中一个
  `type` 值常量的索引，该类型值表示元素类型；第二个操作数是元素数量/
  固定长度。`array_repeat_type`/`array_repeat_fixed_type` 的第一个操作数
  同样是元素类型常量索引。元素类型必须是非数组值类型，包括函数类型和
  `Result<T>` 和用户类型；创建这些数组时元素值必须匹配元素类型，固定长度
  数组从栈上取得全部元素，VM 不自动合成用户类型的默认元素。其余数组操作
  对函数数组、Result 数组和用户类型数组同样
  适用，`contains`/`indexOf` 按值相等规则比较（函数按引用，Result 按状态
  和负载，用户 struct 按字段、class 按引用身份）。`array_new`/`array_repeat`/固定数组指令的标量元素编码还包括
  `error`（23）和 `panicValue`（25）。
- `result_ok` 的栈效果是 `[value] -> [Result]`；`result_err` 的栈效果是
  `[error] -> [Result]`，其类型常量必须是一个 `Result<T>` 类型值。
  `result_is_ok`/`result_is_err` 的栈效果是 `[Result] -> [bool]`；
  `result_unwrap` 压入成功值，`result_unwrap_error` 压入 error，失败时
  触发语言级 panic。`error_message` 的栈效果是 `[error] -> [string]`。
- `defer` 的栈布局与间接调用相同但目标在前：
  `[functionValue, arg0, ..., argN-1] -> []`。它把函数值和实参保存到当前
  调用帧的延迟列表，不立即调用；延迟列表按后进先出在返回、panic 展开等
  时机执行。`panic` 的栈效果是 `[string] -> []`，随后开始语言级展开；
  `recover` 在直接由延迟调用上下文中调用且存在活动 panic 时清除 panic
  并压入该 panic 值，否则压入 `noPanic`；`no_panic` 压入 `noPanic`。
  未恢复的 panic 最终以运行时错误的形式报告，错误标签为 `panic`。
- `new_object` 的第一个操作数是 `type` 值常量索引，必须表示用户 `struct`
  或 `class`；第二个操作数是字段数量，从栈顶弹出对应数量的值，按声明顺序
  构造实例并压入。`struct` 构造不可变值，`class` 构造可变引用。字节码不
  保存字段类型布局，因此模块校验只检查类型常量；字段数量和字段下标在 VM
  执行时检查。
- `default_value` 的常量必须是有效类型值；它压入该类型的默认值。当前 VM
  对需要在运行时保留字段布局的按值 `struct`（以及包含按值 struct 的固定
  长度数组）不能合成默认值；编译器在构造用户类型的默认值时会显式生成
  `new_object`、数组和字段构造指令，`default_value` 主要用于标量、函数、
  Result、class 等不需要字段布局的默认值。
- `check_not_null` 的栈效果是 `[class] -> [class]`；栈顶必须是 class 引用，
  否则是运行时错误；若为 null 则触发可恢复的语言级 panic。
- `load_field` 的栈效果是 `[receiver] -> [fieldValue]`，receiver 可以是
  struct 或 class；class 为 null 时触发语言级 panic。`store_field` 只接受
  class receiver，栈效果是 `[receiver, value] -> []`；`set_struct_field`
  接受 struct 值，栈效果是 `[struct, value] -> [newStruct]`，通过复制实现
  struct 值语义。字段下标从 0 开始，越界是运行时错误。
- 内部 struct 引用类型只能指向用户 struct。`reference_local`/
  `reference_global`/`reference_outer` 创建引用；`load_reference` 的栈效果
  是 `[reference] -> [structValue]`；`set_reference_field` 的栈效果是
  `[reference, value] -> []`，读取当前 struct、替换字段并写回引用。
  引用不会暴露给源语言，主要用于 struct 实例方法的隐藏接收者和
  `this.field = ...` 的写回。
- 实例方法没有独立的调用操作码，使用普通 `call`，第一个实参是隐藏接收者。
  class 方法的接收者是 class 引用，编译器在调用前生成 `check_not_null`；
  struct 方法的接收者是内部引用，编译器从局部/全局/外层变量槽创建引用，
  方法返回后修改通过引用写回调用方变量。
- 数组是运行时引用值；旧式 `array_new`/`array_repeat`/`array_new_fixed`/
  `array_repeat_fixed` 的标量类型编码只用于标量元素类型，函数元素类型
  必须使用上面的 `*_type` 指令。嵌套数组的创建指令留到后续阶段。
  下标、边界、空数组 `pop` 和长度上限都由 VM 在运行时检查。固定数组的
  长度还受源语言编译期长度检查约束。

## 8. 内置函数 ID

内置函数 ID 是稳定编号，后续只追加、不重排：

| ID | 汇编符号 | 源码名 | 参数 | 返回 |
| --- | --- | --- | --- | --- |
| 0 | `print_int` | `print` | int | void |
| 1 | `print_real` | `print` | real | void |
| 2 | `print_bool` | `print` | bool | void |
| 3 | `print_string` | `print` | string | void |
| 4 | `abs_int` | `abs` | int | int |
| 5 | `abs_real` | `abs` | real | real |
| 6 | `sqrt_real` | `sqrt` | real | real |
| 7 | `floor_real` | `floor` | real | real |
| 8 | `ceil_real` | `ceil` | real | real |
| 9 | `to_int_real` | `toInt` | real | int |
| 10 | `to_real_int` | `toReal` | int | real |
| 11 | `to_string_int` | `toString` | int | string |
| 12 | `to_string_real` | `toString` | real | string |
| 13 | `to_string_bool` | `toString` | bool | string |
| 14 | `print_i8` | `print` | i8 | void |
| 15 | `print_i16` | `print` | i16 | void |
| 16 | `print_i32` | `print` | i32 | void |
| 17 | `print_i64` | `print` | i64 | void |
| 18 | `print_i128` | `print` | i128 | void |
| 19 | `print_u8` | `print` | u8 | void |
| 20 | `print_u16` | `print` | u16 | void |
| 21 | `print_u32` | `print` | u32 | void |
| 22 | `print_u64` | `print` | u64 | void |
| 23 | `print_u128` | `print` | u128 | void |
| 24 | `print_f32` | `print` | f32 | void |
| 25 | `print_f64` | `print` | f64 | void |
| 26 | `print_char` | `print` | char | void |
| 27 | `to_string_i8` | `toString` | i8 | string |
| 28 | `to_string_i16` | `toString` | i16 | string |
| 29 | `to_string_i32` | `toString` | i32 | string |
| 30 | `to_string_i64` | `toString` | i64 | string |
| 31 | `to_string_i128` | `toString` | i128 | string |
| 32 | `to_string_u8` | `toString` | u8 | string |
| 33 | `to_string_u16` | `toString` | u16 | string |
| 34 | `to_string_u32` | `toString` | u32 | string |
| 35 | `to_string_u64` | `toString` | u64 | string |
| 36 | `to_string_u128` | `toString` | u128 | string |
| 37 | `to_string_f32` | `toString` | f32 | string |
| 38 | `to_string_f64` | `toString` | f64 | string |
| 39 | `to_string_char` | `toString` | char | string |
| 40 | `print_type` | `print` | type | void |
| 41 | `to_string_type` | `toString` | type | string |

数组内建函数（`len`、`push`、`pop`、`insert`、`remove`、`clear`、
`isEmpty`、`contains`、`indexOf`）不在内置函数 ID 表中；它们由翻译器
编译为上面的数组指令。

## 9. 调试信息

只有当模块头 flags 的 bit 0 为 1 时，函数表之后才有调试段：

```text
[u32 fileCount]
  fileCount × [string path]
for each function in function table order:
  [u32 spanCount]
  spanCount × [u32 instructionIndex][u32 fileId]
               [u32 line][u32 column][u32 offset]
```

- 调试文件数至少为 1；
- 每个函数都有一个跨度列表，数量等于函数数；
- 每个跨度指向函数内有效的指令索引；
- 同一函数的跨度必须按指令索引严格递增；
- `fileId` 指向文件表；
- 调试文件表通常以入口文件为 ID 0，随后按模块初始化顺序列出被导入的
  模块文件；跨度使用其所在模块的文件 ID；
- `line`、`column` 从 1 开始，`offset` 从 0 开始；
- 没有调试段时，运行时错误退化为函数名和指令索引。

## 10. 校验与工具链

- `BytecodeSerializer.Serialize` 在写入前调用 `ModuleValidator.Validate`；
- `BytecodeSerializer.Deserialize` 读取后也调用 `ModuleValidator.Validate`；
- 模块校验还要求：常量类型为可序列化的标量值类型（不能是 `Result<T>`、
  `error`、`panicValue` 或数组）、有限非零实常量的有效数字位数不超过
  模块精度、类型值常量的负载是有效类型（可包含函数类型、`Result<T>`、
  `error` 和 `panicValue`）、全局名唯一、函数名唯一、
  参数/局部变量名在函数内唯一且都符合 `IdentifierRules`；
- 模块类型（常量、全局变量、函数参数/返回/局部变量、类型值负载）不能
  包含泛型类型参数，也不能包含未解析的用户类型占位符；用户类型名必须
  符合规范名格式（简单标识符或 `module.Type`）；
- `result_err` 的常量必须指向一个 `Result<T>` 类型值常量；
- 数组不能作为常量；`array_new`/`array_repeat`/`array_new_fixed`/
  `array_repeat_fixed` 的元素类型操作数必须是标量值类型编码，包含
  `type`（代码 20）；`array_new_type`/`array_repeat_type`/
  `array_new_fixed_type`/`array_repeat_fixed_type` 的第一个操作数必须是
  有效常量索引且指向表示非数组值类型的 `type` 值常量；
- `function_ref` 和 `make_closure` 的函数索引必须有效，`builtin_ref` 的
  内置函数 ID 必须有效；`load_outer`/`store_outer`/`reference_outer` 的深度
  必须至少为 1；`reference_local`/`reference_global` 的槽索引必须在范围内；
  `new_object`/`default_value` 的类型常量必须指向有效的 `type` 值常量，
  `new_object` 还必须指向用户 `struct`/`class` 类型；
  函数表名称（重载内部名和匿名函数内部名）必须唯一；
- 模块不保存字段布局，因此字段下标只检查非负整数，具体越界由 VM 运行时
  检查；`new_object` 的字段数量也只做非负检查，实例实际字段数量由运行时
  的字段读写边界检查保证；
- 模块校验不执行静态栈类型检查；VM 在运行时检查操作数类型、栈形状、
  局部/全局初始化状态和函数返回约定；
- 运行失败时，`.mlbc` 可通过调试信息定位到源文件；
- `.mlasm` 的详细文本格式见 [assembly.md](assembly.md)，CLI 用法见
  [cli.md](cli.md)。

示例 API：

```csharp
using MiniLang.Compiler;
using MiniLang.Core.Bytecode;

BytecodeModule module = MiniLangCompiler.Compile(
    "print(1 + 2);",
    new CompileOptions { FilePath = "hello.ml" });
byte[] bytes = BytecodeSerializer.Serialize(module);
BytecodeModule loaded = BytecodeSerializer.Deserialize(bytes);
```
