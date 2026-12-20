# MiniLang `.mlbc` 字节码格式（版本 1）

`.mlbc` 是 MiniLang 的二进制模块格式，由
[BytecodeSerializer](../src/MiniLang.Core/Bytecode/BytecodeSerializer.cs)
读写。格式采用小端字节序、无对齐填充；同一个模块的序列化结果是确定的。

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

字节码中的类型使用 `TypeRef` 的数值：

| 数值 | 类型 |
| --- | --- |
| 0 | `int` |
| 1 | `real` |
| 2 | `bool` |
| 3 | `string` |
| 4 | `void` |

常量、参数、局部变量和全局变量只能使用值类型 0..3；`void` 只能作为
函数返回类型。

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

## 5. 全局变量表

按槽顺序逐项写入：

```text
[string name][u8 type]
```

全局变量名必须合法且唯一；类型必须是值类型。

## 6. 函数表

按函数表顺序逐项写入：

```text
[string name]
[u8 returnType]
[u32 parameterCount]
  parameterCount × ([string name][u8 type])
[u32 localCount]
  localCount × ([string name][u8 type])
[u32 instructionCount]
  instructionCount × instruction
```

- 函数名必须合法且唯一。
- 参数先占槽，随后是局部变量；参数和局部变量名在整个函数内必须唯一。
- 参数类型不能是 `void`，返回类型可以是 `void`。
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
| `0x08` | `add` | 0 | 整数/实数加法 |
| `0x09` | `sub` | 0 | 整数/实数减法 |
| `0x0A` | `mul` | 0 | 整数/实数乘法 |
| `0x0B` | `div` | 0 | 整数/实数除法 |
| `0x0C` | `mod` | 0 | 整数取模 |
| `0x0D` | `neg` | 0 | 数值取负 |
| `0x0E` | `pow` | 0 | 乘方（指数为 int） |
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

操作数语义：

- `push` 的索引必须在常量池内；
- `load_local`/`store_local` 的槽索引必须在当前函数的总槽数内；
- `load_global`/`store_global`/`init_global` 的索引必须在全局表内；
- `jump`/`jump_if_false` 的目标在当前函数指令范围内；
- `call` 的函数索引必须在函数表内，第二操作数必须等于目标函数的参数个数；
- `call_builtin` 的内置函数 ID 必须存在，第二操作数必须等于该内置函数的参数个数。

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
- `line`、`column` 从 1 开始，`offset` 从 0 开始；
- 没有调试段时，运行时错误退化为函数名和指令索引。

## 10. 校验与工具链

- `BytecodeSerializer.Serialize` 在写入前调用 `ModuleValidator.Validate`；
- `BytecodeSerializer.Deserialize` 读取后也调用 `ModuleValidator.Validate`；
- 模块校验还要求：常量类型为值类型、有限非零实常量的有效数字位数不超过
  模块精度、全局名唯一、函数名唯一、参数/局部变量名在函数内唯一且都符合
  `IdentifierRules`；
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
