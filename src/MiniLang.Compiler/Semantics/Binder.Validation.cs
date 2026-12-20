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
        return SemanticReservedNames.IsReserved(name);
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
}
