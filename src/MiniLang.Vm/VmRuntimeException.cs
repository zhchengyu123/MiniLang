using System.Text;
using MiniLang.Core;

namespace MiniLang.Vm;

/// <summary>
/// 虚拟机运行时错误。
/// </summary>
public sealed class VmRuntimeException : Exception
{
    private const int MaxDisplayedCallFrames = 16;

    public VmRuntimeException(
        string message,
        SourceLocation? location,
        string? functionName,
        int? instructionIndex)
        : this(
            message,
            location,
            functionName,
            instructionIndex,
            Array.Empty<VmStackFrame>())
    {
    }

    public VmRuntimeException(
        string message,
        SourceLocation? location,
        string? functionName,
        int? instructionIndex,
        IReadOnlyList<VmStackFrame> callStack,
        string errorLabel = "runtime error")
        : base(FormatMessage(
            message,
            location,
            functionName,
            instructionIndex,
            callStack,
            errorLabel))
    {
        ArgumentNullException.ThrowIfNull(callStack);

        ErrorMessage = message;
        Location = location;
        FunctionName = functionName;
        InstructionIndex = instructionIndex;
        CallStack = Array.AsReadOnly(callStack.ToArray());
    }

    /// <summary>不含位置前缀的错误消息。</summary>
    public string ErrorMessage { get; }

    /// <summary>出错指令的源码位置（模块带调试信息且该指令有跨度时）。</summary>
    public SourceLocation? Location { get; }

    /// <summary>当前函数名。</summary>
    public string? FunctionName { get; }

    /// <summary>当前函数内的指令索引。</summary>
    public int? InstructionIndex { get; }

    /// <summary>活动调用帧，最近的调用在最前面。</summary>
    public IReadOnlyList<VmStackFrame> CallStack { get; }

    private static string FormatMessage(
        string message,
        SourceLocation? location,
        string? functionName,
        int? instructionIndex,
        IReadOnlyList<VmStackFrame>? callStack,
        string errorLabel)
    {
        string header;

        if (location is SourceLocation sourceLocation)
        {
            header = sourceLocation + ": " + errorLabel + ": " + message;
        }
        else if (functionName is not null && instructionIndex is int index)
        {
            header = functionName + "[" + index +
                "]: " + errorLabel + ": " + message;
        }
        else
        {
            header = errorLabel + ": " + message;
        }

        if (callStack is null || callStack.Count <= 1)
        {
            return header;
        }

        var builder = new StringBuilder(header);
        builder.Append('\n')
            .Append("调用栈（最近的在前）:");

        int displayedCount = Math.Min(
            callStack.Count,
            MaxDisplayedCallFrames);

        for (int index = 0; index < displayedCount; index++)
        {
            VmStackFrame frame = callStack[index];
            builder.Append('\n')
                .Append("  at ")
                .Append(frame.FunctionName)
                .Append('[')
                .Append(frame.InstructionIndex)
                .Append(']');

            if (frame.Location is SourceLocation frameLocation)
            {
                builder.Append(" (")
                    .Append(frameLocation)
                    .Append(')');
            }
        }

        if (callStack.Count > displayedCount)
        {
            builder.Append('\n')
                .Append("  ... 省略 ")
                .Append(callStack.Count - displayedCount)
                .Append(" 个调用帧");
        }

        return builder.ToString();
    }
}
