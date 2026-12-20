using MiniLang.Core;

namespace MiniLang.Vm;

/// <summary>
/// 虚拟机运行时错误。
/// </summary>
public sealed class VmRuntimeException : Exception
{
    public VmRuntimeException(
        string message,
        SourceLocation? location,
        string? functionName,
        int? instructionIndex)
        : base(FormatMessage(message, location, functionName, instructionIndex))
    {
        ErrorMessage = message;
        Location = location;
        FunctionName = functionName;
        InstructionIndex = instructionIndex;
    }

    /// <summary>不含位置前缀的错误消息。</summary>
    public string ErrorMessage { get; }

    /// <summary>出错指令的源码位置（模块带调试信息且该指令有跨度时）。</summary>
    public SourceLocation? Location { get; }

    /// <summary>当前函数名。</summary>
    public string? FunctionName { get; }

    /// <summary>当前函数内的指令索引。</summary>
    public int? InstructionIndex { get; }

    private static string FormatMessage(
        string message,
        SourceLocation? location,
        string? functionName,
        int? instructionIndex)
    {
        if (location is SourceLocation sourceLocation)
        {
            return sourceLocation + ": runtime error: " + message;
        }

        if (functionName is not null && instructionIndex is int index)
        {
            return functionName + "[" + index +
                "]: runtime error: " + message;
        }

        return "runtime error: " + message;
    }
}
