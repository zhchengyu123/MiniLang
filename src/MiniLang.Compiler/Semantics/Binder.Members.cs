using MiniLang.Core;
using MiniLang.Compiler.Syntax;
using static MiniLang.Compiler.Diagnostics.CompilerDiagnostics;

namespace MiniLang.Compiler.Semantics;

internal sealed partial class Binder
{
    private TypeRef BindNullLiteralExpression(
        NullLiteralExpression expression,
        TypeRef? expectedType)
    {
        if (expectedType is null ||
            !expectedType.IsUserClass)
        {
            throw Error(
                expression.Location,
                "无法推断 null 的类型；null 只能用于有明确 class 类型的上下文。");
        }

        if (!TypeRefInfo.IsValid(expectedType))
        {
            throw Error(
                expression.Location,
                "null 的目标 class 类型无效。");
        }

        return expectedType;
    }

    private TypeRef BindThisExpression(ThisExpression expression)
    {
        if (_context?.ThisVariable is null ||
            _context.Function.OwnerType is not TypeSymbol owner)
        {
            throw Error(
                expression.Location,
                "this 只能在实例方法中使用，不能在外层函数或匿名函数中引用。");
        }

        expression.Receiver = _context.ThisVariable;
        return owner.Type;
    }

    private TypeRef BindNewExpression(NewExpression expression)
    {
        TypeRef namedType = ResolveUserTypeReferences(
            expression.NamedType,
            expression.Location);

        if (!namedType.IsUserType)
        {
            throw Error(
                expression.Location,
                "new 只能用于 struct 或 class 类型。");
        }

        TypeSymbol symbol = GetTypeSymbol(namedType, expression.Location);

        if (expression.Arguments.Count > symbol.Fields.Count)
        {
            throw Error(
                expression.Location,
                "类型 '" + symbol.Name + "' 只有 " +
                symbol.Fields.Count + " 个字段，但构造提供了 " +
                expression.Arguments.Count + " 个实参。");
        }

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            FieldSymbol field = symbol.Fields[index];
            Expression argument = expression.Arguments[index];
            TypeRef argumentType = BindExpression(argument, field.Type);
            RequireValue(
                argumentType,
                argument.Location,
                "构造实参");

            if (!CanConvert(argumentType, field.Type))
            {
                throw Error(
                    argument.Location,
                    "构造实参类型 " + TypeName(argumentType) +
                    " 不能转换为字段 '" + field.Name +
                    "' 的类型 " + TypeName(field.Type) + "。");
            }
        }

        expression.Symbol = symbol;
        return symbol.Type;
    }

    private TypeRef BindMemberAccessExpression(
        MemberAccessExpression expression)
    {
        TypeRef targetType = BindExpression(expression.Target);
        RequireValue(
            targetType,
            expression.Target.Location,
            "字段访问目标");

        if (!targetType.IsUserType)
        {
            throw Error(
                expression.MemberLocation,
                "类型 " + TypeName(targetType) +
                " 没有字段 '" + expression.MemberName + "'。");
        }

        TypeSymbol owner = GetTypeSymbol(
            targetType,
            expression.Target.Location);

        if (!owner.FieldsByName.TryGetValue(
                expression.MemberName,
                out FieldSymbol? field))
        {
            if (owner.MethodsByName.ContainsKey(expression.MemberName))
            {
                throw Error(
                    expression.MemberLocation,
                    "类型 '" + owner.Name + "' 的成员 '" +
                    expression.MemberName +
                    "' 是方法，不能作为字段使用。");
            }

            throw Error(
                expression.MemberLocation,
                "类型 '" + owner.Name + "' 没有字段 '" +
                expression.MemberName + "'。");
        }

        expression.Field = field;
        return field.Type;
    }

    private TypeRef BindMemberCallExpression(
        MemberCallExpression expression)
    {
        TypeRef receiverType = BindExpression(expression.Target);
        RequireValue(
            receiverType,
            expression.Target.Location,
            "方法接收者");

        if (!receiverType.IsUserType)
        {
            throw Error(
                expression.MemberLocation,
                "类型 " + TypeName(receiverType) +
                " 没有实例方法 '" + expression.MemberName + "'。");
        }

        TypeSymbol owner = GetTypeSymbol(
            receiverType,
            expression.Target.Location);
        FunctionSymbol method = ResolveMethodSymbol(
            owner,
            expression.MemberName,
            expression.MemberLocation);

        if (owner.IsStruct &&
            !IsSupportedStructReceiver(expression.Target))
        {
            throw Error(
                expression.Target.Location,
                "struct 方法目前只支持直接变量、全局变量或 this 接收者；" +
                "不能直接在字段、数组元素或临时值上调用。");
        }

        BindMethodArguments(
            expression.Arguments,
            method,
            expression.MemberName);
        expression.Method = method;
        AddCallEdge(method.FunctionId);
        return method.ReturnType;
    }

    private bool IsSupportedStructReceiver(Expression receiver)
    {
        if (receiver is ThisExpression)
        {
            return true;
        }

        return receiver is IdentifierExpression
        {
            Field: null,
            Symbol: not null
        };
    }

    private FunctionSymbol ResolveMethodSymbol(
        TypeSymbol owner,
        string name,
        SourceLocation location)
    {
        if (owner.MethodsByName.TryGetValue(
                name,
                out FunctionSymbol? method))
        {
            return method;
        }

        if (owner.FieldsByName.ContainsKey(name))
        {
            throw Error(
                location,
                "字段 '" + name + "' 不是方法，不能像方法一样调用。");
        }

        throw Error(
            location,
            "类型 '" + owner.Name + "' 没有实例方法 '" + name + "'。");
    }

    private void BindMethodArguments(
        IReadOnlyList<Expression> arguments,
        FunctionSymbol method,
        string methodName)
    {
        int sourceParameterCount = method.SourceParameterCount;

        if (arguments.Count != sourceParameterCount)
        {
            throw Error(
                arguments.Count > 0
                    ? arguments[0].Location
                    : method.Location,
                "方法 '" + methodName + "' 需要 " +
                sourceParameterCount + " 个参数，但提供了 " +
                arguments.Count + " 个。");
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            Expression argument = arguments[index];
            TypeRef parameterType = method.ParameterTypes[
                index + method.ReceiverParameterCount];
            TypeRef argumentType = BindExpression(
                argument,
                parameterType);
            RequireValue(
                argumentType,
                argument.Location,
                "方法实参");

            if (!CanConvert(argumentType, parameterType))
            {
                throw Error(
                    argument.Location,
                    "第 " + (index + 1) + " 个实参类型 " +
                    TypeName(argumentType) +
                    " 不能转换为方法 '" + methodName +
                    "' 的参数类型 " +
                    TypeName(parameterType) + "。");
            }
        }
    }

    private TypeRef BindInstanceMethodCallExpression(
        CallExpression expression,
        VariableAccess access)
    {
        TypeRef receiverType = access.Symbol.Type;

        if (!receiverType.IsUserType)
        {
            throw Error(
                expression.Location,
                "变量 '" + expression.Qualifier +
                "' 不是 struct 或 class，不能调用实例方法 '" +
                expression.Name + "'。");
        }

        TypeSymbol owner = GetTypeSymbol(
            receiverType,
            expression.Location);
        FunctionSymbol method = ResolveMethodSymbol(
            owner,
            expression.Name,
            expression.Location);
        BindMethodArguments(
            expression.Arguments,
            method,
            expression.Name);
        expression.Method = method;
        expression.MethodReceiverVariable = access.Symbol;
        expression.MethodReceiverCaptureDepth = access.CaptureDepth;
        AddCallEdge(method.FunctionId);
        return method.ReturnType;
    }

    private void BindSimpleFieldAssignment(
        AssignmentStatement statement,
        VariableAccess access)
    {
        TypeRef receiverType = access.Symbol.Type;

        if (!receiverType.IsUserType)
        {
            throw Error(
                statement.Location,
                "变量 '" + statement.Qualifier +
                "' 不是 struct 或 class，不能访问字段 '" +
                statement.Name + "'。");
        }

        TypeSymbol owner = GetTypeSymbol(
            receiverType,
            statement.Location);

        if (!owner.FieldsByName.TryGetValue(
                statement.Name,
                out FieldSymbol? field))
        {
            if (owner.MethodsByName.ContainsKey(statement.Name))
            {
                throw Error(
                    statement.Location,
                    "方法 '" + statement.Name +
                    "' 不能作为赋值目标。");
            }

            throw Error(
                statement.Location,
                "类型 '" + owner.Name + "' 没有字段 '" +
                statement.Name + "'。");
        }

        BindFieldValue(statement.Value, field, "字段赋值");
        statement.Field = field;
        statement.FieldReceiver = access.Symbol;
        statement.FieldReceiverCaptureDepth = access.CaptureDepth;
    }

    private void BindMemberAssignmentStatement(
        MemberAssignmentStatement statement)
    {
        BindMemberAccessExpression(statement.Target);
        FieldSymbol field = statement.Target.Field ??
            throw new InvalidOperationException(
                "字段赋值目标缺少字段符号。");

        if (field.Owner.IsStruct &&
            statement.Target.Target is not ThisExpression &&
            statement.Target.Target is not IdentifierExpression
            {
                Field: null,
                Symbol: not null
            })
        {
            throw Error(
                statement.Target.Location,
                "struct 字段写入目前只支持直接变量、全局变量或 this；" +
                "请先把嵌套值复制到局部变量再赋回。");
        }

        BindFieldValue(statement.Value, field, "字段赋值");
        statement.Field = field;
    }

    private void BindFieldValue(
        Expression value,
        FieldSymbol field,
        string description)
    {
        TypeRef valueType = BindExpression(value, field.Type);
        RequireValue(
            valueType,
            value.Location,
            description + "右值");

        if (!CanConvert(valueType, field.Type))
        {
            throw Error(
                value.Location,
                description + "值类型 " + TypeName(valueType) +
                " 不能转换为字段 '" + field.Name +
                "' 的类型 " + TypeName(field.Type) + "。");
        }
    }
}
