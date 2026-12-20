using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler;

/// <summary>
/// 一个源模块：文件路径、语法树、导入依赖和模块命名空间。
/// 编译时所有模块合并进一个字节码模块。
/// </summary>
internal sealed class SourceModule
{
    public SourceModule(
        string name,
        string filePath,
        CompilationUnit unit,
        bool isEntry,
        IReadOnlyList<SourceModule> dependencies,
        IReadOnlyDictionary<string, SourceModule> importsByName)
    {
        Name = name;
        FilePath = filePath;
        Unit = unit;
        IsEntry = isEntry;
        Dependencies = dependencies.ToArray();
        ImportsByName = new Dictionary<string, SourceModule>(
            importsByName,
            StringComparer.Ordinal);
    }

    /// <summary>模块命名空间名；入口模块使用内部名。</summary>
    public string Name { get; }

    /// <summary>用于诊断和调试信息的文件路径。</summary>
    public string FilePath { get; }

    public CompilationUnit Unit { get; }

    public bool IsEntry { get; }

    /// <summary>按 import 声明顺序排列的直接依赖。</summary>
    public IReadOnlyList<SourceModule> Dependencies { get; }

    /// <summary>按模块名索引的直接导入模块。</summary>
    public IReadOnlyDictionary<string, SourceModule> ImportsByName { get; }
}

internal sealed class LoadedProgram
{
    public LoadedProgram(
        SourceModule entry,
        IReadOnlyList<SourceModule> initializationOrder)
    {
        Entry = entry;
        InitializationOrder = initializationOrder;
    }

    public SourceModule Entry { get; }

    /// <summary>依赖优先的模块顺序，入口模块在最后。</summary>
    public IReadOnlyList<SourceModule> InitializationOrder { get; }
}
