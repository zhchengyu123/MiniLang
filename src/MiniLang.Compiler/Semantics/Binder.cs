using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Compiler;
using MiniLang.Compiler.Syntax;
using MiniLang.Numerics;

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
/// </summary>
internal sealed class Binder
{
    private static readonly Dictionary<string, ArrayIntrinsic>
        ArrayIntrinsicsByName = new(StringComparer.Ordinal)
        {
            ["len"] = ArrayIntrinsic.Len,
            ["push"] = ArrayIntrinsic.Push,
            ["pop"] = ArrayIntrinsic.Pop,
            ["insert"] = ArrayIntrinsic.Insert,
            ["remove"] = ArrayIntrinsic.Remove,
            ["clear"] = ArrayIntrinsic.Clear,
            ["isEmpty"] = ArrayIntrinsic.IsEmpty,
            ["contains"] = ArrayIntrinsic.Contains,
            ["indexOf"] = ArrayIntrinsic.IndexOf
        };

    private static readonly Dictionary<string, ResultIntrinsic>
        ResultIntrinsicsByName = new(StringComparer.Ordinal)
        {
            ["ok"] = ResultIntrinsic.Ok,
            ["err"] = ResultIntrinsic.Err,
            ["isOk"] = ResultIntrinsic.IsOk,
            ["isErr"] = ResultIntrinsic.IsErr,
            ["unwrap"] = ResultIntrinsic.Unwrap,
            ["unwrapError"] = ResultIntrinsic.UnwrapError,
            ["errorMessage"] = ResultIntrinsic.ErrorMessage
        };

    private static readonly Dictionary<string, ExceptionIntrinsic>
        ExceptionIntrinsicsByName = new(StringComparer.Ordinal)
        {
            ["panic"] = ExceptionIntrinsic.Panic,
            ["recover"] = ExceptionIntrinsic.Recover
        };

    private static readonly HashSet<string> ReservedNames =
        new(
            BuiltinCatalog.All
                .Select(item => item.SourceName)
                .Concat(ArrayIntrinsicsByName.Keys)
                .Concat(ResultIntrinsicsByName.Keys)
                .Concat(ExceptionIntrinsicsByName.Keys),
            StringComparer.Ordinal);

    private readonly SourceModule _entryModule;
    private readonly IReadOnlyList<SourceModule> _modules;
    private readonly Dictionary<SourceModule, ModuleBinding> _moduleBindings =
        new();
    private readonly RealContext _realContext;
    private readonly List<FunctionSymbol> _functions = new();
    private readonly List<GlobalVariableSymbol> _globals = new();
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

    /// <summary>完整语法树，带有绑定阶段写入的注解。</summary>
    public CompilationUnit Unit => _entryModule.Unit;

    public SourceModule EntryModule => _entryModule;

    public IReadOnlyList<SourceModule> Modules => _modules;

    /// <summary>隐式入口函数 $script。</summary>
    public FunctionSymbol EntryFunction =>
        _entryFunction ??
        throw new InvalidOperationException("Binder 尚未完成函数准备阶段。");

    /// <summary>模块函数表顺序：$script 在 0，其后是源码顺序的用户函数。</summary>
    public IReadOnlyList<FunctionSymbol> Functions => _functions;

    /// <summary>按全局槽顺序排列的全局变量。</summary>
    public IReadOnlyList<GlobalVariableSymbol> Globals => _globals;

    /// <summary>执行完整绑定。</summary>
    public void Bind()
    {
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
                                    "导入模块只允许函数声明、全局变量声明和 import，不能包含顶层执行语句。");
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

    private void PrepareFunctions()
    {
        _entryFunction = new FunctionSymbol(
            "$script",
            "$script",
            0,
            _entryModule.Unit.EndLocation,
            TypeRef.Void,
            Array.Empty<TypeRef>(),
            Array.Empty<string>(),
            isReturnTypeInferred: false,
            isSignatureAvailable: true);

        _functions.Add(_entryFunction);

        foreach (SourceModule module in _modules)
        {
            ModuleBinding binding = _moduleBindings[module];
            var functionNameCounts =
                new Dictionary<string, int>(StringComparer.Ordinal);
            var genericDeclarations =
                new List<FunctionDeclaration>();
            var genericNames =
                new Dictionary<string, FunctionDeclaration>(
                    StringComparer.Ordinal);

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is not FunctionDeclaration declaration)
                {
                    continue;
                }

                if (IsReservedName(declaration.Name))
                {
                    throw Error(
                        declaration.NameLocation,
                        "函数名 '" + declaration.Name +
                        "' 是保留的内置函数名。");
                }

                if (declaration.TypeParameters.Count > 0)
                {
                    if (!genericNames.TryAdd(
                            declaration.Name,
                            declaration))
                    {
                        throw Error(
                            declaration.NameLocation,
                            "泛型函数名重复：'" + declaration.Name +
                            "'；第一版不支持泛型函数重载。");
                    }

                    genericDeclarations.Add(declaration);
                }
                else
                {
                    functionNameCounts.TryGetValue(
                        declaration.Name,
                        out int count);
                    functionNameCounts[declaration.Name] = count + 1;
                }
            }

            foreach (FunctionDeclaration generic in
                     genericDeclarations)
            {
                if (functionNameCounts.ContainsKey(generic.Name))
                {
                    throw Error(
                        generic.NameLocation,
                        "函数名 '" + generic.Name +
                        "' 不能同时用于泛型函数和普通函数。");
                }
            }

            foreach (FunctionDeclaration generic in
                     genericDeclarations)
            {
                GenericFunctionTemplate template =
                    CreateGenericFunctionTemplate(
                        generic,
                        binding);
                binding.GenericFunctionsByName.Add(
                    generic.Name,
                    template);
            }

            var functionNameOrdinals =
                new Dictionary<string, int>(StringComparer.Ordinal);
            int nextFunctionId = _functions.Count;

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is not FunctionDeclaration declaration ||
                    declaration.TypeParameters.Count > 0)
                {
                    continue;
                }

                functionNameOrdinals.TryGetValue(
                    declaration.Name,
                    out int ordinal);
                ordinal++;
                functionNameOrdinals[declaration.Name] = ordinal;

                string baseName = module.IsEntry
                    ? declaration.Name
                    : module.Name + "$" + declaration.Name;
                string moduleName =
                    functionNameCounts[declaration.Name] > 1
                        ? baseName + "$" + ordinal
                        : baseName;
                FunctionSymbol symbol = CreateFunctionSymbol(
                    declaration,
                    declaration.Name,
                    moduleName,
                    nextFunctionId);

                if (!binding.FunctionsByName.TryGetValue(
                        declaration.Name,
                        out List<FunctionSymbol>? overloads))
                {
                    overloads = new List<FunctionSymbol>();
                    binding.FunctionsByName.Add(
                        declaration.Name,
                        overloads);
                }

                overloads.Add(symbol);
                _functions.Add(symbol);
                nextFunctionId++;
            }

            if (genericDeclarations.Count > 0)
            {
                var itemIndexes = new Dictionary<TopLevelItem, int>();

                for (int index = 0;
                     index < module.Unit.Items.Count;
                     index++)
                {
                    itemIndexes[module.Unit.Items[index]] = index;
                }

                foreach (FunctionDeclaration generic in
                         genericDeclarations)
                {
                    int templateIndex = itemIndexes[generic];
                    var visibleGlobals =
                        new HashSet<string>(StringComparer.Ordinal);

                    for (int index = 0;
                         index < templateIndex;
                         index++)
                    {
                        if (module.Unit.Items[index] is
                            GlobalVariableDeclaration global)
                        {
                            visibleGlobals.Add(
                                global.Declaration.Name);
                        }
                    }

                    var visibleFunctionIds = new HashSet<int>();

                    foreach (TopLevelItem item in module.Unit.Items)
                    {
                        if (item is not FunctionDeclaration declaration ||
                            declaration.Symbol is not FunctionSymbol symbol)
                        {
                            continue;
                        }

                        int index = itemIndexes[declaration];

                        if (index < templateIndex ||
                            (!symbol.IsReturnTypeInferred &&
                             !symbol.IsSignatureDeferred))
                        {
                            visibleFunctionIds.Add(symbol.FunctionId);
                        }
                    }

                    GenericFunctionTemplate template =
                        binding.GenericFunctionsByName[generic.Name];
                    template.Visibility = new GenericVisibility(
                        binding,
                        visibleGlobals,
                        visibleFunctionIds);
                }
            }
        }
    }

    private FunctionSymbol CreateFunctionSymbol(
        FunctionDeclaration declaration,
        string sourceName,
        string moduleName,
        int functionId)
    {
        ValidateParameters(declaration);

        bool hasDeferredSignature =
            declaration.Parameters.Any(
                parameter => parameter.Type.Type is null) ||
            (declaration.ReturnTypeSyntax is not null &&
             declaration.ReturnTypeSyntax.Type is null);

        TypeRef[] parameterTypes = declaration.Parameters
            .Select(parameter => parameter.Type.Type ?? TypeRef.Void)
            .ToArray();
        string[] parameterNames = declaration.Parameters
            .Select(parameter => parameter.Name)
            .ToArray();

        bool isReturnTypeInferred =
            declaration.ReturnTypeSyntax is null;
        TypeRef returnType =
            declaration.ReturnTypeSyntax?.Type ?? TypeRef.Void;

        var symbol = new FunctionSymbol(
            sourceName,
            moduleName,
            functionId,
            declaration.NameLocation,
            returnType,
            parameterTypes,
            parameterNames,
            isReturnTypeInferred,
            isSignatureAvailable:
                !isReturnTypeInferred && !hasDeferredSignature,
            isSignatureDeferred: hasDeferredSignature);

        symbol.Declaration = declaration;
        declaration.Symbol = symbol;
        return symbol;
    }

    private GenericFunctionTemplate CreateGenericFunctionTemplate(
        FunctionDeclaration declaration,
        ModuleBinding module)
    {
        if (declaration.ReturnTypeSyntax is null)
        {
            throw Error(
                declaration.NameLocation,
                "泛型函数必须显式声明返回类型。");
        }

        if (declaration.ReturnTypeSyntax.Type is null)
        {
            throw Error(
                declaration.ReturnTypeSyntax.Location,
                "泛型函数签名不能使用 typeof 类型表达式。");
        }

        foreach (ParameterSyntax parameter in declaration.Parameters)
        {
            if (parameter.Type.Type is null)
            {
                throw Error(
                    parameter.Type.Location,
                    "泛型函数签名不能使用 typeof 类型表达式。");
            }
        }

        ValidateParameters(declaration);

        var typeParameterNames =
            new HashSet<string>(StringComparer.Ordinal);

        foreach (string typeParameter in declaration.TypeParameters)
        {
            if (IsReservedName(typeParameter))
            {
                throw Error(
                    declaration.NameLocation,
                    "类型参数名 '" + typeParameter +
                    "' 不能使用内置函数名。");
            }

            if (!typeParameterNames.Add(typeParameter))
            {
                throw Error(
                    declaration.NameLocation,
                    "类型参数重复：'" + typeParameter + "'。");
            }
        }

        TypeRef[] parameterTypes = declaration.Parameters
            .Select(parameter => parameter.Type.Type!)
            .ToArray();

        foreach (TypeRef parameterType in parameterTypes)
        {
            if (!TypeRefInfo.IsValueType(parameterType))
            {
                throw Error(
                    declaration.NameLocation,
                    "泛型函数参数类型不能是 void。");
            }
        }

        TypeRef returnType = declaration.ReturnTypeSyntax.Type;

        if (!TypeRefInfo.IsValid(returnType))
        {
            throw Error(
                declaration.ReturnTypeSyntax.Location,
                "泛型函数返回类型无效。");
        }

        TypeRef functionType = TypeRef.FunctionTypeOf(
            parameterTypes,
            returnType);
        var usedTypeParameters =
            new HashSet<string>(StringComparer.Ordinal);
        CollectTypeParameterNames(functionType, usedTypeParameters);

        foreach (string typeParameter in declaration.TypeParameters)
        {
            if (!usedTypeParameters.Contains(typeParameter))
            {
                throw Error(
                    declaration.NameLocation,
                    "类型参数 '" + typeParameter +
                    "' 没有出现在函数签名中，无法推导类型实参。");
            }
        }

        foreach (string used in usedTypeParameters)
        {
            if (!typeParameterNames.Contains(used))
            {
                throw Error(
                    declaration.NameLocation,
                    "未知类型参数 '" + used + "'。");
            }
        }

        string baseName = module.Source.IsEntry
            ? declaration.Name
            : module.Source.Name + "$" + declaration.Name;

        return new GenericFunctionTemplate(
            declaration,
            module,
            declaration.TypeParameters,
            parameterTypes,
            returnType,
            functionType,
            baseName);
    }

    private static void CollectTypeParameterNames(
        TypeRef type,
        HashSet<string> names)
    {
        if (type.IsTypeParameter)
        {
            if (!string.IsNullOrEmpty(type.TypeParameterName))
            {
                names.Add(type.TypeParameterName);
            }

            return;
        }

        if (type.IsArray && type.ElementType is not null)
        {
            CollectTypeParameterNames(type.ElementType, names);
            return;
        }

        if (type.IsFunction && type.FunctionType is not null)
        {
            foreach (TypeRef parameter in
                     type.FunctionType.ParameterTypes)
            {
                CollectTypeParameterNames(parameter, names);
            }

            CollectTypeParameterNames(
                type.FunctionType.ReturnType,
                names);
            return;
        }

        if (type.IsResult && type.ResultTypeArgument is not null)
        {
            CollectTypeParameterNames(
                type.ResultTypeArgument,
                names);
        }
    }

    private void ValidateParameters(FunctionDeclaration declaration)
    {
        var parameterNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (ParameterSyntax parameter in declaration.Parameters)
        {
            if (IsReservedName(parameter.Name))
            {
                throw Error(
                    parameter.Location,
                    "参数名 '" + parameter.Name +
                    "' 是保留的内置函数名。");
            }

            if (!parameterNames.Add(parameter.Name))
            {
                throw Error(
                    parameter.Location,
                    "参数名重复：'" + parameter.Name +
                    "'（函数 '" + declaration.Name + "'）。");
            }

            if (parameter.Type.Type is TypeRef parameterType &&
                !TypeRefInfo.IsValueType(parameterType))
            {
                throw Error(
                    parameter.Type.Location,
                    "参数类型不能是 void。");
            }
        }
    }

    private void BindGlobalVariable(GlobalVariableDeclaration declaration)
    {
        VariableDeclarationSyntax syntax = declaration.Declaration;

        ValidateVariableName(syntax.Name, syntax.NameLocation);

        ModuleBinding module =
            _currentModule ??
            throw new InvalidOperationException(
                "全局变量绑定缺少当前模块。");

        if (module.GlobalsByName.ContainsKey(syntax.Name))
        {
            throw Error(
                syntax.NameLocation,
                "全局变量名称重复：'" + syntax.Name + "'。");
        }

        TypeRef variableType = BindVariableType(syntax);
        string internalName = module.Source.IsEntry
            ? syntax.Name
            : module.Source.Name + "$" + syntax.Name;
        var symbol = new GlobalVariableSymbol(
            internalName,
            variableType,
            _globals.Count);

        _globals.Add(symbol);
        module.GlobalsByName.Add(syntax.Name, symbol);
        declaration.Symbol = symbol;
    }

    private TypeRef BindVariableType(VariableDeclarationSyntax syntax)
    {
        TypeRef? declaredType = syntax.Type is null
            ? null
            : ResolveType(syntax.Type);

        if (declaredType is not null &&
            !TypeRefInfo.IsValueType(declaredType))
        {
            throw Error(
                syntax.Type!.Location,
                "变量类型不能是 void。");
        }

        TypeRef initializerType = BindExpression(
            syntax.Initializer,
            declaredType);
        RequireValue(
            initializerType,
            syntax.Initializer.Location,
            "变量初始化器");

        if (declaredType is null)
        {
            return initializerType;
        }

        if (!CanConvert(initializerType, declaredType))
        {
            throw Error(
                syntax.Initializer.Location,
                "初始化器类型 " + TypeName(initializerType) +
                " 不能转换为变量类型 " + TypeName(declaredType) + "。");
        }

        return declaredType;
    }

    private void BindLocalVariable(VariableDeclarationStatement statement)
    {
        VariableDeclarationSyntax syntax = statement.Declaration;
        LocalScope scope = CurrentScope ??
            throw new InvalidOperationException(
                "局部变量声明没有可用的局部作用域。");

        ValidateVariableName(syntax.Name, syntax.NameLocation);

        if (scope.Symbols.ContainsKey(syntax.Name))
        {
            throw Error(
                syntax.NameLocation,
                "同一作用域内变量名重复：'" + syntax.Name + "'。");
        }

        TypeRef variableType = BindVariableType(syntax);
        (string slotName, int slot) =
            _context!.Allocator.Allocate(syntax.Name);

        var symbol = new LocalVariableSymbol(
            syntax.Name,
            slotName,
            variableType,
            slot);

        _context.Function.Locals.Add(symbol);
        scope.Symbols.Add(syntax.Name, symbol);
        statement.Symbol = symbol;
    }

    private void BindFunction(
        FunctionDeclaration declaration,
        FunctionContext? lexicalParent = null)
    {
        FunctionSymbol symbol = declaration.Symbol ??
            throw new InvalidOperationException(
                "函数声明尚未分配函数符号。");

        if (symbol.IsSignatureDeferred)
        {
            ResolveDeferredSignature(declaration, symbol);
        }

        FunctionContext? previousContext = _context;
        var context = new FunctionContext(
            symbol,
            isFunctionBody: true,
            isInferenceMode: symbol.IsReturnTypeInferred,
            callerFunctionId: symbol.FunctionId,
            lexicalParent: lexicalParent);

        _context = context;

        try
        {
            PushScope();

            for (int index = 0;
                 index < declaration.Parameters.Count;
                 index++)
            {
                ParameterSyntax parameter = declaration.Parameters[index];
                TypeRef parameterType = symbol.ParameterTypes[index];
                var parameterSymbol = new LocalVariableSymbol(
                    parameter.Name,
                    parameter.Name,
                    parameterType,
                    index);

                context.Allocator.RegisterParameter(parameter.Name);
                symbol.Parameters.Add(parameterSymbol);
                CurrentScope!.Symbols.Add(
                    parameter.Name,
                    parameterSymbol);
            }

            BindBlockContents(declaration.Body);
            FinalizeFunction(declaration, symbol, context);
        }
        finally
        {
            _context = previousContext;
        }
    }

    private TypeRef BindFunctionLiteral(
        FunctionLiteralExpression expression)
    {
        FunctionContext? lexicalParent = _context;
        string moduleName = "$fn" + _functions.Count;
        var declaration = new FunctionDeclaration(
            expression.Location,
            moduleName,
            expression.Location,
            expression.Parameters,
            expression.ReturnType,
            expression.Body);
        FunctionSymbol symbol = CreateFunctionSymbol(
            declaration,
            moduleName,
            moduleName,
            _functions.Count);

        expression.Symbol = symbol;
        _functions.Add(symbol);
        BindFunction(declaration, lexicalParent);

        return TypeRef.FunctionTypeOf(
            symbol.ParameterTypes,
            symbol.ReturnType);
    }

    private void ResolveDeferredSignature(
        FunctionDeclaration declaration,
        FunctionSymbol symbol)
    {
        TypeRef[] parameterTypes =
            new TypeRef[declaration.Parameters.Count];

        for (int index = 0;
             index < declaration.Parameters.Count;
             index++)
        {
            parameterTypes[index] =
                ResolveType(declaration.Parameters[index].Type);
        }

        TypeRef? returnType = null;

        if (!symbol.IsReturnTypeInferred)
        {
            if (declaration.ReturnTypeSyntax is null)
            {
                throw new InvalidOperationException(
                    "显式返回类型的函数缺少返回类型语法。");
            }

            returnType = ResolveType(declaration.ReturnTypeSyntax);
        }

        ValidateParameters(declaration);
        symbol.SetDeferredSignature(parameterTypes, returnType);
    }

    private void FinalizeFunction(
        FunctionDeclaration declaration,
        FunctionSymbol symbol,
        FunctionContext context)
    {
        if (context.IsInferenceMode)
        {
            if (context.BareReturns.Count > 0 &&
                context.ValueReturns.Count > 0)
            {
                throw Error(
                    context.BareReturns[0],
                    "同一函数不能混合使用 return; 和 return 表达式;。");
            }

            if (context.ValueReturns.Count == 0)
            {
                symbol.SetInferredReturnType(TypeRef.Void);
                return;
            }

            TypeRef inferredType = context.ValueReturns[0].Type;

            for (int index = 1;
                 index < context.ValueReturns.Count;
                 index++)
            {
                ReturnRecord record = context.ValueReturns[index];

                if (record.Type == inferredType)
                {
                    continue;
                }

                if ((inferredType == TypeRef.Int &&
                     record.Type == TypeRef.Real) ||
                    (inferredType == TypeRef.Real &&
                     record.Type == TypeRef.Int))
                {
                    inferredType = TypeRef.Real;
                    continue;
                }

                throw Error(
                    record.Location,
                    "函数返回类型不一致：无法统一为 " +
                    TypeName(inferredType) + " 或 " +
                    TypeName(record.Type) + "。");
            }

            if (!AllPathsReturn(declaration.Body))
            {
                throw Error(
                    declaration.NameLocation,
                    "非 void 函数并非所有路径都返回值。");
            }

            symbol.SetInferredReturnType(inferredType);
        }
        else if (symbol.ReturnType != TypeRef.Void &&
                 !AllPathsReturn(declaration.Body))
        {
            throw Error(
                declaration.NameLocation,
                "非 void 函数并非所有路径都返回值。");
        }
    }

    private void ValidateOverloadSignatures()
    {
        foreach (SourceModule module in _modules)
        {
            ModuleBinding binding = _moduleBindings[module];

            foreach (KeyValuePair<string, List<FunctionSymbol>> pair in
                     binding.FunctionsByName)
            {
                List<FunctionSymbol> overloads = pair.Value;

                for (int left = 0; left < overloads.Count; left++)
                {
                    for (int right = left + 1;
                         right < overloads.Count;
                         right++)
                    {
                        if (overloads[left].ParameterTypes.SequenceEqual(
                                overloads[right].ParameterTypes))
                        {
                            throw Error(
                                overloads[right].Location,
                                "函数 '" + pair.Key +
                                "' 的重载参数类型重复；不能只根据返回类型重载函数。");
                        }
                    }
                }
            }
        }
    }

    private void CheckRecursionRules()
    {
        foreach (FunctionSymbol function in _functions)
        {
            if (function.FunctionId == 0)
            {
                continue;
            }

            if (!function.IsReturnTypeInferred)
            {
                continue;
            }

            if (CanReach(function.FunctionId))
            {
                throw Error(
                    function.Location,
                    "函数 '" + function.Name +
                    "' 省略了返回类型并参与递归调用；" +
                    "递归、相互递归以及调用环中的函数必须显式声明返回类型。");
            }
        }
    }

    private bool CanReach(int functionId)
    {
        if (!_callEdges.TryGetValue(
                functionId,
                out HashSet<int>? directTargets))
        {
            return false;
        }

        var stack = new Stack<int>();
        var visited = new HashSet<int>();

        foreach (int target in directTargets)
        {
            stack.Push(target);
        }

        while (stack.Count > 0)
        {
            int current = stack.Pop();

            if (current == functionId)
            {
                return true;
            }

            if (!visited.Add(current))
            {
                continue;
            }

            if (_callEdges.TryGetValue(
                    current,
                    out HashSet<int>? targets))
            {
                foreach (int target in targets)
                {
                    stack.Push(target);
                }
            }
        }

        return false;
    }

    private void BindStatement(Statement statement)
    {
        switch (statement)
        {
            case BlockStatement block:
                PushScope();
                try
                {
                    BindBlockContents(block);
                }
                finally
                {
                    PopScope();
                }

                break;

            case VariableDeclarationStatement variable:
                BindLocalVariable(variable);
                break;

            case EmptyStatement:
                break;

            case IfStatement ifStatement:
                BindIfStatement(ifStatement);
                break;

            case WhileStatement whileStatement:
                BindWhileStatement(whileStatement);
                break;

            case ForStatement forStatement:
                BindForStatement(forStatement);
                break;

            case ReturnStatement returnStatement:
                BindReturnStatement(returnStatement);
                break;

            case BreakStatement breakStatement:
                RequireLoop(breakStatement.Location, "break");
                break;

            case ContinueStatement continueStatement:
                RequireLoop(continueStatement.Location, "continue");
                break;

            case AssignmentStatement assignment:
                BindAssignmentStatement(assignment);
                break;

            case IndexAssignmentStatement indexAssignment:
                BindIndexAssignmentStatement(indexAssignment);
                break;

            case ExpressionStatement expressionStatement:
                BindExpression(expressionStatement.Expression);
                break;

            case DeferStatement deferStatement:
                BindDeferStatement(deferStatement);
                break;

            default:
                throw new InvalidOperationException(
                    "未知的语句节点。");
        }
    }

    private void BindBlockContents(BlockStatement block)
    {
        foreach (Statement statement in block.Statements)
        {
            BindStatement(statement);
        }
    }

    private void BindIfStatement(IfStatement statement)
    {
        TypeRef conditionType = BindExpression(statement.Condition);
        RequireBoolean(
            conditionType,
            statement.Condition.Location,
            "if 条件");

        BindStatement(statement.ThenStatement);

        if (statement.ElseStatement is not null)
        {
            BindStatement(statement.ElseStatement);
        }
    }

    private void BindWhileStatement(WhileStatement statement)
    {
        TypeRef conditionType = BindExpression(statement.Condition);
        RequireBoolean(
            conditionType,
            statement.Condition.Location,
            "while 条件");

        _context!.LoopDepth++;
        try
        {
            BindStatement(statement.Body);
        }
        finally
        {
            _context.LoopDepth--;
        }
    }

    private void BindForStatement(ForStatement statement)
    {
        PushScope();

        try
        {
            if (statement.Initializer is not null)
            {
                BindStatement(statement.Initializer);
            }

            if (statement.Condition is not null)
            {
                TypeRef conditionType =
                    BindExpression(statement.Condition);
                RequireBoolean(
                    conditionType,
                    statement.Condition.Location,
                    "for 条件");
            }

            if (statement.Update is not null)
            {
                BindStatement(statement.Update);
            }

            _context!.LoopDepth++;
            try
            {
                BindStatement(statement.Body);
            }
            finally
            {
                _context.LoopDepth--;
            }
        }
        finally
        {
            PopScope();
        }
    }

    private void BindReturnStatement(ReturnStatement statement)
    {
        FunctionContext context = _context!;

        if (!context.IsFunctionBody)
        {
            throw Error(
                statement.Location,
                "return 只能出现在函数体内，不能在顶层使用。");
        }

        if (statement.Value is null)
        {
            if (context.IsInferenceMode)
            {
                context.BareReturns.Add(statement.Location);
                return;
            }

            if (context.Function.ReturnType != TypeRef.Void)
            {
                throw Error(
                    statement.Location,
                    "非 void 函数必须返回一个值。");
            }

            return;
        }

        TypeRef? expectedReturnType =
            context.IsInferenceMode ||
            context.Function.ReturnType == TypeRef.Void
                ? null
                : context.Function.ReturnType;
        TypeRef valueType = BindExpression(
            statement.Value,
            expectedReturnType);
        RequireValue(
            valueType,
            statement.Value.Location,
            "return 表达式");

        if (context.IsInferenceMode)
        {
            context.ValueReturns.Add(
                new ReturnRecord(valueType, statement.Location));
            return;
        }

        if (context.Function.ReturnType == TypeRef.Void)
        {
            throw Error(
                statement.Location,
                "void 函数不能返回值。");
        }

        if (!CanConvert(valueType, context.Function.ReturnType))
        {
            throw Error(
                statement.Value.Location,
                "返回值类型 " + TypeName(valueType) +
                " 不能转换为函数返回类型 " +
                TypeName(context.Function.ReturnType) + "。");
        }
    }

    private void BindAssignmentStatement(AssignmentStatement statement)
    {
        VariableAccess? access;

        if (statement.Qualifier is not null)
        {
            ModuleBinding module = ResolveImportedModule(
                statement.Qualifier,
                statement.Location);

            if (!module.GlobalsByName.TryGetValue(
                    statement.Name,
                    out GlobalVariableSymbol? qualifiedGlobal))
            {
                if (module.FunctionsByName.ContainsKey(statement.Name) ||
                    module.GenericFunctionsByName.ContainsKey(
                        statement.Name))
                {
                    throw Error(
                        statement.Location,
                        "不能给模块 '" + statement.Qualifier +
                        "' 的函数名 '" + statement.Name + "' 赋值。");
                }

                throw Error(
                    statement.Location,
                    "模块 '" + statement.Qualifier +
                    "' 没有变量 '" + statement.Name + "'。");
            }

            access = new VariableAccess(qualifiedGlobal, 0);
        }
        else
        {
            access = LookupVariable(statement.Name);
        }

        if (access is null)
        {
            if (_currentModule is not null &&
                (TryGetVisibleFunctions(
                     statement.Name,
                     out _) ||
                 _currentModule.GenericFunctionsByName.ContainsKey(
                     statement.Name)))
            {
                throw Error(
                    statement.Location,
                    "不能给函数名 '" + statement.Name + "' 赋值。");
            }

            throw Error(
                statement.Location,
                "未定义的变量 '" + statement.Name + "'。");
        }

        VariableSymbol target = access.Value.Symbol;
        TypeRef valueType = BindExpression(
            statement.Value,
            target.Type);
        RequireValue(
            valueType,
            statement.Value.Location,
            "赋值右值");

        if (!CanConvert(valueType, target.Type))
        {
            throw Error(
                statement.Value.Location,
                "赋值值类型 " + TypeName(valueType) +
                " 不能转换为变量类型 " + TypeName(target.Type) + "。");
        }

        statement.Target = target;
        statement.CaptureDepth = access.Value.CaptureDepth;
    }

    private void BindIndexAssignmentStatement(
        IndexAssignmentStatement statement)
    {
        TypeRef elementType = BindExpression(statement.Target);

        TypeRef valueType = BindExpression(
            statement.Value,
            elementType);
        RequireValue(
            valueType,
            statement.Value.Location,
            "数组元素赋值右值");

        if (valueType != elementType)
        {
            throw Error(
                statement.Value.Location,
                "数组元素类型为 " + TypeName(elementType) +
                "，不能存入 " + TypeName(valueType) +
                "（数组元素不做隐式转换）。");
        }
    }

    private TypeRef BindExpression(
        Expression expression,
        TypeRef? expectedType = null)
    {
        TypeRef type = expression switch
        {
            IntLiteralExpression integer => BindIntLiteral(integer),
            RealLiteralExpression real => BindRealLiteral(real),
            CharLiteralExpression character => BindCharLiteral(character),
            BoolLiteralExpression => TypeRef.Bool,
            StringLiteralExpression => TypeRef.String,
            IdentifierExpression identifier =>
                BindIdentifier(identifier, expectedType),
            UnaryExpression unary => BindUnaryExpression(unary),
            BinaryExpression binary => BindBinaryExpression(binary),
            ConversionExpression conversion =>
                BindConversionExpression(conversion),
            TypeOfExpression typeOf =>
                BindTypeOfExpression(typeOf),
            FunctionLiteralExpression functionLiteral =>
                BindFunctionLiteral(functionLiteral),
            CallExpression call => BindCallExpression(
                call,
                expectedType),
            NoPanicExpression => TypeRef.PanicValue,
            ArrayLiteralExpression array =>
                BindArrayLiteral(array, expectedType),
            ArrayRepeatExpression repeat =>
                BindArrayRepeatExpression(repeat, expectedType),
            IndexExpression index =>
                BindIndexExpression(index),
            _ => throw new InvalidOperationException(
                "未知的表达式节点。")
        };

        expression.Type = type;
        return type;
    }

    private TypeRef BindTypeOfExpression(TypeOfExpression expression)
    {
        _typeQueryDepth++;

        try
        {
            BindExpression(expression.Operand);
        }
        finally
        {
            _typeQueryDepth--;
        }

        return TypeRef.Type;
    }

    private TypeRef ResolveType(TypeSyntax syntax)
    {
        ArgumentNullException.ThrowIfNull(syntax);

        if (syntax.Type is TypeRef resolved)
        {
            return resolved;
        }

        if (syntax.TypeExpression is null)
        {
            throw new InvalidOperationException(
                "类型语法既没有已解析类型，也没有类型表达式。");
        }

        _typeQueryDepth++;

        try
        {
            TypeRef type = BindExpression(syntax.TypeExpression);
            syntax.Resolve(type);
            return type;
        }
        finally
        {
            _typeQueryDepth--;
        }
    }

    private TypeRef BindArrayLiteral(
        ArrayLiteralExpression literal,
        TypeRef? expectedType)
    {
        if (literal.Elements.Count == 0)
        {
            if (expectedType is null)
            {
                throw Error(
                    literal.Location,
                    "无法推断空数组字面量的类型，请添加类型标注。");
            }

            if (!expectedType.IsArray)
            {
                throw Error(
                    literal.Location,
                    "空数组字面量需要数组目标类型，实际为 " +
                    TypeName(expectedType) + "。");
            }

            if (expectedType.FixedLength is int emptyFixedLength &&
                emptyFixedLength != 0)
            {
                throw Error(
                    literal.Location,
                    "空数组字面量的长度为 0，但目标类型 " +
                    TypeName(expectedType) + " 需要 " +
                    emptyFixedLength + " 个元素。");
            }

            if (TypeRefInfo
                .GetArrayElementType(expectedType)
                .IsArray)
            {
                throw Error(
                    literal.Location,
                    "暂不支持嵌套数组。");
            }

            return expectedType;
        }

        TypeRef? elementType = null;
        TypeRef? expectedElementType =
            expectedType is not null && expectedType.IsArray
                ? TypeRefInfo.GetArrayElementType(expectedType)
                : null;

        foreach (Expression element in literal.Elements)
        {
            TypeRef currentType = BindExpression(
                element,
                expectedElementType);
            RequireValue(
                currentType,
                element.Location,
                "数组字面量元素");

            if (currentType.IsArray)
            {
                throw Error(
                    element.Location,
                    "暂不支持嵌套数组。");
            }

            if (elementType is null)
            {
                elementType = currentType;
                continue;
            }

            if (currentType != elementType)
            {
                throw Error(
                    element.Location,
                    "数组字面量元素类型必须一致：期望 " +
                    TypeName(elementType) + "，实际为 " +
                    TypeName(currentType) +
                    "（数组元素不做隐式转换）。");
            }
        }

        if (expectedType is not null &&
            expectedType.FixedLength is int fixedLength)
        {
            if (literal.Elements.Count != fixedLength)
            {
                throw Error(
                    literal.Location,
                    "数组字面量长度为 " + literal.Elements.Count +
                    "，但目标固定长度数组 " + TypeName(expectedType) +
                    " 需要 " + fixedLength + " 个元素。");
            }

            if (elementType != expectedElementType)
            {
                throw Error(
                    literal.Location,
                    "数组字面量元素类型为 " +
                    TypeName(elementType!) +
                    "，但目标类型 " + TypeName(expectedType) +
                    " 的元素类型是 " +
                    TypeName(expectedElementType!) + "。");
            }

            return expectedType;
        }

        return TypeRef.DynamicArrayOf(elementType!);
    }

    private TypeRef BindArrayRepeatExpression(
        ArrayRepeatExpression expression,
        TypeRef? expectedType)
    {
        TypeRef? expectedElementType =
            expectedType is not null && expectedType.IsArray
                ? TypeRefInfo.GetArrayElementType(expectedType)
                : null;
        TypeRef valueType = BindExpression(
            expression.Value,
            expectedElementType);
        RequireValue(
            valueType,
            expression.Value.Location,
            "数组重复元素");

        if (valueType.IsArray)
        {
            throw Error(
                expression.Value.Location,
                "暂不支持嵌套数组。");
        }

        TypeRef countType = BindExpression(expression.Count);
        RequireValue(
            countType,
            expression.Count.Location,
            "数组重复数量");

        if (!TypeRefInfo.IsInteger(countType))
        {
            throw Error(
                expression.Count.Location,
                "数组重复数量必须是整数类型，实际为 " +
                TypeName(countType) + "。");
        }

        if (expectedType is not null &&
            expectedType.FixedLength is int fixedLength)
        {
            if (valueType != expectedElementType)
            {
                throw Error(
                    expression.Value.Location,
                    "数组重复元素类型为 " + TypeName(valueType) +
                    "，但目标类型 " + TypeName(expectedType) +
                    " 的元素类型是 " +
                    TypeName(expectedElementType!) + "。");
            }

            if (expression.Count is not IntLiteralExpression countLiteral)
            {
                throw Error(
                    expression.Count.Location,
                    "固定长度数组的重复数量必须是编译期整数常量。");
            }

            if (countLiteral.Value != fixedLength)
            {
                throw Error(
                    expression.Count.Location,
                    "重复数量 " + countLiteral.Value +
                    " 与固定长度 " + fixedLength + " 不一致。");
            }

            return expectedType;
        }

        return TypeRef.DynamicArrayOf(valueType);
    }

    private TypeRef BindIndexExpression(IndexExpression expression)
    {
        TypeRef arrayType = BindExpression(expression.Array);
        RequireValue(
            arrayType,
            expression.Array.Location,
            "数组下标访问目标");

        if (!arrayType.IsArray)
        {
            throw Error(
                expression.Array.Location,
                "下标访问的目标必须是数组，实际为 " +
                TypeName(arrayType) + "。");
        }

        TypeRef indexType = BindExpression(expression.Index);
        RequireValue(
            indexType,
            expression.Index.Location,
            "数组下标");

        if (!TypeRefInfo.IsInteger(indexType))
        {
            throw Error(
                expression.Index.Location,
                "数组下标必须是整数类型，实际为 " +
                TypeName(indexType) + "。");
        }

        return TypeRefInfo.GetArrayElementType(arrayType);
    }

    private static TypeRef BindIntLiteral(IntLiteralExpression literal)
    {
        try
        {
            literal.Value = BigInteger.Parse(
                literal.Text,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw Error(
                literal.Location,
                "无效的整数常量 '" + literal.Text + "'。");
        }

        TypeRef type = literal.FixedType ?? TypeRef.I32;

        if (type != TypeRef.Int)
        {
            if (!TypeRefInfo.TryGetFixedIntegerRange(
                    type,
                    out BigInteger min,
                    out BigInteger max))
            {
                throw Error(
                    literal.Location,
                    "整数常量不能使用类型 '" + TypeName(type) + "'。");
            }

            if (literal.Value < min || literal.Value > max)
            {
                throw Error(
                    literal.Location,
                    "整数常量 '" + literal.Text +
                    "' 超出 " + TypeName(type) + " 的范围。");
            }
        }

        return type;
    }

    private TypeRef BindRealLiteral(RealLiteralExpression literal)
    {
        TypeRef type = literal.FixedType ?? TypeRef.F64;

        if (type == TypeRef.F32 || type == TypeRef.F64)
        {
            ParseFixedFloatLiteral(literal, type);
            return type;
        }

        if (type != TypeRef.Real)
        {
            throw Error(
                literal.Location,
                "实数常量不能使用类型 '" + TypeName(type) + "'。");
        }

        try
        {
            literal.Value = BigReal.Parse(literal.Text, _realContext);
        }
        catch (FormatException)
        {
            throw Error(
                literal.Location,
                "无效的实数常量 '" + literal.Text + "'。");
        }
        catch (BigRealException exception)
        {
            throw Error(
                literal.Location,
                "实数常量超出支持范围：" + exception.Message);
        }

        return TypeRef.Real;
    }

    private static void ParseFixedFloatLiteral(
        RealLiteralExpression literal,
        TypeRef type)
    {
        if (type == TypeRef.F32)
        {
            if (!float.TryParse(
                    literal.Text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) ||
                float.IsInfinity(value))
            {
                throw Error(
                    literal.Location,
                    "f32 常量 '" + literal.Text + "' 无效或超出范围。");
            }

            literal.FloatingValue = value;
            return;
        }

        if (!double.TryParse(
                literal.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double doubleValue) ||
            double.IsInfinity(doubleValue))
        {
            throw Error(
                literal.Location,
                "f64 常量 '" + literal.Text + "' 无效或超出范围。");
        }

        literal.FloatingValue = doubleValue;
    }

    private static TypeRef BindCharLiteral(CharLiteralExpression literal)
    {
        if (!TypeRefInfo.IsValidUnicodeScalar(literal.Value))
        {
            throw Error(
                literal.Location,
                "字符字面量不是合法的 Unicode 标量值。");
        }

        return TypeRef.Char;
    }

    private TypeRef BindConversionExpression(
        ConversionExpression expression)
    {
        TypeRef operandType = BindExpression(expression.Operand);
        RequireValue(
            operandType,
            expression.Operand.Location,
            "类型转换操作数");

        if (!TypeRefInfo.CanExplicitConvert(
                operandType,
                expression.TargetType))
        {
            throw Error(
                expression.Location,
                "不能把 " + TypeName(operandType) +
                " 转换为 " + TypeName(expression.TargetType) + "。");
        }

        return expression.TargetType;
    }

    private TypeRef BindIdentifier(
        IdentifierExpression expression,
        TypeRef? expectedType)
    {
        if (expression.Qualifier is not null)
        {
            ModuleBinding module = ResolveImportedModule(
                expression.Qualifier,
                expression.Location);

            if (module.GlobalsByName.TryGetValue(
                    expression.Name,
                    out GlobalVariableSymbol? global))
            {
                expression.Symbol = global;
                expression.CaptureDepth = 0;
                return global.Type;
            }

            if (module.FunctionsByName.TryGetValue(
                    expression.Name,
                    out List<FunctionSymbol>? qualifiedOverloads))
            {
                FunctionSymbol function =
                    ResolveUserFunctionReference(
                        expression,
                        qualifiedOverloads,
                        expectedType);
                expression.UserFunction = function;
                return FunctionTypeOf(function);
            }

            if (module.GenericFunctionsByName.TryGetValue(
                    expression.Name,
                    out GenericFunctionTemplate? generic))
            {
                return ResolveGenericFunctionReference(
                    expression,
                    generic,
                    expectedType);
            }

            throw Error(
                expression.Location,
                "模块 '" + expression.Qualifier +
                "' 没有变量或函数 '" + expression.Name + "'。");
        }

        VariableAccess? access = LookupVariable(expression.Name);

        if (access is not null)
        {
            expression.Symbol = access.Value.Symbol;
            expression.CaptureDepth = access.Value.CaptureDepth;
            return access.Value.Symbol.Type;
        }

        if (TryGetVisibleFunctions(
                expression.Name,
                out List<FunctionSymbol>? userOverloads))
        {
            FunctionSymbol function =
                ResolveUserFunctionReference(
                    expression,
                    userOverloads!,
                    expectedType);
            expression.UserFunction = function;
            return FunctionTypeOf(function);
        }

        if (_currentModule is not null &&
            _currentModule.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericFunction))
        {
            return ResolveGenericFunctionReference(
                expression,
                genericFunction,
                expectedType);
        }

        IReadOnlyList<BuiltinDescriptor> builtinOverloads =
            BuiltinCatalog.FindOverloads(expression.Name);

        if (builtinOverloads.Count > 0)
        {
            BuiltinDescriptor builtin =
                ResolveBuiltinReference(
                    expression,
                    builtinOverloads,
                    expectedType);
            expression.Builtin = builtin;
            return FunctionTypeOf(builtin);
        }

        if (ArrayIntrinsicsByName.ContainsKey(expression.Name))
        {
            throw Error(
                expression.Location,
                "数组内建函数 '" + expression.Name +
                "' 不能作为值使用。");
        }

        if (ExceptionIntrinsicsByName.ContainsKey(expression.Name))
        {
            throw Error(
                expression.Location,
                "异常内建函数 '" + expression.Name +
                "' 不能作为值使用。");
        }

        if (ResultIntrinsicsByName.ContainsKey(expression.Name))
        {
            throw Error(
                expression.Location,
                "Result 内建函数 '" + expression.Name +
                "' 不能作为值使用。");
        }

        throw Error(
            expression.Location,
            "未定义的变量 '" + expression.Name + "'。");
    }

    private FunctionSymbol ResolveUserFunctionReference(
        IdentifierExpression expression,
        IReadOnlyList<FunctionSymbol> overloads,
        TypeRef? expectedType)
    {
        if (expectedType is not null &&
            !expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        var available = overloads
            .Where(function => function.IsSignatureAvailable)
            .ToArray();

        if (available.Length == 0)
        {
            throw Error(
                expression.Location,
                SignatureUnavailableMessage(expression.Name, overloads));
        }

        if (expectedType is not null)
        {
            FunctionSymbol[] matches = available
                .Where(function =>
                    FunctionTypeOf(function) == expectedType)
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }

            if (matches.Length > 1)
            {
                throw Error(
                    expression.Location,
                    "函数 '" + expression.Name +
                    "' 的重载与函数类型 " +
                    TypeName(expectedType) + " 匹配不唯一。");
            }

            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有与函数类型 " +
                TypeName(expectedType) + " 匹配的重载。");
        }

        if (available.Length > 1)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 有多个重载，需要在目标函数类型上下文中使用。");
        }

        return available[0];
    }

    private BuiltinDescriptor ResolveBuiltinReference(
        IdentifierExpression expression,
        IReadOnlyList<BuiltinDescriptor> overloads,
        TypeRef? expectedType)
    {
        if (expectedType is not null &&
            !expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        if (expectedType is not null)
        {
            BuiltinDescriptor[] matches = overloads
                .Where(builtin =>
                    FunctionTypeOf(builtin) == expectedType)
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }

            if (matches.Length > 1)
            {
                throw Error(
                    expression.Location,
                    "内置函数 '" + expression.Name +
                    "' 的重载与函数类型 " +
                    TypeName(expectedType) + " 匹配不唯一。");
            }

            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 没有与函数类型 " +
                TypeName(expectedType) + " 匹配的重载。");
        }

        if (overloads.Count > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 有多个重载，需要在目标函数类型上下文中使用。");
        }

        return overloads[0];
    }

    private static TypeRef FunctionTypeOf(FunctionSymbol function)
    {
        return TypeRef.FunctionTypeOf(
            function.ParameterTypes,
            function.ReturnType);
    }

    private static TypeRef FunctionTypeOf(BuiltinDescriptor builtin)
    {
        return TypeRef.FunctionTypeOf(
            builtin.ParameterTypes,
            builtin.ReturnType);
    }

    private static string SignatureUnavailableMessage(
        string name,
        IReadOnlyList<FunctionSymbol> overloads)
    {
        foreach (FunctionSymbol function in overloads)
        {
            if (function.IsSignatureAvailable)
            {
                continue;
            }

            if (function.IsSignatureDeferred &&
                !function.IsReturnTypeInferred)
            {
                return "函数 '" + name +
                    "' 的签名使用了 typeof 类型表达式，只能在函数声明位置之后调用。";
            }

            return "函数 '" + name +
                "' 省略了返回类型，必须先定义后调用；" +
                "递归或相互递归函数必须显式声明返回类型。";
        }

        return "函数 '" + name + "' 当前没有可用的签名。";
    }

    private TypeRef BindUnaryExpression(UnaryExpression expression)
    {
        TypeRef operandType = BindExpression(expression.Operand);
        RequireValue(
            operandType,
            expression.Operand.Location,
            "一元运算操作数");

        switch (expression.Operator)
        {
            case UnaryOperator.Negate:
                if (!TypeRefInfo.IsNumeric(operandType) ||
                    TypeRefInfo.IsUnsignedInteger(operandType))
                {
                    throw Error(
                        expression.Location,
                        "一元负号需要带符号的数值操作数，实际为 " +
                        TypeName(operandType) + "。");
                }

                return operandType;

            case UnaryOperator.LogicalNot:
                if (operandType != TypeRef.Bool)
                {
                    throw Error(
                        expression.Location,
                        "! 运算符需要 bool 操作数，实际为 " +
                        TypeName(operandType) + "。");
                }

                return TypeRef.Bool;

            default:
                throw new InvalidOperationException(
                    "未知的一元运算符。");
        }
    }

    private TypeRef BindBinaryExpression(BinaryExpression expression)
    {
        TypeRef leftType = BindExpression(expression.Left);
        RequireValue(
            leftType,
            expression.Left.Location,
            "二元运算左操作数");

        TypeRef rightType = BindExpression(expression.Right);
        RequireValue(
            rightType,
            expression.Right.Location,
            "二元运算右操作数");

        switch (expression.Operator)
        {
            case BinaryOperator.Add:
            case BinaryOperator.Subtract:
            case BinaryOperator.Multiply:
            case BinaryOperator.Divide:
                if (!TypeRefInfo.IsNumeric(leftType) ||
                    !TypeRefInfo.IsNumeric(rightType) ||
                    !(leftType == rightType ||
                      IsIntRealPair(leftType, rightType)))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "算术运算符需要两个相同类型的数值操作数，或 int 与 real，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return leftType == TypeRef.Real ||
                       rightType == TypeRef.Real
                    ? TypeRef.Real
                    : leftType;

            case BinaryOperator.Modulo:
                if (!TypeRefInfo.IsInteger(leftType) ||
                    leftType != rightType)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "% 运算符需要两个相同类型的整数操作数，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return leftType;

            case BinaryOperator.Power:
                if (!TypeRefInfo.IsNumeric(leftType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "** 的底数必须是数值类型，实际为 " +
                        TypeName(leftType) + "。");
                }

                if (!TypeRefInfo.IsInteger(rightType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "** 的指数必须是整数类型，实际为 " +
                        TypeName(rightType) + "。");
                }

                return leftType;

            case BinaryOperator.Equal:
            case BinaryOperator.NotEqual:
                if (leftType.IsArray || rightType.IsArray)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "暂不支持数组的相等比较，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                if (leftType == rightType ||
                    IsIntRealPair(leftType, rightType))
                {
                    return TypeRef.Bool;
                }

                throw Error(
                    expression.OperatorLocation,
                    "相等比较两侧必须类型相同，或一侧为 int 另一侧为 real，实际为 " +
                    TypeName(leftType) + " 和 " +
                    TypeName(rightType) + "。");

            case BinaryOperator.Less:
            case BinaryOperator.LessOrEqual:
            case BinaryOperator.Greater:
            case BinaryOperator.GreaterOrEqual:
                if (!(leftType == rightType &&
                      (TypeRefInfo.IsNumeric(leftType) ||
                       leftType == TypeRef.Char)) &&
                    !IsIntRealPair(leftType, rightType))
                {
                    throw Error(
                        expression.OperatorLocation,
                        "大小比较需要两个相同类型的数值/char 操作数，或 int 与 real，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return TypeRef.Bool;

            case BinaryOperator.LogicalAnd:
            case BinaryOperator.LogicalOr:
                if (leftType != TypeRef.Bool ||
                    rightType != TypeRef.Bool)
                {
                    throw Error(
                        expression.OperatorLocation,
                        "逻辑运算符需要 bool 操作数，实际为 " +
                        TypeName(leftType) + " 和 " +
                        TypeName(rightType) + "。");
                }

                return TypeRef.Bool;

            default:
                throw new InvalidOperationException(
                    "未知的二元运算符。");
        }
    }

    private TypeRef BindCallExpression(
        CallExpression expression,
        TypeRef? expectedType)
    {
        if (expression.Qualifier is not null)
        {
            return BindQualifiedCallExpression(
                expression,
                expectedType);
        }

        if (ArrayIntrinsicsByName.TryGetValue(
                expression.Name,
                out ArrayIntrinsic intrinsic))
        {
            TypeRef[] intrinsicArgumentTypes =
                BindCallArguments(expression, expectedTypes: null);
            return BindArrayIntrinsic(
                expression,
                intrinsic,
                intrinsicArgumentTypes);
        }

        if (ExceptionIntrinsicsByName.TryGetValue(
                expression.Name,
                out ExceptionIntrinsic exceptionIntrinsic))
        {
            return BindExceptionIntrinsic(
                expression,
                exceptionIntrinsic);
        }

        if (ResultIntrinsicsByName.TryGetValue(
                expression.Name,
                out ResultIntrinsic resultIntrinsic))
        {
            return BindResultIntrinsic(
                expression,
                resultIntrinsic,
                expectedType);
        }

        if (TryGetVisibleFunctions(
                expression.Name,
                out List<FunctionSymbol>? overloads))
        {
            return BindUserFunctionCall(expression, overloads!);
        }

        if (_currentModule is not null &&
            _currentModule.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericOverload))
        {
            return BindGenericFunctionCall(
                expression,
                genericOverload,
                expectedType);
        }

        IReadOnlyList<BuiltinDescriptor> builtinOverloads =
            BuiltinCatalog.FindOverloads(expression.Name);

        if (builtinOverloads.Count > 0)
        {
            TypeRef[] argumentTypes =
                BindCallArguments(expression, expectedTypes: null);
            BuiltinDescriptor builtin =
                ResolveBuiltinOverload(expression, argumentTypes);
            expression.Builtin = builtin;
            return builtin.ReturnType;
        }

        VariableAccess? access = LookupVariable(expression.Name);

        if (access is not null)
        {
            return BindIndirectVariableCall(
                expression,
                access.Value);
        }

        throw Error(
            expression.Location,
            "未定义的函数 '" + expression.Name + "'。");
    }

    private TypeRef BindQualifiedCallExpression(
        CallExpression expression,
        TypeRef? expectedType)
    {
        string qualifier =
            expression.Qualifier ??
            throw new InvalidOperationException(
                "限定调用缺少模块名。");
        ModuleBinding module = ResolveImportedModule(
            qualifier,
            expression.Location);

        if (module.FunctionsByName.TryGetValue(
                expression.Name,
                out List<FunctionSymbol>? overloads))
        {
            return BindUserFunctionCall(expression, overloads);
        }

        if (module.GenericFunctionsByName.TryGetValue(
                expression.Name,
                out GenericFunctionTemplate? genericOverload))
        {
            return BindGenericFunctionCall(
                expression,
                genericOverload,
                expectedType);
        }

        if (module.GlobalsByName.TryGetValue(
                expression.Name,
                out GlobalVariableSymbol? global))
        {
            return BindIndirectVariableCall(
                expression,
                new VariableAccess(global, 0));
        }

        throw Error(
            expression.Location,
            "模块 '" + qualifier +
            "' 没有可调用的函数或函数类型变量 '" +
            expression.Name + "'。");
    }

    private TypeRef BindIndirectVariableCall(
        CallExpression expression,
        VariableAccess access)
    {
        VariableSymbol variable = access.Symbol;

        if (!variable.Type.IsFunction)
        {
            throw Error(
                expression.Location,
                "变量 '" + expression.Name +
                "' 不是函数类型，不能调用。");
        }

        FunctionTypeInfo functionType =
            variable.Type.FunctionType ??
            throw new InvalidOperationException(
                "函数类型缺少函数签名。");
        TypeRef?[] expectedTypes = functionType.ParameterTypes
            .Select(type => (TypeRef?)type)
            .ToArray();
        TypeRef[] argumentTypes =
            BindCallArguments(expression, expectedTypes);

        for (int index = 0;
             index < argumentTypes.Length;
             index++)
        {
            TypeRef parameterType =
                functionType.ParameterTypes[index];

            if (!CanConvert(argumentTypes[index], parameterType))
            {
                throw Error(
                    expression.Arguments[index].Location,
                    "第 " + (index + 1) + " 个实参类型 " +
                    TypeName(argumentTypes[index]) +
                    " 不能转换为函数值参数类型 " +
                    TypeName(parameterType) + "。");
            }
        }

        expression.IndirectVariable = variable;
        expression.IndirectCaptureDepth = access.CaptureDepth;
        return functionType.ReturnType;
    }

    private TypeRef BindGenericFunctionCall(
        CallExpression expression,
        GenericFunctionTemplate template,
        TypeRef? expectedType)
    {
        string displayName = QualifiedDisplayName(
            expression.Qualifier,
            expression.Name);

        if (expression.Arguments.Count != template.ParameterTypes.Count)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName + "' 需要 " +
                template.ParameterTypes.Count +
                " 个参数，但提供了 " +
                expression.Arguments.Count + " 个。");
        }

        TypeRef[] actualTypes =
            BindCallArguments(expression, expectedTypes: null);
        var bindings =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        for (int index = 0;
             index < template.ParameterTypes.Count;
             index++)
        {
            TypeRef parameterType = template.ParameterTypes[index];

            if (!TypeRefInfo.ContainsTypeParameter(parameterType))
            {
                continue;
            }

            if (!TryUnifyTypePattern(
                    parameterType,
                    actualTypes[index],
                    bindings,
                    allowConversion: parameterType.IsTypeParameter,
                    out string? failure))
            {
                throw Error(
                    expression.Location,
                    "无法推导泛型函数 '" + displayName +
                    "' 的类型参数：" + failure);
            }
        }

        if (HasUnboundTypeParameter(template, bindings) &&
            expectedType is not null &&
            TypeRefInfo.ContainsTypeParameter(template.ReturnType))
        {
            TryUnifyTypePattern(
                template.ReturnType,
                expectedType,
                bindings,
                allowConversion: false,
                out _);
        }

        EnsureTypeArgumentsBound(
            template,
            bindings,
            expression.Location,
            displayName);
        TypeRef[] typeArguments = template.TypeParameters
            .Select(name => bindings[name])
            .ToArray();
        FunctionSymbol specialization =
            InstantiateGenericFunction(template, typeArguments);

        for (int index = 0;
             index < actualTypes.Length;
             index++)
        {
            TypeRef parameterType =
                specialization.ParameterTypes[index];

            if (!CanConvert(actualTypes[index], parameterType))
            {
                throw Error(
                    expression.Arguments[index].Location,
                    "第 " + (index + 1) + " 个实参类型 " +
                    TypeName(actualTypes[index]) +
                    " 不能转换为泛型函数 '" + displayName +
                    "' 实例化后的参数类型 " +
                    TypeName(parameterType) + "。");
            }
        }

        expression.UserFunction = specialization;
        AddCallEdge(specialization.FunctionId);
        return specialization.ReturnType;
    }

    private TypeRef ResolveGenericFunctionReference(
        IdentifierExpression expression,
        GenericFunctionTemplate template,
        TypeRef? expectedType)
    {
        string displayName = QualifiedDisplayName(
            expression.Qualifier,
            expression.Name);

        if (expectedType is null)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName +
                "' 作为值使用时需要目标函数类型，无法自动推导类型参数。");
        }

        if (!expectedType.IsFunction)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName +
                "' 只能作为函数类型的值使用，目标类型为 " +
                TypeName(expectedType) + "。");
        }

        var bindings =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        if (!TryUnifyTypePattern(
                template.FunctionType,
                expectedType,
                bindings,
                allowConversion: false,
                out string? failure))
        {
            throw Error(
                expression.Location,
                "无法从目标函数类型推导泛型函数 '" +
                displayName + "' 的类型参数：" + failure);
        }

        EnsureTypeArgumentsBound(
            template,
            bindings,
            expression.Location,
            displayName);
        TypeRef[] typeArguments = template.TypeParameters
            .Select(name => bindings[name])
            .ToArray();
        FunctionSymbol specialization =
            InstantiateGenericFunction(template, typeArguments);
        TypeRef instantiatedType = FunctionTypeOf(specialization);

        if (instantiatedType != expectedType)
        {
            throw Error(
                expression.Location,
                "泛型函数 '" + displayName + "' 实例化后的类型 " +
                TypeName(instantiatedType) +
                " 与目标函数类型 " +
                TypeName(expectedType) + " 不一致。");
        }

        expression.UserFunction = specialization;
        return instantiatedType;
    }

    private FunctionSymbol InstantiateGenericFunction(
        GenericFunctionTemplate template,
        IReadOnlyList<TypeRef> typeArguments)
    {
        if (typeArguments.Count != template.TypeParameters.Count)
        {
            throw new InvalidOperationException(
                "泛型类型实参数量与类型参数数量不一致。");
        }

        string specializationKey = string.Join(
            "|",
            typeArguments.Select(TypeRefInfo.ToKeyword));

        if (template.Specializations.TryGetValue(
                specializationKey,
                out FunctionSymbol? existing))
        {
            return existing;
        }

        var typeArgumentMap =
            new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        for (int index = 0;
             index < template.TypeParameters.Count;
             index++)
        {
            TypeRef typeArgument = typeArguments[index];

            if (!TypeRefInfo.IsValueType(typeArgument) ||
                TypeRefInfo.ContainsTypeParameter(typeArgument))
            {
                throw new InvalidOperationException(
                    "泛型类型实参必须是具体值类型。");
            }

            typeArgumentMap.Add(
                template.TypeParameters[index],
                typeArgument);
        }

        FunctionDeclaration declaration =
            GenericSpecializer.Specialize(
                template.Declaration,
                typeArgumentMap);
        string internalName =
            template.InternalBaseName + "$g" +
            (++_genericSpecializationCount);
        FunctionSymbol symbol = CreateFunctionSymbol(
            declaration,
            template.Name,
            internalName,
            _functions.Count);

        _functions.Add(symbol);
        template.Specializations.Add(
            specializationKey,
            symbol);
        _pendingGenericSpecializations.Enqueue(
            new PendingGenericSpecialization(
                template,
                declaration,
                symbol));
        return symbol;
    }

    private static bool HasUnboundTypeParameter(
        GenericFunctionTemplate template,
        IReadOnlyDictionary<string, TypeRef> bindings)
    {
        return template.TypeParameters.Any(
            name => !bindings.ContainsKey(name));
    }

    private static void EnsureTypeArgumentsBound(
        GenericFunctionTemplate template,
        IReadOnlyDictionary<string, TypeRef> bindings,
        SourceLocation location,
        string displayName)
    {
        string[] unbound = template.TypeParameters
            .Where(name => !bindings.ContainsKey(name))
            .ToArray();

        if (unbound.Length == 0)
        {
            return;
        }

        throw Error(
            location,
            "无法推导泛型函数 '" + displayName +
            "' 的类型参数：" + string.Join(", ", unbound) +
            "。");
    }

    private static bool TryUnifyTypePattern(
        TypeRef pattern,
        TypeRef actual,
        Dictionary<string, TypeRef> bindings,
        bool allowConversion,
        out string? failure)
    {
        failure = null;

        if (pattern.IsTypeParameter)
        {
            string name =
                pattern.TypeParameterName ??
                throw new InvalidOperationException(
                    "类型参数缺少名称。");

            if (!bindings.TryGetValue(
                    name,
                    out TypeRef? bound))
            {
                if (!TypeRefInfo.IsValueType(actual))
                {
                    failure = "类型参数 '" + name +
                        "' 不能绑定到 void 或无效类型。";
                    return false;
                }

                bindings.Add(name, actual);
                return true;
            }

            if (actual == bound)
            {
                return true;
            }

            if (allowConversion)
            {
                if (CanConvert(actual, bound))
                {
                    return true;
                }

                if (bound == TypeRef.Int &&
                    actual == TypeRef.Real)
                {
                    bindings[name] = actual;
                    return true;
                }
            }

            failure = "类型参数 '" + name + "' 被推导为 " +
                TypeName(bound) + "，但实际类型为 " +
                TypeName(actual) + "。";
            return false;
        }

        if (pattern.IsArray)
        {
            if (!actual.IsArray)
            {
                failure = "需要数组类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            if (pattern.FixedLength != actual.FixedLength)
            {
                failure = "数组长度不一致：需要 " +
                    TypeName(pattern) + "，实际为 " +
                    TypeName(actual) + "。";
                return false;
            }

            return TryUnifyTypePattern(
                TypeRefInfo.GetArrayElementType(pattern),
                TypeRefInfo.GetArrayElementType(actual),
                bindings,
                allowConversion: false,
                out failure);
        }

        if (pattern.IsFunction)
        {
            if (!actual.IsFunction)
            {
                failure = "需要函数类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            FunctionTypeInfo patternFunction =
                pattern.FunctionType ??
                throw new InvalidOperationException(
                    "函数类型缺少函数签名。");
            FunctionTypeInfo actualFunction =
                actual.FunctionType ??
                throw new InvalidOperationException(
                    "函数类型缺少函数签名。");

            if (patternFunction.ParameterTypes.Count !=
                actualFunction.ParameterTypes.Count)
            {
                failure = "函数参数数量不一致：需要 " +
                    TypeName(pattern) + "，实际为 " +
                    TypeName(actual) + "。";
                return false;
            }

            for (int index = 0;
                 index < patternFunction.ParameterTypes.Count;
                 index++)
            {
                if (!TryUnifyTypePattern(
                        patternFunction.ParameterTypes[index],
                        actualFunction.ParameterTypes[index],
                        bindings,
                        allowConversion: false,
                        out failure))
                {
                    return false;
                }
            }

            return TryUnifyTypePattern(
                patternFunction.ReturnType,
                actualFunction.ReturnType,
                bindings,
                allowConversion: false,
                out failure);
        }

        if (pattern.IsResult)
        {
            if (!actual.IsResult ||
                pattern.ResultTypeArgument is null ||
                actual.ResultTypeArgument is null)
            {
                failure = "需要 Result 类型 " + TypeName(pattern) +
                    "，实际为 " + TypeName(actual) + "。";
                return false;
            }

            return TryUnifyTypePattern(
                pattern.ResultTypeArgument,
                actual.ResultTypeArgument,
                bindings,
                allowConversion: false,
                out failure);
        }

        return true;
    }

    private static string QualifiedDisplayName(
        string? qualifier,
        string name)
    {
        return qualifier is null
            ? name
            : qualifier + "." + name;
    }

    private TypeRef BindUserFunctionCall(
        CallExpression expression,
        IReadOnlyList<FunctionSymbol> overloads)
    {
        FunctionSymbol[] candidates = overloads
            .Where(function =>
                function.IsSignatureAvailable &&
                function.ParameterTypes.Count ==
                    expression.Arguments.Count)
            .ToArray();

        if (candidates.Length == 0)
        {
            bool hasMatchingArity = overloads.Any(
                function =>
                    function.ParameterTypes.Count ==
                    expression.Arguments.Count);

            if (hasMatchingArity &&
                overloads.Any(function =>
                    !function.IsSignatureAvailable))
            {
                throw Error(
                    expression.Location,
                    SignatureUnavailableMessage(
                        expression.Name,
                        overloads));
            }

            if (hasMatchingArity)
            {
                throw Error(
                    expression.Location,
                    "函数 '" + expression.Name +
                    "' 当前没有匹配的可调用重载。");
            }

            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有支持 " +
                expression.Arguments.Count +
                " 个参数的重载。");
        }

        if (candidates.Length == 1)
        {
            FunctionSymbol function = candidates[0];
            TypeRef?[] expectedTypes = function.ParameterTypes
                .Select(type => (TypeRef?)type)
                .ToArray();
            TypeRef[] argumentTypes =
                BindCallArguments(expression, expectedTypes);

            for (int index = 0;
                 index < argumentTypes.Length;
                 index++)
            {
                TypeRef parameterType =
                    function.ParameterTypes[index];

                if (!CanConvert(argumentTypes[index], parameterType))
                {
                    throw Error(
                        expression.Arguments[index].Location,
                        "第 " + (index + 1) + " 个实参类型 " +
                        TypeName(argumentTypes[index]) +
                        " 不能转换为函数 '" + function.Name +
                        "' 的参数类型 " +
                        TypeName(parameterType) + "。");
                }
            }

            expression.UserFunction = function;
            AddCallEdge(function.FunctionId);
            return function.ReturnType;
        }

        TypeRef?[] commonExpectedTypes =
            new TypeRef?[expression.Arguments.Count];

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            TypeRef? common =
                candidates[0].ParameterTypes[index];

            for (int candidateIndex = 1;
                 candidateIndex < candidates.Length;
                 candidateIndex++)
            {
                if (candidates[candidateIndex]
                        .ParameterTypes[index] != common)
                {
                    common = null;
                    break;
                }
            }

            commonExpectedTypes[index] = common;
        }

        TypeRef[] actualTypes =
            BindCallArguments(expression, commonExpectedTypes);
        var exactMatches = new List<FunctionSymbol>();
        var compatibleMatches = new List<FunctionSymbol>();

        foreach (FunctionSymbol candidate in candidates)
        {
            bool exact = true;
            bool compatible = true;

            for (int index = 0;
                 index < actualTypes.Length;
                 index++)
            {
                if (actualTypes[index] !=
                    candidate.ParameterTypes[index])
                {
                    exact = false;
                }

                if (!CanConvert(
                        actualTypes[index],
                        candidate.ParameterTypes[index]))
                {
                    compatible = false;
                    break;
                }
            }

            if (!compatible)
            {
                continue;
            }

            compatibleMatches.Add(candidate);

            if (exact)
            {
                exactMatches.Add(candidate);
            }
        }

        List<FunctionSymbol> matches = exactMatches.Count > 0
            ? exactMatches
            : compatibleMatches;

        if (matches.Count == 0)
        {
            string actualText = string.Join(
                ", ",
                actualTypes.Select(TypeName));
            throw Error(
                expression.Location,
                "函数 '" + expression.Name +
                "' 没有与实参类型 (" + actualText +
                ") 匹配的重载。");
        }

        if (matches.Count > 1)
        {
            string signatureText = string.Join(
                "；",
                matches.Select(function =>
                    TypeName(FunctionTypeOf(function))));
            throw Error(
                expression.Location,
                "调用函数 '" + expression.Name +
                "' 时重载不唯一：" + signatureText + "。");
        }

        FunctionSymbol selected = matches[0];
        expression.UserFunction = selected;
        AddCallEdge(selected.FunctionId);
        return selected.ReturnType;
    }

    private TypeRef[] BindCallArguments(
        CallExpression expression,
        IReadOnlyList<TypeRef?>? expectedTypes)
    {
        var argumentTypes =
            new TypeRef[expression.Arguments.Count];

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            TypeRef? expectedType =
                expectedTypes is not null
                    ? expectedTypes[index]
                    : null;
            TypeRef argumentType = BindExpression(
                expression.Arguments[index],
                expectedType);
            RequireValue(
                argumentType,
                expression.Arguments[index].Location,
                "函数实参");
            argumentTypes[index] = argumentType;
        }

        return argumentTypes;
    }

    private TypeRef BindArrayIntrinsic(
        CallExpression expression,
        ArrayIntrinsic intrinsic,
        TypeRef[] argumentTypes)
    {
        TypeRef resultType;

        switch (intrinsic)
        {
            case ArrayIntrinsic.Len:
                RequireIntrinsicArity(expression, 1);
                RequireArrayArgument(
                    expression,
                    argumentTypes,
                    0);
                resultType = TypeRef.Int;
                break;

            case ArrayIntrinsic.Push:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Void;
                break;
            }

            case ArrayIntrinsic.Pop:
            {
                RequireIntrinsicArity(expression, 1);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                resultType = elementType;
                break;
            }

            case ArrayIntrinsic.Insert:
            {
                RequireIntrinsicArity(expression, 3);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireIntegerArgument(
                    expression,
                    argumentTypes,
                    1);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    2,
                    elementType);
                resultType = TypeRef.Void;
                break;
            }

            case ArrayIntrinsic.Remove:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef arrayType, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                RequireIntegerArgument(
                    expression,
                    argumentTypes,
                    1);
                resultType = elementType;
                break;
            }

            case ArrayIntrinsic.Clear:
            {
                RequireIntrinsicArity(expression, 1);
                (TypeRef arrayType, _) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireMutableArrayArgument(
                    expression,
                    arrayType,
                    0);
                resultType = TypeRef.Void;
                break;
            }

            case ArrayIntrinsic.IsEmpty:
                RequireIntrinsicArity(expression, 1);
                RequireArrayArgument(
                    expression,
                    argumentTypes,
                    0);
                resultType = TypeRef.Bool;
                break;

            case ArrayIntrinsic.Contains:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef _, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Bool;
                break;
            }

            case ArrayIntrinsic.IndexOf:
            {
                RequireIntrinsicArity(expression, 2);
                (TypeRef _, TypeRef elementType) =
                    RequireArrayArgument(
                        expression,
                        argumentTypes,
                        0);
                RequireExactArrayElementArgument(
                    expression,
                    argumentTypes,
                    1,
                    elementType);
                resultType = TypeRef.Int;
                break;
            }

            default:
                throw new InvalidOperationException(
                    "未知的数组内建函数。");
        }

        expression.Intrinsic = intrinsic;
        return resultType;
    }

    private TypeRef BindResultIntrinsic(
        CallExpression expression,
        ResultIntrinsic intrinsic,
        TypeRef? expectedType)
    {
        RequireIntrinsicArity(expression, 1);

        TypeRef? argumentExpectedType = null;

        if (intrinsic == ResultIntrinsic.Err)
        {
            if (expectedType is null || !expectedType.IsResult)
            {
                throw Error(
                    expression.Location,
                    "函数 'err' 需要目标 Result<T> 类型来推导类型实参。");
            }

            argumentExpectedType = TypeRef.Error;
        }

        TypeRef[] argumentTypes = BindCallArguments(
            expression,
            new[] { argumentExpectedType });
        TypeRef argumentType = argumentTypes[0];
        TypeRef resultType;

        switch (intrinsic)
        {
            case ResultIntrinsic.Ok:
                if (!TypeRefInfo.IsValueType(argumentType))
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'ok' 的参数必须是值类型。");
                }

                resultType = TypeRef.ResultOf(argumentType);
                break;

            case ResultIntrinsic.Err:
                if (argumentType != TypeRef.Error)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'err' 的参数必须是 error，实际为 " +
                        TypeName(argumentType) + "。");
                }

                resultType = expectedType!;
                break;

            case ResultIntrinsic.IsOk:
            case ResultIntrinsic.IsErr:
                RequireResultArgument(
                    expression,
                    argumentType,
                    index: 0);
                resultType = TypeRef.Bool;
                break;

            case ResultIntrinsic.Unwrap:
                resultType =
                    RequireResultArgument(
                        expression,
                        argumentType,
                        index: 0)
                    .ResultTypeArgument!;
                break;

            case ResultIntrinsic.UnwrapError:
                RequireResultArgument(
                    expression,
                    argumentType,
                    index: 0);
                resultType = TypeRef.Error;
                break;

            case ResultIntrinsic.ErrorMessage:
                if (argumentType != TypeRef.Error)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'errorMessage' 需要 error 参数，实际为 " +
                        TypeName(argumentType) + "。");
                }

                resultType = TypeRef.String;
                break;

            default:
                throw new InvalidOperationException(
                    "未知的 Result 内建函数。");
        }

        expression.ResultIntrinsic = intrinsic;
        return resultType;
    }

    private TypeRef BindExceptionIntrinsic(
        CallExpression expression,
        ExceptionIntrinsic intrinsic)
    {
        switch (intrinsic)
        {
            case ExceptionIntrinsic.Panic:
                RequireIntrinsicArity(expression, 1);
                TypeRef[] argumentTypes = BindCallArguments(
                    expression,
                    new TypeRef?[] { TypeRef.String });

                if (argumentTypes[0] != TypeRef.String)
                {
                    throw Error(
                        expression.Arguments[0].Location,
                        "函数 'panic' 的参数必须是 string，实际为 " +
                        TypeName(argumentTypes[0]) + "。");
                }

                expression.ExceptionIntrinsic = intrinsic;
                return TypeRef.Void;

            case ExceptionIntrinsic.Recover:
                RequireIntrinsicArity(expression, 0);
                expression.ExceptionIntrinsic = intrinsic;
                return TypeRef.PanicValue;

            default:
                throw new InvalidOperationException(
                    "未知的异常内建函数。");
        }
    }

    private void BindDeferStatement(DeferStatement statement)
    {
        CallExpression call = statement.Call;
        BindExpression(call);

        if (call.ExceptionIntrinsic is not null)
        {
            throw Error(
                call.Location,
                "defer 不支持 panic/recover 内建函数。");
        }

        if (call.Intrinsic is not null ||
            call.ResultIntrinsic is not null)
        {
            throw Error(
                call.Location,
                "defer 只支持用户函数、内置函数或函数值调用。");
        }

        if (call.UserFunction is null &&
            call.Builtin is null &&
            call.IndirectVariable is null)
        {
            throw Error(
                call.Location,
                "defer 调用没有可延迟的函数目标。");
        }
    }

    private static TypeRef RequireResultArgument(
        CallExpression expression,
        TypeRef argumentType,
        int index)
    {
        if (!argumentType.IsResult)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是 Result<T>，实际为 " +
                TypeName(argumentType) + "。");
        }

        return argumentType;
    }

    private static void RequireIntrinsicArity(
        CallExpression expression,
        int expected)
    {
        if (expression.Arguments.Count != expected)
        {
            throw Error(
                expression.Location,
                "函数 '" + expression.Name + "' 需要 " +
                expected + " 个参数，但提供了 " +
                expression.Arguments.Count + " 个。");
        }
    }

    private static (TypeRef ArrayType, TypeRef ElementType)
        RequireArrayArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index)
    {
        TypeRef type = argumentTypes[index];

        if (!type.IsArray)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是数组，实际为 " +
                TypeName(type) + "。");
        }

        TypeRef elementType =
            TypeRefInfo.GetArrayElementType(type);

        if (elementType.IsArray)
        {
            throw Error(
                expression.Arguments[index].Location,
                "暂不支持嵌套数组。");
        }

        return (type, elementType);
    }

    private static void RequireMutableArrayArgument(
        CallExpression expression,
        TypeRef arrayType,
        int index)
    {
        if (!arrayType.IsFixedArray)
        {
            return;
        }

        throw Error(
            expression.Arguments[index].Location,
            "函数 '" + expression.Name +
            "' 不支持固定长度数组 " + TypeName(arrayType) +
            "：固定长度数组的长度不可改变。");
    }

    private static void RequireExactArrayElementArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index,
        TypeRef elementType)
    {
        if (argumentTypes[index] != elementType)
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数类型为 " +
                TypeName(argumentTypes[index]) +
                "，但数组元素类型是 " +
                TypeName(elementType) +
                "（数组元素不做隐式转换）。");
        }
    }

    private static void RequireIntegerArgument(
        CallExpression expression,
        TypeRef[] argumentTypes,
        int index)
    {
        if (!TypeRefInfo.IsInteger(argumentTypes[index]))
        {
            throw Error(
                expression.Arguments[index].Location,
                "函数 '" + expression.Name + "' 的第 " +
                (index + 1) + " 个参数必须是整数类型，实际为 " +
                TypeName(argumentTypes[index]) + "。");
        }
    }

    private static BuiltinDescriptor ResolveBuiltinOverload(
        CallExpression expression,
        TypeRef[] argumentTypes)
    {
        IReadOnlyList<BuiltinDescriptor> candidates =
            BuiltinCatalog.FindOverloads(expression.Name);

        BuiltinDescriptor? exactMatch = null;
        BuiltinDescriptor? compatibleMatch = null;
        int exactCount = 0;
        int compatibleCount = 0;

        foreach (BuiltinDescriptor candidate in candidates)
        {
            if (candidate.Arity != argumentTypes.Length)
            {
                continue;
            }

            bool allCompatible = true;
            bool allExact = true;

            for (int index = 0;
                 index < argumentTypes.Length;
                 index++)
            {
                TypeRef parameterType =
                    candidate.ParameterTypes[index];

                if (!CanConvert(argumentTypes[index], parameterType))
                {
                    allCompatible = false;
                    break;
                }

                if (argumentTypes[index] != parameterType)
                {
                    allExact = false;
                }
            }

            if (!allCompatible)
            {
                continue;
            }

            compatibleCount++;
            compatibleMatch = candidate;

            if (allExact)
            {
                exactCount++;
                exactMatch = candidate;
            }
        }

        if (exactCount == 1)
        {
            return exactMatch!;
        }

        if (exactCount > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 的重载不唯一。");
        }

        if (compatibleCount == 1)
        {
            return compatibleMatch!;
        }

        if (compatibleCount > 1)
        {
            throw Error(
                expression.Location,
                "内置函数 '" + expression.Name +
                "' 的重载不唯一。");
        }

        throw Error(
            expression.Location,
            "没有与实参数量/类型匹配的内置函数 '" +
            expression.Name + "'。");
    }

    private void AddCallEdge(int targetFunctionId)
    {
        if (_typeQueryDepth > 0)
        {
            return;
        }

        int? callerFunctionId = _context?.CallerFunctionId;

        if (callerFunctionId is null)
        {
            return;
        }

        if (!_callEdges.TryGetValue(
                callerFunctionId.Value,
                out HashSet<int>? targets))
        {
            targets = new HashSet<int>();
            _callEdges.Add(callerFunctionId.Value, targets);
        }

        targets.Add(targetFunctionId);
    }

    private VariableAccess? LookupVariable(string name)
    {
        int depth = 0;

        for (FunctionContext? context = _context;
             context is not null;
             context = context.LexicalParent)
        {
            for (int index = context.Scopes.Count - 1;
                 index >= 0;
                 index--)
            {
                if (context.Scopes[index].Symbols.TryGetValue(
                        name,
                        out LocalVariableSymbol? local))
                {
                    return new VariableAccess(local, depth);
                }
            }

            depth++;
        }

        if (_currentModule is null ||
            !_currentModule.GlobalsByName.TryGetValue(
                name,
                out GlobalVariableSymbol? global))
        {
            return null;
        }

        if (_genericVisibility is not null &&
            ReferenceEquals(
                _genericVisibility.Module,
                _currentModule) &&
            !_genericVisibility.Globals.Contains(name))
        {
            return null;
        }

        return new VariableAccess(global, 0);
    }

    private bool TryGetVisibleFunctions(
        string name,
        out List<FunctionSymbol>? overloads)
    {
        overloads = null;

        if (_currentModule is null ||
            !_currentModule.FunctionsByName.TryGetValue(
                name,
                out List<FunctionSymbol>? all))
        {
            return false;
        }

        if (_genericVisibility is not null &&
            ReferenceEquals(
                _genericVisibility.Module,
                _currentModule))
        {
            List<FunctionSymbol> visible = all
                .Where(function => _genericVisibility.FunctionIds
                    .Contains(function.FunctionId))
                .ToList();

            if (visible.Count == 0)
            {
                return false;
            }

            overloads = visible;
            return true;
        }

        overloads = all;
        return true;
    }

    private ModuleBinding ResolveImportedModule(
        string qualifier,
        SourceLocation location)
    {
        ModuleBinding current =
            _currentModule ??
            throw new InvalidOperationException(
                "模块解析缺少当前模块。");

        if (current.Source.ImportsByName.TryGetValue(
                qualifier,
                out SourceModule? imported) &&
            _moduleBindings.TryGetValue(
                imported,
                out ModuleBinding? binding))
        {
            return binding;
        }

        throw Error(
            location,
            "未导入的模块 '" + qualifier + "'。");
    }

    private void PushScope()
    {
        if (_context is null)
        {
            throw new InvalidOperationException(
                "当前没有可用的绑定上下文。");
        }

        _context.Scopes.Add(new LocalScope());
    }

    private void PopScope()
    {
        if (_context is null || _context.Scopes.Count == 0)
        {
            throw new InvalidOperationException(
                "当前没有可弹出的局部作用域。");
        }

        _context.Scopes.RemoveAt(_context.Scopes.Count - 1);
    }

    private LocalScope? CurrentScope =>
        _context is { Scopes.Count: > 0 }
            ? _context.Scopes[^1]
            : null;

    private void ValidateVariableName(
        string name,
        SourceLocation location)
    {
        if (IsReservedName(name))
        {
            throw Error(
                location,
                "变量名 '" + name + "' 是保留的内置函数名。");
        }
    }

    private void RequireLoop(
        SourceLocation location,
        string keyword)
    {
        if (_context is null || _context.LoopDepth == 0)
        {
            throw Error(
                location,
                keyword + " 只能出现在循环体内。");
        }
    }

    private void RequireValue(
        TypeRef type,
        SourceLocation location,
        string context)
    {
        if (!TypeRefInfo.IsValueType(type))
        {
            throw Error(
                location,
                context + "必须是值类型，不能是 void。");
        }
    }

    private void RequireBoolean(
        TypeRef type,
        SourceLocation location,
        string context)
    {
        if (type != TypeRef.Bool)
        {
            throw Error(
                location,
                context + "必须是 bool，实际为 " + TypeName(type) + "。");
        }
    }

    private static bool CanConvert(TypeRef from, TypeRef to)
    {
        if (!TypeRefInfo.IsValueType(from) ||
            !TypeRefInfo.IsValueType(to))
        {
            return false;
        }

        return from == to ||
               (from == TypeRef.Int && to == TypeRef.Real);
    }

    private static bool IsIntRealPair(
        TypeRef left,
        TypeRef right)
    {
        return (left == TypeRef.Int && right == TypeRef.Real) ||
               (left == TypeRef.Real && right == TypeRef.Int);
    }

    private static bool IsReservedName(string name)
    {
        return ReservedNames.Contains(name);
    }

    private static string TypeName(TypeRef type)
    {
        return TypeRefInfo.IsValid(type)
            ? TypeRefInfo.ToKeyword(type)
            : "<未知类型>";
    }

    private static bool AllPathsReturn(Statement statement)
    {
        return statement switch
        {
            BlockStatement block => block.Statements.Any(AllPathsReturn),
            IfStatement ifStatement =>
                ifStatement.ElseStatement is not null &&
                AllPathsReturn(ifStatement.ThenStatement) &&
                AllPathsReturn(ifStatement.ElseStatement),
            ReturnStatement => true,
            WhileStatement => false,
            ForStatement => false,
            _ => false
        };
    }

    private static CompileException Error(
        SourceLocation location,
        string message)
    {
        return new CompileException(location, message);
    }

    private readonly record struct ReturnRecord(
        TypeRef Type,
        SourceLocation Location);

    private readonly record struct VariableAccess(
        VariableSymbol Symbol,
        int CaptureDepth);

    private sealed class LocalScope
    {
        public Dictionary<string, LocalVariableSymbol> Symbols { get; } =
            new(StringComparer.Ordinal);
    }

    private sealed class ModuleBinding
    {
        public ModuleBinding(SourceModule source)
        {
            Source = source;
        }

        public SourceModule Source { get; }

        public Dictionary<string, List<FunctionSymbol>> FunctionsByName { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, GenericFunctionTemplate> GenericFunctionsByName { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, GlobalVariableSymbol> GlobalsByName { get; } =
            new(StringComparer.Ordinal);
    }

    private sealed class GenericFunctionTemplate
    {
        public GenericFunctionTemplate(
            FunctionDeclaration declaration,
            ModuleBinding module,
            IReadOnlyList<string> typeParameters,
            IReadOnlyList<TypeRef> parameterTypes,
            TypeRef returnType,
            TypeRef functionType,
            string internalBaseName)
        {
            Declaration = declaration;
            Module = module;
            TypeParameters = typeParameters.ToArray();
            ParameterTypes = parameterTypes.ToArray();
            ReturnType = returnType;
            FunctionType = functionType;
            InternalBaseName = internalBaseName;
        }

        public FunctionDeclaration Declaration { get; }

        public string Name => Declaration.Name;

        public ModuleBinding Module { get; }

        public IReadOnlyList<string> TypeParameters { get; }

        public IReadOnlyList<TypeRef> ParameterTypes { get; }

        public TypeRef ReturnType { get; }

        public TypeRef FunctionType { get; }

        public string InternalBaseName { get; }

        public GenericVisibility? Visibility { get; set; }

        public Dictionary<string, FunctionSymbol> Specializations { get; } =
            new(StringComparer.Ordinal);
    }

    private sealed class GenericVisibility
    {
        public GenericVisibility(
            ModuleBinding module,
            HashSet<string> globals,
            HashSet<int> functionIds)
        {
            Module = module;
            Globals = globals;
            FunctionIds = functionIds;
        }

        public ModuleBinding Module { get; }

        public HashSet<string> Globals { get; }

        public HashSet<int> FunctionIds { get; }
    }

    private sealed class PendingGenericSpecialization
    {
        public PendingGenericSpecialization(
            GenericFunctionTemplate template,
            FunctionDeclaration declaration,
            FunctionSymbol symbol)
        {
            Template = template;
            Declaration = declaration;
            Symbol = symbol;
        }

        public GenericFunctionTemplate Template { get; }

        public FunctionDeclaration Declaration { get; }

        public FunctionSymbol Symbol { get; }
    }

    private sealed class FunctionContext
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
    }

    private sealed class SlotAllocator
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
}
