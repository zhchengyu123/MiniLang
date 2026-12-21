using System.Numerics;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Compiler.Semantics;
using MiniLang.Compiler.Syntax;
using MiniLang.Numerics;

namespace MiniLang.Compiler.CodeGeneration;

/// <summary>
/// 根据 Binder 注解生成字节码模块。
///
/// 每个函数在源码控制流结束处都会生成一个不可达的兜底返回：
/// - void 函数：return_void；
/// - 非 void 函数：压入该类型的默认值并 return。
///
/// 该兜底保证指向函数尾部的跳转目标仍然落在有效指令上；
/// 语义分析已经保证非 void 函数的所有可达路径都会执行源码中的 return。
/// </summary>
internal sealed class CodeGenerator
{
    private readonly Binder _binder;
    private readonly CompileOptions _options;
    private readonly ConstantPool _constants = new();
    private IReadOnlyDictionary<string, int>? _debugFileIds;
    private FunctionCodeBuilder? _currentFunction;
    private Stack<LoopContext> _loopStack = new();

    public CodeGenerator(Binder binder, CompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentNullException.ThrowIfNull(options);

        _binder = binder;
        _options = options;
    }

    public BytecodeModule Generate()
    {
        bool includeDebugInfo = _options.IncludeDebugInfo;
        string[] debugFiles = Array.Empty<string>();

        if (includeDebugInfo)
        {
            var files = new List<string>();
            AddDebugFile(files, _binder.EntryModule.FilePath);

            foreach (SourceModule sourceModule in _binder.Modules)
            {
                if (!sourceModule.IsEntry)
                {
                    AddDebugFile(files, sourceModule.FilePath);
                }
            }

            debugFiles = files.ToArray();
            _debugFileIds = debugFiles
                .Select((path, index) => (path, index))
                .ToDictionary(
                    item => item.path,
                    item => item.index,
                    StringComparer.Ordinal);
        }

        var functions = new List<FunctionInfo>();
        var functionSpans = new List<IReadOnlyList<DebugSpan>>();

        FunctionCodeResult entry = GenerateFunctionCode(
            _binder.EntryFunction,
            includeDebugInfo,
            isEntryFunction: true);

        functions.Add(entry.Function);
        functionSpans.Add(entry.Spans);

        for (int index = 1; index < _binder.Functions.Count; index++)
        {
            FunctionCodeResult result = GenerateFunctionCode(
                _binder.Functions[index],
                includeDebugInfo,
                isEntryFunction: false);

            functions.Add(result.Function);
            functionSpans.Add(result.Spans);
        }

        DebugInfo? debugInfo = includeDebugInfo
            ? new DebugInfo(debugFiles, functionSpans)
            : null;

        GlobalInfo[] globals = _binder.Globals
            .Select(global => new GlobalInfo(global.Name, global.Type))
            .ToArray();

        var module = new BytecodeModule(
            _options.Precision,
            0,
            _constants.Values,
            globals,
            functions,
            debugInfo);

        ModuleValidator.Validate(module);
        return module;
    }

    private static void AddDebugFile(
        List<string> files,
        string path)
    {
        if (!files.Contains(path, StringComparer.Ordinal))
        {
            files.Add(path);
        }
    }

    private FunctionCodeResult GenerateFunctionCode(
        FunctionSymbol symbol,
        bool includeDebugInfo,
        bool isEntryFunction)
    {
        var builder = new FunctionCodeBuilder(
            symbol,
            includeDebugInfo,
            _debugFileIds);
        _currentFunction = builder;
        _loopStack = new Stack<LoopContext>();

        try
        {
            if (isEntryFunction)
            {
                GenerateTopLevelCode();
            }
            else
            {
                if (symbol.MethodDeclaration is MethodDeclaration method)
                {
                    GenerateStatement(method.Body);
                }
                else
                {
                    FunctionDeclaration declaration =
                        symbol.Declaration ??
                        throw new InvalidOperationException(
                            "用户函数缺少函数声明节点。");

                    GenerateStatement(declaration.Body);
                }
            }

            AppendReturnFallback(symbol, isEntryFunction);
            builder.ResolveJumps();

            FunctionInfo function = CreateFunctionInfo(
                symbol,
                builder.Instructions);

            return new FunctionCodeResult(
                function,
                builder.Spans.ToArray());
        }
        finally
        {
            _currentFunction = null;
            _loopStack = new Stack<LoopContext>();
        }
    }

    private void GenerateTopLevelCode()
    {
        foreach (SourceModule module in _binder.Modules)
        {
            if (module.IsEntry)
            {
                continue;
            }

            foreach (TopLevelItem item in module.Unit.Items)
            {
                switch (item)
                {
                    case ImportDeclaration:
                    case FunctionDeclaration:
                    case TypeDeclaration:
                        break;

                    case GlobalVariableDeclaration global:
                        GenerateGlobalVariable(global);
                        break;

                    case TopLevelStatementItem:
                        throw new InvalidOperationException(
                            "导入模块不能包含顶层执行语句。");

                    default:
                        throw new InvalidOperationException(
                            "未知的顶层语法节点。");
                }
            }
        }

        foreach (TopLevelItem item in _binder.EntryModule.Unit.Items)
        {
            switch (item)
            {
                case ImportDeclaration:
                case FunctionDeclaration:
                case TypeDeclaration:
                    break;

                case GlobalVariableDeclaration global:
                    GenerateGlobalVariable(global);
                    break;

                case TopLevelStatementItem statement:
                    GenerateStatement(statement.Statement);
                    break;

                default:
                    throw new InvalidOperationException(
                        "未知的顶层语法节点。");
            }
        }
    }

    private void GenerateGlobalVariable(
        GlobalVariableDeclaration declaration)
    {
        GlobalVariableSymbol symbol =
            declaration.Symbol ??
            throw new InvalidOperationException(
                "全局变量缺少符号绑定。");

        VariableDeclarationSyntax syntax = declaration.Declaration;
        GenerateExpression(syntax.Initializer);
        EmitConversion(
            syntax.Initializer.Type,
            symbol.Type,
            syntax.Initializer.Location);

        _currentFunction!.Emit(
            OpCode.InitGlobal,
            declaration.Location,
            symbol.Slot);
    }

    private void AppendReturnFallback(
        FunctionSymbol symbol,
        bool isEntryFunction)
    {
        FunctionCodeBuilder builder = _currentFunction!;
        SourceLocation location = isEntryFunction
            ? _binder.Unit.EndLocation
            : symbol.Location;

        if (symbol.ReturnType == TypeRef.Void)
        {
            builder.Emit(OpCode.ReturnVoid, location);
            return;
        }

        if (ContainsRuntimeOnlyValue(symbol.ReturnType))
        {
            // 非 void 函数的所有路径都已验证必须返回；函数值、Result、
            // error 和 panicValue 不能作为普通模块常量序列化，因此
            // 不再为这些类型生成不可达的默认值回退。
            return;
        }

        if (symbol.ReturnType.IsArray)
        {
            TypeRef elementType =
                TypeRefInfo.GetArrayElementType(symbol.ReturnType);

            if (elementType.IsArray)
            {
                throw new InvalidOperationException(
                    "暂不支持嵌套数组返回类型。");
            }

            if (symbol.ReturnType.FixedLength is int fixedLength)
            {
                builder.Emit(
                    OpCode.Push,
                    location,
                    _constants.Add(DefaultValue(elementType)));
                builder.Emit(
                    OpCode.ArrayRepeatFixed,
                    location,
                    TypeRefInfo.GetScalarCode(elementType),
                    fixedLength);
                builder.Emit(OpCode.Return, location);
                return;
            }

            builder.Emit(
                OpCode.ArrayNew,
                location,
                TypeRefInfo.GetScalarCode(elementType),
                0);
            builder.Emit(OpCode.Return, location);
            return;
        }

        int constantIndex = _constants.Add(
            DefaultValue(symbol.ReturnType));

        builder.Emit(OpCode.Push, location, constantIndex);
        builder.Emit(OpCode.Return, location);
    }

    private static Value DefaultValue(TypeRef type)
    {
        if (TypeRefInfo.IsFixedInteger(type))
        {
            return Value.FromFixedInteger(
                type,
                BigInteger.Zero);
        }

        return type.Kind switch
        {
            TypeKind.Int => Value.FromInt(BigInteger.Zero),
            TypeKind.Real => Value.FromReal(BigReal.Zero),
            TypeKind.Bool => Value.FromBool(false),
            TypeKind.String => Value.FromString(string.Empty),
            TypeKind.F32 => Value.FromF32(0.0f),
            TypeKind.F64 => Value.FromF64(0.0),
            TypeKind.Char => Value.FromChar(0),
            TypeKind.Type => Value.FromType(TypeRef.Void),
            TypeKind.Function => Value.FromFunction(
                FunctionValue.Null(type)),
            _ => throw new InvalidOperationException(
                "非 void 函数返回类型无效。")
        };
    }

    private static bool ContainsRuntimeOnlyValue(TypeRef type)
    {
        if (type.IsFunction ||
            type.IsResult ||
            type.IsError ||
            type.IsPanicValue ||
            type.IsUserType ||
            type.IsReference)
        {
            return true;
        }

        return type.IsArray &&
               ContainsRuntimeOnlyValue(
                   TypeRefInfo.GetArrayElementType(type));
    }

    private static FunctionInfo CreateFunctionInfo(
        FunctionSymbol symbol,
        IReadOnlyList<Instruction> instructions)
    {
        TypeRef[] parameterTypes =
            new TypeRef[symbol.Parameters.Count];
        string[] parameterNames =
            new string[symbol.Parameters.Count];

        for (int index = 0; index < symbol.Parameters.Count; index++)
        {
            LocalVariableSymbol parameter = symbol.Parameters[index];
            parameterTypes[index] = parameter.Type;
            parameterNames[index] = parameter.SlotName;
        }

        TypeRef[] localTypes = new TypeRef[symbol.Locals.Count];
        string[] localNames = new string[symbol.Locals.Count];

        for (int index = 0; index < symbol.Locals.Count; index++)
        {
            LocalVariableSymbol local = symbol.Locals[index];
            localTypes[index] = local.Type;
            localNames[index] = local.SlotName;
        }

        return new FunctionInfo(
            symbol.ModuleName,
            symbol.ReturnType,
            parameterTypes,
            parameterNames,
            localTypes,
            localNames,
            instructions);
    }

    private void GenerateStatement(Statement statement)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (Statement child in block.Statements)
                {
                    GenerateStatement(child);
                }

                break;

            case VariableDeclarationStatement variable:
                GenerateVariableDeclaration(variable);
                break;

            case EmptyStatement:
                break;

            case IfStatement ifStatement:
                GenerateIfStatement(ifStatement);
                break;

            case WhileStatement whileStatement:
                GenerateWhileStatement(whileStatement);
                break;

            case ForStatement forStatement:
                GenerateForStatement(forStatement);
                break;

            case ReturnStatement returnStatement:
                GenerateReturnStatement(returnStatement);
                break;

            case BreakStatement breakStatement:
                _currentFunction!.EmitJump(
                    OpCode.Jump,
                    _loopStack.Peek().BreakLabel,
                    breakStatement.Location);
                break;

            case ContinueStatement continueStatement:
                _currentFunction!.EmitJump(
                    OpCode.Jump,
                    _loopStack.Peek().ContinueLabel,
                    continueStatement.Location);
                break;

            case AssignmentStatement assignment:
                GenerateAssignmentStatement(assignment);
                break;

            case IndexAssignmentStatement indexAssignment:
                GenerateIndexAssignmentStatement(indexAssignment);
                break;

            case MemberAssignmentStatement memberAssignment:
                GenerateMemberAssignmentStatement(memberAssignment);
                break;

            case ExpressionStatement expressionStatement:
                GenerateExpression(expressionStatement.Expression);

                if (expressionStatement.Expression.Type != TypeRef.Void)
                {
                    _currentFunction!.Emit(
                        OpCode.Pop,
                        expressionStatement.Location);
                }

                break;

            case DeferStatement deferStatement:
                GenerateDeferStatement(deferStatement);
                break;

            default:
                throw new InvalidOperationException(
                    "未知的语句节点。");
        }
    }

    private void GenerateVariableDeclaration(
        VariableDeclarationStatement statement)
    {
        LocalVariableSymbol symbol =
            statement.Symbol ??
            throw new InvalidOperationException(
                "局部变量缺少符号绑定。");

        VariableDeclarationSyntax syntax = statement.Declaration;
        GenerateExpression(syntax.Initializer);
        EmitConversion(
            syntax.Initializer.Type,
            symbol.Type,
            syntax.Initializer.Location);

        _currentFunction!.Emit(
            OpCode.StoreLocal,
            statement.Location,
            symbol.Slot);
    }

    private void GenerateIfStatement(IfStatement statement)
    {
        GenerateExpression(statement.Condition);

        if (statement.ElseStatement is null)
        {
            var endLabel = new Label();
            _currentFunction!.EmitJumpIfFalse(
                endLabel,
                statement.Condition.Location);

            GenerateStatement(statement.ThenStatement);
            _currentFunction.Mark(endLabel);
            return;
        }

        var elseLabel = new Label();
        var endLabelWithElse = new Label();

        _currentFunction!.EmitJumpIfFalse(
            elseLabel,
            statement.Condition.Location);

        GenerateStatement(statement.ThenStatement);
        _currentFunction.EmitJump(
            OpCode.Jump,
            endLabelWithElse,
            statement.Location);

        _currentFunction.Mark(elseLabel);
        GenerateStatement(statement.ElseStatement);
        _currentFunction.Mark(endLabelWithElse);
    }

    private void GenerateWhileStatement(WhileStatement statement)
    {
        var conditionLabel = new Label();
        var endLabel = new Label();

        _currentFunction!.Mark(conditionLabel);
        GenerateExpression(statement.Condition);
        _currentFunction.EmitJumpIfFalse(
            endLabel,
            statement.Condition.Location);

        _loopStack.Push(new LoopContext(endLabel, conditionLabel));
        try
        {
            GenerateStatement(statement.Body);
        }
        finally
        {
            _loopStack.Pop();
        }

        _currentFunction.EmitJump(
            OpCode.Jump,
            conditionLabel,
            statement.Location);
        _currentFunction.Mark(endLabel);
    }

    private void GenerateForStatement(ForStatement statement)
    {
        if (statement.Initializer is not null)
        {
            GenerateStatement(statement.Initializer);
        }

        var conditionLabel = new Label();
        var updateLabel = new Label();
        var endLabel = new Label();

        _currentFunction!.Mark(conditionLabel);

        if (statement.Condition is not null)
        {
            GenerateExpression(statement.Condition);
            _currentFunction.EmitJumpIfFalse(
                endLabel,
                statement.Condition.Location);
        }

        _loopStack.Push(new LoopContext(endLabel, updateLabel));
        try
        {
            GenerateStatement(statement.Body);
        }
        finally
        {
            _loopStack.Pop();
        }

        _currentFunction.Mark(updateLabel);

        if (statement.Update is not null)
        {
            GenerateStatement(statement.Update);
        }

        _currentFunction.EmitJump(
            OpCode.Jump,
            conditionLabel,
            statement.Location);
        _currentFunction.Mark(endLabel);
    }

    private void GenerateReturnStatement(ReturnStatement statement)
    {
        if (statement.Value is null)
        {
            _currentFunction!.Emit(
                OpCode.ReturnVoid,
                statement.Location);
            return;
        }

        GenerateExpression(statement.Value);
        EmitConversion(
            statement.Value.Type,
            _currentFunction!.Symbol.ReturnType,
            statement.Value.Location);

        _currentFunction.Emit(
            OpCode.Return,
            statement.Location);
    }

    private void GenerateAssignmentStatement(
        AssignmentStatement statement)
    {
        if (statement.Field is FieldSymbol field)
        {
            VariableSymbol receiver = statement.FieldReceiver ??
                throw new InvalidOperationException(
                    "字段赋值缺少接收者变量。");
            GenerateFieldVariableAssignment(
                receiver,
                statement.FieldReceiverCaptureDepth,
                field,
                statement.Value,
                statement.Location);
            return;
        }

        VariableSymbol target =
            statement.Target ??
            throw new InvalidOperationException(
                "赋值语句缺少目标符号。");

        GenerateExpression(statement.Value);
        EmitConversion(
            statement.Value.Type,
            target.Type,
            statement.Value.Location);

        EmitStoreVariable(
            target,
            statement.CaptureDepth,
            statement.Location);
    }

    private void GenerateExpression(Expression expression)
    {
        switch (expression)
        {
            case IntLiteralExpression integer:
                EmitPushConstant(
                    CreateIntegerLiteralValue(integer),
                    integer.Location);
                break;

            case RealLiteralExpression real:
                EmitPushConstant(
                    CreateRealLiteralValue(real),
                    real.Location);
                break;

            case CharLiteralExpression character:
                EmitPushConstant(
                    Value.FromChar(character.Value),
                    character.Location);
                break;

            case BoolLiteralExpression boolean:
                EmitPushConstant(
                    Value.FromBool(boolean.Value),
                    boolean.Location);
                break;

            case StringLiteralExpression text:
                EmitPushConstant(
                    Value.FromString(text.Value),
                    text.Location);
                break;

            case IdentifierExpression identifier:
                GenerateIdentifierExpression(identifier);
                break;

            case NoPanicExpression:
                _currentFunction!.Emit(
                    OpCode.NoPanic,
                    expression.Location);
                break;

            case UnaryExpression unary:
                GenerateUnaryExpression(unary);
                break;

            case BinaryExpression binary:
                GenerateBinaryExpression(binary);
                break;

            case ConversionExpression conversion:
                GenerateConversionExpression(conversion);
                break;

            case TypeOfExpression typeOf:
                GenerateTypeOfExpression(typeOf);
                break;

            case FunctionLiteralExpression functionLiteral:
                GenerateFunctionLiteralExpression(functionLiteral);
                break;

            case CallExpression call:
                GenerateCallExpression(call);
                break;

            case ArrayLiteralExpression array:
                GenerateArrayLiteralExpression(array);
                break;

            case ArrayRepeatExpression repeat:
                GenerateArrayRepeatExpression(repeat);
                break;

            case IndexExpression index:
                GenerateIndexExpression(index);
                break;

            case MemberAccessExpression access:
                GenerateMemberAccessExpression(access);
                break;

            case MemberCallExpression call:
                GenerateMemberCallExpression(call);
                break;

            case NewExpression creation:
                GenerateNewExpression(creation);
                break;

            case NullLiteralExpression nullLiteral:
                EmitDefaultValue(nullLiteral.Type, nullLiteral.Location);
                break;

            case ThisExpression thisExpression:
                GenerateThisExpression(thisExpression);
                break;

            default:
                throw new InvalidOperationException(
                    "未知的表达式节点。");
        }
    }

    private static Value CreateIntegerLiteralValue(
        IntLiteralExpression literal)
    {
        return literal.Type == TypeRef.Int
            ? Value.FromInt(literal.Value)
            : Value.FromFixedInteger(literal.Type, literal.Value);
    }

    private static Value CreateRealLiteralValue(
        RealLiteralExpression literal)
    {
        return literal.Type.Kind switch
        {
            TypeKind.Real => Value.FromReal(
                literal.Value ??
                throw new InvalidOperationException(
                    "实数常量没有绑定值。")),
            TypeKind.F32 => Value.FromF32(
                (float)(literal.FloatingValue ??
                    throw new InvalidOperationException(
                        "f32 常量没有绑定值。"))),
            TypeKind.F64 => Value.FromF64(
                literal.FloatingValue ??
                throw new InvalidOperationException(
                    "f64 常量没有绑定值。")),
            _ => throw new InvalidOperationException(
                "不支持的实数常量类型。")
        };
    }

    private void GenerateIdentifierExpression(
        IdentifierExpression expression)
    {
        if (expression.Field is FieldSymbol field)
        {
            VariableSymbol receiver = expression.FieldReceiver ??
                throw new InvalidOperationException(
                    "字段访问缺少接收者变量。");
            EmitLoadVariable(
                receiver,
                expression.FieldReceiverCaptureDepth,
                expression.Location);
            _currentFunction!.Emit(
                OpCode.LoadField,
                expression.Location,
                field.Index);
            return;
        }

        if (expression.Symbol is VariableSymbol symbol)
        {
            EmitLoadVariable(
                symbol,
                expression.CaptureDepth,
                expression.Location);
            return;
        }

        if (expression.UserFunction is FunctionSymbol function)
        {
            _currentFunction!.Emit(
                OpCode.FunctionRef,
                expression.Location,
                function.FunctionId);
            return;
        }

        if (expression.Builtin is BuiltinDescriptor builtin)
        {
            _currentFunction!.Emit(
                OpCode.BuiltinRef,
                expression.Location,
                (int)builtin.Id);
            return;
        }

        throw new InvalidOperationException(
            "标识符没有绑定变量或函数符号。");
    }

    private void GenerateThisExpression(ThisExpression expression)
    {
        VariableSymbol receiver = expression.Receiver ??
            throw new InvalidOperationException(
                "this 表达式缺少接收者符号。");
        EmitLoadVariable(receiver, 0, expression.Location);

        if (_currentFunction!.Symbol.OwnerType is { IsStruct: true })
        {
            _currentFunction.Emit(
                OpCode.LoadReference,
                expression.Location);
        }
    }

    private void GenerateMemberAccessExpression(
        MemberAccessExpression expression)
    {
        FieldSymbol field = expression.Field ??
            throw new InvalidOperationException(
                "字段访问缺少字段符号。");
        GenerateExpression(expression.Target);
        _currentFunction!.Emit(
            OpCode.LoadField,
            expression.Location,
            field.Index);
    }

    private void GenerateNewExpression(NewExpression expression)
    {
        TypeSymbol symbol = expression.Symbol ??
            throw new InvalidOperationException(
                "new 表达式缺少类型符号。");

        for (int index = 0; index < symbol.Fields.Count; index++)
        {
            FieldSymbol field = symbol.Fields[index];

            if (index < expression.Arguments.Count)
            {
                Expression argument = expression.Arguments[index];
                GenerateExpression(argument);
                EmitConversion(
                    argument.Type,
                    field.Type,
                    argument.Location);
            }
            else
            {
                EmitDefaultValue(
                    field.Type,
                    expression.Location);
            }
        }

        int typeConstant = _constants.Add(
            Value.FromType(symbol.Type));
        _currentFunction!.Emit(
            OpCode.NewObject,
            expression.Location,
            typeConstant,
            symbol.Fields.Count);
    }

    private void EmitDefaultValue(
        TypeRef type,
        SourceLocation location)
    {
        if (type.IsUserStruct)
        {
            TypeSymbol symbol = _binder.FindTypeSymbol(type) ??
                throw new InvalidOperationException(
                    "默认值缺少 struct 类型信息。");

            foreach (FieldSymbol field in symbol.Fields)
            {
                EmitDefaultValue(field.Type, location);
            }

            int typeConstant = _constants.Add(
                Value.FromType(type));
            _currentFunction!.Emit(
                OpCode.NewObject,
                location,
                typeConstant,
                symbol.Fields.Count);
            return;
        }

        if (type.IsArray)
        {
            TypeRef elementType =
                TypeRefInfo.GetArrayElementType(type);
            int length = type.FixedLength ?? 0;

            if (type.FixedLength is not null)
            {
                for (int index = 0; index < length; index++)
                {
                    EmitDefaultValue(elementType, location);
                }
            }

            if (RequiresTypedArrayElement(elementType))
            {
                int typeConstant = _constants.Add(
                    Value.FromType(elementType));

                if (type.FixedLength is not null)
                {
                    _currentFunction!.Emit(
                        OpCode.ArrayNewFixedTyped,
                        location,
                        typeConstant,
                        length);
                }
                else
                {
                    _currentFunction!.Emit(
                        OpCode.ArrayNewTyped,
                        location,
                        typeConstant,
                        0);
                }

                return;
            }

            if (type.FixedLength is not null)
            {
                _currentFunction!.Emit(
                    OpCode.ArrayNewFixed,
                    location,
                    TypeRefInfo.GetScalarCode(elementType),
                    length);
            }
            else
            {
                _currentFunction!.Emit(
                    OpCode.ArrayNew,
                    location,
                    TypeRefInfo.GetScalarCode(elementType),
                    0);
            }

            return;
        }

        if (type.IsReference)
        {
            throw new InvalidOperationException(
                "内部引用类型不能生成默认值。");
        }

        int constant = _constants.Add(Value.FromType(type));
        _currentFunction!.Emit(
            OpCode.DefaultValue,
            location,
            constant);
    }

    private void GenerateVariableMethodReceiver(
        FunctionSymbol method,
        VariableSymbol receiver,
        int captureDepth,
        SourceLocation location)
    {
        TypeSymbol owner = method.OwnerType ??
            throw new InvalidOperationException(
                "实例方法缺少所属类型。");

        if (owner.IsStruct)
        {
            EmitCreateReference(receiver, captureDepth, location);
            return;
        }

        EmitLoadVariable(receiver, captureDepth, location);
        _currentFunction!.Emit(
            OpCode.CheckNotNull,
            location);
    }

    private void GenerateMethodArguments(
        FunctionSymbol method,
        IReadOnlyList<Expression> arguments,
        SourceLocation location)
    {
        if (arguments.Count != method.SourceParameterCount)
        {
            throw new InvalidOperationException(
                "方法调用实参数量与绑定后的形参数量不一致。");
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            Expression argument = arguments[index];
            TypeRef parameterType = method.ParameterTypes[
                index + method.ReceiverParameterCount];
            GenerateExpression(argument);
            EmitConversion(
                argument.Type,
                parameterType,
                argument.Location);
        }
    }

    private void GenerateMemberCallExpression(
        MemberCallExpression expression)
    {
        FunctionSymbol method = expression.Method ??
            throw new InvalidOperationException(
                "成员方法调用缺少方法符号。");
        TypeSymbol owner = method.OwnerType ??
            throw new InvalidOperationException(
                "成员方法调用缺少所属类型。");

        if (owner.IsStruct)
        {
            if (expression.Target is ThisExpression thisExpression &&
                thisExpression.Receiver is LocalVariableSymbol receiver)
            {
                EmitLoadVariable(
                    receiver,
                    0,
                    expression.Location);
            }
            else if (expression.Target is IdentifierExpression identifier &&
                     identifier.Field is null &&
                     identifier.Symbol is VariableSymbol receiverVariable)
            {
                EmitCreateReference(
                    receiverVariable,
                    identifier.CaptureDepth,
                    expression.Location);
            }
            else
            {
                throw new InvalidOperationException(
                    "struct 方法调用的接收者不受支持。");
            }
        }
        else
        {
            GenerateExpression(expression.Target);
            _currentFunction!.Emit(
                OpCode.CheckNotNull,
                expression.Location);
        }

        GenerateMethodArguments(
            method,
            expression.Arguments,
            expression.Location);
        _currentFunction!.Emit(
            OpCode.Call,
            expression.Location,
            method.FunctionId,
            method.ParameterTypes.Count);
    }

    private void GenerateFieldVariableAssignment(
        VariableSymbol receiver,
        int captureDepth,
        FieldSymbol field,
        Expression value,
        SourceLocation location)
    {
        if (field.Owner.IsClass)
        {
            EmitLoadVariable(receiver, captureDepth, location);
            GenerateExpression(value);
            EmitConversion(
                value.Type,
                field.Type,
                value.Location);
            _currentFunction!.Emit(
                OpCode.StoreField,
                location,
                field.Index);
            return;
        }

        EmitLoadVariable(receiver, captureDepth, location);
        GenerateExpression(value);
        EmitConversion(
            value.Type,
            field.Type,
            value.Location);
        _currentFunction!.Emit(
            OpCode.SetStructField,
            location,
            field.Index);
        EmitStoreVariable(receiver, captureDepth, location);
    }

    private void GenerateMemberAssignmentStatement(
        MemberAssignmentStatement statement)
    {
        FieldSymbol field = statement.Field ??
            throw new InvalidOperationException(
                "成员赋值缺少字段符号。");

        if (field.Owner.IsClass)
        {
            GenerateExpression(statement.Target.Target);
            GenerateExpression(statement.Value);
            EmitConversion(
                statement.Value.Type,
                field.Type,
                statement.Value.Location);
            _currentFunction!.Emit(
                OpCode.StoreField,
                statement.Location,
                field.Index);
            return;
        }

        if (statement.Target.Target is ThisExpression thisExpression &&
            thisExpression.Receiver is LocalVariableSymbol receiver)
        {
            EmitLoadVariable(receiver, 0, statement.Location);
            GenerateExpression(statement.Value);
            EmitConversion(
                statement.Value.Type,
                field.Type,
                statement.Value.Location);
            _currentFunction!.Emit(
                OpCode.SetReferenceField,
                statement.Location,
                field.Index);
            return;
        }

        if (statement.Target.Target is IdentifierExpression identifier &&
            identifier.Field is null &&
            identifier.Symbol is VariableSymbol variable)
        {
            GenerateFieldVariableAssignment(
                variable,
                identifier.CaptureDepth,
                field,
                statement.Value,
                statement.Location);
            return;
        }

        throw new InvalidOperationException(
            "struct 字段赋值目标不受支持。");
    }

    private void GenerateFunctionLiteralExpression(
        FunctionLiteralExpression expression)
    {
        FunctionSymbol symbol = expression.Symbol ??
            throw new InvalidOperationException(
                "匿名函数缺少函数符号。");
        _currentFunction!.Emit(
            OpCode.MakeClosure,
            expression.Location,
            symbol.FunctionId);
    }

    private void EmitLoadVariable(
        VariableSymbol symbol,
        int captureDepth,
        SourceLocation location)
    {
        switch (symbol)
        {
            case GlobalVariableSymbol global:
                _currentFunction!.Emit(
                    OpCode.LoadGlobal,
                    location,
                    global.Slot);
                break;

            case LocalVariableSymbol local:
                if (captureDepth == 0)
                {
                    _currentFunction!.Emit(
                        OpCode.LoadLocal,
                        location,
                        local.Slot);
                }
                else
                {
                    _currentFunction!.Emit(
                        OpCode.LoadOuter,
                        location,
                        captureDepth,
                        local.Slot);
                }

                break;

            default:
                throw new InvalidOperationException(
                    "未知的变量符号类型。");
        }
    }

    private void EmitStoreVariable(
        VariableSymbol symbol,
        int captureDepth,
        SourceLocation location)
    {
        switch (symbol)
        {
            case GlobalVariableSymbol global:
                _currentFunction!.Emit(
                    OpCode.StoreGlobal,
                    location,
                    global.Slot);
                break;

            case LocalVariableSymbol local:
                if (captureDepth == 0)
                {
                    _currentFunction!.Emit(
                        OpCode.StoreLocal,
                        location,
                        local.Slot);
                }
                else
                {
                    _currentFunction!.Emit(
                        OpCode.StoreOuter,
                        location,
                        captureDepth,
                        local.Slot);
                }

                break;

            default:
                throw new InvalidOperationException(
                    "未知的变量符号类型。");
        }
    }

    private void EmitCreateReference(
        VariableSymbol symbol,
        int captureDepth,
        SourceLocation location)
    {
        switch (symbol)
        {
            case GlobalVariableSymbol global:
                _currentFunction!.Emit(
                    OpCode.ReferenceGlobal,
                    location,
                    global.Slot);
                break;

            case LocalVariableSymbol local:
                if (captureDepth == 0)
                {
                    _currentFunction!.Emit(
                        OpCode.ReferenceLocal,
                        location,
                        local.Slot);
                }
                else
                {
                    _currentFunction!.Emit(
                        OpCode.ReferenceOuter,
                        location,
                        captureDepth,
                        local.Slot);
                }

                break;

            default:
                throw new InvalidOperationException(
                    "无法为未知变量符号创建引用。");
        }
    }

    private void GenerateUnaryExpression(UnaryExpression expression)
    {
        GenerateExpression(expression.Operand);

        _currentFunction!.Emit(
            expression.Operator == UnaryOperator.Negate
                ? OpCode.Neg
                : OpCode.Not,
            expression.Location);
    }

    private void GenerateBinaryExpression(BinaryExpression expression)
    {
        if (expression.Operator == BinaryOperator.LogicalAnd)
        {
            GenerateLogicalAnd(expression);
            return;
        }

        if (expression.Operator == BinaryOperator.LogicalOr)
        {
            GenerateLogicalOr(expression);
            return;
        }

        TypeRef? conversionTarget = null;

        switch (expression.Operator)
        {
            case BinaryOperator.Add:
            case BinaryOperator.Subtract:
            case BinaryOperator.Multiply:
            case BinaryOperator.Divide:
                conversionTarget = expression.Type;
                break;

            case BinaryOperator.Equal:
            case BinaryOperator.NotEqual:
            case BinaryOperator.Less:
            case BinaryOperator.LessOrEqual:
            case BinaryOperator.Greater:
            case BinaryOperator.GreaterOrEqual:
                conversionTarget =
                    (expression.Left.Type == TypeRef.Int &&
                     expression.Right.Type == TypeRef.Real) ||
                    (expression.Left.Type == TypeRef.Real &&
                     expression.Right.Type == TypeRef.Int)
                        ? TypeRef.Real
                        : null;

                break;
        }

        GenerateExpression(expression.Left);

        if (conversionTarget == TypeRef.Real &&
            expression.Left.Type == TypeRef.Int)
        {
            _currentFunction!.Emit(
                OpCode.IntToReal,
                expression.Left.Location);
        }

        GenerateExpression(expression.Right);

        if (conversionTarget == TypeRef.Real &&
            expression.Right.Type == TypeRef.Int)
        {
            _currentFunction!.Emit(
                OpCode.IntToReal,
                expression.Right.Location);
        }

        _currentFunction!.Emit(
            GetBinaryOpCode(expression.Operator),
            expression.OperatorLocation);
    }

    private void GenerateLogicalAnd(BinaryExpression expression)
    {
        GenerateExpression(expression.Left);

        var falseLabel = new Label();
        var endLabel = new Label();

        _currentFunction!.EmitJumpIfFalse(
            falseLabel,
            expression.OperatorLocation);

        GenerateExpression(expression.Right);
        _currentFunction.EmitJump(
            OpCode.Jump,
            endLabel,
            expression.OperatorLocation);

        _currentFunction.Mark(falseLabel);
        EmitPushConstant(
            Value.FromBool(false),
            expression.OperatorLocation);
        _currentFunction.Mark(endLabel);
    }

    private void GenerateConversionExpression(
        ConversionExpression expression)
    {
        GenerateExpression(expression.Operand);

        if (expression.Operand.Type != expression.TargetType)
        {
            _currentFunction!.Emit(
                OpCode.Convert,
                expression.Location,
                TypeRefInfo.GetScalarCode(expression.TargetType));
        }
    }

    private void GenerateTypeOfExpression(TypeOfExpression expression)
    {
        EmitPushConstant(
            Value.FromType(expression.Operand.Type),
            expression.Location);
    }

    private void GenerateLogicalOr(BinaryExpression expression)
    {
        GenerateExpression(expression.Left);

        var rightLabel = new Label();
        var endLabel = new Label();

        _currentFunction!.EmitJumpIfFalse(
            rightLabel,
            expression.OperatorLocation);

        EmitPushConstant(
            Value.FromBool(true),
            expression.OperatorLocation);
        _currentFunction.EmitJump(
            OpCode.Jump,
            endLabel,
            expression.OperatorLocation);

        _currentFunction.Mark(rightLabel);
        GenerateExpression(expression.Right);
        _currentFunction.Mark(endLabel);
    }

    private void GenerateCallExpression(CallExpression expression)
    {
        if (expression.Method is FunctionSymbol method)
        {
            VariableSymbol receiver =
                expression.MethodReceiverVariable ??
                throw new InvalidOperationException(
                    "实例方法调用缺少接收者变量。");
            GenerateVariableMethodReceiver(
                method,
                receiver,
                expression.MethodReceiverCaptureDepth,
                expression.Location);
            GenerateMethodArguments(
                method,
                expression.Arguments,
                expression.Location);
            _currentFunction!.Emit(
                OpCode.Call,
                expression.Location,
                method.FunctionId,
                method.ParameterTypes.Count);
            return;
        }

        if (expression.Intrinsic is CompilerIntrinsic intrinsic)
        {
            switch (intrinsic)
            {
                case CompilerIntrinsic.Panic:
                    GenerateExpression(expression.Arguments[0]);
                    _currentFunction!.Emit(
                        OpCode.Panic,
                        expression.Location);
                    return;

                case CompilerIntrinsic.Recover:
                    _currentFunction!.Emit(
                        OpCode.Recover,
                        expression.Location);
                    return;

                case CompilerIntrinsic.ResultErr:
                    GenerateExpression(expression.Arguments[0]);
                    int resultTypeConstant =
                        _constants.Add(Value.FromType(expression.Type));
                    _currentFunction!.Emit(
                        OpCode.ResultErr,
                        expression.Location,
                        resultTypeConstant);
                    return;

                case CompilerIntrinsic.ResultOk:
                case CompilerIntrinsic.ResultIsOk:
                case CompilerIntrinsic.ResultIsErr:
                case CompilerIntrinsic.ResultUnwrap:
                case CompilerIntrinsic.ResultUnwrapError:
                case CompilerIntrinsic.ResultErrorMessage:
                    GenerateExpression(expression.Arguments[0]);
                    _currentFunction!.Emit(
                        GetResultIntrinsicOpCode(intrinsic),
                        expression.Location);
                    return;

                case CompilerIntrinsic.ArrayLen:
                case CompilerIntrinsic.ArrayPush:
                case CompilerIntrinsic.ArrayPop:
                case CompilerIntrinsic.ArrayInsert:
                case CompilerIntrinsic.ArrayRemove:
                case CompilerIntrinsic.ArrayClear:
                case CompilerIntrinsic.ArrayIsEmpty:
                case CompilerIntrinsic.ArrayContains:
                case CompilerIntrinsic.ArrayIndexOf:
                    foreach (Expression argument in expression.Arguments)
                    {
                        GenerateExpression(argument);
                    }

                    _currentFunction!.Emit(
                        GetArrayIntrinsicOpCode(intrinsic),
                        expression.Location);
                    return;

                default:
                    throw new InvalidOperationException(
                        "未知的编译器内建函数。");
            }
        }

        if (expression.IndirectVariable is VariableSymbol variable)
        {
            FunctionTypeInfo functionType =
                variable.Type.FunctionType ??
                throw new InvalidOperationException(
                    "间接调用目标不是函数类型。");

            EmitLoadVariable(
                variable,
                expression.IndirectCaptureDepth,
                expression.Location);

            for (int index = 0;
                 index < expression.Arguments.Count;
                 index++)
            {
                Expression argument = expression.Arguments[index];
                GenerateExpression(argument);
                EmitConversion(
                    argument.Type,
                    functionType.ParameterTypes[index],
                    argument.Location);
            }

            _currentFunction!.Emit(
                OpCode.CallIndirect,
                expression.Location,
                expression.Arguments.Count);
            return;
        }

        IReadOnlyList<TypeRef> parameterTypes;
        FunctionSymbol? userFunction = expression.UserFunction;
        BuiltinDescriptor? builtin = expression.Builtin;

        if (userFunction is not null)
        {
            parameterTypes = userFunction.ParameterTypes;
        }
        else if (builtin is not null)
        {
            parameterTypes = builtin.ParameterTypes;
        }
        else
        {
            throw new InvalidOperationException(
                "函数调用没有绑定目标。");
        }

        if (expression.Arguments.Count != parameterTypes.Count)
        {
            throw new InvalidOperationException(
                "函数调用实参数量与绑定后的形参数量不一致。");
        }

        for (int index = 0;
             index < expression.Arguments.Count;
             index++)
        {
            Expression argument = expression.Arguments[index];
            GenerateExpression(argument);
            EmitConversion(
                argument.Type,
                parameterTypes[index],
                argument.Location);
        }

        if (userFunction is not null)
        {
            _currentFunction!.Emit(
                OpCode.Call,
                expression.Location,
                userFunction.FunctionId,
                userFunction.ParameterTypes.Count);
        }
        else
        {
            _currentFunction!.Emit(
                OpCode.CallBuiltin,
                expression.Location,
                (int)builtin!.Id,
                builtin.Arity);
        }
    }

    private void GenerateIndexAssignmentStatement(
        IndexAssignmentStatement statement)
    {
        GenerateExpression(statement.Target.Array);
        GenerateExpression(statement.Target.Index);
        GenerateExpression(statement.Value);

        _currentFunction!.Emit(
            OpCode.ArraySet,
            statement.Location);
    }

    private void GenerateDeferStatement(DeferStatement statement)
    {
        CallExpression call = statement.Call;
        IReadOnlyList<TypeRef> parameterTypes;

        if (call.UserFunction is FunctionSymbol userFunction)
        {
            _currentFunction!.Emit(
                OpCode.FunctionRef,
                call.Location,
                userFunction.FunctionId);
            parameterTypes = userFunction.ParameterTypes;
        }
        else if (call.Builtin is BuiltinDescriptor builtin)
        {
            _currentFunction!.Emit(
                OpCode.BuiltinRef,
                call.Location,
                (int)builtin.Id);
            parameterTypes = builtin.ParameterTypes;
        }
        else if (call.IndirectVariable is VariableSymbol variable)
        {
            FunctionTypeInfo functionType =
                variable.Type.FunctionType ??
                throw new InvalidOperationException(
                    "defer 的间接调用目标不是函数类型。");
            EmitLoadVariable(
                variable,
                call.IndirectCaptureDepth,
                call.Location);
            parameterTypes = functionType.ParameterTypes;
        }
        else
        {
            throw new InvalidOperationException(
                "defer 调用没有可延迟的函数目标。");
        }

        if (call.Arguments.Count != parameterTypes.Count)
        {
            throw new InvalidOperationException(
                "defer 实参数量与绑定后的形参数量不一致。");
        }

        for (int index = 0; index < call.Arguments.Count; index++)
        {
            Expression argument = call.Arguments[index];
            GenerateExpression(argument);
            EmitConversion(
                argument.Type,
                parameterTypes[index],
                argument.Location);
        }

        _currentFunction!.Emit(
            OpCode.Defer,
            call.Location,
            call.Arguments.Count);
    }

    private void GenerateArrayLiteralExpression(
        ArrayLiteralExpression expression)
    {
        if (!expression.Type.IsArray)
        {
            throw new InvalidOperationException(
                "数组字面量必须是数组类型。");
        }

        TypeRef elementType =
            TypeRefInfo.GetArrayElementType(expression.Type);

        foreach (Expression element in expression.Elements)
        {
            GenerateExpression(element);
            EmitConversion(
                element.Type,
                elementType,
                element.Location);
        }

        if (RequiresTypedArrayElement(elementType))
        {
            int typeConstant =
                _constants.Add(Value.FromType(elementType));

            if (expression.Type.FixedLength is int fixedFunctionLength)
            {
                if (expression.Elements.Count != fixedFunctionLength)
                {
                    throw new InvalidOperationException(
                        "固定长度数组字面量长度与类型不一致。");
                }

                _currentFunction!.Emit(
                    OpCode.ArrayNewFixedTyped,
                    expression.Location,
                    typeConstant,
                    fixedFunctionLength);
                return;
            }

            _currentFunction!.Emit(
                OpCode.ArrayNewTyped,
                expression.Location,
                typeConstant,
                expression.Elements.Count);
            return;
        }

        if (expression.Type.FixedLength is int fixedLength)
        {
            if (expression.Elements.Count != fixedLength)
            {
                throw new InvalidOperationException(
                    "固定长度数组字面量长度与类型不一致。");
            }

            _currentFunction!.Emit(
                OpCode.ArrayNewFixed,
                expression.Location,
                TypeRefInfo.GetScalarCode(elementType),
                fixedLength);
            return;
        }

        _currentFunction!.Emit(
            OpCode.ArrayNew,
            expression.Location,
            TypeRefInfo.GetScalarCode(elementType),
            expression.Elements.Count);
    }

    private void GenerateArrayRepeatExpression(
        ArrayRepeatExpression expression)
    {
        if (!expression.Type.IsArray)
        {
            throw new InvalidOperationException(
                "重复数组字面量必须是数组类型。");
        }

        TypeRef elementType =
            TypeRefInfo.GetArrayElementType(expression.Type);

        GenerateExpression(expression.Value);

        if (RequiresTypedArrayElement(elementType))
        {
            int typeConstant =
                _constants.Add(Value.FromType(elementType));

            if (expression.Type.FixedLength is int fixedFunctionLength)
            {
                _currentFunction!.Emit(
                    OpCode.ArrayRepeatFixedTyped,
                    expression.Location,
                    typeConstant,
                    fixedFunctionLength);
                return;
            }

            GenerateExpression(expression.Count);
            _currentFunction!.Emit(
                OpCode.ArrayRepeatTyped,
                expression.Location,
                typeConstant);
            return;
        }

        if (expression.Type.FixedLength is int fixedLength)
        {
            _currentFunction!.Emit(
                OpCode.ArrayRepeatFixed,
                expression.Location,
                TypeRefInfo.GetScalarCode(elementType),
                fixedLength);
            return;
        }

        GenerateExpression(expression.Count);

        _currentFunction!.Emit(
            OpCode.ArrayRepeat,
            expression.Location,
            TypeRefInfo.GetScalarCode(elementType));
    }

    private void GenerateIndexExpression(IndexExpression expression)
    {
        GenerateExpression(expression.Array);
        GenerateExpression(expression.Index);

        _currentFunction!.Emit(
            OpCode.ArrayGet,
            expression.Location);
    }

    private static OpCode GetArrayIntrinsicOpCode(
        CompilerIntrinsic intrinsic)
    {
        return intrinsic switch
        {
            CompilerIntrinsic.ArrayLen => OpCode.ArrayLen,
            CompilerIntrinsic.ArrayPush => OpCode.ArrayPush,
            CompilerIntrinsic.ArrayPop => OpCode.ArrayPop,
            CompilerIntrinsic.ArrayInsert => OpCode.ArrayInsert,
            CompilerIntrinsic.ArrayRemove => OpCode.ArrayRemove,
            CompilerIntrinsic.ArrayClear => OpCode.ArrayClear,
            CompilerIntrinsic.ArrayIsEmpty => OpCode.ArrayIsEmpty,
            CompilerIntrinsic.ArrayContains => OpCode.ArrayContains,
            CompilerIntrinsic.ArrayIndexOf => OpCode.ArrayIndexOf,
            _ => throw new InvalidOperationException(
                "未知的数组内建函数。")
        };
    }

    private static OpCode GetResultIntrinsicOpCode(
        CompilerIntrinsic intrinsic)
    {
        return intrinsic switch
        {
            CompilerIntrinsic.ResultOk => OpCode.ResultOk,
            CompilerIntrinsic.ResultIsOk => OpCode.ResultIsOk,
            CompilerIntrinsic.ResultIsErr => OpCode.ResultIsErr,
            CompilerIntrinsic.ResultUnwrap => OpCode.ResultUnwrap,
            CompilerIntrinsic.ResultUnwrapError => OpCode.ResultUnwrapError,
            CompilerIntrinsic.ResultErrorMessage => OpCode.ErrorMessage,
            _ => throw new InvalidOperationException(
                "未知的 Result 内建函数。")
        };
    }

    private static bool RequiresTypedArrayElement(TypeRef elementType)
    {
        return elementType.IsFunction ||
               elementType.IsResult ||
               elementType.IsUserType;
    }

    private void EmitPushConstant(
        Value value,
        SourceLocation location)
    {
        int constantIndex = _constants.Add(value);
        _currentFunction!.Emit(
            OpCode.Push,
            location,
            constantIndex);
    }

    private void EmitConversion(
        TypeRef from,
        TypeRef to,
        SourceLocation location)
    {
        if (from == to)
        {
            return;
        }

        if (from == TypeRef.Int && to == TypeRef.Real)
        {
            _currentFunction!.Emit(OpCode.IntToReal, location);
            return;
        }

        throw new InvalidOperationException(
            "无法生成不允许的隐式转换：" + from + " -> " + to + "。");
    }

    private static OpCode GetBinaryOpCode(BinaryOperator @operator)
    {
        return @operator switch
        {
            BinaryOperator.Add => OpCode.Add,
            BinaryOperator.Subtract => OpCode.Sub,
            BinaryOperator.Multiply => OpCode.Mul,
            BinaryOperator.Divide => OpCode.Div,
            BinaryOperator.Modulo => OpCode.Mod,
            BinaryOperator.Power => OpCode.Pow,
            BinaryOperator.Equal => OpCode.Eq,
            BinaryOperator.NotEqual => OpCode.Ne,
            BinaryOperator.Less => OpCode.Lt,
            BinaryOperator.LessOrEqual => OpCode.Le,
            BinaryOperator.Greater => OpCode.Gt,
            BinaryOperator.GreaterOrEqual => OpCode.Ge,
            _ => throw new InvalidOperationException(
                "逻辑运算符不应作为普通二元运算生成。")
        };
    }

    private sealed record FunctionCodeResult(
        FunctionInfo Function,
        IReadOnlyList<DebugSpan> Spans);

    private sealed class LoopContext
    {
        public LoopContext(Label breakLabel, Label continueLabel)
        {
            BreakLabel = breakLabel;
            ContinueLabel = continueLabel;
        }

        public Label BreakLabel { get; }

        public Label ContinueLabel { get; }
    }

    private sealed class Label
    {
        public int? Index { get; set; }
    }

    private sealed class ConstantPool
    {
        private readonly List<Value> _values = new();
        private readonly Dictionary<Value, int> _indices = new();

        public IReadOnlyList<Value> Values => _values;

        public int Add(Value value)
        {
            if (_indices.TryGetValue(value, out int existingIndex))
            {
                return existingIndex;
            }

            int index = _values.Count;
            _values.Add(value);
            _indices.Add(value, index);
            return index;
        }
    }

    private sealed class FunctionCodeBuilder
    {
        private readonly bool _includeDebugInfo;
        private readonly IReadOnlyDictionary<string, int>? _fileIds;
        private readonly List<(int InstructionIndex, Label Label)> _jumpFixups =
            new();

        public FunctionCodeBuilder(
            FunctionSymbol symbol,
            bool includeDebugInfo,
            IReadOnlyDictionary<string, int>? fileIds)
        {
            Symbol = symbol;
            _includeDebugInfo = includeDebugInfo;
            _fileIds = fileIds;
        }

        public FunctionSymbol Symbol { get; }

        public List<Instruction> Instructions { get; } = new();

        public List<DebugSpan> Spans { get; } = new();

        public int Emit(
            OpCode code,
            SourceLocation location,
            int operand1 = 0,
            int operand2 = 0)
        {
            int index = Instructions.Count;
            Instructions.Add(new Instruction(code, operand1, operand2));

            if (_includeDebugInfo)
            {
                int fileId = 0;

                if (_fileIds is not null &&
                    _fileIds.TryGetValue(
                        location.FilePath,
                        out int mappedFileId))
                {
                    fileId = mappedFileId;
                }

                Spans.Add(new DebugSpan(
                    index,
                    fileId,
                    location.Line,
                    location.Column,
                    location.Offset));
            }

            return index;
        }

        public void EmitJump(
            OpCode code,
            Label target,
            SourceLocation location)
        {
            if (code != OpCode.Jump &&
                code != OpCode.JumpIfFalse)
            {
                throw new ArgumentException(
                    "跳转辅助方法只接受 jump 或 jump_if_false。",
                    nameof(code));
            }

            ArgumentNullException.ThrowIfNull(target);
            int instructionIndex = Emit(code, location);
            _jumpFixups.Add((instructionIndex, target));
        }

        public void EmitJumpIfFalse(
            Label target,
            SourceLocation location)
        {
            EmitJump(OpCode.JumpIfFalse, target, location);
        }

        public void Mark(Label label)
        {
            ArgumentNullException.ThrowIfNull(label);

            if (label.Index is not null)
            {
                throw new InvalidOperationException(
                    "同一个跳转标签被标记了两次。");
            }

            label.Index = Instructions.Count;
        }

        public void ResolveJumps()
        {
            foreach ((int instructionIndex, Label label) in _jumpFixups)
            {
                if (label.Index is null ||
                    label.Index < 0 ||
                    label.Index >= Instructions.Count)
                {
                    throw new InvalidOperationException(
                        "存在未解析或越界的跳转标签。");
                }

                Instruction instruction = Instructions[instructionIndex];
                Instructions[instructionIndex] = instruction with
                {
                    Operand1 = label.Index.Value
                };
            }
        }
    }
}
