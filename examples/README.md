# MiniLang 示例

先构建项目：

```powershell
dotnet build MiniLang.slnx
```

然后在仓库根目录运行示例（也可以直接运行
`src/MiniLang.Cli/bin/Debug/net10.0/minilang.exe`）：

```powershell
dotnet run --project src/MiniLang.Cli -- run examples/hello.ml
dotnet run --project src/MiniLang.Cli -- run examples/fib.ml
dotnet run --project src/MiniLang.Cli -- run examples/numbers.ml
dotnet run --project src/MiniLang.Cli -- run examples/control.ml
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
```

`hello.ml` 输出：

```text
Hello, MiniLang!
true
3.14159
[i32; 10]
```

`fib.ml` 输出：

```text
55
```

`numbers.ml` 的输出：

```text
1267650600228229401496703205376
1267650600228229401496703205377
0.3
0.25
3.0
2
7
```

`numbers.ml` 使用 `int`/`real` 字面量后缀，演示任意精度类型；不带后缀的
整数和浮点字面量默认分别是 `i32` 和 `f64`。

`control.ml` 输出：

```text
16
3
2
1
```

`fixed_types.ml` 输出：

```text
120
127
250
1.5
0.3333333333333333
A
A
127.0
```

`arrays.ml` 输出：

```text
3
20
40
40
3
15
15
true
2
true
3
```

`fixed_arrays.ml` 输出：

```text
3
20
25
true
2
2
7
0
```

`type_values.ml` 输出：

```text
[i32; 2]
true
f64
40
type
30
```

`functions.ml` 输出：

```text
5
4.0
5
14
9
9
fn(i32, i32) -> i32
```

`closures.ml` 输出：

```text
1
2
15
3
7
```

`closures.ml` 演示逃逸闭包、按引用共享被捕获变量、闭包捕获参数以及闭包
捕获顶层块中的局部变量。

`function_arrays.ml` 输出：

```text
16
2
true
1
7
3
(fn(i32) -> i32)[]
[(fn(i32) -> i32); 2]
16
130
14
```

`function_arrays.ml` 演示函数类型数组的字面量、下标读写、函数数组参数/
返回值、函数数组闭包，以及固定长度和重复初始化。

`modules/main.ml` 输出：

```text
5
13
3
14
12
9
```

`modules/main.ml` 通过 `import` 使用 `math.ml` 和 `util.ml` 模块，演示
跨模块函数与全局变量访问、模块全局变量赋值、传递导入和依赖优先初始化。

`generics.ml` 输出：

```text
1
1.5
true
hello
11
7
0
3
4.0
3.5
42
9
```

`generics.ml` 演示泛型函数的类型推导、数组/函数类型参数、返回类型推导、
闭包实例化和函数值实例化。

`result.ml` 输出：

```text
true
5
true
division by zero
-1
true
true
5
i32
```

`result.ml` 演示 `Result<T>`/`error` 的 `ok`、`err`、`isOk`、`isErr`、
`unwrap`、`unwrapError`、`errorMessage`，以及 Result 数组、泛型
`unwrapOr` 和嵌套 `Result`。

`exceptions.ml` 输出：

```text
true
panicValue
true
before panic
recovered
defer one
after
cleanup
5
```

`exceptions.ml` 演示 `defer` 的后进先出顺序、`panic` 展开、`recover` 只在
延迟函数中直接调用时生效、`panicValue`/`noPanic` 比较，以及泛型函数中的
`defer`。

`structs_classes.ml` 输出：

```text
5
10
2
10
Ada
31
true
true
0
7
9
```

`structs_classes.ml` 演示 `struct` 值复制、`class` 引用与 `null`、字段和
实例方法、`this`、`new` 默认构造，以及由函数返回和传递用户类型。

汇编示例：

```powershell
dotnet run --project src/MiniLang.Cli -- asm examples/countdown.mlasm -o examples/countdown.mlbc
dotnet run --project src/MiniLang.Cli -- exec examples/countdown.mlbc
```

`countdown.mlasm` 输出：

```text
3
2
1
```

也可以把 `.ml` 编译为 `.mlbc`，再反汇编为规范的 `.mlasm`：

```powershell
dotnet run --project src/MiniLang.Cli -- compile examples/fib.ml -o examples/fib.mlbc
dotnet run --project src/MiniLang.Cli -- disasm examples/fib.mlbc -o examples/fib.mlasm
```

更多格式和语义说明见 [docs/README.md](../docs/README.md)。
