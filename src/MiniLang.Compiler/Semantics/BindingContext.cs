using MiniLang.Core;

namespace MiniLang.Compiler.Semantics;

/// <summary>一次返回值记录，用于推导省略返回类型的函数。</summary>
internal readonly record struct ReturnRecord(
    TypeRef Type,
    SourceLocation Location);

/// <summary>按名称查找到的变量及其闭包捕获深度。</summary>
internal readonly record struct VariableAccess(
    VariableSymbol Symbol,
    int CaptureDepth);

/// <summary>一个块级局部作用域。</summary>
internal sealed class LocalScope
{
    public Dictionary<string, LocalVariableSymbol> Symbols { get; } =
        new(StringComparer.Ordinal);
}

/// <summary>
/// 函数体绑定上下文：跟踪当前函数、作用域、槽位分配和 return 记录。
/// </summary>
internal sealed class FunctionContext
{
    public FunctionContext(
        FunctionSymbol function,
        bool isFunctionBody,
        bool isInferenceMode,
        int? callerFunctionId,
        FunctionContext? lexicalParent)
    {
        Function = function;
        IsFunctionBody = isFunctionBody;
        IsInferenceMode = isInferenceMode;
        CallerFunctionId = callerFunctionId;
        LexicalParent = lexicalParent;
    }

    public FunctionSymbol Function { get; }

    public bool IsFunctionBody { get; }

    public bool IsInferenceMode { get; }

    public int? CallerFunctionId { get; }

    public FunctionContext? LexicalParent { get; }

    public SlotAllocator Allocator { get; } = new();

    public List<LocalScope> Scopes { get; } = new();

    public int LoopDepth { get; set; }

    public List<ReturnRecord> ValueReturns { get; } = new();

    public List<SourceLocation> BareReturns { get; } = new();

    /// <summary>实例方法绑定时指向隐藏接收者参数；普通函数和匿名函数为 null。</summary>
    public LocalVariableSymbol? ThisVariable { get; set; }
}

/// <summary>为函数参数和局部变量分配唯一槽位名称。</summary>
internal sealed class SlotAllocator
{
    private readonly HashSet<string> _slotNames =
        new(StringComparer.Ordinal);

    private int _nextSlot;

    public void RegisterParameter(string name)
    {
        if (!_slotNames.Add(name))
        {
            throw new InvalidOperationException(
                "函数参数名重复。");
        }

        _nextSlot++;
    }

    public (string SlotName, int Slot) Allocate(string name)
    {
        string candidate = name;
        int suffix = 1;

        while (!_slotNames.Add(candidate))
        {
            candidate = name + "$" + suffix;
            suffix++;
        }

        int slot = _nextSlot;
        _nextSlot++;
        return (candidate, slot);
    }
}
