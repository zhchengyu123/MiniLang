using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Vm;

/// <summary>
/// MiniLang 栈式虚拟机。
///
/// 虚拟机执行已经通过 ModuleValidator 校验的 BytecodeModule：
/// - 使用共享操作数栈和显式调用帧；
/// - 全局变量和局部变量都有运行时初始化标记；
/// - 每次运算、调用和返回都做运行时类型/栈检查；
/// - 整数使用 BigInteger，real 使用 MiniLang.Numerics 任意精度类型，
///   f32/f64 使用 IEEE 754 单精度/双精度；
/// - 支持显式类型转换和固定宽度范围检查；
/// - 可选输出逐指令执行跟踪和最大执行步数限制；
/// - 运行时错误附带活动调用栈。
/// </summary>
public sealed class VirtualMachine
{
    private static readonly BigInteger MaxIntegerPowerExponent =
        new(1_000_000);

    private static readonly BigInteger MaxFloatPowerExponent =
        new(1_000_000);

    private readonly BytecodeModule _module;
    private readonly VmOptions _options;
    private readonly RealContext _context;
    private readonly TextWriter _output;
    private readonly TextWriter? _traceWriter;
    private readonly List<Value> _stack = new();
    private readonly List<CallFrame> _frames = new();

    private Value[] _globalValues = Array.Empty<Value>();
    private bool[] _globalInitialized = Array.Empty<bool>();
    private long _stepCount;
    private int _currentFunctionId = -1;
    private int _currentInstructionIndex = -1;
    private PanicState? _panicState;

    public VirtualMachine(
        BytecodeModule module,
        VmOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(module);

        options ??= new VmOptions();

        if (options.Output is null)
        {
            throw new ArgumentException(
                "VmOptions.Output 不能为 null。",
                nameof(options));
        }

        if (options.MaxSteps is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaxSteps 不能为负数。");
        }

        if (options.MaxCallDepth is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaxCallDepth 必须是正整数或 null。");
        }

        if (options.MaxOperandStack is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaxOperandStack 必须是正整数或 null。");
        }

        if (options.MaxArrayLength is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaxArrayLength 必须是正整数或 null。");
        }

        ModuleValidator.Validate(module);

        _module = module;
        _options = options;
        _context = new RealContext(module.Precision);
        _output = options.Output;
        _traceWriter = options.Trace
            ? options.TraceWriter ?? Console.Error
            : null;
    }

    /// <summary>执行入口函数 $script。</summary>
    public VmExecutionResult Execute()
    {
        ResetState();
        _frames.Add(CreateFrame(
            _module.EntryFunctionId,
            Array.Empty<Value>(),
            stackBase: 0,
            parentEnvironment: null));

        while (_frames.Count > 0)
        {
            try
            {
                CallFrame frame = _frames[^1];
                _currentFunctionId = frame.FunctionId;
                _currentInstructionIndex = frame.InstructionIndex > 0
                    ? frame.InstructionIndex - 1
                    : 0;

                if (frame.IsUnwinding)
                {
                    ProcessUnwindingFrame(frame);
                    continue;
                }

                if (frame.PendingReturn)
                {
                    ProcessReturningFrame(frame);
                    continue;
                }

                int instructionIndex = frame.InstructionIndex;
                _currentInstructionIndex = instructionIndex;

                if (instructionIndex < 0 ||
                    instructionIndex >= frame.Function.Instructions.Count)
                {
                    throw RuntimeError(
                        "函数 '" + frame.Function.Name +
                        "' 执行到末尾但没有返回。");
                }

                if (_options.MaxSteps is long maxSteps &&
                    _stepCount >= maxSteps)
                {
                    throw RuntimeError(
                        "超过最大执行步数 " + maxSteps + "。");
                }

                Instruction instruction =
                    frame.Function.Instructions[instructionIndex];

                frame.InstructionIndex = instructionIndex + 1;
                _stepCount++;

                if (_traceWriter is not null)
                {
                    WriteTrace(frame, instructionIndex, instruction);
                }

                ExecuteInstruction(frame, instruction);
            }
            catch (LanguagePanicException exception)
            {
                HandleLanguagePanic(exception.State);
            }
        }

        if (_panicState is not null)
        {
            throw CreatePanicRuntimeException(_panicState);
        }

        return new VmExecutionResult(_stepCount);
    }

    private void ResetState()
    {
        _stack.Clear();
        _frames.Clear();
        _stepCount = 0;
        _currentFunctionId = -1;
        _currentInstructionIndex = -1;
        _panicState = null;
        _globalValues = new Value[_module.Globals.Count];
        _globalInitialized = new bool[_module.Globals.Count];
    }

    private CallFrame CreateFrame(
        int functionId,
        Value[] arguments,
        int stackBase,
        FunctionEnvironment? parentEnvironment)
    {
        FunctionInfo function = _module.Functions[functionId];
        int parameterCount = function.ParameterTypes.Count;

        if (arguments.Length != parameterCount)
        {
            throw RuntimeError(
                "调用函数 '" + function.Name + "' 时实参数量不匹配。");
        }

        int slotCount =
            parameterCount + function.LocalTypes.Count;

        var slotTypes = new TypeRef[slotCount];
        var slotNames = new string[slotCount];

        for (int index = 0; index < parameterCount; index++)
        {
            slotTypes[index] = function.ParameterTypes[index];
            slotNames[index] = function.ParameterNames[index];
        }

        for (int index = 0;
             index < function.LocalTypes.Count;
             index++)
        {
            slotTypes[parameterCount + index] =
                function.LocalTypes[index];
            slotNames[parameterCount + index] =
                function.LocalNames[index];
        }

        var environment = new FunctionEnvironment(
            parentEnvironment,
            slotTypes,
            slotNames);

        for (int index = 0; index < arguments.Length; index++)
        {
            Value argument = arguments[index];
            TypeRef expectedType = slotTypes[index];

            if (argument.Type != expectedType)
            {
                throw RuntimeError(
                    "调用函数 '" + function.Name + "' 时第 " +
                    (index + 1) + " 个实参类型为 " +
                    TypeName(argument.Type) + "，但形参类型是 " +
                    TypeName(expectedType) + "。");
            }

            environment.SetValue(index, argument);
        }

        return new CallFrame(
            functionId,
            function,
            environment,
            stackBase);
    }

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

    private void ExecuteInstruction(
        CallFrame frame,
        Instruction instruction)
    {
        switch (instruction.Code)
        {
            case OpCode.Push:
                Push(_module.Constants[instruction.Operand1]);
                break;

            case OpCode.Pop:
                Pop(frame);
                break;

            case OpCode.Dup:
                EnsureStack(frame, 1);
                Push(_stack[^1]);
                break;

            case OpCode.LoadLocal:
                LoadLocal(frame, instruction.Operand1);
                break;

            case OpCode.StoreLocal:
                StoreLocal(frame, instruction.Operand1);
                break;

            case OpCode.LoadGlobal:
                LoadGlobal(instruction.Operand1);
                break;

            case OpCode.StoreGlobal:
                StoreGlobal(frame, instruction.Operand1);
                break;

            case OpCode.InitGlobal:
                InitGlobal(frame, instruction.Operand1);
                break;

            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
                ExecuteNumericBinary(frame, instruction.Code);
                break;

            case OpCode.Mod:
                ExecuteModulo(frame);
                break;

            case OpCode.Neg:
                ExecuteNegate(frame);
                break;

            case OpCode.Pow:
                ExecutePower(frame);
                break;

            case OpCode.Eq:
                ExecuteEquality(frame, negate: false);
                break;

            case OpCode.Ne:
                ExecuteEquality(frame, negate: true);
                break;

            case OpCode.Lt:
            case OpCode.Le:
            case OpCode.Gt:
            case OpCode.Ge:
                ExecuteRelational(frame, instruction.Code);
                break;

            case OpCode.Not:
                ExecuteNot(frame);
                break;

            case OpCode.IntToReal:
                ExecuteIntToReal(frame);
                break;

            case OpCode.Convert:
                ExecuteConvert(frame, instruction.Operand1);
                break;

            case OpCode.ArrayNew:
                ExecuteArrayNew(frame, instruction);
                break;

            case OpCode.ArrayNewFixed:
                ExecuteArrayNewFixed(frame, instruction);
                break;

            case OpCode.ArrayNewTyped:
                ExecuteArrayNewTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeat:
                ExecuteArrayRepeat(frame, instruction);
                break;

            case OpCode.ArrayRepeatTyped:
                ExecuteArrayRepeatTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeatFixed:
                ExecuteArrayRepeatFixed(frame, instruction);
                break;

            case OpCode.ArrayNewFixedTyped:
                ExecuteArrayNewFixedTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeatFixedTyped:
                ExecuteArrayRepeatFixedTyped(frame, instruction);
                break;

            case OpCode.ArrayLen:
                ExecuteArrayLen(frame);
                break;

            case OpCode.ArrayGet:
                ExecuteArrayGet(frame);
                break;

            case OpCode.ArraySet:
                ExecuteArraySet(frame);
                break;

            case OpCode.ArrayPush:
                ExecuteArrayPush(frame);
                break;

            case OpCode.ArrayPop:
                ExecuteArrayPop(frame);
                break;

            case OpCode.ArrayInsert:
                ExecuteArrayInsert(frame);
                break;

            case OpCode.ArrayRemove:
                ExecuteArrayRemove(frame);
                break;

            case OpCode.ArrayClear:
                ExecuteArrayClear(frame);
                break;

            case OpCode.ArrayIsEmpty:
                ExecuteArrayIsEmpty(frame);
                break;

            case OpCode.ArrayContains:
                ExecuteArrayContains(frame, indexOf: false);
                break;

            case OpCode.ArrayIndexOf:
                ExecuteArrayContains(frame, indexOf: true);
                break;

            case OpCode.ResultOk:
                ExecuteResultOk(frame);
                break;

            case OpCode.ResultErr:
                ExecuteResultErr(frame, instruction);
                break;

            case OpCode.ResultIsOk:
                ExecuteResultIsOk(frame, expected: true);
                break;

            case OpCode.ResultIsErr:
                ExecuteResultIsOk(frame, expected: false);
                break;

            case OpCode.ResultUnwrap:
                ExecuteResultUnwrap(frame, unwrapError: false);
                break;

            case OpCode.ResultUnwrapError:
                ExecuteResultUnwrap(frame, unwrapError: true);
                break;

            case OpCode.ErrorMessage:
                ExecuteErrorMessage(frame);
                break;

            case OpCode.Defer:
                ExecuteDefer(frame, instruction);
                break;

            case OpCode.Panic:
                ExecutePanic(frame);
                break;

            case OpCode.Recover:
                ExecuteRecover(frame);
                break;

            case OpCode.NoPanic:
                Push(Value.FromNoPanic());
                break;

            case OpCode.Jump:
                frame.InstructionIndex = instruction.Operand1;
                break;

            case OpCode.JumpIfFalse:
                ExecuteJumpIfFalse(frame, instruction.Operand1);
                break;

            case OpCode.Call:
                ExecuteCall(frame, instruction);
                break;

            case OpCode.CallBuiltin:
                ExecuteBuiltinCall(frame, instruction);
                break;

            case OpCode.FunctionRef:
                ExecuteFunctionRef(instruction);
                break;

            case OpCode.BuiltinRef:
                ExecuteBuiltinRef(instruction);
                break;

            case OpCode.CallIndirect:
                ExecuteCallIndirect(frame, instruction);
                break;

            case OpCode.MakeClosure:
                ExecuteMakeClosure(frame, instruction);
                break;

            case OpCode.LoadOuter:
                ExecuteLoadOuter(frame, instruction);
                break;

            case OpCode.StoreOuter:
                ExecuteStoreOuter(frame, instruction);
                break;

            case OpCode.Return:
                ExecuteReturn(frame, returnVoid: false);
                break;

            case OpCode.ReturnVoid:
                ExecuteReturn(frame, returnVoid: true);
                break;

            default:
                throw RuntimeError(
                    "未知的操作码 " + (byte)instruction.Code + "。");
        }
    }

    private void LoadLocal(CallFrame frame, int slot)
    {
        FunctionEnvironment environment = frame.Environment;

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "局部变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化。");
        }

        Push(environment.GetValue(slot));
    }

    private void StoreLocal(CallFrame frame, int slot)
    {
        Value value = Pop(frame);
        FunctionEnvironment environment = frame.Environment;
        TypeRef expectedType = environment.GetSlotType(slot);

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的局部变量 '" +
                environment.GetSlotName(slot) + "'。");
        }

        environment.SetValue(slot, value);
    }

    private FunctionEnvironment GetOuterEnvironment(
        CallFrame frame,
        int depth)
    {
        FunctionEnvironment? environment = frame.Environment;

        for (int index = 0; index < depth; index++)
        {
            environment = environment.Parent;

            if (environment is null)
            {
                throw RuntimeError(
                    "外层环境深度 " + depth + " 超出当前可用的闭包环境。");
            }
        }

        return environment;
    }

    private void ExecuteLoadOuter(
        CallFrame frame,
        Instruction instruction)
    {
        int depth = instruction.Operand1;
        int slot = instruction.Operand2;
        FunctionEnvironment environment =
            GetOuterEnvironment(frame, depth);

        if (slot < 0 || slot >= environment.SlotCount)
        {
            throw RuntimeError("load_outer 的槽索引超出范围。");
        }

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "外层变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化。");
        }

        Push(environment.GetValue(slot));
    }

    private void ExecuteStoreOuter(
        CallFrame frame,
        Instruction instruction)
    {
        int depth = instruction.Operand1;
        int slot = instruction.Operand2;
        Value value = Pop(frame);
        FunctionEnvironment environment =
            GetOuterEnvironment(frame, depth);

        if (slot < 0 || slot >= environment.SlotCount)
        {
            throw RuntimeError("store_outer 的槽索引超出范围。");
        }

        TypeRef expectedType = environment.GetSlotType(slot);

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入外层变量 '" +
                environment.GetSlotName(slot) + "'，需要 " +
                TypeName(expectedType) + "。");
        }

        environment.SetValue(slot, value);
    }

    private void LoadGlobal(int slot)
    {
        if (!_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 尚未初始化。");
        }

        Push(_globalValues[slot]);
    }

    private void StoreGlobal(CallFrame frame, int slot)
    {
        if (!_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 尚未初始化，不能赋值。");
        }

        Value value = Pop(frame);
        TypeRef expectedType = _module.Globals[slot].Type;

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的全局变量 '" +
                _module.Globals[slot].Name + "'。");
        }

        _globalValues[slot] = value;
    }

    private void InitGlobal(CallFrame frame, int slot)
    {
        if (_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 已经初始化。");
        }

        Value value = Pop(frame);
        TypeRef expectedType = _module.Globals[slot].Type;

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的全局变量 '" +
                _module.Globals[slot].Name + "'。");
        }

        _globalValues[slot] = value;
        _globalInitialized[slot] = true;
    }

    private void ExecuteNumericBinary(
        CallFrame frame,
        OpCode code)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !TypeRefInfo.IsNumeric(left.Type))
        {
            throw RuntimeError(
                "算术运算需要两个相同类型的数值操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        if (TypeRefInfo.IsInteger(left.Type))
        {
            BigInteger leftValue = left.AsInteger();
            BigInteger rightValue = right.AsInteger();
            BigInteger result;

            switch (code)
            {
                case OpCode.Add:
                    result = leftValue + rightValue;
                    break;

                case OpCode.Sub:
                    result = leftValue - rightValue;
                    break;

                case OpCode.Mul:
                    result = leftValue * rightValue;
                    break;

                case OpCode.Div:
                    if (rightValue.IsZero)
                    {
                        throw RuntimeError(
                            "整数除法的除数为零。");
                    }

                    result = leftValue / rightValue;
                    break;

                default:
                    throw new InvalidOperationException(
                        "非法的算术操作码。");
            }

            Push(CreateIntegerValue(left.Type, result));
            return;
        }

        if (left.Type == TypeRef.Real)
        {
            BigReal leftReal = left.AsReal();
            BigReal rightReal = right.AsReal();

            try
            {
                BigReal result = code switch
                {
                    OpCode.Add => BigReal.Add(
                        leftReal, rightReal, _context),
                    OpCode.Sub => BigReal.Subtract(
                        leftReal, rightReal, _context),
                    OpCode.Mul => BigReal.Multiply(
                        leftReal, rightReal, _context),
                    OpCode.Div => BigReal.Divide(
                        leftReal, rightReal, _context),
                    _ => throw new InvalidOperationException(
                        "非法的算术操作码。")
                };

                Push(Value.FromReal(result));
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }

            return;
        }

        if (left.Type == TypeRef.F32)
        {
            float leftValue = (float)left.AsFloating();
            float rightValue = (float)right.AsFloating();
            float result = code switch
            {
                OpCode.Add => leftValue + rightValue,
                OpCode.Sub => leftValue - rightValue,
                OpCode.Mul => leftValue * rightValue,
                OpCode.Div => leftValue / rightValue,
                _ => throw new InvalidOperationException(
                    "非法的算术操作码。")
            };

            Push(Value.FromF32(result));
            return;
        }

        if (left.Type == TypeRef.F64)
        {
            double leftValue = left.AsFloating();
            double rightValue = right.AsFloating();
            double result = code switch
            {
                OpCode.Add => leftValue + rightValue,
                OpCode.Sub => leftValue - rightValue,
                OpCode.Mul => leftValue * rightValue,
                OpCode.Div => leftValue / rightValue,
                _ => throw new InvalidOperationException(
                    "非法的算术操作码。")
            };

            Push(Value.FromF64(result));
            return;
        }

        throw RuntimeError(
            "算术运算不支持类型 " + TypeName(left.Type) + "。");
    }

    private void ExecuteModulo(CallFrame frame)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !TypeRefInfo.IsInteger(left.Type))
        {
            throw RuntimeError(
                "% 运算需要两个相同类型的整数操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        BigInteger divisor = right.AsInteger();

        if (divisor.IsZero)
        {
            throw RuntimeError("整数取模的除数为零。");
        }

        Push(CreateIntegerValue(
            left.Type,
            left.AsInteger() % divisor));
    }

    private void ExecuteNegate(CallFrame frame)
    {
        Value value = Pop(frame);

        if (TypeRefInfo.IsSignedInteger(value.Type))
        {
            Push(CreateIntegerValue(
                value.Type,
                -value.AsInteger()));
            return;
        }

        if (value.Type == TypeRef.Real)
        {
            Push(Value.FromReal(value.AsReal().Negate()));
            return;
        }

        if (value.Type == TypeRef.F32)
        {
            Push(Value.FromF32(
                -(float)value.AsFloating()));
            return;
        }

        if (value.Type == TypeRef.F64)
        {
            Push(Value.FromF64(-value.AsFloating()));
            return;
        }

        throw RuntimeError(
            "一元负号需要带符号的数值操作数，实际为 " +
            TypeName(value.Type) + "。");
    }

    private void ExecutePower(CallFrame frame)
    {
        (Value baseValue, Value exponentValue) =
            PopBinaryOperands(frame);

        if (!TypeRefInfo.IsInteger(exponentValue.Type))
        {
            throw RuntimeError(
                "** 的指数必须是整数类型，实际为 " +
                TypeName(exponentValue.Type) + "。");
        }

        BigInteger exponent = exponentValue.AsInteger();

        if (TypeRefInfo.IsInteger(baseValue.Type))
        {
            Push(CreateIntegerValue(
                baseValue.Type,
                IntegerPower(
                    baseValue.AsInteger(),
                    exponent)));
            return;
        }

        if (baseValue.Type == TypeRef.Real)
        {
            try
            {
                BigReal result = BigReal.Pow(
                    baseValue.AsReal(),
                    exponent,
                    _context);

                Push(Value.FromReal(result));
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }

            return;
        }

        if (baseValue.Type == TypeRef.F32 ||
            baseValue.Type == TypeRef.F64)
        {
            if (BigInteger.Abs(exponent) > MaxFloatPowerExponent)
            {
                throw RuntimeError(
                    "浮点数幂的指数超出实现资源限制。");
            }

            double exponentDouble = (double)exponent;

            if (baseValue.Type == TypeRef.F32)
            {
                Push(Value.FromF32(
                    MathF.Pow(
                        (float)baseValue.AsFloating(),
                        (float)exponentDouble)));
            }
            else
            {
                Push(Value.FromF64(
                    Math.Pow(
                        baseValue.AsFloating(),
                        exponentDouble)));
            }

            return;
        }

        throw RuntimeError(
            "** 的底数必须是数值类型，实际为 " +
            TypeName(baseValue.Type) + "。");
    }

    private BigInteger IntegerPower(
        BigInteger baseValue,
        BigInteger exponent)
    {
        if (exponent.Sign < 0)
        {
            throw RuntimeError("整数幂的指数不能为负。");
        }

        if (exponent.IsZero)
        {
            return BigInteger.One;
        }

        if (baseValue.IsZero)
        {
            return BigInteger.Zero;
        }

        if (baseValue.IsOne)
        {
            return BigInteger.One;
        }

        if (baseValue == BigInteger.MinusOne)
        {
            return IsEven(exponent)
                ? BigInteger.One
                : BigInteger.MinusOne;
        }

        if (exponent > MaxIntegerPowerExponent)
        {
            throw RuntimeError(
                "整数幂的指数超出实现资源限制。");
        }

        return BigInteger.Pow(baseValue, (int)exponent);
    }

    private void ExecuteEquality(
        CallFrame frame,
        bool negate)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type)
        {
            throw RuntimeError(
                "相等比较需要两个相同类型的值，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        bool equal = ValuesEqual(left, right);

        Push(Value.FromBool(negate ? !equal : equal));
    }

    private bool ValuesEqual(Value left, Value right)
    {
        if (TypeRefInfo.IsInteger(left.Type))
        {
            return left.AsInteger() == right.AsInteger();
        }

        return left.Type.Kind switch
        {
            TypeKind.Real => BigReal.NumericEquals(
                left.AsReal(), right.AsReal()),
            TypeKind.F32 or TypeKind.F64 =>
                left.AsFloating() == right.AsFloating(),
            TypeKind.Char => left.AsChar() == right.AsChar(),
            TypeKind.Bool => left.AsBool() == right.AsBool(),
            TypeKind.String => string.Equals(
                left.AsString(),
                right.AsString(),
                StringComparison.Ordinal),
            TypeKind.Type => left.AsType() == right.AsType(),
            TypeKind.Function => left.AsFunction().Equals(
                right.AsFunction()),
            TypeKind.Error => string.Equals(
                left.AsError(),
                right.AsError(),
                StringComparison.Ordinal),
            TypeKind.Result => left.AsResult().Equals(
                right.AsResult()),
            TypeKind.PanicValue => left.AsPanicValue().Equals(
                right.AsPanicValue()),
            _ => throw RuntimeError(
                "相等比较不支持类型 " + TypeName(left.Type) + "。")
        };
    }

    private void ExecuteRelational(
        CallFrame frame,
        OpCode code)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type ||
            !(TypeRefInfo.IsNumeric(left.Type) ||
              left.Type == TypeRef.Char))
        {
            throw RuntimeError(
                "大小比较需要两个相同类型的数值或 char 操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        bool result;

        if (TypeRefInfo.IsInteger(left.Type))
        {
            int comparison = BigInteger.Compare(
                left.AsInteger(),
                right.AsInteger());

            result = FromComparison(comparison, code);
        }
        else if (left.Type == TypeRef.Char)
        {
            int comparison = left.AsChar().CompareTo(right.AsChar());
            result = FromComparison(comparison, code);
        }
        else if (left.Type == TypeRef.Real)
        {
            int? comparison = BigReal.CompareNumeric(
                left.AsReal(),
                right.AsReal());

            result = comparison.HasValue &&
                FromComparison(comparison.Value, code);
        }
        else
        {
            result = CompareFloating(
                left.AsFloating(),
                right.AsFloating(),
                code);
        }

        Push(Value.FromBool(result));
    }

    private static bool CompareFloating(
        double left,
        double right,
        OpCode code)
    {
        return code switch
        {
            OpCode.Lt => left < right,
            OpCode.Le => left <= right,
            OpCode.Gt => left > right,
            OpCode.Ge => left >= right,
            _ => throw new InvalidOperationException(
                "非法的比较操作码。")
        };
    }

    private static bool FromComparison(
        int comparison,
        OpCode code)
    {
        return code switch
        {
            OpCode.Lt => comparison < 0,
            OpCode.Le => comparison <= 0,
            OpCode.Gt => comparison > 0,
            OpCode.Ge => comparison >= 0,
            _ => throw new InvalidOperationException(
                "非法的比较操作码。")
        };
    }

    private void ExecuteNot(CallFrame frame)
    {
        Value value = Pop(frame);

        if (value.Type != TypeRef.Bool)
        {
            throw RuntimeError(
                "! 运算符需要 bool 操作数，实际为 " +
                TypeName(value.Type) + "。");
        }

        Push(Value.FromBool(!value.AsBool()));
    }

    private void ExecuteIntToReal(CallFrame frame)
    {
        Value value = Pop(frame);

        if (value.Type != TypeRef.Int)
        {
            throw RuntimeError(
                "i2r 需要 int 操作数，实际为 " +
                TypeName(value.Type) + "。");
        }

        try
        {
            Push(Value.FromReal(BigReal.FromInteger(
                value.AsInt(),
                _context)));
        }
        catch (BigRealException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private void ExecuteConvert(
        CallFrame frame,
        int targetCode)
    {
        Value value = Pop(frame);
        TypeRef source = value.Type;

        if (!TypeRefInfo.TryGetScalarType(
                targetCode,
                out TypeRef target))
        {
            throw RuntimeError(
                "无效的转换目标类型编码 " + targetCode + "。");
        }

        if (!TypeRefInfo.IsCastTarget(target))
        {
            throw RuntimeError(
                "无效的转换目标类型编码 " + targetCode + "。");
        }

        if (!TypeRefInfo.CanExplicitConvert(source, target))
        {
            throw RuntimeError(
                "不能把 " + TypeName(source) + " 值转换为 " +
                TypeName(target) + "。");
        }

        if (source == target)
        {
            Push(value);
            return;
        }

        if (TypeRefInfo.IsInteger(target))
        {
            BigInteger integer = ToBigIntegerForCast(value);
            Push(CreateIntegerValue(target, integer));
            return;
        }

        if (target == TypeRef.Char)
        {
            BigInteger integer = ToBigIntegerForCast(value);

            if (integer < 0 ||
                integer > TypeRefInfo.MaxUnicodeCodePoint ||
                !TypeRefInfo.IsValidUnicodeScalar((int)integer))
            {
                throw RuntimeError(
                    "转换结果不是合法的 Unicode 标量值。");
            }

            Push(Value.FromChar((int)integer));
            return;
        }

        switch (target.Kind)
        {
            case TypeKind.Real:
                Push(Value.FromReal(ToBigRealForCast(value)));
                return;

            case TypeKind.F32:
                Push(Value.FromF32(
                    (float)ToDoubleForCast(value)));
                return;

            case TypeKind.F64:
                Push(Value.FromF64(ToDoubleForCast(value)));
                return;

            case TypeKind.Error:
                if (!value.IsString)
                {
                    throw RuntimeError(
                        "只能把 string 转换为 error。");
                }

                Push(Value.FromError(value.AsString()));
                return;

            default:
                throw RuntimeError(
                    "不支持的转换目标类型 " +
                    TypeName(target) + "。");
        }
    }

    private void ExecuteArrayNew(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteResultOk(CallFrame frame)
    {
        Value value = Pop(frame);

        if (!TypeRefInfo.IsValueType(value.Type))
        {
            throw RuntimeError("Result.Ok 需要值类型。");
        }

        Push(Value.FromResult(ResultValue.Ok(value)));
    }

    private void ExecuteResultErr(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef resultType = GetResultTypeConstant(
            instruction.Operand1);
        Value error = Pop(frame);

        if (!error.IsError)
        {
            throw RuntimeError(
                "Result.Err 需要 error 值，实际为 " +
                TypeName(error.Type) + "。");
        }

        Push(Value.FromResult(
            ResultValue.ErrorOf(resultType, error)));
    }

    private void ExecuteResultIsOk(CallFrame frame, bool expected)
    {
        ResultValue result = PopResult(
            frame,
            expected ? "isOk" : "isErr");
        Push(Value.FromBool(result.IsOk == expected));
    }

    private void ExecuteResultUnwrap(
        CallFrame frame,
        bool unwrapError)
    {
        ResultValue result = PopResult(
            frame,
            unwrapError ? "unwrapError" : "unwrap");

        if (unwrapError)
        {
            if (result.IsOk)
            {
                RaisePanic("不能从 Ok 结果中解包错误。");
            }

            Push(result.Error);
            return;
        }

        if (!result.IsOk)
        {
            RaisePanic("不能从 Err 结果中解包成功值。");
        }

        Push(result.Value);
    }

    private void ExecuteErrorMessage(CallFrame frame)
    {
        Value value = Pop(frame);

        if (!value.IsError)
        {
            throw RuntimeError(
                "errorMessage 需要 error 值，实际为 " +
                TypeName(value.Type) + "。");
        }

        Push(Value.FromString(value.AsError()));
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

    private TypeRef GetResultTypeConstant(int constantIndex)
    {
        if (constantIndex < 0 ||
            constantIndex >= _module.Constants.Count)
        {
            throw RuntimeError(
                "Result 类型常量索引超出范围：" +
                constantIndex + "。");
        }

        Value descriptor = _module.Constants[constantIndex];

        if (!descriptor.IsType ||
            !descriptor.AsType().IsResult)
        {
            throw RuntimeError(
                "Result 类型常量必须是 Result 类型值。");
        }

        return descriptor.AsType();
    }

    private ResultValue PopResult(CallFrame frame, string operation)
    {
        Value value = Pop(frame);

        if (!value.IsResult)
        {
            throw RuntimeError(
                operation + " 需要 Result 值，实际为 " +
                TypeName(value.Type) + "。");
        }

        return value.AsResult();
    }

    private void ExecuteArrayNewTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int count)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            count > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + count +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        Value[] values = PopArguments(frame, count);

        foreach (Value value in values)
        {
            EnsureArrayElementType(
                value,
                elementType,
                "数组字面量元素");
        }

        var array = new ArrayValue(
            TypeRef.DynamicArrayOf(elementType));

        foreach (Value value in values)
        {
            array.Add(value);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayNewFixed(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewFixedTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewFixedWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int length)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            length > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + length +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        Value[] values = PopArguments(frame, length);

        foreach (Value value in values)
        {
            EnsureArrayElementType(
                value,
                elementType,
                "固定长度数组元素");
        }

        var array = new ArrayValue(
            TypeRef.FixedArrayOf(elementType, length));

        for (int index = 0; index < values.Length; index++)
        {
            array.Set(index, values[index]);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayRepeat(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatWithElementType(frame, elementType);
    }

    private void ExecuteArrayRepeatTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatWithElementType(frame, elementType);
    }

    private void ExecuteArrayRepeatWithElementType(
        CallFrame frame,
        TypeRef elementType)
    {
        EnsureStack(frame, 2);
        Value countValue = Pop(frame);
        Value elementValue = Pop(frame);

        EnsureArrayElementType(
            elementValue,
            elementType,
            "数组重复元素");

        if (!TypeRefInfo.IsInteger(countValue.Type))
        {
            throw RuntimeError(
                "数组重复数量必须是整数类型，实际为 " +
                TypeName(countValue.Type) + "。");
        }

        BigInteger countBig = countValue.AsInteger();

        if (countBig < 0)
        {
            throw RuntimeError(
                "数组长度不能为负数：" + countBig + "。");
        }

        if (_options.MaxArrayLength is int maxArrayLength &&
            countBig > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + countBig +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        int count = (int)countBig;
        var array = new ArrayValue(
            TypeRef.DynamicArrayOf(elementType));

        for (int index = 0; index < count; index++)
        {
            array.Add(elementValue);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayRepeatFixed(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayRepeatFixedTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayRepeatFixedWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int length)
    {
        EnsureStack(frame, 1);
        Value elementValue = Pop(frame);

        if (_options.MaxArrayLength is int maxArrayLength &&
            length > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + length +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        EnsureArrayElementType(
            elementValue,
            elementType,
            "数组重复元素");

        var array = new ArrayValue(
            TypeRef.FixedArrayOf(elementType, length));

        for (int index = 0; index < length; index++)
        {
            array.Set(index, elementValue);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayLen(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "len");

        Push(Value.FromInt(new BigInteger(array.Count)));
    }

    private void ExecuteArrayGet(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "数组下标读取");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        Push(array[index]);
    }

    private void ExecuteArraySet(CallFrame frame)
    {
        EnsureStack(frame, 3);
        Value value = Pop(frame);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "数组下标赋值");

        TypeRef elementType = GetArrayElementType(array);
        EnsureArrayElementType(value, elementType, "数组下标赋值");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        array.Set(index, value);
    }

    private void ExecuteArrayPush(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "push");

        RequireDynamicArray(array, "push");
        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            "push 元素");
        EnsureArrayCapacity(array);

        array.Add(value);
    }

    private void ExecuteArrayPop(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "pop");

        RequireDynamicArray(array, "pop");

        if (array.Count == 0)
        {
            throw RuntimeError("不能对空数组执行 pop。");
        }

        Push(array.RemoveAt(array.Count - 1));
    }

    private void ExecuteArrayInsert(CallFrame frame)
    {
        EnsureStack(frame, 3);
        Value value = Pop(frame);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "insert");

        RequireDynamicArray(array, "insert");
        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            "insert 元素");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: true,
            "插入位置");

        EnsureArrayCapacity(array);
        array.Insert(index, value);
    }

    private void ExecuteArrayRemove(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "remove");

        RequireDynamicArray(array, "remove");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        Push(array.RemoveAt(index));
    }

    private void ExecuteArrayClear(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "clear");

        RequireDynamicArray(array, "clear");
        array.Clear();
    }

    private void ExecuteArrayIsEmpty(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "isEmpty");

        Push(Value.FromBool(array.Count == 0));
    }

    private void ExecuteArrayContains(
        CallFrame frame,
        bool indexOf)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value arrayValue = Pop(frame);
        string operation = indexOf ? "indexOf" : "contains";
        ArrayValue array = RequireArray(arrayValue, operation);

        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            operation + " 元素");

        int found = -1;

        for (int index = 0; index < array.Count; index++)
        {
            if (ValuesEqual(array[index], value))
            {
                found = index;
                break;
            }
        }

        if (indexOf)
        {
            Push(Value.FromInt(new BigInteger(found)));
        }
        else
        {
            Push(Value.FromBool(found >= 0));
        }
    }

    private TypeRef GetArrayElementTypeOperand(int code)
    {
        if (!TypeRefInfo.TryGetScalarType(
                code,
                out TypeRef elementType) ||
            !TypeRefInfo.IsValueType(elementType))
        {
            throw RuntimeError(
                "无效的数组元素类型编码 " + code + "。");
        }

        return elementType;
    }

    private TypeRef GetTypedArrayElementTypeOperand(int constantIndex)
    {
        if (constantIndex < 0 ||
            constantIndex >= _module.Constants.Count)
        {
            throw RuntimeError(
                "数组元素类型常量索引超出范围：" + constantIndex + "。");
        }

        Value descriptor = _module.Constants[constantIndex];

        if (!descriptor.IsType)
        {
            throw RuntimeError(
                "数组元素类型常量必须是 type 值。");
        }

        TypeRef elementType = descriptor.AsType();

        if (!TypeRefInfo.IsValid(elementType) ||
            !TypeRefInfo.IsValueType(elementType) ||
            elementType.IsArray)
        {
            throw RuntimeError(
                "无效的数组元素类型 " + TypeName(elementType) + "。");
        }

        return elementType;
    }

    private ArrayValue RequireArray(
        Value value,
        string operation)
    {
        if (!value.IsArray)
        {
            throw RuntimeError(
                "数组操作 " + operation + " 需要数组值，实际为 " +
                TypeName(value.Type) + "。");
        }

        return value.AsArray();
    }

    private static TypeRef GetArrayElementType(ArrayValue array)
    {
        return array.Type.ElementType ??
            throw new InvalidOperationException(
                "数组类型缺少元素类型。");
    }

    private void EnsureArrayElementType(
        Value value,
        TypeRef elementType,
        string context)
    {
        if (value.Type != elementType)
        {
            throw RuntimeError(
                context + "的类型为 " +
                TypeName(value.Type) +
                "，但数组元素类型是 " +
                TypeName(elementType) + "。");
        }
    }

    private void RequireDynamicArray(
        ArrayValue array,
        string operation)
    {
        if (array.Type.IsFixedArray)
        {
            throw RuntimeError(
                "固定长度数组不支持 " + operation + " 操作。");
        }
    }

    private void EnsureArrayCapacity(ArrayValue array)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            array.Count >= maxArrayLength)
        {
            throw RuntimeError(
                "数组长度超过最大数组长度 " + maxArrayLength + "。");
        }
    }

    private int ResolveArrayIndex(
        Value indexValue,
        int count,
        bool allowEnd,
        string context)
    {
        if (!TypeRefInfo.IsInteger(indexValue.Type))
        {
            throw RuntimeError(
                context + "必须是整数类型，实际为 " +
                TypeName(indexValue.Type) + "。");
        }

        BigInteger index = indexValue.AsInteger();

        if (index < 0)
        {
            throw RuntimeError(
                context + "不能为负数：" + index + "。");
        }

        if (index > count ||
            (!allowEnd && index == count))
        {
            throw RuntimeError(
                context + " " + index +
                " 超出范围，当前数组长度为 " + count + "。");
        }

        return (int)index;
    }

    private BigInteger ToBigIntegerForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            return value.AsInteger();
        }

        if (value.Type == TypeRef.Char)
        {
            return new BigInteger(value.AsChar());
        }

        if (value.Type == TypeRef.Real)
        {
            BigReal real = value.AsReal();

            if (!real.IsFinite)
            {
                throw RuntimeError(
                    "不能把非有限实数转换为整数。");
            }

            try
            {
                return real.ToBigInteger();
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            double floating = value.AsFloating();

            if (!double.IsFinite(floating))
            {
                throw RuntimeError(
                    "不能把非有限浮点数转换为整数。");
            }

            return new BigInteger(Math.Truncate(floating));
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为整数。");
    }

    private BigReal ToBigRealForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            try
            {
                return BigReal.FromInteger(
                    value.AsInteger(),
                    _context);
            }
            catch (BigRealException exception)
            {
                throw RuntimeError(exception.Message);
            }
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            return DoubleToBigReal(value.AsFloating());
        }

        if (value.Type == TypeRef.Real)
        {
            return value.AsReal();
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为 real。");
    }

    private double ToDoubleForCast(Value value)
    {
        if (TypeRefInfo.IsInteger(value.Type))
        {
            BigInteger integer = value.AsInteger();

            try
            {
                return (double)integer;
            }
            catch (OverflowException)
            {
                return integer.Sign < 0
                    ? double.NegativeInfinity
                    : double.PositiveInfinity;
            }
        }

        if (value.Type == TypeRef.Real)
        {
            return BigRealToDouble(value.AsReal());
        }

        if (value.Type == TypeRef.F32 ||
            value.Type == TypeRef.F64)
        {
            return value.AsFloating();
        }

        throw new InvalidOperationException(
            "不能从类型 " + TypeName(value.Type) + " 转换为浮点数。");
    }

    private double BigRealToDouble(BigReal value)
    {
        if (value.IsNaN)
        {
            return double.NaN;
        }

        if (value.Kind == BigRealKind.PositiveInfinity)
        {
            return double.PositiveInfinity;
        }

        if (value.Kind == BigRealKind.NegativeInfinity)
        {
            return double.NegativeInfinity;
        }

        if (double.TryParse(
                value.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double result))
        {
            return result;
        }

        throw RuntimeError("实数无法转换为浮点数。");
    }

    private BigReal DoubleToBigReal(double value)
    {
        if (double.IsNaN(value))
        {
            return BigReal.NaN;
        }

        if (double.IsPositiveInfinity(value))
        {
            return BigReal.PositiveInfinity;
        }

        if (double.IsNegativeInfinity(value))
        {
            return BigReal.NegativeInfinity;
        }

        try
        {
            return BigReal.Parse(
                value.ToString("R", CultureInfo.InvariantCulture),
                _context);
        }
        catch (FormatException exception)
        {
            throw RuntimeError(
                "浮点数转换为 real 失败：" + exception.Message);
        }
        catch (BigRealException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private void ExecuteJumpIfFalse(
        CallFrame frame,
        int target)
    {
        Value condition = Pop(frame);

        if (condition.Type != TypeRef.Bool)
        {
            throw RuntimeError(
                "jump_if_false 需要 bool 条件，实际为 " +
                TypeName(condition.Type) + "。");
        }

        if (!condition.AsBool())
        {
            frame.InstructionIndex = target;
        }
    }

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

    private void Push(Value value)
    {
        if (_options.MaxOperandStack is int maxOperandStack &&
            _stack.Count >= maxOperandStack)
        {
            throw RuntimeError(
                "超过最大操作数栈大小 " + maxOperandStack + "。");
        }

        _stack.Add(value);
    }

    private Value CreateIntegerValue(
        TypeRef type,
        BigInteger value)
    {
        if (type == TypeRef.Int)
        {
            return Value.FromInt(value);
        }

        if (!TypeRefInfo.TryGetFixedIntegerRange(
                type,
                out BigInteger min,
                out BigInteger max))
        {
            throw new InvalidOperationException(
                "类型不是整数类型：" + TypeName(type) + "。");
        }

        if (value < min || value > max)
        {
            throw RuntimeError(
                "结果超出 " + TypeName(type) + " 的范围。");
        }

        return Value.FromFixedInteger(type, value);
    }

    private Value Pop(CallFrame frame)
    {
        if (_stack.Count <= frame.StackBase)
        {
            throw RuntimeError("操作数栈下溢。");
        }

        Value value = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return value;
    }

    private void EnsureStack(CallFrame frame, int count)
    {
        if (_stack.Count - frame.StackBase < count)
        {
            throw RuntimeError("操作数栈下溢。");
        }
    }

    private (Value Left, Value Right) PopBinaryOperands(
        CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value right = Pop(frame);
        Value left = Pop(frame);
        return (left, right);
    }

    private Value[] PopArguments(
        CallFrame frame,
        int count)
    {
        EnsureStack(frame, count);
        var arguments = new Value[count];

        for (int index = count - 1; index >= 0; index--)
        {
            arguments[index] = Pop(frame);
        }

        return arguments;
    }

    private void WriteTrace(
        CallFrame frame,
        int instructionIndex,
        Instruction instruction)
    {
        if (_traceWriter is null)
        {
            return;
        }

        var builder = new StringBuilder();
        builder.Append("[step ")
            .Append(_stepCount)
            .Append("] ")
            .Append(frame.Function.Name)
            .Append('[')
            .Append(instructionIndex)
            .Append("] ")
            .Append(instruction)
            .Append(" | stack: [");

        for (int index = frame.StackBase;
             index < _stack.Count;
             index++)
        {
            if (index > frame.StackBase)
            {
                builder.Append(", ");
            }

            builder.Append(FormatTraceValue(_stack[index]));
        }

        builder.Append(']');
        _traceWriter.WriteLine(builder.ToString());
    }

    private VmRuntimeException RuntimeError(string message)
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

        return new VmRuntimeException(
            message,
            location,
            functionName,
            instructionIndex,
            callStack);
    }

    private IReadOnlyList<VmStackFrame> CaptureCallStack()
    {
        if (_frames.Count == 0)
        {
            return Array.Empty<VmStackFrame>();
        }

        var callStack = new VmStackFrame[_frames.Count];

        for (int index = _frames.Count - 1; index >= 0; index--)
        {
            CallFrame frame = _frames[index];
            int instructionIndex =
                index == _frames.Count - 1 &&
                _currentInstructionIndex >= 0
                    ? _currentInstructionIndex
                    : frame.InstructionIndex - 1;

            if (instructionIndex < 0)
            {
                instructionIndex = 0;
            }

            SourceLocation? location = TryGetSourceLocation(
                frame.FunctionId,
                instructionIndex);

            callStack[_frames.Count - 1 - index] = new VmStackFrame(
                frame.Function.Name,
                instructionIndex,
                location);
        }

        return Array.AsReadOnly(callStack);
    }

    private SourceLocation? TryGetSourceLocation(
        int functionId,
        int instructionIndex)
    {
        DebugInfo? debugInfo = _module.DebugInfo;

        if (debugInfo is null ||
            functionId < 0 ||
            functionId >= debugInfo.FunctionSpans.Count)
        {
            return null;
        }

        IReadOnlyList<DebugSpan> spans =
            debugInfo.FunctionSpans[functionId];

        int low = 0;
        int high = spans.Count - 1;

        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            DebugSpan span = spans[middle];

            if (span.InstructionIndex == instructionIndex)
            {
                return new SourceLocation(
                    debugInfo.Files[span.FileId],
                    span.Line,
                    span.Column,
                    span.Offset);
            }

            if (span.InstructionIndex < instructionIndex)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return null;
    }

    private static string FormatValue(Value value)
    {
        return value.ToString();
    }

    private static string FormatTraceValue(Value value)
    {
        string typeName = TypeRefInfo.ToKeyword(value.Type);

        string content = value.Type.Kind switch
        {
            TypeKind.Bool => value.AsBool() ? "true" : "false",
            TypeKind.String => QuoteForTrace(value.AsString()),
            TypeKind.Char => QuoteForTrace(value.ToString()),
            _ => value.ToString()
        };

        return typeName + ":" + content;
    }

    private static string QuoteForTrace(string text)
    {
        var builder = new StringBuilder(text.Length + 2);
        builder.Append('"');

        foreach (char character in text)
        {
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;

                case '\\':
                    builder.Append("\\\\");
                    break;

                case '\n':
                    builder.Append("\\n");
                    break;

                case '\r':
                    builder.Append("\\r");
                    break;

                case '\t':
                    builder.Append("\\t");
                    break;

                default:
                    if (char.IsControl(character))
                    {
                        builder.Append("\\u").Append(
                            ((int)character).ToString(
                                "X4",
                                CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static bool IsEven(BigInteger value)
    {
        return (value & BigInteger.One).IsZero;
    }

    private static string TypeName(TypeRef type)
    {
        return TypeRefInfo.IsValid(type)
            ? TypeRefInfo.ToKeyword(type)
            : "<未知类型>";
    }

    private sealed class DeferredCall
    {
        public DeferredCall(
            FunctionValue target,
            Value[] arguments)
        {
            Target = target;
            Arguments = arguments;
        }

        public FunctionValue Target { get; }

        public Value[] Arguments { get; }
    }

    private sealed record PanicState(
        PanicValue Value,
        SourceLocation? Location,
        string? FunctionName,
        int? InstructionIndex,
        IReadOnlyList<VmStackFrame> CallStack);

    private sealed class LanguagePanicException : Exception
    {
        public LanguagePanicException(PanicState state)
            : base(state.Value.Message)
        {
            State = state;
        }

        public PanicState State { get; }
    }

    private sealed class CallFrame
    {
        public CallFrame(
            int functionId,
            FunctionInfo function,
            FunctionEnvironment environment,
            int stackBase)
        {
            FunctionId = functionId;
            Function = function;
            Environment = environment;
            StackBase = stackBase;
        }

        public int FunctionId { get; }

        public FunctionInfo Function { get; }

        public FunctionEnvironment Environment { get; }

        public int StackBase { get; }

        public int InstructionIndex { get; set; }

        public List<DeferredCall> DeferredCalls { get; } = new();

        public bool PendingReturn { get; set; }

        public bool PendingReturnVoid { get; set; }

        public Value PendingReturnValue { get; set; }

        public bool IsUnwinding { get; set; }

        public bool IsDeferredInvocation { get; set; }

        public bool DeferPhaseStarted { get; set; }

        public int NextDeferredIndex { get; set; } = -1;
    }
}
