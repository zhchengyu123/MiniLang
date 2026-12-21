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

            case MemberAssignmentStatement memberAssignment:
                BindMemberAssignmentStatement(memberAssignment);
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
            if (!TryResolveImportedModule(
                    statement.Qualifier,
                    out _))
            {
                access = LookupVariable(statement.Qualifier);

                if (access is not null)
                {
                    BindSimpleFieldAssignment(
                        statement,
                        access.Value);
                    return;
                }

                // 没有同名变量时，让模块解析给出原有的“未导入模块”错误。
                _ = ResolveImportedModule(
                    statement.Qualifier,
                    statement.Location);
                throw new InvalidOperationException(
                    "模块解析应该已经抛出错误。");
            }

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

    private void BindDeferStatement(DeferStatement statement)
    {
        CallExpression call = statement.Call;
        BindExpression(call);

        if (call.Method is not null)
        {
            throw Error(
                call.Location,
                "实例方法调用暂不能作为 defer 目标。");
        }

        if (call.Intrinsic is CompilerIntrinsic intrinsic)
        {
            if (intrinsic is CompilerIntrinsic.Panic or
                CompilerIntrinsic.Recover)
            {
                throw Error(
                    call.Location,
                    "defer 不支持 panic/recover 内建函数。");
            }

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
}
