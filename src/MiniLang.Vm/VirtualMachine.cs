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
/// - 整数和实数运算使用 MiniLang.Numerics 的任意精度类型；
/// - 可选输出逐指令执行跟踪和最大执行步数限制；
/// - 运行时错误附带活动调用栈。
/// </summary>
public sealed class VirtualMachine
{
    private static readonly BigInteger MaxIntegerPowerExponent =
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
            stackBase: 0));

        while (_frames.Count > 0)
        {
            CallFrame frame = _frames[^1];
            int instructionIndex = frame.InstructionIndex;

            _currentFunctionId = frame.FunctionId;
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

        return new VmExecutionResult(_stepCount);
    }

    private void ResetState()
    {
        _stack.Clear();
        _frames.Clear();
        _stepCount = 0;
        _currentFunctionId = -1;
        _currentInstructionIndex = -1;
        _globalValues = new Value[_module.Globals.Count];
        _globalInitialized = new bool[_module.Globals.Count];
    }

    private CallFrame CreateFrame(
        int functionId,
        Value[] arguments,
        int stackBase)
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

        var locals = new Value[slotCount];
        var localInitialized = new bool[slotCount];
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

            locals[index] = argument;
            localInitialized[index] = true;
        }

        return new CallFrame(
            functionId,
            function,
            locals,
            localInitialized,
            slotTypes,
            slotNames,
            stackBase);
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
        if (!frame.LocalInitialized[slot])
        {
            throw RuntimeError(
                "局部变量 '" + frame.SlotNames[slot] +
                "' 尚未初始化。");
        }

        Push(frame.Locals[slot]);
    }

    private void StoreLocal(CallFrame frame, int slot)
    {
        Value value = Pop(frame);
        TypeRef expectedType = frame.SlotTypes[slot];

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的局部变量 '" +
                frame.SlotNames[slot] + "'。");
        }

        frame.Locals[slot] = value;
        frame.LocalInitialized[slot] = true;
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

        if (left.Type != right.Type || !IsNumeric(left.Type))
        {
            throw RuntimeError(
                "算术运算需要两个相同类型的 int 或 real 操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        if (left.Type == TypeRef.Int)
        {
            BigInteger leftValue = left.AsInt();
            BigInteger rightValue = right.AsInt();

            switch (code)
            {
                case OpCode.Add:
                    Push(Value.FromInt(leftValue + rightValue));
                    return;

                case OpCode.Sub:
                    Push(Value.FromInt(leftValue - rightValue));
                    return;

                case OpCode.Mul:
                    Push(Value.FromInt(leftValue * rightValue));
                    return;

                case OpCode.Div:
                    if (rightValue.IsZero)
                    {
                        throw RuntimeError(
                            "整数除法的除数为零。");
                    }

                    Push(Value.FromInt(leftValue / rightValue));
                    return;
            }
        }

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
    }

    private void ExecuteModulo(CallFrame frame)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != TypeRef.Int ||
            right.Type != TypeRef.Int)
        {
            throw RuntimeError(
                "% 运算需要两个 int 操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        BigInteger divisor = right.AsInt();

        if (divisor.IsZero)
        {
            throw RuntimeError("整数取模的除数为零。");
        }

        Push(Value.FromInt(left.AsInt() % divisor));
    }

    private void ExecuteNegate(CallFrame frame)
    {
        Value value = Pop(frame);

        switch (value.Type)
        {
            case TypeRef.Int:
                Push(Value.FromInt(-value.AsInt()));
                return;

            case TypeRef.Real:
                Push(Value.FromReal(value.AsReal().Negate()));
                return;

            default:
                throw RuntimeError(
                    "一元负号需要 int 或 real 操作数，实际为 " +
                    TypeName(value.Type) + "。");
        }
    }

    private void ExecutePower(CallFrame frame)
    {
        (Value baseValue, Value exponentValue) =
            PopBinaryOperands(frame);

        if (exponentValue.Type != TypeRef.Int)
        {
            throw RuntimeError(
                "** 的指数必须是 int，实际为 " +
                TypeName(exponentValue.Type) + "。");
        }

        BigInteger exponent = exponentValue.AsInt();

        switch (baseValue.Type)
        {
            case TypeRef.Int:
                Push(Value.FromInt(IntegerPower(
                    baseValue.AsInt(),
                    exponent)));
                return;

            case TypeRef.Real:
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

            default:
                throw RuntimeError(
                    "** 的底数必须是 int 或 real，实际为 " +
                    TypeName(baseValue.Type) + "。");
        }
    }

    private BigInteger IntegerPower(
        BigInteger baseValue,
        BigInteger exponent)
    {
        if (exponent.Sign < 0)
        {
            throw RuntimeError("int ** int 的指数不能为负。");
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

        bool equal = left.Type switch
        {
            TypeRef.Int => left.AsInt() == right.AsInt(),
            TypeRef.Real => BigReal.NumericEquals(
                left.AsReal(), right.AsReal()),
            TypeRef.Bool => left.AsBool() == right.AsBool(),
            TypeRef.String => string.Equals(
                left.AsString(),
                right.AsString(),
                StringComparison.Ordinal),
            _ => throw RuntimeError(
                "相等比较不支持类型 " + TypeName(left.Type) + "。")
        };

        Push(Value.FromBool(negate ? !equal : equal));
    }

    private void ExecuteRelational(
        CallFrame frame,
        OpCode code)
    {
        (Value left, Value right) = PopBinaryOperands(frame);

        if (left.Type != right.Type || !IsNumeric(left.Type))
        {
            throw RuntimeError(
                "大小比较需要两个相同类型的 int 或 real 操作数，实际为 " +
                TypeName(left.Type) + " 和 " +
                TypeName(right.Type) + "。");
        }

        bool result;

        if (left.Type == TypeRef.Int)
        {
            int comparison = BigInteger.Compare(
                left.AsInt(),
                right.AsInt());

            result = FromComparison(comparison, code);
        }
        else
        {
            int? comparison = BigReal.CompareNumeric(
                left.AsReal(),
                right.AsReal());

            result = comparison.HasValue &&
                FromComparison(comparison.Value, code);
        }

        Push(Value.FromBool(result));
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
            stackBase);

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

        try
        {
            switch (builtin.Id)
            {
                case BuiltinId.PrintInt:
                case BuiltinId.PrintReal:
                case BuiltinId.PrintBool:
                case BuiltinId.PrintString:
                    _output.WriteLine(FormatValue(argument));
                    return null;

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

                case BuiltinId.ToStringInt:
                case BuiltinId.ToStringReal:
                case BuiltinId.ToStringBool:
                    return Value.FromString(FormatValue(argument));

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

            _frames.RemoveAt(_frames.Count - 1);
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

        Push(result);
        _frames.RemoveAt(_frames.Count - 1);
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
        return value.Type switch
        {
            TypeRef.Int => value.AsInt().ToString(
                CultureInfo.InvariantCulture),
            TypeRef.Real => value.AsReal().ToString(),
            TypeRef.Bool => value.AsBool() ? "true" : "false",
            TypeRef.String => value.AsString(),
            _ => throw new InvalidOperationException(
                "未知的值类型。")
        };
    }

    private static string FormatTraceValue(Value value)
    {
        string typeName = TypeRefInfo.ToKeyword(value.Type);

        string content = value.Type switch
        {
            TypeRef.Int => value.AsInt().ToString(
                CultureInfo.InvariantCulture),
            TypeRef.Real => value.AsReal().ToString(),
            TypeRef.Bool => value.AsBool() ? "true" : "false",
            TypeRef.String => QuoteForTrace(value.AsString()),
            _ => "?"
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

    private static bool IsNumeric(TypeRef type)
    {
        return type == TypeRef.Int || type == TypeRef.Real;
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

    private sealed class CallFrame
    {
        public CallFrame(
            int functionId,
            FunctionInfo function,
            Value[] locals,
            bool[] localInitialized,
            TypeRef[] slotTypes,
            string[] slotNames,
            int stackBase)
        {
            FunctionId = functionId;
            Function = function;
            Locals = locals;
            LocalInitialized = localInitialized;
            SlotTypes = slotTypes;
            SlotNames = slotNames;
            StackBase = stackBase;
        }

        public int FunctionId { get; }

        public FunctionInfo Function { get; }

        public Value[] Locals { get; }

        public bool[] LocalInitialized { get; }

        public TypeRef[] SlotTypes { get; }

        public string[] SlotNames { get; }

        public int StackBase { get; }

        public int InstructionIndex { get; set; }
    }
}
