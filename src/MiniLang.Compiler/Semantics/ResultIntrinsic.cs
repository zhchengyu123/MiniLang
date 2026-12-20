namespace MiniLang.Compiler.Semantics;

/// <summary>编译器内建的 Result 函数。</summary>
internal enum ResultIntrinsic
{
    Ok,
    Err,
    IsOk,
    IsErr,
    Unwrap,
    UnwrapError,
    ErrorMessage
}
