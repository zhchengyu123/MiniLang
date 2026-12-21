using System.Globalization;
using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Compiler;
using MiniLang.Compiler.Syntax;
using MiniLang.Numerics;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Semantics;

internal sealed partial class Binder
{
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

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is not TypeDeclaration declaration ||
                    declaration.Symbol is not TypeSymbol typeSymbol)
                {
                    continue;
                }

                foreach (MethodDeclaration method in declaration.Methods)
                {
                    FunctionSymbol methodSymbol = CreateMethodSymbol(
                        typeSymbol,
                        method);
                    typeSymbol.Methods.Add(methodSymbol);
                    typeSymbol.MethodsByName.Add(
                        method.Name,
                        methodSymbol);
                    method.Symbol = methodSymbol;
                    _functions.Add(methodSymbol);
                }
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
        NormalizeFunctionSignatureTypes(declaration);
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
}
