namespace MiniLang.Compiler.Semantics;

/// <summary>编译器内建的 panic/recover 函数。</summary>
internal enum ExceptionIntrinsic
{
    Panic,
    Recover
}
