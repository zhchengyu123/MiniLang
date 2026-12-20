namespace MiniLang.Core.Bytecode;

/// <summary>
/// 一条指令对应的源码位置。
/// Line、Column 从 1 开始，Offset 从 0 开始。
/// </summary>
public readonly record struct DebugSpan(
    int InstructionIndex,
    int FileId,
    int Line,
    int Column,
    int Offset);
