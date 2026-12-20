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
///
/// 实现按职责拆分到 VirtualMachine.*.cs；CallFrame、DeferredCall、
/// PanicState 和 LanguagePanicException 位于独立文件。
/// </summary>
public sealed partial class VirtualMachine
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
}
