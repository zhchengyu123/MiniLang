using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Vm;

public sealed partial class VirtualMachine
{
    private void WriteTrace(
        CallFrame frame,
        int instructionIndex,
        Instruction instruction)
    {
        if (_traceWriter is null)
        {
            return;
        }

        var builder = new StringBuilder();
        builder.Append("[step ")
            .Append(_stepCount)
            .Append("] ")
            .Append(frame.Function.Name)
            .Append('[')
            .Append(instructionIndex)
            .Append("] ")
            .Append(instruction)
            .Append(" | stack: [");

        for (int index = frame.StackBase;
             index < _stack.Count;
             index++)
        {
            if (index > frame.StackBase)
            {
                builder.Append(", ");
            }

            builder.Append(FormatTraceValue(_stack[index]));
        }

        builder.Append(']');
        _traceWriter.WriteLine(builder.ToString());
    }

    private VmRuntimeException RuntimeError(string message)
    {
        int? instructionIndex = _currentInstructionIndex >= 0
            ? _currentInstructionIndex
            : null;

        string? functionName = null;
        if (_currentFunctionId >= 0 &&
            _currentFunctionId < _module.Functions.Count)
        {
            functionName =
                _module.Functions[_currentFunctionId].Name;
        }

        SourceLocation? location = TryGetSourceLocation(
            _currentFunctionId,
            _currentInstructionIndex);
        IReadOnlyList<VmStackFrame> callStack = CaptureCallStack();

        return new VmRuntimeException(
            message,
            location,
            functionName,
            instructionIndex,
            callStack);
    }

    private IReadOnlyList<VmStackFrame> CaptureCallStack()
    {
        if (_frames.Count == 0)
        {
            return Array.Empty<VmStackFrame>();
        }

        var callStack = new VmStackFrame[_frames.Count];

        for (int index = _frames.Count - 1; index >= 0; index--)
        {
            CallFrame frame = _frames[index];
            int instructionIndex =
                index == _frames.Count - 1 &&
                _currentInstructionIndex >= 0
                    ? _currentInstructionIndex
                    : frame.InstructionIndex - 1;

            if (instructionIndex < 0)
            {
                instructionIndex = 0;
            }

            SourceLocation? location = TryGetSourceLocation(
                frame.FunctionId,
                instructionIndex);

            callStack[_frames.Count - 1 - index] = new VmStackFrame(
                frame.Function.Name,
                instructionIndex,
                location);
        }

        return Array.AsReadOnly(callStack);
    }

    private SourceLocation? TryGetSourceLocation(
        int functionId,
        int instructionIndex)
    {
        DebugInfo? debugInfo = _module.DebugInfo;

        if (debugInfo is null ||
            functionId < 0 ||
            functionId >= debugInfo.FunctionSpans.Count)
        {
            return null;
        }

        IReadOnlyList<DebugSpan> spans =
            debugInfo.FunctionSpans[functionId];

        int low = 0;
        int high = spans.Count - 1;

        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            DebugSpan span = spans[middle];

            if (span.InstructionIndex == instructionIndex)
            {
                return new SourceLocation(
                    debugInfo.Files[span.FileId],
                    span.Line,
                    span.Column,
                    span.Offset);
            }

            if (span.InstructionIndex < instructionIndex)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return null;
    }

    private static string FormatValue(Value value)
    {
        return value.ToString();
    }

    private static string FormatTraceValue(Value value)
    {
        string typeName = TypeRefInfo.ToKeyword(value.Type);

        string content = value.Type.Kind switch
        {
            TypeKind.Bool => value.AsBool() ? "true" : "false",
            TypeKind.String => QuoteForTrace(value.AsString()),
            TypeKind.Char => QuoteForTrace(value.ToString()),
            _ => value.ToString()
        };

        return typeName + ":" + content;
    }

    private static string QuoteForTrace(string text)
    {
        var builder = new StringBuilder(text.Length + 2);
        builder.Append('"');

        foreach (char character in text)
        {
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;

                case '\\':
                    builder.Append("\\\\");
                    break;

                case '\n':
                    builder.Append("\\n");
                    break;

                case '\r':
                    builder.Append("\\r");
                    break;

                case '\t':
                    builder.Append("\\t");
                    break;

                default:
                    if (char.IsControl(character))
                    {
                        builder.Append("\\u").Append(
                            ((int)character).ToString(
                                "X4",
                                CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static string TypeName(TypeRef type)
    {
        return TypeRefInfo.IsValid(type)
            ? TypeRefInfo.ToKeyword(type)
            : "<未知类型>";
    }
}
