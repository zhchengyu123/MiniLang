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
```

`hello.ml` 输出：

```text
Hello, MiniLang!
true
3.14159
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
