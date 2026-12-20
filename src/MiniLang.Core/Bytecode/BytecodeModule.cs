using MiniLang.Core;

namespace MiniLang.Core.Bytecode;

/// <summary>
/// 已编译的 MiniLang 字节码模块。
///
/// 模块只保存结构数据和代码，不保存语法树或编译器内部状态。
/// 结构正确性由 ModuleValidator 检查，.mlbc 编解码由 BytecodeSerializer 负责。
/// </summary>
public sealed class BytecodeModule
{
    /// <summary>当前 .mlbc 格式版本。</summary>
    public const ushort CurrentFormatVersion = 1;

    public BytecodeModule(
        int precision,
        int entryFunctionId,
        IReadOnlyList<Value> constants,
        IReadOnlyList<GlobalInfo> globals,
        IReadOnlyList<FunctionInfo> functions,
        DebugInfo? debugInfo = null)
    {
        ArgumentNullException.ThrowIfNull(constants);
        ArgumentNullException.ThrowIfNull(globals);
        ArgumentNullException.ThrowIfNull(functions);

        Precision = precision;
        EntryFunctionId = entryFunctionId;
        Constants = Array.AsReadOnly(constants.ToArray());
        Globals = Array.AsReadOnly(globals.ToArray());
        Functions = Array.AsReadOnly(functions.ToArray());
        DebugInfo = debugInfo;
    }

    /// <summary>模块级实数精度（有效十进制数字位数）。</summary>
    public int Precision { get; }

    /// <summary>入口函数在 Functions 中的索引。</summary>
    public int EntryFunctionId { get; }

    /// <summary>常量池。</summary>
    public IReadOnlyList<Value> Constants { get; }

    /// <summary>全局变量表。</summary>
    public IReadOnlyList<GlobalInfo> Globals { get; }

    /// <summary>函数表，包含隐式入口函数 $script。</summary>
    public IReadOnlyList<FunctionInfo> Functions { get; }

    /// <summary>可选调试信息。</summary>
    public DebugInfo? DebugInfo { get; }

    /// <summary>是否存在调试信息。</summary>
    public bool HasDebugInfo => DebugInfo is not null;
}
