using MiniLang.Core;

namespace MiniLang.Core.Bytecode;

/// <summary>一个全局变量的元数据。</summary>
public sealed record GlobalInfo(string Name, TypeRef Type);
