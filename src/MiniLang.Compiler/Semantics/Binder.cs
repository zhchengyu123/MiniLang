using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Compiler;
using MiniLang.Compiler.Syntax;
using MiniLang.Numerics;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Semantics;

/// <summary>
/// 语义分析与符号绑定。
///
/// Binder 完成以下工作：
/// - 收集显式返回类型函数的签名；
/// - 按源码顺序绑定全局变量、函数体和顶层语句；
/// - 处理作用域、块遮蔽、类型转换和 return 类型推导；
/// - 解析函数调用和内置函数重载；
/// - 记录函数调用图，检查递归/相互递归函数的显式返回类型规则。
///
/// Binder 会把表达式类型、变量符号、调用目标等注解直接写入 AST；
/// 后续 CodeGenerator 只负责根据这些注解生成指令。
///
/// 实现按职责拆分到 Binder.Functions.cs、Binder.Declarations.cs、
/// Binder.Statements.cs、Binder.Expressions.cs、Binder.References.cs、
/// Binder.Calls.cs、Binder.Generics.cs、Binder.Intrinsics.cs、
/// Binder.Modules.cs 和 Binder.Validation.cs；本文件只包含绑定状态、
/// 构造、入口流程和公共查询。
/// </summary>
internal sealed partial class Binder
{
    private readonly SourceModule _entryModule;

    private readonly IReadOnlyList<SourceModule> _modules;

    private readonly Dictionary<SourceModule, ModuleBinding> _moduleBindings =
        new();

    private readonly RealContext _realContext;

    private readonly List<FunctionSymbol> _functions = new();

    private readonly List<GlobalVariableSymbol> _globals = new();

    private readonly List<TypeSymbol> _types = new();

    private readonly Dictionary<string, TypeSymbol> _typesByCanonicalName =
        new(StringComparer.Ordinal);

    private readonly Dictionary<int, HashSet<int>> _callEdges = new();

    private readonly Queue<PendingGenericSpecialization>
        _pendingGenericSpecializations = new();

    private FunctionSymbol? _entryFunction;

    private int _typeQueryDepth;

    private int _genericSpecializationCount;

    private FunctionContext? _context;

    private ModuleBinding? _currentModule;

    private GenericVisibility? _genericVisibility;

    public Binder(LoadedProgram program, CompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(options);

        _entryModule = program.Entry;
        _modules = program.InitializationOrder;
        _realContext = new RealContext(options.Precision);

        foreach (SourceModule module in _modules)
        {
            _moduleBindings.Add(module, new ModuleBinding(module));
        }
    }

    public CompilationUnit Unit => _entryModule.Unit;

    public SourceModule EntryModule => _entryModule;

    public IReadOnlyList<SourceModule> Modules => _modules;

    public FunctionSymbol EntryFunction =>
        _entryFunction ??
        throw new InvalidOperationException("Binder 尚未完成函数准备阶段。");

    public IReadOnlyList<FunctionSymbol> Functions => _functions;

    public IReadOnlyList<GlobalVariableSymbol> Globals => _globals;

    public IReadOnlyList<TypeSymbol> Types => _types;

    public TypeSymbol? FindTypeSymbol(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!type.IsUserType ||
            type.UserTypeName is null)
        {
            return null;
        }

        return _typesByCanonicalName.TryGetValue(
            type.UserTypeName,
            out TypeSymbol? symbol)
            ? symbol
            : null;
    }

    public void Bind()
    {
        PrepareTypes();
        PrepareFunctions();

        var scriptContext = new FunctionContext(
            _entryFunction!,
            isFunctionBody: false,
            isInferenceMode: false,
            callerFunctionId: null,
            lexicalParent: null);

        _context = scriptContext;

        try
        {
            foreach (SourceModule module in _modules)
            {
                _currentModule = _moduleBindings[module];

                foreach (TopLevelItem item in module.Unit.Items)
                {
                    switch (item)
                    {
                        case ImportDeclaration:
                            break;

                        case TypeDeclaration:
                            break;

                        case FunctionDeclaration function:
                            if (function.TypeParameters.Count > 0)
                            {
                                break;
                            }

                            BindFunction(function);
                            break;

                        case GlobalVariableDeclaration global:
                            BindGlobalVariable(global);
                            break;

                        case TopLevelStatementItem statement:
                            if (!module.IsEntry)
                            {
                                throw Error(
                                    statement.Location,
                                    "导入模块只允许类型声明、函数声明、全局变量声明和 import，不能包含顶层执行语句。");
                            }

                            BindStatement(statement.Statement);
                            break;

                        default:
                            throw new InvalidOperationException(
                                "未知的顶层语法节点。");
                    }
                }
            }
        }
        finally
        {
            _context = null;
        }

        BindMethodBodies();
        BindPendingGenericSpecializations();
        CheckRecursionRules();
        ValidateOverloadSignatures();
    }

    private void BindPendingGenericSpecializations()
    {
        while (_pendingGenericSpecializations.Count > 0)
        {
            PendingGenericSpecialization pending =
                _pendingGenericSpecializations.Dequeue();
            ModuleBinding? previousModule = _currentModule;
            GenericVisibility? previousVisibility = _genericVisibility;
            _currentModule = pending.Template.Module;
            _genericVisibility = pending.Template.Visibility;

            try
            {
                BindFunction(
                    pending.Declaration,
                    lexicalParent: null);
            }
            finally
            {
                _currentModule = previousModule;
                _genericVisibility = previousVisibility;
            }
        }
    }
}
