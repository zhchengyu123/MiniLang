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

    private bool TryResolveImportedModule(
        string qualifier,
        out ModuleBinding? binding)
    {
        binding = null;
        ModuleBinding? current = _currentModule;

        if (current is null)
        {
            return false;
        }

        if (current.Source.ImportsByName.TryGetValue(
                qualifier,
                out SourceModule? imported) &&
            _moduleBindings.TryGetValue(
                imported,
                out ModuleBinding? found))
        {
            binding = found;
            return true;
        }

        return false;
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
}
