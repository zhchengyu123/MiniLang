using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Vm;

public sealed partial class VirtualMachine
{
    private void ExecuteCall(
        CallFrame frame,
        Instruction instruction)
    {
        int functionId = instruction.Operand1;
        int argumentCount = instruction.Operand2;

        if (functionId < 0 ||
            functionId >= _module.Functions.Count)
        {
            throw RuntimeError("函数索引超出范围。");
        }

        FunctionInfo callee = _module.Functions[functionId];

        if (argumentCount != callee.ParameterCount)
        {
            throw RuntimeError(
                "调用函数 '" + callee.Name +
                "' 的实参数量不匹配。");
        }

        if (_options.MaxCallDepth is int maxCallDepth &&
            _frames.Count >= maxCallDepth)
        {
            throw RuntimeError(
                "调用函数 '" + callee.Name +
                "' 时超过最大调用深度 " + maxCallDepth + "。");
        }

        Value[] arguments = PopArguments(frame, argumentCount);
        int stackBase = _stack.Count;
        CallFrame calleeFrame = CreateFrame(
            functionId,
            arguments,
            stackBase,
            parentEnvironment: null);

        _frames.Add(calleeFrame);
    }

    private void ExecuteBuiltinCall(
        CallFrame frame,
        Instruction instruction)
    {
        int builtinId = instruction.Operand1;
        int argumentCount = instruction.Operand2;

        if (!BuiltinCatalog.TryGetById(
                (BuiltinId)builtinId,
                out BuiltinDescriptor builtin))
        {
            throw RuntimeError(
                "未知的内置函数 ID " + builtinId + "。");
        }

        if (argumentCount != builtin.Arity)
        {
            throw RuntimeError(
                "调用内置函数 '" + builtin.Symbol +
                "' 的实参数量不匹配。");
        }

        Value[] arguments = PopArguments(frame, argumentCount);
        InvokeBuiltin(builtin, arguments);
    }

    private void InvokeBuiltin(
        BuiltinDescriptor builtin,
        Value[] arguments)
    {
        for (int index = 0; index < arguments.Length; index++)
        {
            TypeRef expectedType = builtin.ParameterTypes[index];

            if (arguments[index].Type != expectedType)
            {
                throw RuntimeError(
                    "调用内置函数 '" + builtin.Symbol + "' 时第 " +
                    (index + 1) + " 个实参类型为 " +
                    TypeName(arguments[index].Type) + "，但形参类型是 " +
                    TypeName(expectedType) + "。");
            }
        }

        Value? result = ExecuteBuiltin(builtin, arguments);

        if (result.HasValue)
        {
            if (result.Value.Type != builtin.ReturnType)
            {
                throw new InvalidOperationException(
                    "内置函数返回值类型与描述不一致。");
            }

            Push(result.Value);
        }
        else if (builtin.ReturnType != TypeRef.Void)
        {
            throw new InvalidOperationException(
                "内置函数缺少返回值。");
        }
    }

    private void ExecuteFunctionRef(Instruction instruction)
    {
        int functionId = instruction.Operand1;

        if (functionId < 0 ||
            functionId >= _module.Functions.Count)
        {
            throw RuntimeError("function_ref 的函数索引超出范围。");
        }

        FunctionInfo function = _module.Functions[functionId];
        TypeRef functionType = TypeRef.FunctionTypeOf(
            function.ParameterTypes,
            function.ReturnType);
        Push(Value.FromFunction(FunctionValue.UserFunction(
            functionId,
            functionType)));
    }

    private void ExecuteMakeClosure(
        CallFrame frame,
        Instruction instruction)
    {
        int functionId = instruction.Operand1;

        if (functionId < 0 ||
            functionId >= _module.Functions.Count)
        {
            throw RuntimeError("make_closure 的函数索引超出范围。");
        }

        FunctionInfo function = _module.Functions[functionId];
        TypeRef functionType = TypeRef.FunctionTypeOf(
            function.ParameterTypes,
            function.ReturnType);
        Push(Value.FromFunction(FunctionValue.UserFunction(
            functionId,
            functionType,
            frame.Environment)));
    }

    private void ExecuteBuiltinRef(Instruction instruction)
    {
        int builtinId = instruction.Operand1;

        if (!BuiltinCatalog.TryGetById(
                (BuiltinId)builtinId,
                out BuiltinDescriptor builtin))
        {
            throw RuntimeError(
                "builtin_ref 使用了未知的内置函数 ID " +
                builtinId + "。");
        }

        TypeRef functionType = TypeRef.FunctionTypeOf(
            builtin.ParameterTypes,
            builtin.ReturnType);
        Push(Value.FromFunction(FunctionValue.Builtin(
            builtinId,
            functionType)));
    }

    private void ExecuteCallIndirect(
        CallFrame frame,
        Instruction instruction)
    {
        int argumentCount = instruction.Operand1;
        EnsureStack(frame, argumentCount + 1);
        Value[] arguments = PopArguments(frame, argumentCount);
        Value functionValue = Pop(frame);

        if (!functionValue.IsFunction)
        {
            throw RuntimeError(
                "call_indirect 需要一个函数值，实际为 " +
                TypeName(functionValue.Type) + "。");
        }

        FunctionValue functionReference =
            functionValue.AsFunction();

        if (functionReference.IsNull)
        {
            throw RuntimeError("不能调用空的函数值。");
        }

        FunctionTypeInfo functionType =
            functionValue.Type.FunctionType ??
            throw RuntimeError("函数值缺少函数类型信息。");

        if (functionType.ParameterTypes.Count != argumentCount)
        {
            throw RuntimeError(
                "间接调用需要 " +
                functionType.ParameterTypes.Count +
                " 个参数，但提供了 " + argumentCount + " 个。");
        }

        switch (functionReference.Kind)
        {
            case FunctionValueKind.UserFunction:
            {
                int functionId = functionReference.Id;

                if (functionId < 0 ||
                    functionId >= _module.Functions.Count)
                {
                    throw RuntimeError(
                        "函数值的用户函数索引超出范围。");
                }

                FunctionInfo callee =
                    _module.Functions[functionId];
                TypeRef expectedType = TypeRef.FunctionTypeOf(
                    callee.ParameterTypes,
                    callee.ReturnType);

                if (functionValue.Type != expectedType)
                {
                    throw RuntimeError(
                        "函数值的类型与目标函数 '" +
                        callee.Name + "' 不一致。");
                }

                if (_options.MaxCallDepth is int maxCallDepth &&
                    _frames.Count >= maxCallDepth)
                {
                    throw RuntimeError(
                        "调用函数 '" + callee.Name +
                        "' 时超过最大调用深度 " +
                        maxCallDepth + "。");
                }

                int stackBase = _stack.Count;
                CallFrame calleeFrame = CreateFrame(
                    functionId,
                    arguments,
                    stackBase,
                    functionReference.Environment);
                _frames.Add(calleeFrame);
                break;
            }

            case FunctionValueKind.Builtin:
            {
                if (!BuiltinCatalog.TryGetById(
                        (BuiltinId)functionReference.Id,
                        out BuiltinDescriptor builtin))
                {
                    throw RuntimeError(
                        "函数值引用了未知的内置函数 ID " +
                        functionReference.Id + "。");
                }

                TypeRef expectedType = TypeRef.FunctionTypeOf(
                    builtin.ParameterTypes,
                    builtin.ReturnType);

                if (functionValue.Type != expectedType)
                {
                    throw RuntimeError(
                        "函数值的类型与内置函数 '" +
                        builtin.Symbol + "' 不一致。");
                }

                InvokeBuiltin(builtin, arguments);
                break;
            }

            default:
                throw RuntimeError("函数值种类无效。");
        }
    }

    private Value? ExecuteBuiltin(
        BuiltinDescriptor builtin,
        Value[] arguments)
    {
        if (arguments.Length != 1)
        {
            throw new InvalidOperationException(
                "当前内置函数实现只支持一个参数。");
        }

        Value argument = arguments[0];

        if (builtin.SourceName == "print")
        {
            _output.WriteLine(FormatValue(argument));
            return null;
        }

        if (builtin.SourceName == "toString")
        {
            return Value.FromString(FormatValue(argument));
        }

        try
        {
            switch (builtin.Id)
            {
                case BuiltinId.AbsInt:
                    return Value.FromInt(
                        BigInteger.Abs(argument.AsInt()));

                case BuiltinId.AbsReal:
                    return Value.FromReal(argument.AsReal().Abs());

                case BuiltinId.SqrtReal:
                    return Value.FromReal(BigReal.Sqrt(
                        argument.AsReal(),
                        _context));

                case BuiltinId.FloorReal:
                    return Value.FromReal(argument.AsReal().Floor());

                case BuiltinId.CeilReal:
                    return Value.FromReal(argument.AsReal().Ceil());

                case BuiltinId.ToIntReal:
                    return Value.FromInt(
                        argument.AsReal().ToBigInteger());

                case BuiltinId.ToRealInt:
                    return Value.FromReal(BigReal.FromInteger(
                        argument.AsInt(),
                        _context));

                default:
                    throw new InvalidOperationException(
                        "未知的内置函数 ID。");
            }
        }
        catch (BigRealException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private void ExecuteReturn(
        CallFrame frame,
        bool returnVoid)
    {
        FunctionInfo function = frame.Function;

        if (returnVoid)
        {
            if (function.ReturnType != TypeRef.Void)
            {
                throw RuntimeError(
                    "非 void 函数 '" + function.Name +
                    "' 不能使用 return_void。");
            }

            if (_stack.Count != frame.StackBase)
            {
                throw RuntimeError(
                    "函数 '" + function.Name +
                    "' 返回时操作数栈不平衡。");
            }

            frame.PendingReturn = true;
            frame.PendingReturnVoid = true;
            frame.PendingReturnValue = default;
            frame.DeferPhaseStarted = true;
            frame.NextDeferredIndex =
                frame.DeferredCalls.Count - 1;
            return;
        }

        if (function.ReturnType == TypeRef.Void)
        {
            throw RuntimeError(
                "void 函数 '" + function.Name +
                "' 不能使用 return 返回值。");
        }

        if (_stack.Count != frame.StackBase + 1)
        {
            throw RuntimeError(
                "函数 '" + function.Name +
                "' 返回时操作数栈不平衡。");
        }

        Value result = Pop(frame);

        if (result.Type != function.ReturnType)
        {
            throw RuntimeError(
                "函数 '" + function.Name + "' 的返回值类型是 " +
                TypeName(result.Type) + "，但声明的返回类型是 " +
                TypeName(function.ReturnType) + "。");
        }

        if (_frames.Count == 1)
        {
            throw RuntimeError("入口函数必须返回 void。");
        }

        frame.PendingReturn = true;
        frame.PendingReturnVoid = false;
        frame.PendingReturnValue = result;
        frame.DeferPhaseStarted = true;
        frame.NextDeferredIndex =
            frame.DeferredCalls.Count - 1;
    }
}
