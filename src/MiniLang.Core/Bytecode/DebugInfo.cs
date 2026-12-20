namespace MiniLang.Core.Bytecode;

/// <summary>
/// 模块的可选调试信息。
/// Files 是文件表，FunctionSpans 按函数表顺序为每个函数保存调试跨度。
/// </summary>
public sealed class DebugInfo
{
    public DebugInfo(
        IReadOnlyList<string> files,
        IReadOnlyList<IReadOnlyList<DebugSpan>> functionSpans)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(functionSpans);

        string[] copiedFiles = files.ToArray();
        var copiedFunctionSpans =
            new IReadOnlyList<DebugSpan>[functionSpans.Count];

        for (int index = 0; index < functionSpans.Count; index++)
        {
            IReadOnlyList<DebugSpan>? spans = functionSpans[index];
            if (spans is null)
            {
                throw new ArgumentException(
                    "调试跨度列表不能包含 null。",
                    nameof(functionSpans));
            }

            copiedFunctionSpans[index] =
                Array.AsReadOnly(spans.ToArray());
        }

        Files = Array.AsReadOnly(copiedFiles);
        FunctionSpans = Array.AsReadOnly(copiedFunctionSpans);
    }

    /// <summary>调试文件表。</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>按函数表顺序保存的调试跨度。</summary>
    public IReadOnlyList<IReadOnlyList<DebugSpan>> FunctionSpans { get; }
}
