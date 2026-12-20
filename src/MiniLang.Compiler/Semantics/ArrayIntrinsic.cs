namespace MiniLang.Compiler.Semantics;

/// <summary>编译器内建的数组函数。</summary>
internal enum ArrayIntrinsic
{
    Len,
    Push,
    Pop,
    Insert,
    Remove,
    Clear,
    IsEmpty,
    Contains,
    IndexOf
}
