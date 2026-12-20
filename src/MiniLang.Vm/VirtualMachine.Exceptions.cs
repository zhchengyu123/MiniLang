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
    private void HandleLanguagePanic(PanicState state)
    {
        _panicState = state;

        if (_frames.Count > 0)
        {
            MarkFrameUnwinding(_frames[^1]);
        }
    }

    private void MarkFrameUnwinding(CallFrame frame)
    {
        frame.PendingReturn = false;
        frame.IsUnwinding = true;
        TruncateStack(frame.StackBase);

        if (!frame.DeferPhaseStarted)
        {
            frame.DeferPhaseStarted = true;
            frame.NextDeferredIndex = frame.DeferredCalls.Count - 1;
        }
    }

    private void ProcessReturningFrame(CallFrame frame)
    {
        if (!frame.DeferPhaseStarted)
        {
            frame.DeferPhaseStarted = true;
            frame.NextDeferredIndex = frame.DeferredCalls.Count - 1;
        }

        if (frame.NextDeferredIndex >= 0)
        {
            DeferredCall deferred =
                frame.DeferredCalls[frame.NextDeferredIndex--];
            StartDeferredCall(frame, deferred);
            return;
        }

        bool pushResult =
            !frame.IsDeferredInvocation &&
            !frame.PendingReturnVoid;
        Value result = frame.PendingReturnValue;
        _frames.RemoveAt(_frames.Count - 1);

        if (pushResult)
        {
            Push(result);
        }
    }

    private void ProcessUnwindingFrame(CallFrame frame)
    {
        if (!frame.DeferPhaseStarted)
        {
            frame.DeferPhaseStarted = true;
            frame.NextDeferredIndex = frame.DeferredCalls.Count - 1;
        }

        if (frame.NextDeferredIndex >= 0)
        {
            DeferredCall deferred =
                frame.DeferredCalls[frame.NextDeferredIndex--];
            StartDeferredCall(frame, deferred);
            return;
        }

        TruncateStack(frame.StackBase);
        bool recovered = _panicState is null;
        Value result = recovered &&
                       frame.Function.ReturnType != TypeRef.Void
            ? CreateDefaultValue(frame.Function.ReturnType)
            : default;
        bool pushResult =
            recovered &&
            !frame.IsDeferredInvocation &&
            frame.Function.ReturnType != TypeRef.Void;

        _frames.RemoveAt(_frames.Count - 1);

        if (pushResult)
        {
            Push(result);
        }

        if (!recovered && _frames.Count > 0)
        {
            MarkFrameUnwinding(_frames[^1]);
        }
    }

    private void StartDeferredCall(
        CallFrame owner,
        DeferredCall deferred)
    {
        FunctionValue target = deferred.Target;

        if (target.IsNull)
        {
            RaisePanic("不能调用空的函数值。");
            return;
        }

        if (!target.Type.IsFunction ||
            target.Type.FunctionType is null)
        {
            throw RuntimeError(
                "延迟调用的目标不是有效函数类型。");
        }

        if (target.Kind == FunctionValueKind.Builtin)
        {
            if (!BuiltinCatalog.TryGetById(
                    (BuiltinId)target.Id,
                    out BuiltinDescriptor builtin))
            {
                throw RuntimeError(
                    "延迟调用的内置函数 ID 无效：" +
                    target.Id + "。");
            }

            TypeRef builtinType = TypeRef.FunctionTypeOf(
                builtin.ParameterTypes,
                builtin.ReturnType);

            if (target.Type != builtinType)
            {
                throw RuntimeError(
                    "延迟调用函数值的类型与内置函数 '" +
                    builtin.Symbol + "' 不一致。");
            }

            int stackCount = _stack.Count;
            InvokeBuiltin(builtin, deferred.Arguments);
            TruncateStack(stackCount);
            return;
        }

        if (target.Kind != FunctionValueKind.UserFunction)
        {
            throw RuntimeError("延迟调用的函数值种类无效。");
        }

        if (target.Id < 0 ||
            target.Id >= _module.Functions.Count)
        {
            throw RuntimeError(
                "延迟调用的用户函数索引超出范围。");
        }

        FunctionInfo callee = _module.Functions[target.Id];
        TypeRef expectedType = TypeRef.FunctionTypeOf(
            callee.ParameterTypes,
            callee.ReturnType);

        if (target.Type != expectedType)
        {
            throw RuntimeError(
                "延迟调用函数值的类型与目标函数 '" +
                callee.Name + "' 不一致。");
        }

        if (_options.MaxCallDepth is int maxCallDepth &&
            _frames.Count >= maxCallDepth)
        {
            throw RuntimeError(
                "调用函数 '" + callee.Name +
                "' 时超过最大调用深度 " + maxCallDepth + "。");
        }

        CallFrame calleeFrame = CreateFrame(
            target.Id,
            deferred.Arguments,
            _stack.Count,
            target.Environment);
        calleeFrame.IsDeferredInvocation = true;
        _frames.Add(calleeFrame);
    }

    private void TruncateStack(int count)
    {
        if (_stack.Count > count)
        {
            _stack.RemoveRange(count, _stack.Count - count);
        }
    }

    private void RaisePanic(string message)
    {
        throw new LanguagePanicException(CreatePanicState(message));
    }

    private PanicState CreatePanicState(string message)
    {
        int? instructionIndex = _currentInstructionIndex >= 0
            ? _currentInstructionIndex
            : null;

        string? functionName = null;
        if (_currentFunctionId >= 0 &&
            _currentFunctionId < _module.Functions.Count)
        {
            functionName =
                _module.Functions[_currentFunctionId].Name;
        }

        SourceLocation? location = TryGetSourceLocation(
            _currentFunctionId,
            _currentInstructionIndex);
        IReadOnlyList<VmStackFrame> callStack = CaptureCallStack();

        return new PanicState(
            PanicValue.FromMessage(message),
            location,
            functionName,
            instructionIndex,
            callStack);
    }

    private VmRuntimeException CreatePanicRuntimeException(
        PanicState state)
    {
        return new VmRuntimeException(
            state.Value.Message,
            state.Location,
            state.FunctionName,
            state.InstructionIndex,
            state.CallStack,
            errorLabel: "panic");
    }

    private Value CreateDefaultValue(TypeRef type)
    {
        if (type.IsArray)
        {
            return Value.FromArray(new ArrayValue(type));
        }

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
            TypeKind.Error => Value.FromError(string.Empty),
            TypeKind.Result => Value.FromResult(
                ResultValue.ErrorOf(
                    type,
                    Value.FromError(string.Empty))),
            TypeKind.PanicValue => Value.FromNoPanic(),
            _ => throw new InvalidOperationException(
                "无法为类型创建默认值：" +
                TypeRefInfo.ToKeyword(type) + "。")
        };
    }

    private void ExecuteDefer(
        CallFrame frame,
        Instruction instruction)
    {
        int argumentCount = instruction.Operand1;
        EnsureStack(frame, argumentCount + 1);
        Value[] arguments = PopArguments(frame, argumentCount);
        Value targetValue = Pop(frame);

        if (!targetValue.IsFunction)
        {
            throw RuntimeError(
                "defer 需要一个函数值，实际为 " +
                TypeName(targetValue.Type) + "。");
        }

        frame.DeferredCalls.Add(new DeferredCall(
            targetValue.AsFunction(),
            arguments));
    }

    private void ExecutePanic(CallFrame frame)
    {
        Value value = Pop(frame);

        if (!value.IsString)
        {
            throw RuntimeError(
                "panic 需要 string 消息，实际为 " +
                TypeName(value.Type) + "。");
        }

        RaisePanic(value.AsString());
    }

    private void ExecuteRecover(CallFrame frame)
    {
        PanicValue value = PanicValue.NoPanic;

        if (frame.IsDeferredInvocation &&
            _panicState is not null)
        {
            value = _panicState.Value;
            _panicState = null;
        }

        Push(Value.FromPanic(value));
    }
}
