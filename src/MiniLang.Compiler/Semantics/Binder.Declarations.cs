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
}
