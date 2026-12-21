using MiniLang.Core;
using MiniLang.Compiler.Syntax;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Semantics;

internal sealed partial class Binder
{
    private void PrepareTypes()
    {
        // 先收集所有模块中的类型名，允许类型在声明前被引用，也允许
        // 字段和函数签名引用同一模块中稍后出现的类型。
        foreach (SourceModule module in _modules)
        {
            ModuleBinding binding = _moduleBindings[module];
            _currentModule = binding;

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is not TypeDeclaration declaration)
                {
                    continue;
                }

                if (binding.TypesByName.ContainsKey(declaration.Name))
                {
                    throw Error(
                        declaration.NameLocation,
                        "类型名重复：'" + declaration.Name + "'。");
                }

                string canonicalName = module.IsEntry
                    ? declaration.Name
                    : module.Name + "." + declaration.Name;
                var symbol = new TypeSymbol(
                    declaration.Name,
                    canonicalName,
                    module,
                    declaration.IsClass,
                    declaration);

                if (!_typesByCanonicalName.TryAdd(
                        canonicalName,
                        symbol))
                {
                    throw Error(
                        declaration.NameLocation,
                        "类型名 '" + canonicalName + "' 重复。");
                }

                binding.TypesByName.Add(declaration.Name, symbol);
                declaration.Symbol = symbol;
                _types.Add(symbol);
            }
        }

        foreach (SourceModule module in _modules)
        {
            ModuleBinding binding = _moduleBindings[module];
            _currentModule = binding;

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is TypeDeclaration declaration)
                {
                    ResolveTypeDeclaration(declaration);
                }
                else if (item is FunctionDeclaration function)
                {
                    NormalizeFunctionSignatureTypes(function);
                }
            }
        }

        ValidateStructCycles();
    }

    private void ResolveTypeDeclaration(TypeDeclaration declaration)
    {
        TypeSymbol symbol = declaration.Symbol ??
            throw new InvalidOperationException(
                "类型声明缺少类型符号。");

        foreach (FieldDeclaration field in declaration.Fields)
        {
            TypeRef fieldType = ResolveDeclarationType(
                field.Type,
                "字段");

            if (!TypeRefInfo.IsValueType(fieldType))
            {
                throw Error(
                    field.Type.Location,
                    "字段 '" + field.Name + "' 的类型必须是值类型。");
            }

            if (fieldType.IsReference ||
                TypeRefInfo.ContainsTypeParameter(fieldType))
            {
                throw Error(
                    field.Type.Location,
                    "字段 '" + field.Name + "' 的类型不能是内部引用或类型参数。");
            }

            if (symbol.FieldsByName.ContainsKey(field.Name))
            {
                throw Error(
                    field.NameLocation,
                    "字段名重复：'" + field.Name +
                    "'（类型 '" + symbol.Name + "'）。");
            }

            var fieldSymbol = new FieldSymbol(
                symbol,
                field.Name,
                fieldType,
                symbol.Fields.Count,
                field.Location);
            symbol.Fields.Add(fieldSymbol);
            symbol.FieldsByName.Add(field.Name, fieldSymbol);
            field.Symbol = fieldSymbol;
        }

        var methodNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (MethodDeclaration method in declaration.Methods)
        {
            if (!methodNames.Add(method.Name))
            {
                throw Error(
                    method.NameLocation,
                    "方法名重复：'" + method.Name +
                    "'（类型 '" + symbol.Name + "'）。");
            }

            if (symbol.FieldsByName.ContainsKey(method.Name))
            {
                throw Error(
                    method.NameLocation,
                    "方法名 '" + method.Name +
                    "' 与字段名重复（类型 '" + symbol.Name + "'）。");
            }

            var parameterNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (ParameterSyntax parameter in method.Parameters)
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
                        "'（方法 '" + method.Name + "'）。");
                }

                TypeRef parameterType = ResolveDeclarationType(
                    parameter.Type,
                    "方法参数");

                if (!TypeRefInfo.IsValueType(parameterType))
                {
                    throw Error(
                        parameter.Type.Location,
                        "方法参数类型不能是 void。");
                }

                if (parameterType.IsReference ||
                    TypeRefInfo.ContainsTypeParameter(parameterType))
                {
                    throw Error(
                        parameter.Type.Location,
                        "方法参数类型不能是内部引用或类型参数。");
                }
            }

            TypeRef returnType = ResolveDeclarationType(
                method.ReturnTypeSyntax,
                "方法返回类型");

            if (!TypeRefInfo.IsValid(returnType) ||
                TypeRefInfo.ContainsTypeParameter(returnType) ||
                returnType.IsReference)
            {
                throw Error(
                    method.ReturnTypeSyntax.Location,
                    "方法返回类型无效。");
            }
        }
    }

    private TypeRef ResolveDeclarationType(
        TypeSyntax syntax,
        string role)
    {
        if (syntax.TypeExpression is not null)
        {
            throw Error(
                syntax.Location,
                role + "声明不能使用 typeof 类型表达式。");
        }

        TypeRef type = syntax.Type ??
            throw new InvalidOperationException(
                role + "声明缺少类型。");
        TypeRef resolved = ResolveUserTypeReferences(
            type,
            syntax.Location);

        if (resolved != type)
        {
            syntax.ReplaceResolvedType(resolved);
        }

        return resolved;
    }

    private void NormalizeFunctionSignatureTypes(
        FunctionDeclaration declaration)
    {
        foreach (ParameterSyntax parameter in declaration.Parameters)
        {
            NormalizeTypeSyntax(parameter.Type);
        }

        if (declaration.ReturnTypeSyntax is not null)
        {
            NormalizeTypeSyntax(declaration.ReturnTypeSyntax);
        }
    }

    private void NormalizeTypeSyntax(TypeSyntax syntax)
    {
        if (syntax.TypeExpression is not null ||
            syntax.Type is not TypeRef type)
        {
            return;
        }

        TypeRef resolved = ResolveUserTypeReferences(type, syntax.Location);

        if (resolved != type)
        {
            syntax.ReplaceResolvedType(resolved);
        }
    }

    private TypeRef ResolveUserTypeReferences(
        TypeRef type,
        SourceLocation location)
    {
        if (type.IsUserTypeReference)
        {
            string name = type.UserTypeName ??
                throw new InvalidOperationException(
                    "未解析的用户类型缺少名称。");
            return ResolveUserTypeSymbol(name, location).Type;
        }

        if (type.IsArray && type.ElementType is not null)
        {
            TypeRef elementType = ResolveUserTypeReferences(
                type.ElementType,
                location);

            return type.FixedLength is int length
                ? TypeRef.FixedArrayOf(elementType, length)
                : TypeRef.DynamicArrayOf(elementType);
        }

        if (type.IsReference && type.ElementType is not null)
        {
            return TypeRef.ReferenceOf(
                ResolveUserTypeReferences(type.ElementType, location));
        }

        if (type.IsFunction && type.FunctionType is not null)
        {
            TypeRef[] parameterTypes = type.FunctionType.ParameterTypes
                .Select(parameterType =>
                    ResolveUserTypeReferences(parameterType, location))
                .ToArray();
            TypeRef returnType = ResolveUserTypeReferences(
                type.FunctionType.ReturnType,
                location);
            return TypeRef.FunctionTypeOf(parameterTypes, returnType);
        }

        if (type.IsResult && type.ResultTypeArgument is not null)
        {
            return TypeRef.ResultOf(
                ResolveUserTypeReferences(
                    type.ResultTypeArgument,
                    location));
        }

        if (TypeRefInfo.ContainsUserTypeReference(type))
        {
            throw new InvalidOperationException(
                "存在无法解析的用户类型引用。");
        }

        return type;
    }

    private TypeSymbol ResolveUserTypeSymbol(
        string name,
        SourceLocation location)
    {
        ModuleBinding binding = _currentModule ??
            throw new InvalidOperationException(
                "类型解析缺少当前模块。");
        string typeName = name;
        string? qualifier = null;
        int separator = name.IndexOf('.', StringComparison.Ordinal);

        if (separator >= 0)
        {
            qualifier = name[..separator];
            typeName = name[(separator + 1)..];

            if (!binding.Source.ImportsByName.TryGetValue(
                    qualifier,
                    out SourceModule? imported) ||
                !_moduleBindings.TryGetValue(
                    imported,
                    out ModuleBinding? importedBinding))
            {
                throw Error(
                    location,
                    "未导入的模块 '" + qualifier + "'。");
            }

            binding = importedBinding;
        }

        if (!binding.TypesByName.TryGetValue(
                typeName,
                out TypeSymbol? symbol))
        {
            throw Error(
                location,
                qualifier is null
                    ? "未定义的类型 '" + name + "'。"
                    : "模块 '" + qualifier + "' 没有类型 '" +
                      typeName + "'。");
        }

        return symbol;
    }

    private TypeSymbol GetTypeSymbol(
        TypeRef type,
        SourceLocation location)
    {
        TypeSymbol? symbol = FindTypeSymbol(type);

        if (symbol is null)
        {
            throw Error(
                location,
                "未知的用户类型 '" + TypeName(type) + "'。");
        }

        return symbol;
    }

    private void ValidateStructCycles()
    {
        var states = new Dictionary<TypeSymbol, int>();

        foreach (TypeSymbol symbol in _types)
        {
            if (!symbol.IsStruct)
            {
                continue;
            }

            ValidateStructCycle(symbol, states);
        }
    }

    private FunctionSymbol CreateMethodSymbol(
        TypeSymbol owner,
        MethodDeclaration declaration)
    {
        TypeRef receiverType = owner.IsClass
            ? owner.Type
            : TypeRef.ReferenceOf(owner.Type);
        TypeRef[] parameterTypes = new TypeRef[
            declaration.Parameters.Count + 1];
        string[] parameterNames = new string[
            declaration.Parameters.Count + 1];
        parameterTypes[0] = receiverType;
        parameterNames[0] = "this";

        for (int index = 0;
             index < declaration.Parameters.Count;
             index++)
        {
            ParameterSyntax parameter = declaration.Parameters[index];
            parameterTypes[index + 1] =
                parameter.Type.Type ??
                throw new InvalidOperationException(
                    "方法参数类型尚未解析。");
            parameterNames[index + 1] = parameter.Name;
        }

        TypeRef returnType = declaration.ReturnTypeSyntax.Type ??
            throw new InvalidOperationException(
                "方法返回类型尚未解析。");
        string moduleName =
            "$method$" + owner.FunctionPrefix + "$" + declaration.Name;
        var symbol = new FunctionSymbol(
            declaration.Name,
            moduleName,
            _functions.Count,
            declaration.NameLocation,
            returnType,
            parameterTypes,
            parameterNames,
            isReturnTypeInferred: false,
            isSignatureAvailable: true);
        symbol.OwnerType = owner;
        symbol.MethodDeclaration = declaration;
        return symbol;
    }

    private void ValidateStructCycle(
        TypeSymbol symbol,
        Dictionary<TypeSymbol, int> states)
    {
        if (states.TryGetValue(symbol, out int state))
        {
            if (state == 1)
            {
                throw Error(
                    symbol.Declaration.NameLocation,
                    "struct 类型 '" + symbol.Name +
                    "' 不能直接或间接按值包含自身。");
            }

            if (state == 2)
            {
                return;
            }
        }

        states[symbol] = 1;

        foreach (FieldSymbol field in symbol.Fields)
        {
            TypeSymbol? dependency = GetValueStructDependency(field.Type);

            if (dependency is null)
            {
                continue;
            }

            if (dependency == symbol)
            {
                throw Error(
                    field.Location,
                    "struct 类型 '" + symbol.Name +
                    "' 的字段 '" + field.Name +
                    "' 不能按值包含自身。");
            }

            if (states.TryGetValue(dependency, out int dependencyState) &&
                dependencyState == 1)
            {
                throw Error(
                    field.Location,
                    "struct 类型 '" + symbol.Name +
                    "' 不能直接或间接按值包含自身。");
            }

            ValidateStructCycle(dependency, states);
        }

        states[symbol] = 2;
    }

    private TypeSymbol? GetValueStructDependency(TypeRef type)
    {
        if (type.IsUserStruct)
        {
            return FindTypeSymbol(type);
        }

        if (type.IsArray &&
            type.FixedLength is not null &&
            type.ElementType is not null)
        {
            return GetValueStructDependency(type.ElementType);
        }

        return null;
    }

    private void BindMethodBodies()
    {
        foreach (SourceModule module in _modules)
        {
            _currentModule = _moduleBindings[module];
            _genericVisibility = null;

            foreach (TopLevelItem item in module.Unit.Items)
            {
                if (item is not TypeDeclaration declaration ||
                    declaration.Symbol is not TypeSymbol symbol)
                {
                    continue;
                }

                foreach (FunctionSymbol method in symbol.Methods)
                {
                    BindMethodBody(method);
                }
            }
        }
    }

    private void BindMethodBody(FunctionSymbol method)
    {
        TypeSymbol owner = method.OwnerType ??
            throw new InvalidOperationException(
                "方法缺少所属类型。");
        MethodDeclaration declaration = method.MethodDeclaration ??
            throw new InvalidOperationException(
                "方法缺少声明节点。");

        FunctionContext? previousContext = _context;
        var context = new FunctionContext(
            method,
            isFunctionBody: true,
            isInferenceMode: false,
            callerFunctionId: method.FunctionId,
            lexicalParent: null);

        _context = context;

        try
        {
            PushScope();

            if (method.ParameterTypes.Count == 0)
            {
                throw new InvalidOperationException(
                    "实例方法缺少隐藏接收者参数。");
            }

            var receiverSymbol = new LocalVariableSymbol(
                "this",
                "this",
                method.ParameterTypes[0],
                0);
            context.Allocator.RegisterParameter("this");
            method.Parameters.Add(receiverSymbol);
            context.ThisVariable = receiverSymbol;

            for (int index = 0;
                 index < declaration.Parameters.Count;
                 index++)
            {
                ParameterSyntax parameter = declaration.Parameters[index];
                TypeRef parameterType = method.ParameterTypes[index + 1];
                var parameterSymbol = new LocalVariableSymbol(
                    parameter.Name,
                    parameter.Name,
                    parameterType,
                    index + 1);

                context.Allocator.RegisterParameter(parameter.Name);
                method.Parameters.Add(parameterSymbol);
                CurrentScope!.Symbols.Add(
                    parameter.Name,
                    parameterSymbol);
            }

            BindBlockContents(declaration.Body);

            if (method.ReturnType != TypeRef.Void &&
                !AllPathsReturn(declaration.Body))
            {
                throw Error(
                    declaration.NameLocation,
                    "非 void 方法并非所有路径都返回值。");
            }
        }
        finally
        {
            _context = previousContext;
        }
    }
}
