using MiniLang.Core;
using MiniLang.Compiler.Lexing;
using MiniLang.Compiler.Syntax;

namespace MiniLang.Compiler;

/// <summary>
/// 读取源代码文件、解析 import 语句并构建模块依赖图。
/// 所有模块在编译时合并进一个字节码模块。
/// </summary>
internal sealed class ModuleLoader
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private static readonly HashSet<string> ReservedModuleNames =
        new(StringComparer.Ordinal)
        {
            "var",
            "fn",
            "if",
            "else",
            "while",
            "for",
            "return",
            "defer",
            "noPanic",
            "break",
            "continue",
            "true",
            "false",
            "typeof",
            "import",
            "Result"
        };

    private readonly CompileOptions _options;
    private readonly Dictionary<string, SourceModule> _loadedByPath =
        new(PathComparer);
    private readonly HashSet<string> _loadingPaths =
        new(PathComparer);
    private readonly Dictionary<string, string> _moduleNames =
        new(StringComparer.Ordinal);

    public ModuleLoader(CompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public LoadedProgram Load(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        string entryPath = string.IsNullOrEmpty(_options.FilePath)
            ? "<source>"
            : _options.FilePath;
        bool isPlaceholder = IsPlaceholderPath(entryPath);
        string entryKey = isPlaceholder
            ? "<entry>"
            : GetPathKey(entryPath);
        string entryBaseDirectory = GetBaseDirectory(entryPath);

        SourceModule entry = LoadModule(
            entryPath,
            entryKey,
            source,
            isEntry: true,
            entryBaseDirectory,
            moduleName: "$entry");

        var order = new List<SourceModule>();
        var visited = new HashSet<SourceModule>();

        void Visit(SourceModule module)
        {
            if (!visited.Add(module))
            {
                return;
            }

            foreach (SourceModule dependency in module.Dependencies)
            {
                Visit(dependency);
            }

            order.Add(module);
        }

        Visit(entry);
        return new LoadedProgram(entry, order);
    }

    private SourceModule LoadModule(
        string diagnosticPath,
        string pathKey,
        string source,
        bool isEntry,
        string baseDirectory,
        string moduleName)
    {
        if (!_loadingPaths.Add(pathKey))
        {
            throw new InvalidOperationException(
                "模块路径正在加载中：" + pathKey);
        }

        var lexer = new Lexer(source, diagnosticPath);
        List<Token> tokens = lexer.Tokenize();

        var parser = new Parser(tokens);
        CompilationUnit unit = parser.ParseCompilationUnit();

        if (!isEntry)
        {
            foreach (TopLevelItem item in unit.Items)
            {
                if (item is TopLevelStatementItem statement)
                {
                    throw Error(
                        statement.Location,
                        "导入模块只允许函数声明、全局变量声明和 import，不能包含顶层执行语句。");
                }
            }
        }

        var imports = new List<ImportDeclaration>();

        foreach (TopLevelItem item in unit.Items)
        {
            if (item is ImportDeclaration importDeclaration)
            {
                imports.Add(importDeclaration);
            }
        }

        var dependencies = new List<SourceModule>();
        var importsByName =
            new Dictionary<string, SourceModule>(StringComparer.Ordinal);

        foreach (ImportDeclaration import in imports)
        {
            string fullPath;

            try
            {
                fullPath = Path.GetFullPath(
                    Path.Combine(baseDirectory, import.Path));
            }
            catch (Exception exception)
                when (IsFileAccessException(exception))
            {
                throw Error(
                    import.PathLocation,
                    "无法解析 import 路径 '" + import.Path +
                    "'：" + exception.Message);
            }

            if (_loadingPaths.Contains(fullPath))
            {
                throw Error(
                    import.PathLocation,
                    "检测到循环导入：'" + import.Path +
                    "' 指向正在加载的模块。");
            }

            SourceModule target;

            if (_loadedByPath.TryGetValue(fullPath, out SourceModule? existing))
            {
                target = existing;
            }
            else
            {
                string targetName =
                    Path.GetFileNameWithoutExtension(fullPath);

                if (!IsValidModuleName(targetName))
                {
                    throw Error(
                        import.PathLocation,
                        "导入文件名 '" + targetName +
                        "' 不能作为模块名；模块名必须是合法的源码标识符。");
                }

                if (_moduleNames.TryGetValue(
                        targetName,
                        out string? existingPath))
                {
                    throw Error(
                        import.PathLocation,
                        "模块名 '" + targetName + "' 冲突：'" +
                        existingPath + "' 和 '" + fullPath + "'。");
                }

                string targetSource;

                try
                {
                    targetSource = File.ReadAllText(fullPath);
                }
                catch (Exception exception)
                    when (IsFileAccessException(exception))
                {
                    throw Error(
                        import.PathLocation,
                        "无法读取导入文件 '" + import.Path +
                        "'：" + exception.Message);
                }

                _moduleNames.Add(targetName, fullPath);
                string targetBaseDirectory =
                    Path.GetDirectoryName(fullPath) ?? baseDirectory;
                target = LoadModule(
                    fullPath,
                    fullPath,
                    targetSource,
                    isEntry: false,
                    targetBaseDirectory,
                    targetName);
            }

            if (importsByName.ContainsKey(target.Name))
            {
                throw Error(
                    import.PathLocation,
                    "模块 '" + target.Name + "' 被重复导入。");
            }

            importsByName.Add(target.Name, target);

            if (!dependencies.Contains(target))
            {
                dependencies.Add(target);
            }
        }

        var module = new SourceModule(
            moduleName,
            diagnosticPath,
            unit,
            isEntry,
            dependencies,
            importsByName);

        _loadingPaths.Remove(pathKey);
        _loadedByPath[pathKey] = module;
        return module;
    }

    private static bool IsValidModuleName(string name)
    {
        if (!IdentifierRules.IsValidIdentifier(name) ||
            name.Contains('$', StringComparison.Ordinal) ||
            ReservedModuleNames.Contains(name) ||
            TypeRefInfo.TryParseKeyword(name, out _))
        {
            return false;
        }

        return true;
    }

    private static bool IsPlaceholderPath(string path)
    {
        return path.Length >= 2 &&
               path[0] == '<' &&
               path[^1] == '>';
    }

    private static string GetBaseDirectory(string filePath)
    {
        if (IsPlaceholderPath(filePath))
        {
            return Directory.GetCurrentDirectory();
        }

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            return Path.GetDirectoryName(fullPath) ??
                   Directory.GetCurrentDirectory();
        }
        catch (Exception exception)
            when (IsFileAccessException(exception))
        {
            return Directory.GetCurrentDirectory();
        }
    }

    private static string GetPathKey(string filePath)
    {
        try
        {
            return Path.GetFullPath(filePath);
        }
        catch (Exception exception)
            when (IsFileAccessException(exception))
        {
            return filePath;
        }
    }

    private static bool IsFileAccessException(Exception exception)
    {
        return exception is IOException or
               UnauthorizedAccessException or
               ArgumentException or
               NotSupportedException;
    }

    private static CompileException Error(
        SourceLocation location,
        string message)
    {
        return new CompileException(location, message);
    }
}
