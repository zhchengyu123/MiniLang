using MiniLang.Core;
using MiniLang.Core.Bytecode;

namespace MiniLang.Assembler;

internal sealed record AssemblyFileEntry(
    int Id,
    string Path,
    int Line,
    int Column);

internal sealed record AssemblyConstant(
    string Name,
    Value Value);

internal sealed record AssemblyGlobal(
    string Name,
    TypeRef Type);

internal sealed record AssemblyParameter(
    string Name,
    TypeRef Type);

internal sealed record AssemblyLocal(
    string Name,
    TypeRef Type);

internal sealed record AssemblyLabel(
    int InstructionIndex,
    int Line,
    int Column);

internal sealed record AssemblyPendingLocation(
    int FileId,
    int Line,
    int Column,
    int Offset,
    int SourceLine,
    int SourceColumn);

internal sealed class AssemblyInstruction
{
    public AssemblyInstruction(
        OpCode code,
        int line,
        string? symbolName = null,
        int symbolColumn = 0,
        int argumentCount = 0,
        int argumentCountColumn = 0,
        int? firstNumber = null)
    {
        Code = code;
        Line = line;
        SymbolName = symbolName;
        SymbolColumn = symbolColumn;
        ArgumentCount = argumentCount;
        ArgumentCountColumn = argumentCountColumn;
        FirstNumber = firstNumber;
    }

    public OpCode Code { get; }

    public int Line { get; }

    public string? SymbolName { get; }

    public int SymbolColumn { get; }

    public int ArgumentCount { get; }

    public int ArgumentCountColumn { get; }

    public int? FirstNumber { get; }
}

internal sealed class AssemblyFunction
{
    public AssemblyFunction(
        string name,
        int line,
        int column,
        TypeRef returnType)
    {
        Name = name;
        Line = line;
        Column = column;
        ReturnType = returnType;
    }

    public string Name { get; }

    public int Line { get; }

    public int Column { get; }

    public TypeRef ReturnType { get; }

    public List<AssemblyParameter> Parameters { get; } = new();

    public List<AssemblyLocal> Locals { get; } = new();

    public Dictionary<string, int> SlotIndexes { get; } =
        new(StringComparer.Ordinal);

    public List<AssemblyInstruction> Instructions { get; } = new();

    public Dictionary<string, AssemblyLabel> Labels { get; } =
        new(StringComparer.Ordinal);

    public List<DebugSpan> DebugSpans { get; } = new();

    public AssemblyPendingLocation? PendingLocation { get; set; }

    public bool BodyStarted { get; set; }
}
